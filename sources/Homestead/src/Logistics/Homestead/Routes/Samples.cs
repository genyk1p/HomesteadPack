using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Routes.Core;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// What a sample round trip of a cargo route (ТЗ этап 4, порция 4-1; <see cref="SampleFlight"/>) reads from the game: which
    /// resources count (Б2), the tanks, the dry mass of the parts, the planet of a body; and the events from elsewhere — a
    /// takeoff from Kerbin with its fee (<see cref="Takeoff"/>, from the launch fee) and a transfer from another vessel
    /// (<see cref="Transferred"/>, from NearbyTransfer).
    /// </summary>
    public static class Samples
    {
        /// <summary>Free (8.2): electric charge and the air the intakes take.</summary>
        static readonly HashSet<string> Free = new HashSet<string> { "ElectricCharge", "IntakeAir", "IntakeAtm" };

        static HashSet<string> _lifeSupport;

        /// <summary>The crew's life support: every input and output of Kerbalism's rules (eating, drinking, breathing …) —
        /// the route pays it as the crew's flow from depot A, not as burned. Without Kerbalism — food, water, oxygen.</summary>
        public static HashSet<string> LifeSupport
        {
            get
            {
                if (_lifeSupport != null)
                    return _lifeSupport;
                var set = new HashSet<string>();
                try
                {
                    foreach (var profile in GameDatabase.Instance.GetConfigNodes("Profile"))
                        foreach (var rule in profile.GetNodes("Rule"))
                            foreach (var value in rule.GetValues("input").Concat(rule.GetValues("output")))
                            {
                                string name = value.Split('@')[0].Trim();
                                if (name.Length > 0 && !Free.Contains(name))
                                    set.Add(name);
                            }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] routes: reading Kerbalism's rules failed, the crew's life support is food, water and oxygen: {e.Message}");
                    set.Clear();
                }
                if (set.Count == 0)
                    set.UnionWith(new[] { "Food", "Water", "Oxygen" });
                Debug.Log($"[Homestead] routes: the crew's life support, not counted as burned: {string.Join(", ", set.OrderBy(s => s))}");
                return _lifeSupport = set;
            }
        }

        /// <summary>Counted as burned when it leaves the tanks: has mass, not free, not the crew's life support.</summary>
        public static bool Counted(PartResourceDefinition def) =>
            def != null && def.density > 0 && !Free.Contains(def.name) && !LifeSupport.Contains(def.name);

        public static bool IsFree(string resource) => Free.Contains(resource);

        /// <summary>The counted resources in the vessel's tanks, units (<paramref name="into"/> is cleared first).</summary>
        public static void ReadTanks(Vessel v, Dictionary<string, double> into)
        {
            into.Clear();
            foreach (var p in v.parts)
            {
                var list = p.Resources;
                for (int i = 0; i < list.Count; i++)
                {
                    var r = list[i];
                    if (!Counted(r.info))
                        continue;
                    into.TryGetValue(r.resourceName, out double was);
                    into[r.resourceName] = was + r.amount;
                }
            }
        }

        /// <summary>The dry mass of every part, t, by its persistent id — without its crew: Part.mass counts a kerbal aboard
        /// (PhysicsGlobals.KerbalCrewMass) and what he carries (his resources and inventory, Part.UpdateMass). Otherwise crew that
        /// left at A before scoring (a ship with crew cannot join a fleet yet) would look like lost dry mass. Launch clamps are left out.</summary>
        public static void ReadDry(Vessel v, Dictionary<uint, double> into)
        {
            into.Clear();
            foreach (var p in v.parts)
            {
                if (p.FindModuleImplementing<LaunchClamp>() != null)
                    continue;   // it stays on the pad: not the ship's
                double m = p.mass;
                if (p.protoModuleCrew != null && !p.isKerbalEVA())
                    foreach (var c in p.protoModuleCrew)
                        if (c != null)
                            m -= PhysicsGlobals.KerbalCrewMass + c.ResourceMass() + c.InventoryMass();
                into[p.persistentId] = Math.Max(0, m);
            }
        }

        /// <summary>The planet of <paramref name="body"/>: the body going round a star (itself if it does); a star is its own
        /// planet (<paramref name="star"/>).</summary>
        public static string PlanetOf(CelestialBody body, out bool star)
        {
            star = body.isStar;
            var b = body;
            while (!b.isStar && b.referenceBody != null && b.referenceBody != b && !b.referenceBody.isStar)
                b = b.referenceBody;
            return b.name;
        }

        /// <summary>Tonnes of the burned resources of a leg that have mass.</summary>
        public static double Tonnes(Dictionary<string, double> units)
        {
            double t = 0;
            var lib = PartResourceLibrary.Instance;
            foreach (var p in units)
            {
                var def = lib?.GetDefinition(p.Key);
                if (def != null)
                    t += p.Value * def.density;
            }
            return t;
        }

        /// <summary>The model's step of the resource, or false (a depot cannot pay it).</summary>
        public static bool InModel(string resource) => Colonies.Units.Table.TryGet(resource, out _);

        /// <summary>Propellants the engines drew that have mass, are not free and have no step in the model.</summary>
        public static List<string> PropellantsNotInModel(SampleFlight s)
        {
            var lib = PartResourceLibrary.Instance;
            return s.Propellants.Where(r => !IsFree(r) && (lib?.GetDefinition(r)?.density ?? 0) > 0 && !InModel(r)).ToList();
        }

        /// <summary>Burned resources with mass the model has no step for (Ablator): shown, not paid.</summary>
        public static List<string> BurnedNotInModel(SampleFlight s) =>
            s.Burned[0].Keys.Concat(s.Burned[1].Keys).Distinct().Where(r => !InModel(r)).OrderBy(r => r).ToList();

        /// <summary>Propellants made of electric charge (8.2: no route): KSPIE's VacuumPlasma (it has a density in this build,
        /// CommunityResourcePack), and any massless propellant other than electric charge itself.</summary>
        static readonly HashSet<string> EcMade = new HashSet<string> { "VacuumPlasma" };

        public static bool MadeOfEc(string resource, PartResourceDefinition def) =>
            EcMade.Contains(resource) || ((def == null || def.density <= 0) && resource != "ElectricCharge");

        // ------------------------------------------------------------ events from elsewhere

        /// <summary>Every cargo transporter recording a sample on <paramref name="v"/> (two recorder parts may both record).</summary>
        public static List<Homestead_TransporterModule> Recording(Vessel v)
        {
            var list = new List<Homestead_TransporterModule>();
            if (v == null || !v.loaded)
                return list;
            foreach (var m in v.FindPartModulesImplementing<Homestead_TransporterModule>())
                if (m.RecordsSample && m.Sample.Recording)
                    list.Add(m);
            return list;
        }

        /// <summary>A takeoff from Kerbin was charged (LaunchFees.Report): its full fee goes to the sample (Б9); after dropped
        /// wings (Г8) <paramref name="fee"/> is the full VAB fee of that takeoff (SampleFlight.Takeoff adds the difference).</summary>
        public static void Takeoff(Vessel v, string kind, double fee)
        {
            try
            {
                bool takeoff = kind != "wings dropped";
                foreach (var m in Recording(v))
                {
                    double before = m.Sample.LaunchFee;
                    m.Sample.Takeoff(fee, takeoff);
                    Debug.Log($"[Homestead] routes: {v.vesselName}: {kind} of the sample (fee {fee:F0}), " +
                              $"+{m.Sample.LaunchFee - before:F0} to its virtual launch fee (now {m.Sample.LaunchFee:F0})");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: a takeoff of {v?.vesselName} not added to its sample's launch fee: {e}");
            }
        }

        /// <summary>A maintenance takes <paramref name="units"/> out of the ship's tanks (Service/FlightService, the workshop on board): its samples do not count
        /// them as burned (ГМ18), and look at the wear before it is taken off.</summary>
        public static void Maintenance(Vessel v, IEnumerable<KeyValuePair<string, double>> units, bool look)
        {
            try
            {
                foreach (var m in Recording(v))
                {
                    foreach (var u in units)
                        if (Counted(PartResourceLibrary.Instance?.GetDefinition(u.Key)))
                            m.Sample.Excuse(u.Key, u.Value);
                    if (look)
                        m.FeedWear(true);
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: the materials of a maintenance of {v?.vesselName} may be counted as burned in its sample: {e}");
            }
        }

        /// <summary>Resources moved between <paramref name="v"/> and another vessel (NearbyTransfer): its samples break (8.1).</summary>
        public static void Transferred(Vessel v)
        {
            try
            {
                foreach (var m in Recording(v))
                    m.BreakSample("transfer");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: looking for the samples of {v?.vesselName} after a transfer failed, a sample on it " +
                               $"may go on unbroken: {e}");
            }
        }
    }
}
