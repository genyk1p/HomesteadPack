using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The power lines laid and rolled up by the brigades (7.5; Р95, Р83; r1 С31, С38–С42). «line» — lines from the queue's node to another
    /// node of the body, or to a field of solar stations of its own: their cable and converters are taken off the node's warehouse at the queueing and go back there when the work is
    /// cancelled; done — the pair has so many lines more (PowerLines). «line_down» — one line of the pair rolled up: from the queueing it
    /// carries nothing (the flow must fit the others: the player lowers it first, which asks the given node's reserve — С31); done — a kit
    /// with half its cable and its converters falls on the warehouse of the queue's node. The work of both — LineRules.Work. No weight to
    /// lift: the cable is paid out of its reels. The works hold nothing of the depot.
    /// </summary>
    internal static partial class Jobs
    {
        static string P(string key, params object[] args) => PowerLines.L(key, args);

        static string Km(double km) => LineKits.N(km, 1);

        /// <summary>Why <paramref name="count"/> lines cannot be laid from the node to <paramref name="to"/> now; null — they can.</summary>
        internal static string LineRefusal(string body, string biome, string to, int count, out double km, out double cableKm)
        {
            km = cableKm = 0;
            var rules = LineKits.Rules;
            if (rules == null) return P("NoRules");
            if (!PowerLines.Founded(body, biome) || !PowerLines.MayEnd(body, biome, to)) return P("Gone");
            km = PowerLines.Way(body, biome, to);
            if (count < 1) return P("NoCount");
            if (!(km > 0)) return P("NoWay");
            double one = rules.CableKm(km);
            if (double.IsNaN(one)) return P("TooLong", Km(rules.MaxKm));
            cableKm = one * count;
            LineKits.On(body, biome, out double hasKm, out int hasSets);
            if (rules.Fits(km, hasKm, hasSets) < count) return P("NoKit", Km(cableKm), count, Km(hasKm), hasSets);
            return null;
        }

        /// <summary>The player's «Проложить»: the work at the end of the node's queue. The message.</summary>
        internal static string QueueLine(string body, string biome, string to, int count)
        {
            string why = LineRefusal(body, biome, to, count, out double km, out double cableKm);
            if (why != null) return why;
            if (!ConstructionScenario.IsLoaded) return KSP.Localization.Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            // the last of the cable may be a rounding short of what is asked
            LineKits.On(body, biome, out double hasKm, out _);
            cableKm = Math.Min(cableKm, hasKm);
            if (!LineKits.Take(body, biome, cableKm, count)) return P("NoKit", Km(cableKm), count, Km(hasKm), 0);
            var j = new JobRecord
            {
                Kind = JobRecord.Line, Body = body, Biome = biome, QueuedUT = Now, Work = LineKits.Rules.Work(km, cableKm, count),
                LineTo = to, LineCount = count, LineKm = km, LineCableKm = cableKm,
            };
            if (!ConstructionScenario.AddJob(j))
            {
                LineKits.Put(body, biome, cableKm, count, P("FromCancelled"));
                return KSP.Localization.Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            }
            return Queued(j);
        }

        /// <summary>The player's «Снять»: one line of the pair rolled up. The message.</summary>
        internal static string QueueLineDown(string body, string biome, int lineId)
        {
            var l = ConstructionScenario.AllLines.FirstOrDefault(x => x.Id == lineId);
            string why = LineDownRefusal(l, body, biome);
            if (why != null) return why;
            double cableKm = l.CableKm / l.Count;
            var j = new JobRecord
            {
                Kind = JobRecord.LineDown, Body = body, Biome = biome, QueuedUT = Now, Work = LineKits.Rules.Work(l.Km, cableKm, 1),
                LineTo = l.Other(biome), LineCount = 1, LineKm = l.Km, LineCableKm = cableKm, LineId = l.Id,
            };
            return ConstructionScenario.AddJob(j) ? Queued(j) : KSP.Localization.Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
        }

        /// <summary>Why a line of the pair cannot be rolled up now; null — it can.</summary>
        internal static string LineDownRefusal(PowerLine l, string body, string biome)
        {
            if (LineKits.Rules == null) return P("NoRules");
            if (l == null || l.Body != body || !l.Ends(biome)) return P("Gone");
            int left = PowerLines.Capacity(l) - LineKits.Rules.CapacityKW;
            if (left < 0) return P("AllGoingDown");
            // a field: the stations the queue still puts up there need the line as well
            var field = PowerLines.FieldOf(l);
            if (field != null) return PowerLines.Carried(l) + QueuedKw(field) > left ? P("StripFirst", HomesteadUnits.Format(left)) : null;
            return PowerLines.Carried(l) > left ? P("LowerFirst", HomesteadUnits.Format(left)) : null;
        }

        static string Queued(JobRecord j)
        {
            Describe(j);
            _next = 0;
            Debug.Log($"[Homestead] jobs: work {j.Id} queued at {j.Node}: {j.Kind} to {(j.IsField ? j.FieldName : $"{j.LineTo}, {j.LineCount} × {j.LineKm:0.###} km, cable {j.LineCableKm:0.###} km")}, {j.Work:0.###} CP·days");
            double cp = Brigades.CpHere(j.Body, j.Biome);
            return P("Queued", j.Titles, j.Node) + " " + (cp > 0 ? KSP.Localization.Localizer.Format("#LOC_Homestead_Job_QueuedDays", Num(cp), Days(JobRules.DaysLeft(j.Work, cp)))
                : KSP.Localization.Localizer.Format("#LOC_Homestead_Job_QueuedNoBrigade"));
        }

        /// <summary>The other end as the player reads it.</summary>
        static string To(JobRecord j) => PowerLines.TitleOf(j.Body, j.LineTo);

        static void DescribeLine(JobRecord j)
        {
            j.Titles = j.IsLineDown ? P("DownTitle", To(j), Km(j.LineKm)) : P("JobTitle", To(j), Km(j.LineKm), j.LineCount);
            j.MassT = LineKits.Rules?.MassT(j.LineCableKm, j.LineCount) ?? 0;
            j.HeaviestT = 0;
            j.HeaviestTitle = j.Titles;
        }

        /// <summary>One «line» or «line_down» of the queue in its order (LookAt).</summary>
        static bool LookAtLine(JobRecord j, bool brigade, double cp, bool going)
        {
            if (!brigade)
            {
                j.State = KSP.Localization.Localizer.Format("#LOC_Homestead_Job_StateNoBrigade");
                return going;
            }
            if (!j.Started)
            {
                if (going)
                {
                    j.State = KSP.Localization.Localizer.Format("#LOC_Homestead_Job_StateQueued");
                    return going;
                }
                j.Started = true;
                j.StartedUT = Now;
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} began: {j.Kind} to {j.LineTo}");
                Messenger.DisplayMessage(P("Started", j.Node, j.Titles));
            }
            j.Goes = true;
            j.State = going ? KSP.Localization.Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? KSP.Localization.Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(JobRules.DaysLeft(j.Left, cp)))
                : KSP.Localization.Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        static void FinishLine(JobRecord j)
        {
            j.Goes = false;
            Describe(j);
            if (j.IsLineDown)
            {
                var l = ConstructionScenario.AllLines.FirstOrDefault(x => x.Id == j.LineId);
                ConstructionScenario.RemoveJob(j);
                if (l == null)
                {
                    Debug.LogError($"[Homestead] jobs: work {j.Id} at {j.Node}: the line {j.LineId} is not there any more — nothing rolled up");
                    Messenger.DisplayMessage(P("Gone"));
                    return;
                }
                l.Count--;
                l.CableKm -= j.LineCableKm;
                if (l.Count <= 0) ConstructionScenario.RemoveLine(l);
                var kit = LineKits.Put(j.Body, j.Biome, j.LineCableKm / 2, 1, P("FromDown"));
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: a line to {j.LineTo} rolled up, {l.Count} left; its kit is place {kit?.Id.ToString() ?? "none"}");
                Messenger.DisplayMessage(P("DownDone", To(j), j.Node));
                return;
            }
            ConstructionScenario.RemoveJob(j);
            var pair = PowerLines.Between(j.Body, j.Biome, j.LineTo);
            if (pair == null)
                ConstructionScenario.AddLine(pair = new PowerLine { Body = j.Body, A = j.Biome, B = j.LineTo, Km = j.LineKm });
            pair.Count += j.LineCount;
            pair.CableKm += j.LineCableKm;
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: {j.LineCount} lines to {j.LineTo} laid, now {pair.Count} (line {pair.Id})");
            Messenger.DisplayMessage(P(PowerLines.FieldOf(pair) != null ? "DoneField" : "Done", j.Node, To(j), HomesteadUnits.Format(PowerLines.Capacity(pair))));
        }

        static string CancelLine(JobRecord j)
        {
            Describe(j);
            ConstructionScenario.RemoveJob(j);
            _next = 0;
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} cancelled after {j.Done:0.###} of {j.Work:0.###} CP·days: {j.Kind} to {j.LineTo}");
            if (j.IsLineDown) return P("DownCancelled", To(j), j.Node);
            LineKits.Put(j.Body, j.Biome, j.LineCableKm, j.LineCount, P("FromCancelled"));
            return P("Cancelled", To(j), j.Node);
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP, god mode, mcp_* saves): «Проложить».</summary>
        public static string McpLine(string body, string biome, string to, int count) => QueueLine(body, biome, to, count);

        /// <summary>Test (MCP, god mode, mcp_* saves): «Снять».</summary>
        public static string McpLineDown(string body, string biome, int lineId) => QueueLineDown(body, biome, lineId);
    }
}
