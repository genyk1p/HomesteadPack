using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Homestead.Finance;
using UnityEngine;

namespace Homestead.Diagnostics
{
    /// <summary>
    /// Thin events for an outside debug log of a career (the personal mod KSPMods/CareerLog, todo/career-log-tz.md): what
    /// moves money in Homestead — the payday, the department sums, the ships, the science and building queues, the crew.
    /// Homestead writes no file for them and nobody listens unless that mod is installed; then the fields are built only for
    /// a listener (<see cref="Fire"/> takes them lazily). A failure — of the fields or of the listener — never reaches the
    /// game: logged once per kind, and the listener gets the event again with the only field «error» (the log shows the gap).
    /// The log subscribes by reflection (it does not reference Homestead): the event and both pulls use only types of
    /// mscorlib — a field is a number, a bool, a text, a list (IList) or a nested IDictionary&lt;string, object&gt;.
    /// </summary>
    public static class CareerEvents
    {
        /// <summary>(type, fields): the type is the event of the log (payday, dept_sum, ship_queued, …), the fields its data.</summary>
        public static event Action<string, IDictionary<string, object>> Fired;

        static readonly HashSet<string> warned = new HashSet<string>();

        public static bool Listening => Fired != null;

        /// <summary>Pass an event on to the listeners; <paramref name="fields"/> is called only when someone listens.</summary>
        public static void Fire(string type, Func<IDictionary<string, object>> fields)
        {
            var f = Fired;
            if (f == null) return;
            try
            {
                f(type, fields());
            }
            catch (Exception e)
            {
                if (warned.Add(type))
                    Debug.LogWarning($"[Homestead] career events: «{type}» not passed on (logged once per kind; the game goes on): {e}");
                try
                {
                    f(type, F("error", e.GetType().Name + ": " + e.Message));   // the log shows the gap
                }
                catch (Exception)
                {
                    // the listener itself failed: its own log says so
                }
            }
        }

        /// <summary>A field list: «name, value, name, value…».</summary>
        public static IDictionary<string, object> F(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
        }

        /// <summary>The parts of a craft: part name (as in its config) -> how many.</summary>
        public static IDictionary<string, object> Parts(ConfigNode craft)
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var pn in craft?.GetNodes("PART") ?? new ConfigNode[0])
            {
                string p = pn.GetValue("part") ?? "";
                int bar = p.LastIndexOf('_');   // «name_persistentId»; names have no «_» (the game makes them «.»)
                string name = bar > 0 ? p.Substring(0, bar) : p;
                counts[name] = counts.TryGetValue(name, out int n) ? n + 1 : 1;
            }
            return counts.ToDictionary(kv => kv.Key, kv => (object)kv.Value);
        }

        /// <summary>A ship's mark «left the ground since its rollout» for a line: true, false, or null — not known
        /// (Ships.Core.LaunchMarks.Liftoff).</summary>
        public static object Liftoff(string mark) =>
            mark == Ships.Core.LaunchMarks.Lifted ? (object)true : mark == Ships.Core.LaunchMarks.Stamped ? (object)false : null;

        /// <summary>What each kerbal carries in the pockets: kerbal -> (part name -> pieces); kerbals with empty pockets left
        /// out.</summary>
        public static IDictionary<string, object> Pockets(IEnumerable<ProtoCrewMember> crew)
        {
            var d = new Dictionary<string, object>();
            foreach (var k in crew ?? Enumerable.Empty<ProtoCrewMember>())
            {
                var stored = k?.KerbalInventoryModule?.storedParts;
                if (stored == null || stored.Count == 0) continue;
                var items = new SortedDictionary<string, int>(StringComparer.Ordinal);
                foreach (StoredPart sp in stored.Values)
                {
                    if (sp == null) continue;
                    string name = sp.partName ?? "";
                    items[name] = (items.TryGetValue(name, out int n) ? n : 0) + Math.Max(1, sp.quantity);
                }
                d[k.name] = items.ToDictionary(kv => kv.Key, kv => (object)kv.Value);
            }
            return d;
        }

        /// <summary>For the log's lines of the game (launch, recovery): the id of the ship of the list a vessel
        /// (<see cref="Vessel"/> or <see cref="ProtoVessel"/>) was rolled out as, or null (a rollout past the list, an older
        /// rollout, another object).</summary>
        public static string ShipId(object vessel)
        {
            if (vessel is Vessel v) return Ships.ShipCopies.ShipIdOf(v);
            if (vessel is ProtoVessel pv) return Ships.ShipCopies.ShipIdOf(pv);
            return null;
        }

        /// <summary>For the log's line «session»: Homestead's version, whether the finance module is on, the line «model FROZEN
        /// &lt;hash&gt;» of the header of Finance/Model.cfg (which model the game's numbers come from).</summary>
        public static IDictionary<string, object> Session()
        {
            string model = null;
            try
            {
                string path = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "Homestead", "Finance", "Model.cfg");
                if (File.Exists(path))
                    model = File.ReadLines(path).Take(30).FirstOrDefault(l => l.Contains("model FROZEN"))?.TrimStart('/', ' ');
            }
            catch (Exception e)
            {
                model = "not read: " + e.Message;
            }
            return F("homestead", typeof(CareerEvents).Assembly.GetName().Version?.ToString(),
                "finance_on", Finances.Enabled,
                "model", model);
        }

        /// <summary>For the log's daily line: per department the sum, the paid output (points a month), the duty shift, the
        /// maximum output at this sum and level, the building level, the work done and lost (running totals since 0.8.39)
        /// (DeptState.WorkDone, WorkLost: a day's work is the difference of two lines); the queues (ship and building work in tonnes, science in
        /// units); the WOLF debt and the next payday. Null when the finance module is off or its scenario not loaded.</summary>
        public static IDictionary<string, object> Daily()
        {
            var s = FinanceScenario.Instance;
            var m = Finances.Model;
            if (s == null || m == null || !Finances.Enabled) return null;
            var depts = new Dictionary<string, object>();
            foreach (Finance.Core.Dept d in Enum.GetValues(typeof(Finance.Core.Dept)))
            {
                var st = s.State(d);
                int level = s.Level(d);
                depts[Finance.Core.Depts.Id(d)] = F("sum", st.Sum, "paid", st.Paid, "duty", m[d].BasePoints,
                    "max", Finance.Core.DeptMath.MaxOut(m, d, st.Sum, level), "level", level,
                    "done", st.WorkDone, "lost", st.WorkLost);
            }
            return F("depts", depts,
                "queue_ships_t", s.Yard.Jobs.Sum(j => j.Left), "queue_ship_jobs", s.Yard.Jobs.Count,
                "queue_science", s.Science.Left, "queue_science_topics", s.Science.Topics.Count,
                "queue_build_t", s.Buildings.Jobs.Where(j => !j.Done).Sum(j => j.Left),
                "ships_in_list", s.Yard.Ships.Count,
                "wolf_debt", s.WolfDebt, "next_payday", s.NextPayday);
        }
    }
}
