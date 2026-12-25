using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Homestead.Construction;
using Homestead.Service.Core;
using Homestead.Ships;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Service
{
    /// <summary>
    /// The workshop on board a ship (todo/eng-tz.md Э9д, ДВ7 A): the part «Модуль обслуживания» not connected to a node services the nodes of
    /// the place «shop» of its ship — wherever it flies —, 1 t of work a day, by the kerbals aboard, 10 kW. It works only while the ship is
    /// loaded (on the rails of a warp too), by Kerbalism's rule of a laboratory: the power is asked for each step, the step counts while
    /// there is some left — at a high warp a step asks for more than the batteries hold, and only the balance tells. The materials go with
    /// the work, the repair kits at the end. A node or the workshop off the ship — the work is dropped, what it used is gone.
    /// In the save: WORK { work; done; kits; EC; NODE { part; node; title } …; PER_T { &lt;material&gt; = &lt;units a tonne of work&gt; }
    /// SPENT { &lt;material&gt; = &lt;units&gt; } }.
    /// </summary>
    public class Homestead_ModuleWorkshop : PartModule
    {
        const string WorkNode = "WORK", EC = "ElectricCharge";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [KSPField(guiActive = false, guiName = "#LOC_Homestead_Upkeep_AboardField")]
        public string state = "";

        readonly List<ServiceOrder.Node> nodes = new List<ServiceOrder.Node>();
        readonly Dictionary<string, double> perT = new Dictionary<string, double>(StringComparer.Ordinal), spent = new Dictionary<string, double>(StringComparer.Ordinal);
        double workT, done, spentEC;
        int kits;
        List<Part> parts;
        float lookAt;
        string waits;
        bool failed;

        public bool Busy => nodes.Count > 0;
        internal bool Has(uint partId, string type) => nodes.Any(n => n.Is(partId, type));

        static string U(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Upkeep_" + key, args);

        public override string GetModuleDisplayName() => U("AboardInfoName");

        /// <summary>Written while the parts load: the table of the maintenance is there by then (GameDatabase).</summary>
        public override string GetInfo()
        {
            var t = ServiceData.Table;
            return t == null ? "" : Homestead.UI.HsText.Format("#LOC_Homestead_Upkeep_AboardInfo", t.WorkshopTPerDay.ToString("0.##"), t.WorkshopKW.ToString("0.##"));
        }

        // ------------------------------------------------------------------ the part's menu

        [KSPEvent(guiActive = true, guiActiveUnfocused = true, externalToEVAOnly = false, unfocusedRange = 200, guiName = "#LOC_Homestead_Upkeep_AboardButton")]
        public void ServiceAboard() => ServiceWindow.OpenAboard(this);

        [KSPEvent(guiActive = true, guiActiveUnfocused = true, externalToEVAOnly = false, unfocusedRange = 200, active = false, guiName = "#LOC_Homestead_Upkeep_AboardStop")]
        public void StopService()
        {
            if (Busy) Drop(U("AboardStopped", vessel.vesselName));
        }

        public override void OnStart(StartState start)
        {
            Menu();
            if (HighLogic.LoadedSceneIsFlight) GameEvents.onVesselWasModified.Add(OnModified);
        }

        void OnDestroy() => GameEvents.onVesselWasModified.Remove(OnModified);

        void OnModified(Vessel v)
        {
            if (v == vessel) parts = null;   // looked for again at the next step
        }

        /// <summary>The buttons by the switch and the work (again when the settings change in flight: ServiceWindow).</summary>
        internal void Menu()
        {
            bool on = HighLogic.LoadedSceneIsFlight && ServiceParameters.On;
            Events[nameof(ServiceAboard)].active = on;
            Events[nameof(StopService)].active = on && Busy;
            Fields[nameof(state)].guiActive = Busy;
        }

        // ------------------------------------------------------------------ the work

        /// <summary>The work begins (Service/AboardMode checked the crew, the tanks, the kits).</summary>
        internal void Begin(IEnumerable<LiveNode> marked, ServiceNeed need)
        {
            Clear();
            foreach (var n in marked) nodes.Add(new ServiceOrder.Node { Part = n.Part.flightID, Type = n.Info.Type, Title = FlightService.Node(n) });
            workT = need.WorkT;
            kits = need.Kits;
            foreach (var kv in need.Units(ServiceData.Density).Where(u => u.Value > 0)) perT[kv.Key] = kv.Value / workT;
            spent.Clear();
            spentEC = 0;
            Menu();
            Debug.Log($"[Homestead] service: the workshop of {vessel.vesselName} begins: {workT:0.####} t, kits {kits}, nodes " +
                      string.Join(", ", nodes.Select(n => n.Part + "/" + n.Type).ToArray()));
        }

        void Clear()
        {
            nodes.Clear();
            perT.Clear();
            parts = null;
            workT = done = 0;
            kits = 0;
            waits = null;
            failed = false;
        }

        void Drop(string say)
        {
            Debug.Log($"[Homestead] service: the workshop of {vessel?.vesselName} drops its work after {done:0.####} of {workT:0.####} t: {say}");
            Clear();
            Menu();
            Messenger.DisplayMessage(say);
        }

        public void FixedUpdate()
        {
            if (nodes.Count == 0 || !HighLogic.LoadedSceneIsFlight || vessel == null || !vessel.loaded || failed) return;
            try
            {
                Step(TimeWarp.fixedDeltaTime);
            }
            catch (Exception e)
            {
                failed = true;
                state = Localizer.Format("#LOC_Homestead_Job_StateFailed");
                Debug.LogError($"[Homestead] service: the workshop of {vessel.vesselName} failed, its work stands till the ship is loaded again: {e}");
            }
        }

        void Step(double elapsed)
        {
            // each step: the game tells only the old ship that it was modified, the module may have left with the new one
            if (parts != null && parts.Any(p => p == null || p.vessel != vessel)) parts = null;
            if (parts == null)
            {
                parts = new List<Part>();
                foreach (var n in nodes)
                {
                    var p = vessel.parts.FirstOrDefault(x => x != null && x.flightID == n.Part);
                    if (p == null)
                    {
                        Drop(U("AboardLost", vessel.vesselName, n.Title));
                        return;
                    }
                    parts.Add(p);
                }
            }
            // who works and whether an engine runs: looked at twice a second
            if (Time.unscaledTime >= lookAt)
            {
                lookAt = Time.unscaledTime + 0.5f;
                waits = Waits();
                Say();
            }
            if (waits != null || !(workT > 0)) return;
            if (done >= workT - 1e-9)
            {
                // the kits may have gone since the last look
                Stand(Waits());
                if (waits == null) End();
                return;
            }
            double day = Routes.Fleets.DaySeconds, t = Math.Min(workT - done, ServiceData.Table.WorkshopTPerDay * elapsed / day);
            foreach (var kv in perT)
                if (Tanks.Amount(vessel, kv.Key) < kv.Value * t * (1 - 1e-6))
                {
                    Stand(U("AboardNoMaterial", ServiceData.Title(kv.Key)));
                    return;
                }
            double ec = ServiceData.Table.WorkshopKW * elapsed;
            string who = U("AboardBroker");
            Tanks.Consume(vessel, EC, ec, who);
            if (!(Tanks.Amount(vessel, EC) > 1e-9))
            {
                Stand(U("AboardNoPower"));
                return;
            }
            spentEC += ec;
            used.Clear();
            foreach (var kv in perT)
            {
                Tanks.Consume(vessel, kv.Key, kv.Value * t, who);
                used.Add(new KeyValuePair<string, double>(kv.Key, kv.Value * t));
                spent[kv.Key] = (spent.TryGetValue(kv.Key, out double s) ? s : 0) + kv.Value * t;
            }
            done += t;
            Routes.Samples.Maintenance(vessel, used, false);
        }

        /// <summary>The materials of the last step.</summary>
        readonly List<KeyValuePair<string, double>> used = new List<KeyValuePair<string, double>>();

        /// <summary>Why it stands; null — it works. The power and the materials are told by the step itself.</summary>
        string Waits()
        {
            if (!ServiceData.On) return U("StateOff");
            var board = FlightService.Board(vessel);
            foreach (string spec in nodes.SelectMany((n, i) => Crew(parts[i], n.Type)).Distinct())
                if (!FlightRepair.Crew.Check(spec, board)) return U("AboardNoCrew", ServiceData.Crew(spec));
            for (int i = 0; i < nodes.Count; i++)
                if (nodes[i].Type == ShipCopies.EngineFailuresModule && parts[i] != null
                    && parts[i].FindModulesImplementing<ModuleEngines>().Any(e => e.EngineIgnited && (e.finalThrust > 0 || e.currentThrottle > 0)))
                    return U("AboardEngine", parts[i].partInfo.title);
            if (done >= workT - 1e-9)
            {
                int have = FlightRepair.Kits.Inventories(null, vessel).Sum(FlightRepair.Kits.In);
                if (have < kits) return U("AboardNoKits", kits, have);
            }
            return null;
        }

        /// <summary>Everyone a node's work needs: nobody goes outside, so who would go out works from inside.</summary>
        internal static IEnumerable<string> Crew(Part p, string type)
        {
            var s = ServiceData.Table.Find(p?.partInfo?.name, type)?.Step;
            return s == null ? Enumerable.Empty<string>() : new[] { s.Eva }.Concat(s.Board);
        }

        void Stand(string why)
        {
            waits = why;
            Say();
        }

        void Say() =>
            state = waits != null ? U("AboardWaits", waits)
                : U("AboardGoes", (int)Math.Floor(100 * done / Math.Max(1e-9, workT)), Jobs.Days((workT - done) / ServiceData.Table.WorkshopTPerDay));

        void End()
        {
            int taken = FlightRepair.Kits.Take(FlightRepair.Kits.Inventories(null, vessel), kits);
            if (taken < kits) Debug.LogError($"[Homestead] service: the workshop of {vessel.vesselName}: {taken} of {kits} kits taken — its nodes are renewed anyway");
            Routes.Samples.Maintenance(vessel, new KeyValuePair<string, double>[0], true);   // a sample looks at the wear before it is gone
            var failures = new List<string>();
            int renewed = NodeReset.Do(vessel, nodes.ToList(), Planetarium.GetUniversalTime(), failures, out int gone);
            Debug.Log($"[Homestead] service: the workshop of {vessel.vesselName} has done: {renewed} nodes as new, {workT:0.####} t, kits {taken}, {spentEC / 3600:0.###} kW·h; " +
                      string.Join(", ", spent.Select(s => $"{s.Key} {s.Value:0.###}").ToArray()) + (failures.Count + gone > 0 ? $"; failed {failures.Count}, gone {gone}" : ""));
            Diagnostics.CareerEvents.Fire("aboard_service", () => Diagnostics.CareerEvents.F("vessel", vessel.vesselName, "nodes", renewed, "work_t", workT, "kits", taken,
                "units", spent.ToDictionary(u => u.Key, u => (object)u.Value), "ship_id", Diagnostics.CareerEvents.ShipId(vessel)));
            Clear();
            Menu();
            Messenger.DisplayMessage(failures.Count + gone == 0 ? U("AboardDone", vessel.vesselName, renewed) : U("AboardDonePartly", vessel.vesselName, renewed, failures.Count + gone));
        }

        // ------------------------------------------------------------------ the save

        public override void OnSave(ConfigNode node)
        {
            if (nodes.Count == 0 && spent.Count == 0) return;
            var w = node.AddNode(WorkNode);
            w.AddValue("work", workT.ToString("R", Inv));
            w.AddValue("done", done.ToString("R", Inv));
            w.AddValue("kits", kits);
            w.AddValue("EC", spentEC.ToString("R", Inv));
            foreach (var n in nodes)
            {
                var m = w.AddNode("NODE");
                m.AddValue("part", n.Part);
                m.AddValue("node", n.Type);
                m.AddValue("title", n.Title ?? "");
            }
            var a = w.AddNode("PER_T");
            foreach (var kv in perT) a.AddValue(kv.Key, kv.Value.ToString("R", Inv));
            var b = w.AddNode("SPENT");
            foreach (var kv in spent) b.AddValue(kv.Key, kv.Value.ToString("R", Inv));
        }

        public override void OnLoad(ConfigNode node)
        {
            var w = node.GetNode(WorkNode);
            if (w == null) return;
            Clear();
            spent.Clear();
            bool bad = !Num(w, "work", out workT) || !Num(w, "done", out done) || !w.TryGetValue("kits", ref kits);
            Num(w, "EC", out spentEC);
            foreach (var m in w.GetNodes("NODE"))
            {
                var n = new ServiceOrder.Node { Type = m.GetValue("node"), Title = m.GetValue("title") ?? "" };
                bad |= !uint.TryParse(m.GetValue("part"), NumberStyles.None, Inv, out n.Part) || string.IsNullOrEmpty(n.Type);
                nodes.Add(n);
            }
            Read(w.GetNode("PER_T"), perT, ref bad);
            Read(w.GetNode("SPENT"), spent, ref bad);
            if (!bad && (nodes.Count == 0 || workT > 0)) return;
            Debug.LogError($"[Homestead] service: the work of the workshop of {vessel?.vesselName} in the save did not read — dropped:\n{w}");
            Clear();
        }

        static void Read(ConfigNode n, Dictionary<string, double> d, ref bool bad)
        {
            if (n == null) return;
            foreach (ConfigNode.Value v in n.values)
                if (double.TryParse(v.value, NumberStyles.Float, Inv, out double x) && x >= 0) d[v.name] = x;
                else bad = true;
        }

        static bool Num(ConfigNode n, string key, out double v)
        {
            v = 0;
            return double.TryParse(n.GetValue(key), NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && v >= 0;
        }

        // ------------------------------------------------------------------ MCP

        /// <summary>Test (MCP, reflect_invoke of the module): the work and what it has used.</summary>
        public string McpState() =>
            $"nodes [{string.Join(", ", nodes.Select(n => n.Part + "/" + n.Type).ToArray())}] done {done:0.######}/{workT:0.######} t, kits {kits}, {spentEC / 3600:0.###} kW·h; spent " +
            string.Join(", ", spent.Select(s => $"{s.Key} {s.Value:0.###}").ToArray()) + $" | {state}";
    }

    /// <summary>The resources of a ship as Kerbalism counts them (its API, by name: taken with all the ship makes and uses in the same step);
    /// without Kerbalism — the game's own tanks.</summary>
    internal static class Tanks
    {
        static bool looked;
        static Action<Vessel, string, double, string> consume;
        static Func<Vessel, string, double> amount;

        static void Look()
        {
            if (looked) return;
            looked = true;
            try
            {
                var api = AccessTools.TypeByName("KERBALISM.API");
                var c = api == null ? null : AccessTools.Method(api, "ConsumeResource", new[] { typeof(Vessel), typeof(string), typeof(double), typeof(string) });
                var a = api == null ? null : AccessTools.Method(api, "ResourceAmount", new[] { typeof(Vessel), typeof(string) });
                if (c == null || a == null) throw new MissingMethodException("KERBALISM.API", "ConsumeResource / ResourceAmount");
                consume = (Action<Vessel, string, double, string>)Delegate.CreateDelegate(typeof(Action<Vessel, string, double, string>), c);
                amount = (Func<Vessel, string, double>)Delegate.CreateDelegate(typeof(Func<Vessel, string, double>), a);
            }
            catch (Exception e)
            {
                consume = null;
                Debug.LogError($"[Homestead] service: Kerbalism's resources not found ({e.Message}) — a workshop on board takes from the game's tanks");
            }
        }

        public static double Amount(Vessel v, string resource)
        {
            Look();
            if (consume != null) return amount(v, resource);
            v.GetConnectedResourceTotals(ServiceData.Id(resource), out double have, out double _);
            return have;
        }

        public static void Consume(Vessel v, string resource, double units, string who)
        {
            Look();
            if (resource != "ElectricCharge") Acceptance.AcceptanceRun.Touched(v);
            if (consume != null) consume(v, resource, units, who);
            else v.rootPart.RequestResource(ServiceData.Id(resource), units, ResourceFlowMode.ALL_VESSEL);
        }
    }

    /// <summary>The workshop on board (Э9д): the nodes of the place «shop» of its ship, by the crew aboard, no money.</summary>
    internal sealed class AboardMode : ServiceMode
    {
        public Homestead_ModuleWorkshop Workshop;

        public override string Title => U("AboardTitle");
        public override string GoText => U("AboardGo");
        public override string GoTip => U("AboardTip");
        public override string None => U("AboardNone");
        public override string HaveTip => L("ColHaveTip");
        public override string Who(LiveNode n) => L("WhoBoard", string.Join(", ", Homestead_ModuleWorkshop.Crew(n.Part, n.Info.Type).Select(ServiceData.Crew).ToArray()));
        public override bool Over => Ship == null || !Ship.loaded || Workshop == null || Workshop.vessel != Ship;
        public override List<LiveNode> Nodes() => NodesOf(Ship, ServicePlace.Shop);

        public override string Blocked(LiveNode n)
        {
            string busy = NodeUpkeep.Busy(Ship, n.Part.flightID, n.Info.Type);
            if (busy != null) return busy;
            if (n.Critical) return L("Critical");
            var board = FlightService.Board(Ship);
            var lack = Homestead_ModuleWorkshop.Crew(n.Part, n.Info.Type).Where(s => !FlightRepair.Crew.Check(s, board)).Select(ServiceData.Crew).ToArray();
            return lack.Length == 0 ? null : L("NoCrew", L("WhoBoard", string.Join(", ", lack)));
        }

        public override ServiceTotals Sum(List<LiveNode> marked)
        {
            var c = FlightService.Sum(Ship, null, marked);
            double days = c.Need.WorkT / ServiceData.Table.WorkshopTPerDay, kw = ServiceData.Table.WorkshopKW;
            var t = new ServiceTotals
            {
                Main = U("ShopMain", c.Need.Kits, Kg(c.Need.WorkT), Jobs.Days(days)), Note = U("AboardNote", Num(kw, 0), Num(kw * days * Routes.Fleets.DaySeconds / 3600, 0)),
                Kits = c.Need.Kits, KitsHave = c.Kits, Why = Workshop.Busy ? U("AboardBusy") : FlightService.LackText(c),
            };
            foreach (var kv in c.Units)
                t.Materials[kv.Key] = new ServiceTotals.Line { Need = kv.Value, Have = Num(c.Have[kv.Key], c.Have[kv.Key] < 10 ? 2 : 1), Short = c.Lack.ContainsKey(kv.Key) };
            return t;
        }

        public override string Do(ICollection<string> keys, out bool done)
        {
            done = false;
            if (!ServiceData.On) return L("Off");
            if (Over) return L("NotLoaded");
            var marked = Nodes().Where(n => keys.Contains(n.Key) && Blocked(n) == null).ToList();
            if (marked.Count == 0) return L("NoneMarked");
            var t = Sum(marked);
            if (t.Why != null) return t.Why;
            var need = new ServiceNeed();
            foreach (var n in marked) need.Add(n.Need);
            Workshop.Begin(marked, need);
            done = true;
            return U("AboardStarted", Ship.vesselName, marked.Count, Jobs.Days(need.WorkT / ServiceData.Table.WorkshopTPerDay));
        }
    }
}
