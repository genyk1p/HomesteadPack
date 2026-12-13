using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// Pure logic of the sample of a passenger route (ECONOMY.md Б10, Б11; passenger_proposals_r4.txt П1–П5, П20–П28 with Н5, Н6;
// порция 5-3). No KSP or Unity types here: compiled into Homestead.Tests too.
namespace Homestead.Passengers.Core
{
    /// <summary>Whether a pair of depots may carry seats (П2, П5); <see cref="Ok"/> — it may.</summary>
    public enum SeatTopology
    {
        Ok,
        /// <summary>A surface of one body and the orbital node of another: only through the orbit of the surface's body.</summary>
        SurfaceToOtherOrbit,
        /// <summary>Two surfaces: only through their orbits.</summary>
        SurfaceToSurface,
        /// <summary>The same node at both ends (not a pair).</summary>
        SameNode,
    }

    /// <summary>Why the passengers of a sample do not open seats (П22, Н5); <see cref="None"/> — they do (so far).</summary>
    public enum PassengerFault
    {
        None,
        /// <summary>A passenger left the vessel between A and B: EVA or a transfer to another vessel (Н5).</summary>
        Left,
        /// <summary>A passenger was not aboard the vessel with the recorder at B (gone, dead, left by another way).</summary>
        NotAboard,
        /// <summary>A Kerbalism rule of a passenger at B reached its danger threshold (П22: dose, stress, food, water, air, CO₂, climate).</summary>
        Rule,
        /// <summary>A breakdown of a passenger counted on the way A -> B (П22: at a stress at or above the warning threshold).</summary>
        Breakdown,
        /// <summary>Kerbalism has data of a passenger, but it could not be read: «in order» cannot be judged (logged).</summary>
        Unread,
    }

    /// <summary>One Kerbalism rule of a kerbal now: its problem and the rule's thresholds.</summary>
    public struct RuleReading
    {
        public string Rule;
        public double Problem, Warning, Danger;
        /// <summary>The rule makes breakdowns (Kerbalism's stress).</summary>
        public bool Breakdown;
    }

    /// <summary>A passenger as found at B (the module reads the game).</summary>
    public sealed class PassengerCheck
    {
        public string Name;
        /// <summary>Aboard the vessel with the recorder, alive.</summary>
        public bool Aboard;
        /// <summary>His Kerbalism rules now; empty — no Kerbalism (only «aboard» counts).</summary>
        public readonly List<RuleReading> Rules = new List<RuleReading>();
        /// <summary>Breakdowns counted on the way A -> B (<see cref="SeatRules.BreakdownCounts"/>).</summary>
        public int Breakdowns;
        /// <summary>His Kerbalism data is there but could not be read.</summary>
        public bool Unread;
    }

    public static class SeatRules
    {
        /// <summary>The depot «biome» of an orbital node (Homestead_AbstractPartModule.GetVesselBiome).</summary>
        public const string OrbitBiome = "Orbit";

        /// <summary>
        /// П2: seats only between the surface of a body and its own orbital node, or between the orbital nodes of two bodies. A
        /// spaceplane (П4: Kerbin's runways <-> LKO) needs no rule of its own: Kerbin's surface pairs only with LKO here, and a
        /// ground terminal on Kerbin stands only at a stock pad or runway (П11, порция 5-1).
        /// </summary>
        public static SeatTopology Topology(string aBody, string aBiome, string bBody, string bBiome)
        {
            bool aOrbit = aBiome == OrbitBiome, bOrbit = bBiome == OrbitBiome;
            if (aBody == bBody && aBiome == bBiome)
                return SeatTopology.SameNode;
            if (aOrbit && bOrbit)
                return aBody == bBody ? SeatTopology.SameNode : SeatTopology.Ok;
            if (!aOrbit && !bOrbit)
                return SeatTopology.SurfaceToSurface;
            string surfaceBody = aOrbit ? bBody : aBody, orbitBody = aOrbit ? aBody : bBody;
            return surfaceBody == orbitBody ? SeatTopology.Ok : SeatTopology.SurfaceToOtherOrbit;
        }

        /// <summary>The share of the warning threshold Kerbalism adds to the stress right before a random breakdown
        /// (Rule.Execute: problem += warning_threshold × 0.05, then Misc.Breakdown).</summary>
        public const double BreakdownBump = 0.05;

        /// <summary>
        /// П22, Б11: a breakdown counts if the stress was at or above the rule's warning threshold when it came. Kerbalism calls
        /// Misc.Breakdown with the stress already raised by <see cref="BreakdownBump"/> × warning (a random breakdown) or set to
        /// (warning + danger) ÷ 2 (the stress reached the fatal threshold — an overload): <paramref name="problemAfter"/> − bump ≥
        /// warning, so an overload always counts while danger ≥ 1,1 × warning (Kerbalism's own 0,33 / 0,66).
        /// </summary>
        public static bool BreakdownCounts(double problemAfter, double warning) =>
            !double.IsNaN(problemAfter) && problemAfter - BreakdownBump * warning >= warning - 1e-9;

        /// <summary>The first rule at or above its danger threshold, or null (П22: each rule below its own threshold).</summary>
        public static RuleReading? InDanger(IEnumerable<RuleReading> rules)
        {
            foreach (var r in rules ?? Enumerable.Empty<RuleReading>())
                if (r.Danger > 0 && r.Problem >= r.Danger - 1e-9)
                    return r;
            return null;
        }
    }

    /// <summary>
    /// The passengers of a sample round trip (П20–П22, Н5): who of the crew aboard at A is the route's crew (the player marks
    /// them) and who are passengers, by name; whether they all came to B aboard, alive and «in order». Seats S = the number of
    /// passengers, if they did — the same both ways (П21). The way back does not check them (П22). Saved with the sample.
    /// </summary>
    public sealed class PassengerSample
    {
        /// <summary>The route's crew marked at A (they go into the route with the ship).</summary>
        public readonly List<string> Crew = new List<string>();
        /// <summary>The other crew kerbals aboard at A (only type Crew, П21).</summary>
        public readonly List<string> Passengers = new List<string>();
        public PassengerFault Fault;
        /// <summary>Who and what failed (<see cref="Fault"/>): the kerbal, the rule, its problem and the threshold.</summary>
        public string FaultName, FaultRule;
        public double FaultValue, FaultLimit;
        /// <summary>The passengers were checked at B.</summary>
        public bool CheckedAtB;
        /// <summary>At B their dose was counted with the storms at the solar cycle's mean (И7) — the verdict may say so.</summary>
        public bool StormsCorrected;
        /// <summary>Keys of the last <see cref="Load"/> it could not read (for the log).</summary>
        public readonly List<string> LoadErrors = new List<string>();

        /// <summary>A passenger sample: someone besides the route's crew was aboard at A.</summary>
        public bool Any => Passengers.Count > 0;

        /// <summary>The seats it opens: all passengers came to B in order — their number; else 0.</summary>
        public int Seats => CheckedAtB && Fault == PassengerFault.None ? Passengers.Count : 0;

        public void Reset()
        {
            Crew.Clear();
            Passengers.Clear();
            Fault = PassengerFault.None;
            FaultName = FaultRule = null;
            FaultValue = FaultLimit = 0;
            CheckedAtB = false;
            StormsCorrected = false;
            LoadErrors.Clear();
        }

        /// <summary>Connected at A: <paramref name="crew"/> — the route's crew, <paramref name="passengers"/> — the others.</summary>
        public void Start(IEnumerable<string> crew, IEnumerable<string> passengers)
        {
            Reset();
            foreach (var n in crew ?? Enumerable.Empty<string>())
                if (!string.IsNullOrEmpty(n) && !Crew.Contains(n))
                    Crew.Add(n);
            foreach (var n in passengers ?? Enumerable.Empty<string>())
                if (!string.IsNullOrEmpty(n) && !Crew.Contains(n) && !Passengers.Contains(n))
                    Passengers.Add(n);
        }

        /// <summary>Н5: <paramref name="name"/> left the vessel (EVA, a transfer to another vessel) on the way to B. True — he is a
        /// passenger and this is the sample's first fault.</summary>
        public bool Left(string name)
        {
            if (CheckedAtB || Fault != PassengerFault.None || !Passengers.Contains(name))
                return false;
            Fault = PassengerFault.Left;
            FaultName = name;
            return true;
        }

        /// <summary>
        /// At B: every passenger aboard and alive, every Kerbalism rule below its danger threshold, no breakdown counted (П22). The
        /// first fault in the order of the passengers stays (a fault from the way — Н5 — is kept). A passenger without a check
        /// given is not aboard.
        /// </summary>
        public void CheckAtB(IEnumerable<PassengerCheck> checks)
        {
            if (CheckedAtB)
                return;
            CheckedAtB = true;
            if (Fault != PassengerFault.None)
                return;
            var byName = (checks ?? Enumerable.Empty<PassengerCheck>()).Where(c => c?.Name != null)
                .GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First());
            foreach (var name in Passengers)
            {
                if (!byName.TryGetValue(name, out var c) || !c.Aboard)
                {
                    Fail(PassengerFault.NotAboard, name);
                    return;
                }
                if (c.Unread)
                {
                    Fail(PassengerFault.Unread, name);
                    return;
                }
                var danger = SeatRules.InDanger(c.Rules);
                if (danger != null)
                {
                    Fail(PassengerFault.Rule, name, danger.Value.Rule, danger.Value.Problem, danger.Value.Danger);
                    return;
                }
                if (c.Breakdowns > 0)
                {
                    Fail(PassengerFault.Breakdown, name, null, c.Breakdowns, 0);
                    return;
                }
            }
        }

        /// <summary>The check at B could not be made (the game's data failed): checked, and no seats — <see cref="PassengerFault.Unread"/>
        /// unless a fault is there already.</summary>
        public void FailCheck(string name)
        {
            CheckedAtB = true;
            if (Fault == PassengerFault.None)
                Fail(PassengerFault.Unread, name);
        }

        private void Fail(PassengerFault fault, string name, string rule = null, double value = 0, double limit = 0)
        {
            Fault = fault;
            FaultName = name;
            FaultRule = rule;
            FaultValue = value;
            FaultLimit = limit;
        }

        // ------------------------------------------------------------ save / load (into the sample's node)

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Nothing for a sample without passengers or crew marked (a cargo sample).</summary>
        public void Save(Action<string, string> set)
        {
            if (Crew.Count == 0 && Passengers.Count == 0)
                return;
            // kerbal names have no '|'; a rule name has neither '|' nor ','
            set("paxCrew", string.Join("|", Crew));
            set("paxPassengers", string.Join("|", Passengers));
            set("paxFault", string.Join("|", Fault.ToString(), FaultName ?? "", FaultRule ?? "",
                FaultValue.ToString("R", Inv), FaultLimit.ToString("R", Inv)));
            set("paxChecked", CheckedAtB.ToString());
            if (StormsCorrected)
                set("paxStorms", "True");
        }

        /// <summary>A node without passenger values — a cargo sample (nothing read, no error).</summary>
        public void Load(Func<string, string> get)
        {
            Reset();
            string crew = get("paxCrew"), pax = get("paxPassengers");
            if (crew == null && pax == null)
                return;
            foreach (var n in Names(crew))
                if (!Crew.Contains(n))
                    Crew.Add(n);
            foreach (var n in Names(pax))
                if (!Crew.Contains(n) && !Passengers.Contains(n))
                    Passengers.Add(n);
            var f = (get("paxFault") ?? "").Split('|');
            if (f.Length == 5 && Enum.TryParse(f[0], out PassengerFault fault) && Enum.IsDefined(typeof(PassengerFault), fault)
                && double.TryParse(f[3], NumberStyles.Float, Inv, out double v) && double.TryParse(f[4], NumberStyles.Float, Inv, out double l))
            {
                Fault = fault;
                FaultName = f[1].Length > 0 ? f[1] : null;
                FaultRule = f[2].Length > 0 ? f[2] : null;
                FaultValue = v;
                FaultLimit = l;
            }
            else
                LoadErrors.Add("paxFault");
            if (bool.TryParse(get("paxChecked"), out bool chk))
                CheckedAtB = chk;
            else
                LoadErrors.Add("paxChecked");
            StormsCorrected = get("paxStorms") == "True";
        }

        private static IEnumerable<string> Names(string s) =>
            (s ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// The breakdowns of passengers counted on the way A -> B (Б11: a Harmony postfix on Kerbalism's Misc.Breakdown records them,
    /// on a loaded vessel or not): kerbal and time. The sample counts those of its passengers between its connections at A and B
    /// — a passenger could not be elsewhere then (leaving the vessel is a fault of its own, Н5). Saved by the passengers' scenario.
    /// </summary>
    public sealed class BreakdownLog
    {
        public struct Entry
        {
            public string Name;
            public double UT;
            /// <summary>The stress when Kerbalism called it (with its bump), for the log.</summary>
            public double Stress;
        }

        public readonly List<Entry> Entries = new List<Entry>();

        public void Add(string name, double ut, double stress) => Entries.Add(new Entry { Name = name, UT = ut, Stress = stress });

        /// <summary>Breakdowns of <paramref name="name"/> from <paramref name="fromUT"/> to <paramref name="toUT"/> (both included).</summary>
        public int Count(string name, double fromUT, double toUT) =>
            Entries.Count(e => e.Name == name && e.UT >= fromUT - 1e-6 && e.UT <= toUT + 1e-6);

        /// <summary>Drops the entries older than <paramref name="beforeUT"/> and those of kerbals <paramref name="keep"/> says no to.</summary>
        public int Prune(double beforeUT, Func<string, bool> keep)
        {
            return Entries.RemoveAll(e => e.UT < beforeUT || (keep != null && !keep(e.Name)));
        }
    }
}
