using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Radiation;
using Homestead.Radiation.Core;
using Homestead.Valve.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The berms of the queue (этап 8.5, И4; rules_radiation.txt РД3–РД7): the fourth step of a building with people at a place with
    /// something to shield from (Radiation/BermSites). The berms of a batch go into the queue as it joins, right where its work was —
    /// the living quarters' first; a camp's — when a brigade is at the node. On the ground of regolith (by default): the brigades'
    /// work, 0,1 CP·day a tonne, nothing to bring. Of water: no CP — its tonnes gather by the node's free stream (the first berm books
    /// all there is, the next waits for it, as the slabs: Н2) and of the tanks of the vessels there, when the player pours them
    /// (<see cref="PourBerm"/>; at any time while it gathers — РД6 takes them at the queueing, when no vessel need be there: решено
    /// разработчиком, игрок вправе поправить). At an orbital node the regolith is Dirt brought there, gathered the same way, then the
    /// brigades' work. The player may change what a berm is made of (what was done is gone) and cancel it: the building goes on
    /// waiting, its berm can be queued again.
    /// </summary>
    internal static partial class Jobs
    {
        static string B(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Berm_" + key, args);

        /// <summary>What the next berms on the ground are made of — the tab's choice for this session (not saved).</summary>
        internal static BermMaterial GroundBerm = BermMaterial.Regolith;
        /// <summary>The same at an orbital node.</summary>
        internal static BermMaterial OrbitBerm = BermMaterial.Water;

        static bool IsOrbit(string biome) => biome != null && biome.StartsWith("Orbit", StringComparison.Ordinal);

        internal static BermMaterial BermChoice(string biome) => IsOrbit(biome) ? OrbitBerm : GroundBerm;

        internal static void ChooseBerm(string biome, BermMaterial of)
        {
            if (IsOrbit(biome)) OrbitBerm = of;
            else GroundBerm = of;
        }

        /// <summary>The resource a berm's stuff comes as.</summary>
        internal static string BermResource(JobRecord j) => j.Material == BermMaterial.Water ? "Water" : "Dirt";

        /// <summary>What a work's booking of the node's stream (<see cref="JobRecord.Flow"/>) is of: a slab's concrete, a berm's stuff.</summary>
        internal static string FlowResource(JobRecord j) => j.IsBerm ? BermResource(j) : BasePlan.Concrete;

        /// <summary>A brigade is at the node (as the queue's check sees it).</summary>
        internal static bool BrigadeAt(string body, string biome) =>
            _assumeBrigade || ConstructionScenario.AllBrigades.Any(r => r.Body == body && r.Biome == biome && r.AwaySince < 0);

        /// <summary>The building of a berm; null — its record is no more.</summary>
        static ModuleRecord BuildingOf(JobRecord j) => Valve.DebtValve.DepotOf(j.Body, j.Biome)?.Modules.FirstOrDefault(m => m.Id == j.ModuleId);

        /// <summary>The berm of living quarters: the new slabs do not go before it (РД6: «плиты наперёд» would keep the kerbals aboard).</summary>
        static bool IsHabitatBerm(JobRecord j) => j.IsBerm && BermRules.IsHabitat(BuildingOf(j));

        // ------------------------------------------------------------------ into the queue

        /// <summary>
        /// The berms of <paramref name="buildings"/> of the node go into its queue right before <paramref name="before"/> (null — at the
        /// end), the living quarters' first, of what the tab chose. The messages for the player.
        /// </summary>
        internal static List<string> QueueBerms(Depot depot, IList<ModuleRecord> buildings, JobRecord before, BermMaterial? material = null)
        {
            var messages = new List<string>();
            if (depot == null || buildings == null || buildings.Count == 0) return messages;
            var of = material ?? BermChoice(depot.Biome);
            double total = 0, work = 0;
            var titles = new List<string>();
            foreach (var m in buildings.OrderBy(m => BermRules.IsHabitat(m) ? 0 : 1))
            {
                if (m.Berm != Berm.Waiting && m.Berm != Berm.Unshielded) continue;
                if (ConstructionScenario.JobsOf(depot.Body, depot.Biome).Any(w => w.IsBerm && w.ModuleId == m.Id)) continue;
                var cell = m.CellId > 0 ? ConstructionScenario.CellRecord(m.CellId) : null;
                var j = new JobRecord
                {
                    Kind = JobRecord.Berm, Body = depot.Body, Biome = depot.Biome, QueuedUT = Now, ModuleId = m.Id, Title = m.Title,
                    HasCell = cell != null && cell.HasCell, X = cell?.X ?? 0, Y = cell?.Y ?? 0,
                };
                if (!Make(j, of))
                {
                    Debug.LogError($"[Homestead] jobs: no berm counted for #{m.Id} «{m.Title}» at {j.Node} ({BermSites.LevelOf(j.Body, j.Biome)?.ToString() ?? "no level"}, " +
                                   $"{CampSites.Rules?.BermCpPerT ?? 0} CP·day a tonne) — not queued");
                    messages.Add(CampSites.Rules == null ? Localizer.Format("#LOC_Homestead_Build_RulesUnread") : B("NotCounted", m.Title));
                    continue;
                }
                if (!ConstructionScenario.InsertJob(j, before))
                {
                    messages.Add(Localizer.Format("#LOC_Homestead_Store_TabNotLoaded"));
                    return messages;
                }
                m.BermAsked = true;
                total += j.BermT;
                if (!j.Started) work += j.Work;
                titles.Add(m.Title);
                Debug.Log($"[Homestead] jobs: work {j.Id} queued at {j.Node}: the berm of #{m.Id} «{m.Title}» ({BermRules.Key(m.Berm)}), " +
                          $"{BermRules.Key(of)} {j.BermT:0.###} t" + (before != null ? $", before work {before.Id}" : ""));
            }
            if (titles.Count == 0) return messages;
            double cp = Brigades.CpHere(depot.Body, depot.Biome);
            messages.Add(B(of == BermMaterial.Water ? "QueuedWater" : "Queued", $"{depot.Body}:{depot.Biome}", BermSites.Names(titles), T(total))
                         + (work > 0 && cp > 0 ? " " + B("QueuedDays", Days(JobRules.DaysLeft(work, cp))) : ""));
            _next = 0;
            return messages;
        }

        /// <summary>A berm made of <paramref name="of"/> from the start: its tonnes by the node's level, its work, nothing gathered; false —
        /// the node has no level that asks one, or the rules were not read.</summary>
        static bool Make(JobRecord j, BermMaterial of)
        {
            double t = BermSites.Tons(j.Body, j.Biome, of, out _);
            double perT = CampSites.Rules?.BermCpPerT ?? 0;
            if (!(t > 0) || of == BermMaterial.Regolith && !(perT > 0)) return false;
            j.Material = of;
            j.BermT = t;
            j.GotT = 0;
            j.Flow = 0;
            j.FlowUT = -1;
            j.Done = 0;
            j.Goes = false;
            // water takes no CP: its work is its tonnes in, begun at once (Gathered writes them into Done)
            j.Work = of == BermMaterial.Water ? t : t * perT;
            j.Started = of == BermMaterial.Water;
            j.StartedUT = j.Started ? Now : -1;
            j.Titles = null;
            return true;
        }

        /// <summary>The player's «Засыпать»: the berm of a building that waits for one, at the end of the queue. The messages.</summary>
        internal static List<string> QueueBerm(string body, string biome, int moduleId, BermMaterial? material = null)
        {
            var depot = Valve.DebtValve.DepotOf(body, biome);
            var m = depot?.Modules.FirstOrDefault(x => x.Id == moduleId);
            if (m == null || m.Berm != Berm.Waiting && m.Berm != Berm.Unshielded) return new List<string> { B("NoNeed") };
            return QueueBerms(depot, new[] { m }, null, material);
        }

        /// <summary>
        /// РД6: the batch of a finished work stands (Finish): the berms of its waiting buildings go where the work was. Nothing waits
        /// (a quiet place, the switch off) — nothing.
        /// </summary>
        static void QueueBermsOf(DeployPlan plan, JobRecord before)
        {
            var waiting = plan?.Records.Where(r => r.Berm == Berm.Waiting).ToList();
            if (waiting == null || waiting.Count == 0) return;
            foreach (var line in QueueBerms(plan.Depot, waiting, before)) Messenger.DisplayMessage(line);
        }

        // ------------------------------------------------------------------ once a second

        /// <summary>A berm of the queue in its order (TickNode). Water — its tonnes gather beside the other works, no CP; regolith — the
        /// brigades' CP in the queue's order (in orbit its Dirt gathers first). Returns whether a work up to this one takes the CP.</summary>
        static bool LookAtBerm(JobRecord j, IDepot depot, bool brigade, double cp, bool going)
        {
            var m = BuildingOf(j);
            if (m == null)
            {
                BuildingLost(j);
                return going;
            }
            if (m.Berm != Berm.Waiting && m.Berm != Berm.Unshielded)
            {
                // let go already: the work goes too
                DropBerm(j, "its building is " + BermRules.Key(m.Berm));
                return going;
            }
            if (!j.BermIn)
            {
                GatherBerm(j, depot);
                if (!j.BermIn)
                {
                    double perDay = j.Flow * BasePlan.StepOf(BermResource(j));
                    string what = B(j.Material == BermMaterial.Water ? "OfWater" : "OfDirt");
                    j.State = j.Flow > 0 ? B("StateGathering", what, T(j.GotT), T(j.BermT), Days(perDay > 0 ? (j.BermT - j.GotT) / perDay : double.PositiveInfinity))
                        : B("StateNoStream", what, T(j.GotT), T(j.BermT));
                    return going;
                }
            }
            if (j.Material == BermMaterial.Water)
                return going;   // all in: its end comes with the next check (TickNode)
            if (!brigade)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateNoBrigade");
                return going;
            }
            if (!j.Started)
            {
                if (going)
                {
                    j.State = Localizer.Format("#LOC_Homestead_Job_StateQueued");
                    return going;
                }
                j.Started = true;
                j.StartedUT = Now;
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} began: the berm of #{j.ModuleId} «{j.Title}», {j.BermT:0.###} t");
                Messenger.DisplayMessage(B("Started", j.Node, j.Title, T(j.BermT)));
            }
            j.Goes = true;
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(JobRules.DaysLeft(j.Left, cp)))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>A building taken apart takes its work with it (DropBermOf): no record — it did not read in the save: the work waits for a
        /// fixed one, with what was poured.</summary>
        static void BuildingLost(JobRecord j)
        {
            SayOnce("berm lost " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node}: no record #{j.ModuleId} of «{j.Title}» at the node (a NODE_MODULE of the " +
                                         "save that did not read?) — its berm waits (logged once a work)");
            j.State = B("StateLost");
        }

        /// <summary>The berm's stuff by the node's stream (as a slab's concrete, Gather): counts by the clock what it has booked, books all
        /// that is free — more of it when the stream grows (a finished building must not wait at the rate of its first day) —, gives the
        /// booking back once it has all.</summary>
        static void GatherBerm(JobRecord j, IDepot depot)
        {
            double now = Now;
            string res = BermResource(j);
            if (j.Flow > 0)
            {
                double days = DaySeconds > 0 && j.FlowUT >= 0 ? (now - j.FlowUT) / DaySeconds : 0;
                j.GotT = SlabRules.Gather(j.GotT, j.BermT, j.Flow * BasePlan.StepOf(res), days);
                j.FlowUT = now;
                Gathered(j, depot);
                if (j.BermIn) return;
            }
            BasePlan.StreamTPerDay(depot, res, out int free);
            if (free <= 0) return;
            if (depot.NegotiateConsumer(new Dictionary<string, int>(StringComparer.Ordinal) { [res] = free }) is FailedNegotiationResult) return;
            j.Flow += free;
            j.FlowUT = now;
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node}: the berm of «{j.Title}» books {free} steps a day of {res} to gather {j.BermT - j.GotT:0.###} t");
        }

        /// <summary>The berm's tonnes in changed: a water one's work is they; all in — the booking goes back.</summary>
        static void Gathered(JobRecord j, IDepot depot)
        {
            if (j.GotT >= j.BermT - SlabRules.Eps)
            {
                j.GotT = j.BermT;
                ReleaseFlow(j, depot);
            }
            if (j.Material == BermMaterial.Water) j.Done = Math.Min(j.Work, j.GotT);
        }

        /// <summary>The berm is done: the building gives what it held back, a terminal serves, a guest rests (BermSites.Release).</summary>
        static void FinishBerm(JobRecord j, Depot depot)
        {
            j.Goes = false;
            var m = BuildingOf(j);
            if (m == null)
            {
                BuildingLost(j);
                return;
            }
            bool waited = m.Berm == Berm.Waiting;
            // the work first: whatever fails after, the next second must not release the building again
            if (j.Flow > 0) ReleaseFlow(j, depot);
            ConstructionScenario.RemoveJob(j);
            if (!BermSites.Release(depot, m, Berm.Done))
            {
                Debug.LogWarning($"[Homestead] jobs: work {j.Id} at {j.Node}: the berm of #{j.ModuleId} «{j.Title}» is done, but the building does not wait for it " +
                                 $"({BermRules.Key(m.Berm)})");
                return;
            }
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: the berm of #{j.ModuleId} «{j.Title}», {BermRules.Key(j.Material)} {j.BermT:0.###} t");
            Messenger.DisplayMessage(B(waited ? "Done" : "DoneCamp", j.Node, j.Title));
        }

        // ------------------------------------------------------------------ the player's buttons

        /// <summary>«Залить из баков»: what the berm still lacks off the tanks of the loaded vessels at the node. The message.</summary>
        internal static string PourBerm(int id)
        {
            var j = ConstructionScenario.Job(id);
            if (j == null || !j.IsBerm) return Localizer.Format("#LOC_Homestead_Job_Gone");
            if (!j.BermGathers || j.BermIn) return B("NoNeed");
            string res = BermResource(j);
            double took = BasePlan.TakeTanks(j.Body, j.Biome, j.BermT - j.GotT, res);
            if (!(took > SlabRules.Eps)) return B("TanksEmpty", B(j.Material == BermMaterial.Water ? "OfWater" : "OfDirt"));
            j.GotT = Math.Min(j.BermT, j.GotT + took);
            Gathered(j, Valve.DebtValve.DepotOf(j.Body, j.Biome));
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node}: {took:0.###} t of {res} off the tanks into the berm of «{j.Title}» ({j.GotT:0.###} of {j.BermT:0.###} t)");
            _next = 0;
            return B("Poured", T(took), j.Title, T(j.GotT), T(j.BermT));
        }

        /// <summary>The berm of the other stuff (water or regolith): begun again, what was done and poured is gone. The message.</summary>
        internal static string SwitchBerm(int id)
        {
            var j = ConstructionScenario.Job(id);
            if (j == null || !j.IsBerm) return Localizer.Format("#LOC_Homestead_Job_Gone");
            var to = j.Material == BermMaterial.Water ? BermMaterial.Regolith : BermMaterial.Water;
            double gone = j.GotT;
            if (j.Flow > 0) ReleaseFlow(j, Valve.DebtValve.DepotOf(j.Body, j.Biome));
            if (!Make(j, to)) return B("NotCounted", j.Title);
            Describe(j);
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node}: the berm of «{j.Title}» is of {BermRules.Key(to)} now, {j.BermT:0.###} t ({gone:0.###} t gathered gone)");
            _next = 0;
            return B(to == BermMaterial.Water ? "NowWater" : "NowRegolith", j.Title, T(j.BermT));
        }

        /// <summary>A berm cancelled: its booking back, what was poured gone, the building waits on (Cancel). The message.</summary>
        static string CancelBerm(JobRecord j)
        {
            DropBerm(j, "cancelled");
            _next = 0;
            var m = BuildingOf(j);
            return B(m?.Berm == Berm.Unshielded ? "CancelledCamp" : "Cancelled", j.Title, j.Node);
        }

        static void DropBerm(JobRecord j, string why)
        {
            if (j.Flow > 0) ReleaseFlow(j, Valve.DebtValve.DepotOf(j.Body, j.Biome));
            ConstructionScenario.RemoveJob(j);
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node}: the berm of #{j.ModuleId} «{j.Title}» dropped after {j.Done:0.###} of {j.Work:0.###} " +
                      $"({j.GotT:0.###} t gathered gone): {why}");
        }

        /// <summary>The building <paramref name="moduleId"/> of the node is taken apart (the debt's valve): its berm's work goes at once — a
        /// module joining next may get its number.</summary>
        internal static void DropBermOf(string body, string biome, int moduleId)
        {
            foreach (var j in ConstructionScenario.JobsOf(body, biome).Where(j => j.IsBerm && j.ModuleId == moduleId)) DropBerm(j, "its building is taken apart");
        }

        /// <summary>Every berm's work goes (РД28: the switch off). How many.</summary>
        internal static int DropBerms()
        {
            var all = ConstructionScenario.AllJobs.Where(j => j.IsBerm).ToList();
            foreach (var j in all) DropBerm(j, "the switch is off");
            _next = 0;
            return all.Count;
        }

        // ------------------------------------------------------------------ for the window

        /// <summary>What a berm is made of and what there is of it at the node, for its line in the tab.</summary>
        internal static string BermLine(JobRecord j)
        {
            if (!j.BermGathers) return B("RowRegolith", T(j.BermT), Num(j.Work));
            string res = BermResource(j);
            var depot = Valve.DebtValve.DepotOf(j.Body, j.Biome);
            double free = BasePlan.StreamTPerDay(depot, res, out _) + j.Flow * BasePlan.StepOf(res);
            return B(j.Material == BermMaterial.Water ? "RowWater" : "RowDirt", T(BasePlan.TanksT(j.Body, j.Biome, res)), Colonies.Units.Tonnes(Math.Round(free * 1000)));
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): «Засыпать» building <paramref name="moduleId"/> of body:biome of «regolith», «water» or «» — the tab's.</summary>
        public static string McpBerm(string body, string biome, int moduleId, string material)
        {
            BermMaterial? of = null;
            if (!string.IsNullOrEmpty(material))
            {
                if (!BermRules.TryKey(material, out BermMaterial m)) return $"material «{material}»: regolith or water";
                of = m;
            }
            return string.Join("\n", QueueBerm(body, biome, moduleId, of).ToArray());
        }

        /// <summary>Test (MCP): «Залить из баков».</summary>
        public static string McpPour(int id) => PourBerm(id);

        /// <summary>Test (MCP): the berm's other stuff.</summary>
        public static string McpSwitchBerm(int id) => SwitchBerm(id);

        /// <summary>Test (MCP): what the next berms are made of — «regolith» or «water», on the ground or in orbit.</summary>
        public static string McpBermChoice(string material, bool orbit)
        {
            if (!BermRules.TryKey(material, out BermMaterial m)) return $"material «{material}»: regolith or water";
            ChooseBerm(orbit ? "Orbit" : "", m);
            return $"ground {GroundBerm}, orbit {OrbitBerm}";
        }
    }
}
