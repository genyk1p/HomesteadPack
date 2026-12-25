using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Roads.Core;
using Homestead.UI.Core;
using Homestead.Yard;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>
    /// A piece of way ordered, built, left half-way, finished later, taken off (ТС9–ТС14, ТС8, ТС43). The builder is a base of the network that touches the piece: its
    /// brigades, its free MaterialKits and Metals, a freight yard of the piece's kind anywhere in its network. The work itself is «road» of the base's queue
    /// (Construction/JobsRoad).
    /// </summary>
    internal static class RoadBuilds
    {
        internal static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Road_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        internal static string N(double v, int decimals = 0) => NumberFormat.Number(v, decimals, Ru) ?? "0";
        /// <summary>«8,2», «335».</summary>
        internal static string T(double t) => N(t, t < 100 ? 1 : 0);
        internal static string Base(string body, string biome) => PowerLines.TitleOf(body, biome);

        /// <summary>«Дорога между A и B, 208 км».</summary>
        internal static string Title(RoadPiece p) => p == null ? "?" : L("Title_" + RoadRules.IdOf(p.Kind), Base(p.Body, p.A), Base(p.Body, p.B), N(p.Km));

        internal static JobRecord WorkOf(int piece) => ConstructionScenario.AllJobs.FirstOrDefault(j => j.IsRoad && j.Way.PieceId == piece);

        /// <summary>A work of some queue builds the piece — one the save's queue could not read too.</summary>
        internal static bool HasWork(int piece) => WorkOf(piece) != null || BrokenWork(piece);

        static bool BrokenWork(int piece) => ConstructionScenario.HasBrokenJob(JobRecord.Road, "piece", piece.ToString(CultureInfo.InvariantCulture));

        /// <summary>What of the piece stands, 0–1: with what its work has done so far; of a ready piece with a work — of the lane it adds.</summary>
        internal static double ShareOf(RoadPiece p)
        {
            var j = WorkOf(p.Id);
            if (j == null || !(j.Work > 0)) return p.Done;
            double from = p.Ready ? p.LaneDone : p.Done;
            return from + (1 - from) * Math.Min(1, j.Done / j.Work);
        }

        // ------------------------------------------------------------------ the order

        /// <summary>An order as its placing would go: what the window shows before the press.</summary>
        internal sealed class Plan
        {
            public string Body, Builder, A, B;
            public WayKind Kind;
            /// <summary>The way found (null — a piece there is already: <see cref="Unfinished"/>).</summary>
            public RoadPath Path;
            public List<double[]> Via = new List<double[]>();
            /// <summary>A piece left half-way, to be finished, or a ready one — one lane more (ТС6, ДО-8).</summary>
            public RoadPiece Unfinished;
            public double Km;
            public RoadCost Cost;
            /// <summary>How long a brigade may work at the builder's base, days (RoadSites.ShiftDays; NaN — not known).</summary>
            public double ShiftDays;
            public RoadOrder Order;
            /// <summary>Steps a day each material would reserve; null — refused before the streams.</summary>
            public Dictionary<string, int> Reserve;
            /// <summary>What the player set for them (null — «Авто»): the order is checked again with it at the press.</summary>
            public IDictionary<string, int> Flows;
            /// <summary>The bases that will need a recharging post with this piece and have none yet.</summary>
            public List<string> Posts = new List<string>();
            public string Refusal;
        }

        static Plan Refused(Plan p, string why)
        {
            p.Refusal = why;
            return p;
        }

        /// <summary>Why no way of this kind may be ordered between the two bases by the builder, before a way is looked for; null — it may.</summary>
        internal static string Closed(string body, string builder, string a, string b, WayKind kind, bool unfinished)
        {
            var rules = RoadSites.Rules;
            var cb = FlightGlobals.GetBodyByName(body);
            if (rules == null || cb == null) return L("NoRules");
            if (!RoadsScenario.IsLoaded || !ConstructionScenario.IsLoaded || Routes.Fleets.Registry == null) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            if (!RoadSites.On) return L("Off");
            if (a == b) return L("SameBase");
            foreach (string end in new[] { a, b, builder })
                if (!PowerLines.Founded(body, end)) return L("NotFounded", Base(body, end));
            foreach (string end in new[] { a, b })
                if (!PowerLines.PointOf(body, end, out _, out _)) return L("NoPoint", Base(body, end));
            if (!rules.Allowed(kind, cb.GeeASL)) return L("TooLight", N(cb.GeeASL, 2), N(rules.GMin, 2));
            var net = RoadNets.Of(body);
            // ТС9: no yard — nothing to build with; first of all, for it is the first thing to do
            if (net.Have(kind, builder) <= 0) return L("NoYard_" + RoadRules.IdOf(kind));
            var near = net.Component(builder);
            if (!near.Contains(a) && !near.Contains(b)) return L("Apart", Base(body, builder));
            if (unfinished) return null;
            var old = RoadsScenario.Pieces.FirstOrDefault(p => p.Joins(body, a, b));
            if (old != null) return L(old.Ready ? "Joined" : "HalfBuilt", Title(old));
            return RoadsScenario.Broken(RoadPiece.NodeName).Any(n => n.GetValue("body") == body && (n.GetValue("a") == a && n.GetValue("b") == b || n.GetValue("a") == b && n.GetValue("b") == a))
                ? L("Unread") : null;
        }

        /// <summary>The refusal of a search that found no way.</summary>
        internal static string NoWay(string body, WayKind kind, RoadPath path)
        {
            var rules = RoadSites.Rules;
            switch (path.Verdict)
            {
                case PathVerdict.Ok: return null;
                case PathVerdict.Sea: return L("NoWaySea", N(rules.BridgeKm, 1));
                case PathVerdict.Unscanned: return L("NoWayUnscanned");
                case PathVerdict.TooLong: return L("NoWayLong", N(Math.Max(path.Km, path.StraightKm)), N(rules.PieceKm), N(path.Where[0], 1), N(path.Where[1], 1));
                case PathVerdict.Slopes: return L("NoWaySlopes_" + RoadRules.IdOf(kind));
                case PathVerdict.PointWater: return L("PointWater");
                case PathVerdict.PointUnscanned: return L("PointUnscanned");
                default: return L("Searching");
            }
        }

        /// <summary>The checks of an order in their order, nothing taken. <paramref name="path"/> — the way found, or null with <paramref name="unfinished"/>: the piece left
        /// half-way is finished, a ready one gets one lane more. <paramref name="flows"/> — steps a day by material; null — «Авто».</summary>
        internal static Plan Check(string body, string builder, string a, string b, WayKind kind, RoadPath path, IEnumerable<double[]> via, RoadPiece unfinished, IDictionary<string, int> flows)
        {
            var plan = new Plan { Body = body, Builder = builder, A = a, B = b, Kind = kind, Path = path, Unfinished = unfinished, Flows = flows };
            if (via != null) plan.Via.AddRange(via);
            string why = Closed(body, builder, a, b, kind, unfinished != null);
            if (why != null) return Refused(plan, why);
            var rules = RoadSites.Rules;
            if (unfinished != null)
            {
                if (HasWork(unfinished.Id)) return Refused(plan, L(WorkOf(unfinished.Id) != null ? "HasWork" : "BrokenWork", Title(unfinished)));
                plan.Km = unfinished.Km;
                plan.Cost = unfinished.Cost.Left(unfinished.Ready ? unfinished.LaneDone : unfinished.Done);
            }
            else
            {
                why = NoWay(body, kind, path);
                if (why != null) return Refused(plan, why);
                plan.Km = path.Km;
                plan.Cost = RoadCost.Of(rules, kind, FlightGlobals.GetBodyByName(body).GeeASL, path.Km, path.LevelKm, path.TunnelKm, path.BridgeKm);
            }
            plan.ShiftDays = RoadSites.ShiftDays(body, builder);
            bool lane = unfinished != null && unfinished.Ready;
            var o = plan.Order = new RoadOrder { Body = body, Biome = builder, Lanes = lane ? unfinished.Lanes + 1 : 1 };
            o.Need(RoadOrder.Kits, plan.Cost.KitsT);
            o.Need(RoadOrder.Metals, plan.Cost.MetalsT);
            // ТС43: the posts before the materials — a ready road never comes to a base with nothing to charge from; one lane more brings no way
            foreach (string end in lane ? new string[0] : new[] { a, b })
            {
                if (!RoadPosts.Missing(body, end, 1)) continue;
                plan.Posts.Add(end);
                if (RoadPosts.FreePower(Valve.DebtValve.DepotOf(body, end)) < rules.PostKW && plan.Refusal == null) plan.Refusal = L("NoPost", Base(body, end), N(rules.PostKW));
            }
            if (plan.Refusal != null) return plan;
            plan.Reserve = YardOrders.Reserve(o, Valve.DebtValve.DepotOf(body, builder), flows, plan.Cost.Work, out why);
            return plan.Reserve == null ? Refused(plan, why) : plan;
        }

        /// <summary>The player's «строить»: the plan the window showed is checked again (it may be a moment old, or pressed twice), then the posts of both ends, the piece, the work at the
        /// end of the builder's queue — all or nothing. The message.</summary>
        internal static string Queue(Plan shown, out JobRecord job)
        {
            job = null;
            if (shown.Unfinished != null && !RoadsScenario.Pieces.Contains(shown.Unfinished)) return L("Gone");
            var plan = Check(shown.Body, shown.Builder, shown.A, shown.B, shown.Kind, shown.Path, shown.Via, shown.Unfinished, shown.Flows);
            if (plan.Refusal != null) return plan.Refusal;
            var depot = Valve.DebtValve.DepotOf(plan.Body, plan.Builder);
            var posts = new List<RoadPost>();
            var reserve = plan.Reserve;
            bool reserved = false, added = false;
            RoadPiece piece = plan.Unfinished;
            try
            {
                foreach (string end in plan.Posts)
                {
                    if (!RoadPosts.Take(Valve.DebtValve.DepotOf(plan.Body, end))) return Undo(L("NoPost", Base(plan.Body, end), N(RoadSites.Rules.PostKW)));
                    posts.Add(RoadPosts.Of(plan.Body, end));
                }
                if (reserve.Count > 0 && depot.NegotiateConsumer(new Dictionary<string, int>(reserve, StringComparer.Ordinal)) is FailedNegotiationResult)
                    return Undo(Localizer.Format("#LOC_Homestead_Yard_ReserveFailed"));
                reserved = true;
                if (piece == null)
                {
                    piece = new RoadPiece
                    {
                        Body = plan.Body, A = plan.A, B = plan.B, Kind = plan.Kind, Km = plan.Km, Work = plan.Cost.Work, KitsT = plan.Cost.KitsT, MetalsT = plan.Cost.MetalsT,
                        TunnelKm = plan.Path.TunnelKm, BridgeKm = plan.Path.BridgeKm, Path = plan.Path.Track.ToList(), Via = plan.Via, Digs = plan.Path.Digs.ToList(),
                    };
                    added = RoadsScenario.Add(piece);
                    if (!added) return Undo(Localizer.Format("#LOC_Homestead_Store_TabNotLoaded"));
                }
                double now = Planetarium.GetUniversalTime();
                foreach (var kv in reserve)
                {
                    plan.Order.Stocks[kv.Key].Flow = kv.Value;
                    plan.Order.Stocks[kv.Key].FlowUT = now;
                }
                plan.Order.PieceId = piece.Id;
                // begun at once, as a module's build: it holds nothing of the depot but its reserves
                var j = new JobRecord { Kind = JobRecord.Road, Body = plan.Body, Biome = plan.Builder, Work = plan.Cost.Work, Started = true, QueuedUT = now, StartedUT = now, Way = plan.Order };
                if (!ConstructionScenario.AddJob(j)) return Undo(Localizer.Format("#LOC_Homestead_Store_TabNotLoaded"));
                plan.Order.JobId = j.Id;
                job = j;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] roads: {plan.Body}: {plan.A} – {plan.B} not ordered: {e}");
                return Undo(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            Debug.Log($"[Homestead] roads: work {job.Id} at {job.Node}: piece {piece.Id} {RoadRules.IdOf(piece.Kind)} {piece.A} – {piece.B}, {piece.Km:0.###} km{(piece.Ready ? ", one lane more" : "")}, from {(piece.Ready ? piece.LaneDone : piece.Done):P0}: " +
                      $"{job.Work:0.###} CP·days, MaterialKits {plan.Cost.KitsT:0.###} t, Metals {plan.Cost.MetalsT:0.###} t; reserves [{Brigades.BookedText(reserve)}]; posts [{string.Join(", ", plan.Posts.ToArray())}]");
            Jobs.Poke();
            double cp = Brigades.CpHere(job.Body, job.Biome);
            return L("Queued", job.Way.Title, Base(job.Body, job.Biome)) + " " +
                   (cp > 0 ? Localizer.Format("#LOC_Homestead_Job_QueuedDays", N(cp), Jobs.Days(JobRules.DaysLeft(job.Work, cp))) : Localizer.Format("#LOC_Homestead_Job_QueuedNoBrigade"));

            string Undo(string why)
            {
                try
                {
                    if (added) RoadsScenario.Remove(piece);
                    if (reserved && reserve.Count > 0) Brigades.Release(reserve, plan.Body + ":" + plan.Builder, "a road not ordered", depot);
                    foreach (var p in posts)
                        if (p != null) RoadPosts.Give(p, Valve.DebtValve.DepotOf(p.Body, p.Biome), "the road is not ordered");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] roads: {plan.Body}: {plan.A} – {plan.B}: what the order took is not all given back: {e}");
                }
                return why;
            }
        }

        // ------------------------------------------------------------------ the end, a cancel, a piece taken off

        /// <summary>The work is done with all its materials in: the piece carries.</summary>
        internal static void Built(JobRecord j)
        {
            var p = RoadsScenario.Piece(j.Way.PieceId);
            ConstructionScenario.RemoveJob(j);
            YardOrders.EndReserves(j.Way);
            if (p == null)
            {
                Debug.LogError($"[Homestead] roads: work {j.Id} at {j.Node} is done, but its piece {j.Way.PieceId} is not there any more");
                return;
            }
            bool lane = p.Ready;
            p.Done = 1;
            p.LaneDone = 0;
            p.Lanes = Math.Max(p.Lanes, j.Way.Lanes);
            RoadsScenario.Poke();   // the parcels waiting for room
            Debug.Log($"[Homestead] roads: piece {p.Id} {p.Body}: {p.A} – {p.B} is ready after {j.Work:0.###} CP·days (work {j.Id})");
            string said = lane ? L("ReadyLane", Title(p), p.Lanes, T(CapOf(p))) : L("Ready_" + RoadRules.IdOf(p.Kind), Base(p.Body, p.A), Base(p.Body, p.B), N(p.Km));
            if (RoadHauls.Better(p.Body, out int count, out double saves)) said += "\n" + L("BetterWays", count, N(Math.Floor(saves)));
            Messenger.DisplayMessage(said);
        }

        /// <summary>ТС12: the work is taken off its queue — its reserves back, what is gathered gone, the km built stay as a piece left half-way.</summary>
        internal static string Cancel(JobRecord j)
        {
            var p = RoadsScenario.Piece(j.Way.PieceId);
            double share = p == null ? 0 : ShareOf(p);
            ConstructionScenario.RemoveJob(j);
            YardOrders.EndReserves(j.Way);
            Debug.Log($"[Homestead] roads: work {j.Id} at {j.Node} cancelled after {j.Done:0.###} of {j.Work:0.###} CP·days: piece {j.Way.PieceId} built to {share:P1}");
            if (p == null) return L("CancelledLost");
            if (p.Ready)
            {
                if (share >= 1)
                {
                    // done, only not looked at by the queue yet
                    p.LaneDone = 0;
                    p.Lanes = Math.Max(p.Lanes, j.Way.Lanes);
                    RoadsScenario.Poke();
                    return L("ReadyLane", Title(p), p.Lanes, T(CapOf(p)));
                }
                p.LaneDone = share >= 0.001 ? share : 0;
                return p.LaneDone > 0 ? L("LaneCancelled", Title(p), N(Math.Floor(share * 100))) : L("CancelledNone", j.Way.Title);
            }
            p.Done = share;
            string title = Title(p);
            // below a thousandth nothing stands on the ground
            if (share >= 0.001) return L("Cancelled", title, N(Math.Floor(share * 100)));
            RoadsScenario.Remove(p);
            return L("CancelledNone", title);
        }

        /// <summary>The question before the cancel of a work.</summary>
        internal static string CancelText(JobRecord j)
        {
            var p = RoadsScenario.Piece(j.Way.PieceId);
            return L("CancelText", j.Way.Title, Base(j.Body, j.Biome), N(Math.Floor((p == null ? 0 : ShareOf(p)) * 100)));
        }

        /// <summary>ТС13: why the piece may not be taken off now; null — it may.</summary>
        internal static string DropRefusal(RoadPiece p)
        {
            if (!RoadSites.On) return L("Off");
            // without the queues (the editor) it is not known whether a brigade builds it
            if (!ConstructionScenario.IsLoaded) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            if (HasWork(p.Id)) return L(WorkOf(p.Id) != null ? "DropWork" : "BrokenWork", Title(p));
            if (!p.Ready) return null;
            var net = RoadNets.Of(p.Body);
            if (net == null) return L("NoRules");
            if (RoadNets.Hidden(p.Body)) return L("BrokenHaul");
            var no = net.CanDropPiece(p.Id);
            return no == null ? null : no.GoesKg > 0 ? L("DropGoes", T(no.GoesKg / 1000)) : L("DropLacks", N(no.Lacks), L("Haul_" + RoadRules.IdOf(no.Kind)));
        }

        /// <summary>The player's «снять»: the message.</summary>
        internal static string Drop(int id)
        {
            var p = RoadsScenario.Piece(id);
            if (p == null) return L("Gone");
            string why = DropRefusal(p);
            if (why != null) return why;
            RoadsScenario.Remove(p);
            Debug.Log($"[Homestead] roads: piece {p.Id} {p.Body}: {p.A} – {p.B} ({p.Km:0.###} km, built {p.Done:P0}) taken off");
            Jobs.Poke();
            return L("Dropped", Title(p));
        }

        /// <summary>T a day each way with its lanes.</summary>
        internal static double CapOf(RoadPiece p) => RoadSites.Rules?.CapOf(p.Kind, p.Km, p.Lanes) ?? 0;

        /// <summary>ТС13: why a lane of the piece may not be taken off now; null — it may.</summary>
        internal static string DropLaneRefusal(RoadPiece p)
        {
            if (!RoadSites.On) return L("Off");
            if (!ConstructionScenario.IsLoaded) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            if (!p.Ready || p.Lanes < 2) return L("Gone");
            if (HasWork(p.Id)) return L(WorkOf(p.Id) != null ? "DropWork" : "BrokenWork", Title(p));
            var net = RoadNets.Of(p.Body);
            if (net == null) return L("NoRules");
            if (RoadNets.Hidden(p.Body)) return L("BrokenHaul");
            var no = net.CanDropLane(p.Id);
            return no == null ? null : L("LaneOver", T(no.OverKg / 1000));
        }

        /// <summary>The player's «снять полосу»: the message.</summary>
        internal static string DropLane(int id)
        {
            var p = RoadsScenario.Piece(id);
            if (p == null) return L("Gone");
            string why = DropLaneRefusal(p);
            if (why != null) return why;
            p.Lanes--;
            Debug.Log($"[Homestead] roads: piece {p.Id} {p.Body}: {p.A} – {p.B}: a lane taken off, {p.Lanes} left");
            Jobs.Poke();
            return L("LaneDropped", Title(p), p.Lanes, T(CapOf(p)));
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>MCP: the roads of a body — the bases with their yards and posts, the pieces, the works, the t·km taken and given.</summary>
        public static string McpState(string body)
        {
            if (!RoadsScenario.IsLoaded) return "no roads scenario in this scene";
            var net = RoadNets.Of(body);
            var cb = FlightGlobals.GetBodyByName(body);
            if (net == null) return "no numbers or no body";
            var sb = new StringBuilder();
            sb.Append($"{body}: {cb.GeeASL:0.####} g, factor {RoadSites.Rules.Factor(cb.GeeASL):0.###}, road allowed {RoadSites.Rules.Allowed(WayKind.Road, cb.GeeASL)}");
            foreach (var d in Routes.Fleets.Registry.GetDepots().Where(d => d.Body == body))
                sb.Append($"\nbase {d.Biome}: yards {RoadNets.Given(d, WayKind.Road)} / {RoadNets.Given(d, WayKind.Line)}, network [{string.Join(", ", net.Component(d.Biome).ToArray())}], taken " +
                          $"{net.Used(WayKind.Road, d.Biome)} of {net.Have(WayKind.Road, d.Biome)} road, {net.Used(WayKind.Line, d.Biome)} of {net.Have(WayKind.Line, d.Biome)} line; ways {RoadPosts.WaysAt(body, d.Biome)}, " +
                          $"post {RoadPosts.HeldAt(body, d.Biome)} kW needed {RoadPosts.Needed(body, d.Biome)} short {RoadPosts.IsShort(body, d.Biome)}; Power free {RoadPosts.FreePower(d)}");
            foreach (var p in RoadsScenario.Pieces.Where(p => p.Body == body))
            {
                var n = net.Piece(p.Id);
                sb.Append($"\npiece {p.Id} {RoadRules.IdOf(p.Kind)} {p.A} – {p.B}: {p.Km:0.###} km, lanes {p.Lanes} (one more {p.LaneDone:0.######}), done {p.Done:0.######} (share {ShareOf(p):0.######}), work {p.Work:0.###}, " +
                          $"MaterialKits {p.KitsT:0.###} t, Metals {p.MetalsT:0.###} t, points {p.Path.Count}, via {p.Via.Count}, digs {p.Digs.Count}; goes {net.SideKg(n, true):0.###} / {net.SideKg(n, false):0.###} kg a day; " +
                          $"take off: {DropRefusal(p) ?? "may"}");
            }
            foreach (var j in ConstructionScenario.AllJobs.Where(j => j.IsRoad && j.Body == body))
                sb.Append($"\nwork {j.Id} at {j.Biome}: piece {j.Way.PieceId}, raised {j.Way.Raised}, done {j.Done:0.######}/{j.Work:0.###} cap {j.YardCap:0.######} goes {j.Goes} «{j.State}»; stocks " +
                          string.Join(", ", j.Way.Stocks.Values.Select(s => $"{s.Name} {s.Got:0.######}/{s.Need:0.######} flow {s.Flow}@{s.FlowUT:0}").ToArray()));
            return sb.ToString();
        }

        static Dictionary<string, int> Flows(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string item in text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var bits = item.Split('=');
                d[bits[0].Trim()] = int.Parse(bits[1].Trim(), CultureInfo.InvariantCulture);
            }
            return d;
        }

        /// <summary>MCP (god mode, mcp_* saves): orders a way from a to b by the builder; the way is searched at once. <paramref name="flows"/> — «MaterialKits=500,Metals=20» steps a day,
        /// "" — «Авто»; a piece left half-way between them is finished.</summary>
        public static string McpQueue(string body, string builder, string a, string b, string kind, string flows)
        {
            if (!RoadRules.TryKind(kind, out var way)) return "no kind " + kind;
            var old = RoadsScenario.Pieces.FirstOrDefault(p => p.Joins(body, a, b) && !p.Ready);
            RoadPath path = null;
            string closed = Closed(body, builder, a, b, way, old != null);
            if (closed != null) return "refused: " + closed;
            if (old == null)
            {
                PowerLines.PointOf(body, a, out double lat1, out double lon1);
                PowerLines.PointOf(body, b, out double lat2, out double lon2);
                path = new RoadPath(RoadSites.Rules, way, RoadSites.Ground(FlightGlobals.GetBodyByName(body)), new[] { new[] { lat1, lon1 }, new[] { lat2, lon2 } });
                while (!path.Step(1000)) { }
            }
            var plan = Check(body, builder, a, b, old?.Kind ?? way, path, null, old, Flows(flows));
            if (plan.Refusal != null) return "refused: " + plan.Refusal;
            return Queue(plan, out _) + $"\n{plan.Cost.Work:0.###} CP·days, {plan.Cost.Days(RoadSites.Rules, 1):0.#} days, shift {plan.ShiftDays:0.#} -> {plan.Cost.Shifts(RoadSites.Rules, plan.ShiftDays)}\n" + McpState(body);
        }

        /// <summary>MCP (god mode, mcp_* saves): one lane more of a ready piece, by the builder; flows — as in <see cref="McpQueue"/>.</summary>
        public static string McpLane(int piece, string builder, string flows)
        {
            var p = RoadsScenario.Piece(piece);
            if (p == null || !p.Ready) return "no ready piece " + piece;
            var plan = Check(p.Body, builder, p.A, p.B, p.Kind, null, null, p, Flows(flows));
            return plan.Refusal != null ? "refused: " + plan.Refusal : Queue(plan, out _) + "\n" + McpState(p.Body);
        }

        public static string McpDropLane(int piece) => DropLane(piece) + "\n" + McpState(RoadsScenario.Piece(piece)?.Body ?? "");

        /// <summary>MCP: the work's share done (0–1): its CP·days and as much of its materials; 1 — finished as the queue finishes it.</summary>
        public static string McpFinish(int job, double share)
        {
            var j = ConstructionScenario.Job(job);
            if (j == null || !j.IsRoad) return $"no road work {job}";
            foreach (var s in j.Way.Stocks.Values) s.Got = Math.Max(s.Got, s.Need * share);
            j.Done = Math.Max(j.Done, j.Work * share);
            Jobs.McpTickNow();
            return McpState(j.Body);
        }

        /// <summary>MCP (god mode, mcp_* saves): a tunnel or a bridge put into a road, km along it — for its look only, neither its price nor its length change; to an end of
        /// 0 — all of them taken out.</summary>
        public static string McpDig(int piece, bool tunnel, double fromKm, double toKm)
        {
            var p = RoadsScenario.Piece(piece);
            var cb = p == null ? null : FlightGlobals.GetBodyByName(p.Body);
            if (cb == null) return "no piece " + piece;
            var line = new WayLine(p.Path, cb.Radius, 0);
            if (toKm <= 0) p.Digs.Clear();
            else
            {
                var (lat1, lon1) = line.At(fromKm * 1000);
                var (lat2, lon2) = line.At(toKm * 1000);
                p.Digs.Add(new Dig { Tunnel = tunnel, Lat1 = lat1, Lon1 = lon1, Lat2 = lat2, Lon2 = lon2 });
            }
            // another list: its look is made anew
            p.Path = p.Path.ToList();
            return $"digs {p.Digs.Count}";
        }

        public static string McpDrop(int piece)
        {
            string body = RoadsScenario.Piece(piece)?.Body;
            return Drop(piece) + (body == null ? "" : "\n" + McpState(body));
        }
    }
}
