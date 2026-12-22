using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction;
using Homestead.Ships;
using Homestead.Yard;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Service
{
    /// <summary>
    /// What the maintenance of a ship at a node shares (todo/eng-tz.md Э9г, Э9д): which node the ship stands at and what is there, which
    /// nodes are in a work already (one node — one work), the giving back of a dropped work's materials and kits.
    /// </summary>
    internal static class NodeUpkeep
    {
        static string U(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Upkeep_" + key, args);

        /// <summary>The ship, or null. One destroyed or taken whole into a colony (Poof) while the game flies it stays in the game's list
        /// without parts till the scene changes: it is gone too.</summary>
        public static Vessel Find(Guid id) =>
            FlightGlobals.Vessels?.FirstOrDefault(v => v != null && v.id == id && v.state != Vessel.State.DEAD && !(v.loaded && v.parts.Count == 0));

        /// <summary>The depot of the node the ship stands at; null — none there.</summary>
        public static IDepot DepotAt(Vessel v, out string body, out string biome)
        {
            body = v?.mainBody?.name;
            biome = v == null ? null : Homestead_AbstractPartModule.GetVesselBiome(v);
            var reg = Routes.Fleets.Registry;
            if (reg == null || string.IsNullOrEmpty(body) || string.IsNullOrEmpty(biome) || !reg.HasEstablishedDepot(body, biome)) return null;
            return reg.TryGetDepot(body, biome, out var depot) ? depot : null;
        }

        public static IResourceStream Stream(IDepot depot, string resource) => depot?.GetResources()?.FirstOrDefault(r => r.ResourceName == resource);

        public static bool HasShop(IDepot depot) => (Stream(depot, ServiceOrder.Maintenance)?.Incoming ?? 0) > 0;

        public static bool HasYard(IDepot depot) => Shipyard.LimitT(depot) > 0;

        /// <summary>«в работе: верфь Mun:Orbit» — the node of the part (<see cref="ServiceOrder.Whole"/> — any of it) is in a work; null — free.</summary>
        public static string Busy(Vessel ship, uint part, string type)
        {
            foreach (var j in ConstructionScenario.AllJobs)
                if (j.IsService && j.Upkeep != null && j.Upkeep.Has(part, type)) return U(j.Upkeep.IsShop ? "BusyShop" : "BusyYard", j.Node);
            if (ship != null && ship.loaded)
                foreach (var m in ship.FindPartModulesImplementing<Homestead_ModuleWorkshop>())
                    if (m != null && m.Has(part, type)) return U("BusyAboard");
            return null;
        }

        /// <summary>The works of a ship at nodes.</summary>
        public static List<JobRecord> WorksOf(Vessel ship) =>
            ship == null ? new List<JobRecord>() : ConstructionScenario.AllJobs.Where(j => j.IsService && j.Upkeep != null && j.Upkeep.VesselId == ship.id).ToList();

        /// <summary>Tonnes of materials back into the ship's tanks, as much as they take; t given, <paramref name="lost"/> — what did not go in.</summary>
        public static double GiveBack(Vessel ship, IDictionary<string, double> tonnes, out double lost)
        {
            double given = 0;
            lost = 0;
            Acceptance.AcceptanceRun.Touched(ship);
            foreach (var kv in tonnes.Where(t => t.Value > 1e-9))
            {
                double density = ServiceData.Density(kv.Key), units = density > 0 ? kv.Value / density : 0, left = units;
                if (ship != null && units > 0)
                {
                    if (ship.loaded) left -= Math.Max(0, -ship.rootPart.RequestResource(ServiceData.Id(kv.Key), -units, ResourceFlowMode.ALL_VESSEL));
                    else if (ship.protoVessel != null)
                        foreach (var r in ship.protoVessel.protoPartSnapshots.SelectMany(p => p.resources).Where(r => r.resourceName == kv.Key))
                        {
                            double add = Math.Min(left, Math.Max(0, r.maxAmount - r.amount));
                            r.amount += add;
                            left -= add;
                        }
                }
                left = Math.Max(0, left);
                given += (units - left) * density;
                lost += density > 0 ? left * density : kv.Value;
            }
            return given;
        }

        /// <summary>Repair kits put on the node's warehouse as one place; false — not (KSP.log says).</summary>
        public static bool KitsToStore(string body, string biome, int kits, string from)
        {
            try
            {
                var prefab = PartLoader.getPartInfoByName(FlightRepair.KitPart)?.partPrefab ?? throw new InvalidOperationException("no part " + FlightRepair.KitPart);
                var node = new ConfigNode("PART");
                new ProtoPartSnapshot(prefab, null).Save(node);
                if (ConstructionScenario.Add(body, biome, node, kits, true, from) != null) return true;
                Debug.LogError($"[Homestead] service: {kits} repair kits of «{from}» not put on the warehouse of {body}:{biome} — its scenario is not there");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] service: {kits} repair kits of «{from}» not put on the warehouse of {body}:{biome}: {e}");
            }
            return false;
        }
    }

    /// <summary>
    /// In flight: the buttons «ТО на верфи» and «ТО в мастерской» on the pods and probe cores of the loaded ships standing at a node that has
    /// one (looked at every two seconds), and a ship in such a work that docks — the work is dropped before its tanks become the other
    /// ship's too (a kerbal sitting down or a single part put on it is not a docking).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class NodeUpkeepWatch : MonoBehaviour
    {
        const float Every = 2;
        float next;
        bool failed;

        void Start() => GameEvents.onPartCouple.Add(OnCouple);

        void OnDestroy() => GameEvents.onPartCouple.Remove(OnCouple);

        void OnCouple(GameEvents.FromToAction<Part, Part> e)
        {
            try
            {
                Vessel a = e.from?.vessel, b = e.to?.vessel;
                if (a == null || b == null || a == b) return;
                // «from» is the ship that goes: whatever it joins, its tanks are the other's from here
                foreach (var (ship, other, goes) in new[] { (a, b, true), (b, a, false) })
                    if (!other.isEVA && (goes || other.parts.Count > 1))
                        foreach (var j in NodeUpkeep.WorksOf(ship))
                            Messenger.DisplayMessage(Jobs.DropService(j, Localizer.Format("#LOC_Homestead_Upkeep_ShipDocked", ship.vesselName, j.Node)));
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] service: the maintenance of a docking ship not dropped: {ex}");
            }
        }

        void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + Every;
            try
            {
                foreach (var v in FlightGlobals.VesselsLoaded ?? new List<Vessel>())
                {
                    if (v == null || v.isEVA) continue;
                    var depot = ServiceData.On ? NodeUpkeep.DepotAt(v, out _, out _) : null;
                    bool yard = depot != null && NodeUpkeep.HasYard(depot), shop = depot != null && NodeUpkeep.HasShop(depot);
                    foreach (var p in v.parts)
                        if (p != null && (p == v.rootPart || p.Modules.GetModule<ModuleCommand>() != null))
                            p.Modules.GetModule<Homestead_PartRecord>()?.NodeButtons(yard, shop);
                }
            }
            catch (Exception e)
            {
                if (!failed) Debug.LogError($"[Homestead] service: the buttons of the maintenance at a node not set (logged once a scene): {e}");
                failed = true;
            }
        }
    }
}
