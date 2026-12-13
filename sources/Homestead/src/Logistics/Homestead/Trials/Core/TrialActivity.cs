using System;
using System.Collections.Generic;

namespace Homestead.Trials.Core
{
    /// <summary>One vessel making a group's resource, as its last steps showed it (Т9: the window's «who tests, how fast, why it
    /// stands»).</summary>
    public sealed class TrialTester
    {
        public Guid VesselId;
        public string VesselName;
        /// <summary>What the vessel's last step did for the group.</summary>
        public TrialOutcome Outcome;
        /// <summary>Game time the outcome began (the first step that had it).</summary>
        public double SinceUT;
        /// <summary>Game time of the last step; real time of it (seconds since the game started) — a vessel no longer stepped
        /// (recovered, destroyed, a debris) is told by the real time standing still.</summary>
        public double LastUT, LastReal;
        /// <summary>Kg counted and seconds stepped since the outcome began (the rate of a counting vessel).</summary>
        public double Kg, Seconds;
        /// <summary>Kg its tanks can still take (NaN — not known).</summary>
        public double RoomKg = double.NaN;
        /// <summary>Mode «all», outcome NotAll: the processes that made nothing.</summary>
        public readonly List<TrialProcess> Missing = new List<TrialProcess>();

        /// <summary>Kg a second while counting; 0 — not counting, or too short to say.</summary>
        public double KgPerSecond => Outcome == TrialOutcome.Counted && Seconds > 0 && Kg > 0 ? Kg / Seconds : 0;
    }

    /// <summary>
    /// Т9: what the vessels made for each tried group in this session (the window reads it; nothing of it is saved). The trial
    /// counter writes every step of a vessel that made the group's resource once — so a vessel that stops shows «stands», not
    /// nothing. A vessel that made nothing is not written until it makes something.
    /// </summary>
    public sealed class TrialActivity
    {
        readonly Dictionary<string, Dictionary<Guid, TrialTester>> byGroup =
            new Dictionary<string, Dictionary<Guid, TrialTester>>(StringComparer.Ordinal);
        static readonly IReadOnlyCollection<TrialTester> None = new TrialTester[0];

        /// <summary>A step of vessel <paramref name="vesselId"/> for group <paramref name="group"/>: <paramref name="outcome"/> over
        /// <paramref name="seconds"/> of game time, <paramref name="creditKg"/> counted of <paramref name="madeKg"/> made.</summary>
        public void Record(string group, Guid vesselId, string vesselName, double ut, double real, double seconds,
                           TrialOutcome outcome, double madeKg, double creditKg, double roomKg, List<TrialProcess> missing)
        {
            if (string.IsNullOrEmpty(group))
                return;
            if (!byGroup.TryGetValue(group, out var testers))
            {
                if (!(madeKg > 0))
                    return;
                byGroup[group] = testers = new Dictionary<Guid, TrialTester>();
            }
            if (!testers.TryGetValue(vesselId, out var t))
            {
                if (!(madeKg > 0))
                    return;
                testers[vesselId] = t = new TrialTester { VesselId = vesselId, Outcome = outcome, SinceUT = ut };
            }
            if (t.Outcome != outcome)
            {
                t.Outcome = outcome;
                t.SinceUT = ut;
                t.Kg = t.Seconds = 0;
            }
            t.VesselName = vesselName;
            t.LastUT = ut;
            t.LastReal = real;
            if (seconds > 0 && !double.IsInfinity(seconds))
                t.Seconds += seconds;
            if (creditKg > 0 && !double.IsInfinity(creditKg))
                t.Kg += creditKg;
            t.RoomKg = roomKg;
            t.Missing.Clear();
            if (outcome == TrialOutcome.NotAll && missing != null)
                t.Missing.AddRange(missing);
        }

        /// <summary>The vessels written for the group (none — an empty collection).</summary>
        public IReadOnlyCollection<TrialTester> Of(string group) =>
            group != null && byGroup.TryGetValue(group, out var testers) ? (IReadOnlyCollection<TrialTester>)testers.Values : None;

        public void Clear() => byGroup.Clear();
    }
}
