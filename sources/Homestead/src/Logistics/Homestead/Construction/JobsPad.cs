using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>A pad of concrete looked at before it is queued (Jobs.CheckPad): why not, or what it takes and when it is ready.</summary>
    internal sealed class PadOrder
    {
        public PadSpot Spot;
        public string Refusal;
        /// <summary>The lines for the player, an item a line.</summary>
        public List<string> Lines = new List<string>();
        /// <summary>ПЛ11: there is no concrete here at all.</summary>
        public string Warning;
        public double SoilT, ConcreteT, TanksT;
    }

    /// <summary>
    /// The landing pads of concrete in the queue (todo/pad-tz.md З5; rules_pad.txt ПЛ9–ПЛ13, ПЛ24, ПЛ25): two works — the soil under the plates and round
    /// them («padsoil», nothing to bring, 0,1 CP·day a tonne as a berm), then the concrete («pad», 192 t, 0,2 CP·day a tonne) — ordered at once on the
    /// plan of the base, in flight, for the ground is felt by rays: the height of the top is written then, for good. The concrete comes by the node's
    /// free stream and off the tanks, in as many goes as the player likes; two things are not as with the slabs of buildings: while a slab of a
    /// building waits for concrete the pad gives its stream away, and a batch reckons with the pad's stream as with its own (ПЛ12). When the
    /// concrete is in, the pad sets; then it is ready — after its surface was made once near a vessel (<see cref="SitePads"/>).
    /// </summary>
    internal static partial class Jobs
    {
        static string Pd(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Pad_" + key, args);

        /// <summary>The CP a brigade has when none is at the node, for the estimate of the days (balance.toml: a brigade; Economy/Lines.cfg).</summary>
        static double OneBrigadeCp => LineKits.Rules?.BrigadeCp ?? 5;

        /// <summary>A concrete tank of the model's own (its bunker), t — for «seven bunkers» of the warning.</summary>
        const double BunkerT = 30;

        /// <summary>«в 120 м к северу от депо».</summary>
        static string PadPlace(JobRecord j)
        {
            var site = BasePlan.SiteOf(j.Body, j.Biome);
            var b = FlightGlobals.GetBodyByName(j.Body);
            if (site == null || b == null) return "";
            var (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, j.PadLat, j.PadLon, b.Radius);
            return double.IsNaN(e) ? "" : PadTexts.Way((0, 0), (e, n));
        }

        static void DescribePad(JobRecord j)
        {
            j.Titles = Pd(j.IsPadSoil ? "SoilTitle" : "PourTitle", PadPlace(j));
            j.MassT = j.HeaviestT = 0;
            j.HeaviestTitle = j.Titles;
        }

        static string PadLine(JobRecord j, int number)
        {
            double all = j.IsPadSoil ? j.PadSoilT : j.SlabT;
            return Pd(j.IsPadSoil ? "SoilLine" : "PourLine", number, j.Titles, Tonnes(j.Work > 0 ? all * Math.Min(1, j.Done / j.Work) : 0), Tonnes(all));
        }

        /// <summary>The soil work of a pad's concrete still in the queue; null — it is done.</summary>
        internal static JobRecord SoilOf(JobRecord j) => j.IsPadPour && j.ForJob > 0 && ConstructionScenario.Job(j.ForJob) is JobRecord soil && soil.IsPadSoil ? soil : null;

        // ------------------------------------------------------------------ into the queue

        /// <summary>
        /// ПЛ11: a pad of concrete at the place — what it takes, when it is ready, or why not. A vessel with nobody aboard is not in the way: the work waits
        /// till the brigades carry it off.
        /// </summary>
        internal static PadOrder CheckPad(string body, string biome, PadSpot spot, string why)
        {
            var o = new PadOrder { Spot = spot };
            var n = CampSites.Pads;
            var b = FlightGlobals.GetBodyByName(body);
            o.Refusal = PadRefusal(body, biome) ?? why;
            if (n == null || b == null || spot?.Shape == null || double.IsNaN(spot.DropM)) return o;
            bool ru = Ru;
            o.Lines.Add(Pd("Drop", PadTexts.Num(spot.DropM), PadTexts.Num(n.ConcreteDropM)));
            o.Lines.Add(PadTexts.People(spot) + (spot.PeopleM < n.AdviceM ? " " + Pd("AdviceNote", PadTexts.M(n.AdviceM)) : ""));
            if (o.Refusal != null) return o;
            o.SoilT = spot.Shape.SoilM3 * n.SoilTPerM3;
            o.ConcreteT = n.ConcreteT;
            o.TanksT = Math.Min(o.ConcreteT, BasePlan.TanksT(body, biome));
            double cp = Brigades.CpHere(body, biome), of = cp > 0 ? cp : OneBrigadeCp;
            var queue = ConstructionScenario.JobsOf(body, biome);
            double ahead = queue.Sum(w => w.Left) / of, soil = o.SoilT * n.SoilCpDayPerT / of, pour = o.ConcreteT * n.ConcreteCpDayPerT / of;
            o.Lines.Add(Pd("OrderSoil", Tonnes(o.SoilT), Days(soil)));
            o.Lines.Add(Pd("OrderConcrete", Tonnes(o.ConcreteT), Days(pour)));
            // what the slabs and the pads before it still lack comes first; the stream they have booked is the node's too (Н2, ПЛ12)
            IDepot depot = null;
            Routes.Fleets.Registry?.TryGetDepot(body, biome, out depot);
            double stream = BasePlan.StreamTPerDay(depot, out _) + queue.Where(w => w.IsSlab || w.IsPadPour).Sum(w => w.Flow) * BasePlan.StepT;
            double lack = o.ConcreteT - o.TanksT, before = queue.Where(w => w.IsSlab || w.IsPadPour).Sum(w => Math.Max(0, w.StreamT - w.GotT));
            double gather = lack <= SlabRules.Eps ? 0 : stream > 0 ? (before + lack) / stream : double.PositiveInfinity;
            if (o.TanksT > SlabRules.Eps) o.Lines.Add(Pd("OrderTanks", Tonnes(BasePlan.TanksT(body, biome))));
            if (stream > 0) o.Lines.Add(Pd("OrderStream", Tonnes(stream), Days(gather)));
            else if (lack > SlabRules.Eps) o.Warning = o.TanksT > SlabRules.Eps ? Pd("OrderLack", Tonnes(lack)) : Pd("OrderNone", Tonnes(o.ConcreteT), Math.Ceiling(o.ConcreteT / BunkerT).ToString("0"), Tonnes(BunkerT));
            double dug = ahead + soil, stay = Math.Max(dug, gather) + pour;
            if (cp <= 0) o.Lines.Add(Pd("OrderNoBrigade"));
            if (!double.IsInfinity(stay))
            {
                o.Lines.Add(Pd("OrderReady", Days(stay + n.CureDays), Days(n.CureDays)));
                // ПЛ25: the dose is of the days under the sky, waiting for the concrete too; «Радиация на базах» has nothing to do with it
                if (Radiation.KerbalismRadiation.Available(out _))
                    o.Lines.Add(gather > dug + 1 ? Pd("OrderStayWait", Days(dug), Days(gather), Days(pour), Days(stay)) : Pd("OrderStay", Days(stay)));
            }
            if (spot.Carryable != null) o.Lines.Add(Pd("OrderCarry", spot.Carryable));
            return o;
        }

        /// <summary>Why no pad of concrete is ordered at the node now, whatever the place; null — one may be.</summary>
        internal static string PadRefusal(string body, string biome)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Pd("OrderFlight");
            if (CampSites.Pads == null || CampSites.Rules == null) return Localizer.Format("#LOC_Homestead_Build_RulesUnread");
            var b = FlightGlobals.GetBodyByName(body);
            if (b == null || b.isHomeWorld) return Pd("OrderHome");
            if (!ConstructionParameters.On) return Pd("OrderOff");
            if (!BasePlan.Slabs(body, biome)) return Pd("OrderHome");
            var reg = Routes.Fleets.Registry;
            if (!ConstructionScenario.IsLoaded || reg == null || !reg.HasEstablishedDepot(body, biome)) return Localizer.Format("#LOC_Homestead_Store_DeployNoDepot", Node(body, biome));
            return null;
        }

        /// <summary>«Построить площадку»: the place looked at again, its two works at the end of the queue, the tanks' concrete taken. The messages.</summary>
        internal static List<string> QueuePad(string body, string biome, double lat, double lon)
        {
            var finder = PadFinder.Of(body, biome);
            string why = null;
            var spot = finder?.Look(lat, lon, PadKind.Concrete, CampSites.Pads.ConcreteDropM, true, out why, true);
            var o = CheckPad(body, biome, spot, finder == null ? Localizer.Format("#LOC_Homestead_Plan_NoPlan", Node(body, biome)) : why);
            if (o.Refusal != null) return new List<string> { Pd("OrderNo", o.Refusal) };
            var n = CampSites.Pads;
            var b = FlightGlobals.GetBodyByName(body);
            JobRecord Make(string kind, double work) => new JobRecord
            {
                Kind = kind, Body = body, Biome = biome, Work = work, QueuedUT = Now, PadLat = lat, PadLon = lon, PadTop = spot.Shape.Top, PadBottom = spot.Shape.Bottom,
                PadReach = spot.Shape.ReachM, PqsMin = b.pqsController.minLevel, PqsMax = b.pqsController.maxLevel, PadSoilT = o.SoilT,
                PadCells = PadGround.CellsOf(spot.Shape, b, biome, lat, lon),
            };
            var soil = Make(JobRecord.PadSoil, o.SoilT * n.SoilCpDayPerT);
            if (!ConstructionScenario.InsertJob(soil, null)) return new List<string> { Localizer.Format("#LOC_Homestead_Store_TabNotLoaded") };
            var pour = Make(JobRecord.PadPour, o.ConcreteT * n.ConcreteCpDayPerT);
            pour.SlabT = pour.StreamT = o.ConcreteT;
            pour.ForJob = soil.Id;
            if (!ConstructionScenario.InsertJob(pour, null))
            {
                ConstructionScenario.RemoveJob(soil);
                return new List<string> { Localizer.Format("#LOC_Homestead_Store_TabNotLoaded") };
            }
            Describe(soil);
            Describe(pour);
            Debug.Log($"[Homestead] pads: works {soil.Id} (soil {o.SoilT:0.###} t) and {pour.Id} (concrete {o.ConcreteT:0.###} t) queued at {soil.Node}: a pad at {lat:F6}, {lon:F6}, drop {spot.DropM:0.00} m, " +
                      $"top {soil.PadTop:0.000}, ramps to {soil.PadReach:0.0} m, cells {soil.PadCells.Count}");
            BasePlan.DropMarks(body, biome, soil.PadCells);
            var messages = new List<string> { Pd("Ordered", soil.Node, PadPlace(soil), Tonnes(o.SoilT), Tonnes(o.ConcreteT)) };
            if (o.TanksT > SlabRules.Eps) messages.Add(PourPad(pour.Id));
            if (Brigades.CpHere(body, biome) <= 0) messages.Add(Localizer.Format("#LOC_Homestead_Job_QueuedNoBrigade"));
            _next = 0;
            return messages;
        }

        // ------------------------------------------------------------------ once a second

        /// <summary>
        /// ПЛ12 а: a slab of a building lacks concrete — every pad counts what it gathered and gives its stream back, before the queue is looked over: the slab
        /// books it in the same second. True — the pads book nothing now.
        /// </summary>
        static bool SlabsFirst(List<JobRecord> queue, IDepot depot)
        {
            if (!queue.Any(j => j.IsSlab && !j.ConcreteIn)) return false;
            foreach (var j in queue.Where(j => j.IsPadPour && j.Flow > 0))
            {
                CountPad(j, depot);
                if (j.Flow > 0) ReleaseFlow(j, depot);
            }
            return true;
        }

        /// <summary>What the booked stream brought since it was looked at; all in — the booking goes back.</summary>
        static void CountPad(JobRecord j, IDepot depot)
        {
            if (j.Flow <= 0) return;
            double days = DaySeconds > 0 && j.FlowUT >= 0 ? (Now - j.FlowUT) / DaySeconds : 0;
            j.GotT = SlabRules.Gather(j.GotT, j.StreamT, j.Flow * BasePlan.StepT, days);
            j.FlowUT = Now;
            if (j.GotT < j.StreamT - SlabRules.Eps) return;
            j.GotT = j.StreamT;
            ReleaseFlow(j, depot);
            Messenger.DisplayMessage(Pd("Gathered", j.Node, Tonnes(j.SlabT)));
        }

        /// <summary>The pad's concrete by the node's stream: books all that is free, more of it when it grows (as a berm's water).</summary>
        static void GatherPad(JobRecord j, IDepot depot, bool slabsFirst)
        {
            CountPad(j, depot);
            if (j.ConcreteIn || j.StreamT <= SlabRules.Eps || slabsFirst)
            {
                if (j.Flow > 0) ReleaseFlow(j, depot);
                return;
            }
            BasePlan.StreamTPerDay(depot, out int free);
            if (free <= 0) return;
            if (depot.NegotiateConsumer(new Dictionary<string, int>(StringComparer.Ordinal) { [BasePlan.Concrete] = free }) is FailedNegotiationResult) return;
            j.Flow += free;
            j.FlowUT = Now;
            Debug.Log($"[Homestead] pads: work {j.Id} at {j.Node}: the pad books {free} steps a day of concrete to gather {j.StreamT - j.GotT:0.###} t");
        }

        /// <summary>A pad's work of the queue in its order (TickNode): the soil — a brigade and an empty square; the concrete — the soil done, all of it in, the
        /// same. Returns whether a work up to this one takes the CP.</summary>
        static bool LookAtPad(JobRecord j, IDepot depot, bool brigade, double cp, bool going, bool slabsFirst)
        {
            j.Blocker = null;
            if (j.IsPadPour)
            {
                GatherPad(j, depot, slabsFirst);
                string have = Tonnes(j.TankT + j.GotT), all = Tonnes(j.SlabT);
                double perDay = j.Flow * BasePlan.StepT;
                string gathers = j.ConcreteIn ? null
                    : slabsFirst ? Pd("StateYields", have, all)
                    : j.Flow > 0 ? Localizer.Format("#LOC_Homestead_Slab_StateGathering", have, all, Days(perDay > 0 ? (j.StreamT - j.GotT) / perDay : double.PositiveInfinity))
                    : Pd("StateNoConcrete", have, all);
                if (SoilOf(j) != null)
                {
                    j.State = gathers == null ? Pd("StateSoil") : Pd("StateSoil") + "; " + gathers;
                    return going;
                }
                if (gathers != null)
                {
                    j.State = gathers;
                    return going;
                }
            }
            var vessel = BasePlan.VesselIn(j.Body, j.Biome, j.PadCells);
            if (vessel != null)
            {
                j.State = Blocked(j, vessel);
                return going;
            }
            string loose = BasePlan.LooseOn(FlightGlobals.GetBodyByName(j.Body), j.PadLat, j.PadLon, j.PadReach);
            if (loose != null)
            {
                j.State = Pd("StateLoose", loose);
                return going;
            }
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
                Debug.Log($"[Homestead] pads: work {j.Id} at {j.Node} began: {j.Kind}");
                Messenger.DisplayMessage(Pd(j.IsPadSoil ? "SoilStarted" : "PourStarted", j.Node, Tonnes(j.IsPadSoil ? j.PadSoilT : j.SlabT)));
            }
            j.Goes = true;
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(JobRules.DaysLeft(j.Left, cp)))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        static void FinishPadSoil(JobRecord j)
        {
            j.Goes = false;
            ConstructionScenario.RemoveJob(j);
            foreach (var pour in ConstructionScenario.JobsOf(j.Body, j.Biome).Where(w => w.IsPadPour && w.ForJob == j.Id)) pour.ForJob = 0;
            Debug.Log($"[Homestead] pads: work {j.Id} at {j.Node} done: the soil of a pad, {j.PadSoilT:0.###} t");
            Messenger.DisplayMessage(Pd("SoilDone", j.Node, Tonnes(j.PadSoilT)));
        }

        /// <summary>The concrete is cast: the pad is there, hard at once, and sets (ПЛ13).</summary>
        static void FinishPad(JobRecord j, IDepot depot)
        {
            j.Goes = false;
            if (j.Flow > 0) ReleaseFlow(j, depot);
            var n = CampSites.Pads;
            double cure = n?.CureDays ?? 0;
            var pad = new Pad
            {
                Body = j.Body, Biome = j.Biome, Latitude = j.PadLat, Longitude = j.PadLon, DeployedUT = Now, Kind = PadKind.Concrete, Top = j.PadTop, Bottom = j.PadBottom,
                ReachM = j.PadReach, PqsMin = j.PqsMin, PqsMax = j.PqsMax, CuredUT = Now + cure * DaySeconds, Cells = j.PadCells,
            };
            if (!PassengersScenario.AddPad(pad))
            {
                j.State = Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
                return;
            }
            ConstructionScenario.RemoveJob(j);
            Debug.Log($"[Homestead] pads: work {j.Id} at {j.Node} done: pad {pad.Id} of concrete at {pad.Latitude:F6}, {pad.Longitude:F6}, top {pad.Top:0.000}, set at {pad.CuredUT:0}");
            Messenger.DisplayMessage(Pd("PourDone", j.Node, PassengersScenario.NameOf(pad), Days(cure)));
            SitePads.LookSoon();
        }

        // ------------------------------------------------------------------ the player's buttons

        /// <summary>«Взять бетон из баков» (ПЛ12 б): what the pad still lacks off the tanks of the loaded vessels at the node. The message.</summary>
        internal static string PourPad(int id)
        {
            var j = ConstructionScenario.Job(id);
            if (j == null || !j.IsPadPour) return Localizer.Format("#LOC_Homestead_Job_Gone");
            double lack = j.StreamT - j.GotT;
            if (lack <= SlabRules.Eps) return Pd("NoNeed");
            double took = BasePlan.TakeTanks(j.Body, j.Biome, lack);
            if (!(took > SlabRules.Eps)) return Pd("TanksEmpty");
            // the tanks give what the stream need not any more: the two make the whole always
            j.TankT = Math.Min(j.SlabT - j.GotT, j.TankT + took);
            j.StreamT = j.SlabT - j.TankT;
            Debug.Log($"[Homestead] pads: work {j.Id} at {j.Node}: {took:0.###} t of concrete off the tanks ({j.TankT + j.GotT:0.###} of {j.SlabT:0.###} t)");
            _next = 0;
            return Pd("Poured", Tonnes(took), Tonnes(j.TankT + j.GotT), Tonnes(j.SlabT));
        }

        /// <summary>A pad cancelled — either of its works takes the other along: the stream back, the concrete and the soil are gone. The message.</summary>
        static string CancelPad(JobRecord j)
        {
            var pour = j.IsPadPour ? j : ConstructionScenario.JobsOf(j.Body, j.Biome).FirstOrDefault(w => w.IsPadPour && w.ForJob == j.Id);
            var soil = j.IsPadSoil ? j : SoilOf(j);
            double lost = pour == null ? 0 : pour.TankT + pour.GotT;
            if (pour != null && pour.Flow > 0) ReleaseFlow(pour, Valve.DebtValve.DepotOf(pour.Body, pour.Biome));
            foreach (var w in new[] { soil, pour }.Where(w => w != null))
            {
                ConstructionScenario.RemoveJob(w);
                Debug.Log($"[Homestead] pads: work {w.Id} at {w.Node} cancelled after {w.Done:0.###} of {w.Work:0.###} CP·days: {w.Kind}, {lost:0.###} t of concrete gone");
            }
            _next = 0;
            return lost > SlabRules.Eps ? Pd("Cancelled", j.Node, Tonnes(lost)) : Pd("CancelledDry", j.Node);
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): the order of a pad of concrete at a place of body:biome — its lines or why not; <paramref name="queue"/> — ordered too.</summary>
        public static string McpPadOrder(string body, string biome, double lat, double lon, bool queue)
        {
            if (queue) return string.Join("\n", QueuePad(body, biome, lat, lon).ToArray());
            var finder = PadFinder.Of(body, biome);
            if (finder == null) return "no plan or no numbers";
            var o = CheckPad(body, biome, finder.Look(lat, lon, PadKind.Concrete, CampSites.Pads.ConcreteDropM, true, out string why, true), why);
            return $"refusal: {o.Refusal ?? "-"}\nwarning: {o.Warning ?? "-"}\n" + string.Join("\n", o.Lines.ToArray());
        }

        /// <summary>Test (MCP): «Взять бетон из баков».</summary>
        public static string McpPourPad(int id) => PourPad(id);
    }
}
