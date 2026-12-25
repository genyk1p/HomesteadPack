using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Service.Core;
using Homestead.Ships;
using Homestead.UI.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Service
{
    /// <summary>
    /// The maintenance of a ship in flight (todo/eng-tz.md Э9е; ДП22, ДВ5, ДВ6 A): a kerbal outside renews the nodes of the place
    /// «kit» — all the ship's, docked or grabbed vessels are one ship —, from the materials in its tanks and the repair kits in its
    /// inventories and the kerbal's pack; no money. Checked whole before anything is taken: short of one thing, nothing is taken.
    /// </summary>
    internal static class FlightService
    {
        /// <summary>The kerbal may drift this far from the part the window was opened at, m (the button itself works from 3,5 m).</summary>
        const double KeepRange = 15;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Service_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        /// <summary>The nodes of the ship serviced in flight.</summary>
        public static List<LiveNode> Nodes(Vessel ship)
        {
            var list = new List<LiveNode>();
            if (ship == null || !ship.loaded) return list;
            foreach (var p in ship.parts)
                foreach (var n in LiveNode.Of(p).Where(n => n.Place == ServicePlace.Kit))
                    if (n.CanReset) list.Add(n);
                    else ServiceData.SayOnce("reset " + p.partInfo.name + n.Info.Type, $"{p.partInfo.name}: the table says «{n.Info.Type}» is serviced in " +
                                             "flight, but this version cannot renew it — not offered", true);
            return list;
        }

        /// <summary>The kerbal outside, if it is the active vessel; else null.</summary>
        public static Vessel Eva => FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.isEVA ? FlightGlobals.ActiveVessel : null;

        /// <summary>Why the kerbal cannot work on the ship now (nobody outside, too far from <paramref name="at"/> — or it is gone),
        /// or null.</summary>
        public static string Away(Vessel eva, Part at)
        {
            if (eva == null) return L("NoEva");
            if (at == null || at.transform == null) return L("PartGone");
            if ((eva.transform.position - at.transform.position).magnitude > KeepRange)
                return L("Far", at.partInfo?.title ?? "", (int)KeepRange);
            return null;
        }

        /// <summary>Why a node is not serviced now — a critical failure, who is missing —, or null.</summary>
        public static string Blocked(LiveNode n, Vessel eva, List<ProtoCrewMember> board)
        {
            if (n.Critical) return L("Critical");
            string busy = NodeUpkeep.Busy(n.Part.vessel, n.Part.flightID, n.Info.Type);
            if (busy != null) return busy;
            var lack = new List<string>();
            if (eva != null && !FlightRepair.Crew.Check(n.Info.Step.Eva, eva, out _)) lack.Add(Loc.T("#LOC_Homestead_Service_WhoEva", ServiceData.Crew(n.Info.Step.Eva)));
            foreach (string b in n.Info.Step.Board)
                if (!FlightRepair.Crew.Check(b, board))
                    lack.Add(Loc.T("#LOC_Homestead_Service_WhoBoard", ServiceData.Crew(b)));
            return lack.Count == 0 ? null : L("NoCrew", string.Join("; ", lack.ToArray()));
        }

        /// <summary>The kerbals on board who work (no tourists: theirs is no profession, CrewSpecs).</summary>
        public static List<ProtoCrewMember> Board(Vessel ship) =>
            ship == null ? new List<ProtoCrewMember>() : ship.GetVesselCrew().Where(k => k != null && k.type != ProtoCrewMember.KerbalType.Tourist).ToList();

        /// <summary>What the marked nodes take and what the ship has.</summary>
        public sealed class Count
        {
            public ServiceNeed Need = new ServiceNeed();
            public Dictionary<string, double> Units = new Dictionary<string, double>();
            public Dictionary<string, double> Have = new Dictionary<string, double>(), Room = new Dictionary<string, double>();
            public Dictionary<string, double> Lack = new Dictionary<string, double>();
            public int Kits;
            public bool NoTanks, NoInventory;
            public bool Enough => Lack.Count == 0 && Kits >= Need.Kits;
        }

        public static Count Sum(Vessel ship, Vessel eva, IEnumerable<LiveNode> marked)
        {
            var c = new Count();
            foreach (var n in marked) c.Need.Add(n.Need);
            c.Units = c.Need.Units(ServiceData.Density);
            foreach (string m in ServiceData.Materials)
            {
                ship.GetConnectedResourceTotals(ServiceData.Id(m), out double amount, out double max);
                c.Have[m] = amount;
                c.Room[m] = max;
            }
            c.Lack = ServiceCost.Short(c.Units, m => c.Have.TryGetValue(m, out double h) ? h : 0);
            var inventories = FlightRepair.Kits.Inventories(eva, ship);
            c.Kits = inventories.Sum(FlightRepair.Kits.In);
            c.NoInventory = inventories.Count == 0;
            c.NoTanks = c.Room.Values.All(v => v <= 0);
            return c;
        }

        /// <summary>«не хватает: Robotics 7,3 ед., ремкомплектов 3» and where to get it; null — enough.</summary>
        public static string LackText(Count c)
        {
            if (c.Enough) return null;
            var items = c.Lack.Select(kv => L("LackUnits", ServiceData.Title(kv.Key), Number(kv.Value))).ToList();
            if (c.Kits < c.Need.Kits) items.Add(L("LackKits", c.Need.Kits - c.Kits));
            string text = L("Lack", string.Join(", ", items.ToArray()).TrimEnd('.'));   // «ед.» ends the sentence itself
            return text + " " + (c.Lack.Count > 0 && c.NoTanks || c.Kits < c.Need.Kits && c.NoInventory ? L("LackTanks") : L("LackWhere"));
        }

        /// <summary>Units for the player: up, so that «нужно 7,3» is enough; three digits for a small amount.</summary>
        public static string Number(double v)
        {
            if (v <= 0) return "0";
            int d = v >= 100 ? 0 : v >= 10 ? 1 : v >= 1 ? 2 : 3;
            double k = Math.Pow(10, d);
            return NumberFormat.Number(Math.Ceiling(v * k - 1e-6) / k, d, Ru);
        }

        /// <summary>
        /// The maintenance: every check again, then the materials (all or nothing — what was taken goes back if one falls short), the kits, the nodes as new.
        /// Returns what to tell the player; <paramref name="done"/> — it was done.
        /// </summary>
        public static string Do(Vessel ship, Part at, ICollection<string> keys, out bool done)
        {
            done = false;
            if (!ServiceData.On) return L("Off");
            var eva = Eva;
            if (ship == null || !ship.loaded) return L("NotLoaded");
            string away = at != null && at.vessel != ship ? L("PartGone") : Away(eva, at);
            if (away != null) return away;
            if (ship.packed) return L("Warping");
            var board = Board(ship);
            var marked = Nodes(ship).Where(n => keys.Contains(n.Key)).ToList();
            if (marked.Count == 0) return L("NoneMarked");
            foreach (var n in marked)
            {
                string no = Blocked(n, eva, board);
                if (no != null) return Node(n) + ": " + no;
            }
            var c = Sum(ship, eva, marked);
            string lack = LackText(c);
            if (lack != null) return lack;

            string lacking = TakeMaterials(ship, c.Units, out bool back);
            if (lacking != null) return back ? L("TankFailed", ServiceData.Title(lacking)) : L("TankFailedLost", ServiceData.Title(lacking));
            // From here the maintenance is done whatever fails; each step is caught on its own and said.
            var failed = new List<string>();
            int kits = 0;
            try
            {
                kits = FlightRepair.Kits.Take(FlightRepair.Kits.Inventories(eva, ship), c.Need.Kits);
            }
            catch (Exception e)
            {
                failed.Add("kits");
                Debug.LogError($"[Homestead] service: {ship.vesselName}: the kits were not taken cleanly — serviced anyway: {e}");
            }
            if (kits < c.Need.Kits) Debug.LogError($"[Homestead] service: {ship.vesselName}: {kits} of {c.Need.Kits} kits taken (counted {c.Kits}) — serviced anyway");
            double now = Planetarium.GetUniversalTime();
            int reset = 0;
            foreach (var n in marked)
                try
                {
                    n.Reset(now, failed);
                    reset++;
                }
                catch (Exception e)
                {
                    failed.Add(Node(n));
                    Debug.LogError($"[Homestead] service: {ship.vesselName}: {n.Part.partInfo?.name} {n.Info.Type} not reset though its materials are taken: {e}");
                }
            try
            {
                FlightRepair.Kerbalism.ResetReliabilityStatus(ship);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] service: {ship.vesselName}: Kerbalism's reliability status not refreshed: {e}");
            }
            done = reset > 0;
            string materials = string.Join(", ", c.Units.Where(u => u.Value > 0).Select(u => $"{u.Key} {u.Value:0.####}").ToArray());
            Debug.Log($"[Homestead] service: {ship.vesselName}: {reset} of {marked.Count} nodes as new by {eva.vesselName}, kits {kits}, {c.Need.WorkT:0.####} t of " +
                      $"materials ({materials})" + (failed.Count > 0 ? "; failed: " + string.Join(", ", failed.ToArray()) : ""));
            Diagnostics.CareerEvents.Fire("flight_service", () => Diagnostics.CareerEvents.F("vessel", ship.vesselName, "by", eva.vesselName, "nodes", reset,
                "kits", kits, "work_t", c.Need.WorkT, "units", c.Units.ToDictionary(u => u.Key, u => (object)u.Value),
                "ship_id", Diagnostics.CareerEvents.ShipId(ship)));
            string spent = Number(c.Need.WorkT * 1000);
            return failed.Count == 0 ? L("Done", reset, kits, spent) : L("DonePartly", reset, marked.Count, kits, spent);
        }

        /// <summary>All the materials out of the tanks, or none: one that falls short (or a failure of the game's tanks) puts back what was
        /// taken. Null — taken; else the material; <paramref name="back"/> — everything taken is in the tanks again.</summary>
        internal static string TakeMaterials(Vessel ship, IDictionary<string, double> units, out bool back)
        {
            back = true;
            Acceptance.AcceptanceRun.Touched(ship);
            var fromTanks = new List<KeyValuePair<string, double>>();
            var taken = new List<KeyValuePair<int, double>>();
            foreach (var kv in units.Where(u => u.Value > 0))
            {
                double got = 0;
                string why = null;
                try
                {
                    int id = ServiceData.Id(kv.Key);
                    got = ship.rootPart.RequestResource(id, kv.Value, ResourceFlowMode.ALL_VESSEL);
                    taken.Add(new KeyValuePair<int, double>(id, got));
                }
                catch (Exception e)
                {
                    why = e.ToString();
                }
                if (why == null && got >= kv.Value - Math.Max(1e-5, kv.Value * 1e-4))
                {
                    fromTanks.Add(new KeyValuePair<string, double>(kv.Key, got));
                    continue;
                }
                double lost = 0;
                foreach (var t in taken)
                    try
                    {
                        lost += Math.Max(0, t.Value + ship.rootPart.RequestResource(t.Key, -t.Value, ResourceFlowMode.ALL_VESSEL));
                    }
                    catch (Exception e)
                    {
                        lost += t.Value;
                        Debug.LogError($"[Homestead] service: {ship.vesselName}: {t.Value} of resource {t.Key} not put back: {e}");
                    }
                back = lost <= 1e-3;
                Debug.LogError($"[Homestead] service: {ship.vesselName}: {got} of {kv.Value} {kv.Key} taken though they were counted — nothing done, " +
                               (back ? "all given back" : $"{lost} units did not go back") + (why == null ? "" : ": " + why));
                return kv.Key;
            }
            Routes.Samples.Maintenance(ship, fromTanks, true);
            return null;
        }

        /// <summary>«Большой улучшенный гиродин: Маховик».</summary>
        public static string Node(LiveNode n) => (n.Part.partInfo?.title ?? "") + ": " + n.Title;
    }
}
