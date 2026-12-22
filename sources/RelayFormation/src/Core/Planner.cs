using System;
using System.Collections.Generic;
using System.Linq;

namespace RelayFormation.Core
{
    /// <summary>
    /// The formation of relays around one body (the author's spec todo/relay-formation-tz.md, stage 1): one circular orbit — one
    /// radius (one period), one plane — and equal phase gaps, 360° / N. For every relay that can move: a turn into the plane
    /// at the node with it, two burns to the radius (the second one also starts the phase shift), the phase shift by a
    /// phasing orbit of k revolutions and the burn out of it. A relay that cannot move — no engine, no fuel, no power, or not
    /// enough Δv for its plan — is an anchor: it stays, the plane, the radius and the phases are taken from it, the others
    /// stand around it. Counted again on the orbits as they are, a relay in its place gets nothing to do.
    /// Stage 2 (several planes, Settings.Planes): the same orbit in planes whose nodes are a spacing apart; each relay goes to the
    /// nearest plane (or the player's), every plane has its own ring of places, the ring of a plane is a phase shift ahead of the
    /// previous one's. One plane is the formation of stage 1 exactly.
    /// </summary>
    public static class Planner
    {
        /// <summary>A plane closer than this is left as it is, degrees.</summary>
        public const double PlaneTolDeg = 0.5;
        /// <summary>A phase closer than this to its place is left as it is, degrees.</summary>
        public const double PhaseTolDeg = 0.5;
        /// <summary>A relay that burns anyway (plane, radius, period) is put on its place to this, degrees.</summary>
        public const double FinePhaseDeg = 0.01;
        /// <summary>A burn smaller than this is left out of the plan, m/s.</summary>
        public const double EmptyBurn = 0.001;
        /// <summary>Tie-break of the places: Δv a degree of shift is worth, m/s (a ring in its places stays centred on them).</summary>
        const double ShiftWeight = 0.001;
        /// <summary>Apsides within this share of the radius count as circular (the phase then wobbles by ±2e: ±0.6°).</summary>
        public const double EccTol = 0.005;
        /// <summary>The first burn starts not sooner than this after the count, s: an hour to look at the plan and get to the
        /// relay (player's word 2026-12-05).</summary>
        public const double LeadSeconds = 3600;
        /// <summary>Burns of two relays: from the end of one to the start of the other at least this, s — time to switch the
        /// vessel (player's word 2026-12-05: «не накладываются… интервал минут 10-20 хотя бы»).</summary>
        public const double SwitchGapSeconds = 1200;
        /// <summary>Two burns of one relay not closer than this, s.</summary>
        public const double BurnGapSeconds = 1800;
        /// <summary>How many later passes of a point of the orbit (or extra revolutions of a phasing) are tried for a free time.</summary>
        const int MaxTries = 200;
        /// <summary>Of two ways about equal in Δv (this share), the sooner one.</summary>
        const double Similar = 0.02;
        const double G0 = 9.80665;
        const int MaxPermute = 7;
        /// <summary>An anchor of another plane than the first anchor's stands on its ring if it is this close to a place of it, degrees.</summary>
        public const double AnchorPhaseTolDeg = 1;

        sealed class Member
        {
            public RelayResult Row;
            public RelayInput In;
            public bool Anchor, HardAnchor;
            public readonly List<Burn> ShapeBurns = new List<Burn>();
            public double ShapeCost;
            /// <summary>The state where the phasing (or the last burn to the formation's orbit) starts, before that burn.</summary>
            public State Entry;
            public Elements EntryOrbit;
            /// <summary>The first time the entry can be, s, and the step to the next one (the period of the transfer orbit:
            /// its apsis at the formation's radius comes once a revolution); 0 — any time (no transfer).</summary>
            public double EntryEarliest, EntryStep;
            /// <summary>Mass after the burns before the entry, kg (burn times).</summary>
            public double Mass;
            public bool Shaped;
            /// <summary>Burns in any case (plane, radius or period): its phase is set exactly, not left within the tolerance.</summary>
            public bool Touched;
            /// <summary>Burns at the entry in any case (to the radius, or a period trim): it ends at the entry's true phase.</summary>
            public bool BurnsAtEntry;
            /// <summary>Phase at the time of the count it would have on the formation's orbit: by the position at the entry
            /// (true) and by the mean anomaly (mean; anchors and relays left as they are).</summary>
            public double PhaseTrue, PhaseMean;
            public double SlotPhase;
            /// <summary>Its plane: the index and the plane's frame (one formation of one plane — the whole formation's).</summary>
            public int Plane;
            public Ctx C;
            public string Name => In.Name;
        }

        /// <summary>The formation: its orbit and — for a plane — the frame of that plane (<see cref="Planes"/>; X to the plane's
        /// node). Radius, period and inclination are the same in every plane.</summary>
        sealed class Ctx
        {
            public BodyInput Body;
            public Settings S;
            public double Mu => Body.Mu;
            public double A, Inc, Lan, T, N;
            public Vec3 X, Y, Z;
            /// <summary>Planes: their number, the angle between neighbouring nodes and the phase shift between neighbouring rings, radians.</summary>
            public int P = 1;
            public double Spacing, PhaseStep;
            public Ctx[] Planes = new Ctx[0];
            /// <summary>Nodes of the planes, radians (set before their frames: the anchors' check, the nearest plane).</summary>
            public double[] PlaneLans = new double[0];
            public int Index;

            /// <summary>The same formation in a plane with node <paramref name="lan"/>.</summary>
            public Ctx Plane(int index, double lan)
            {
                var c = (Ctx)MemberwiseClone();
                c.Index = index;
                c.Lan = Kepler.Wrap(lan);
                Frame(c.Inc, c.Lan, out c.X, out c.Y, out c.Z);
                return c;
            }
        }

        public static FormationResult Plan(BodyInput body, IList<RelayInput> relays, Settings s)
        {
            var res = new FormationResult { Now = s.Now };
            var members = new List<Member>();
            double limit = Math.Max(Math.Abs(s.Inclination) * s.InclinationTolerancePct / 100, 1.0);
            foreach (var r in relays)
            {
                var row = new RelayResult { Input = r };
                res.Rows.Add(row);
                if (!r.Included)
                {
                    row.Status = RowStatus.Excluded;
                    continue;
                }
                if (!r.Orbiting || r.Orbit.E >= 1 || r.Orbit.A <= 0)
                {
                    row.Status = RowStatus.NotOrbiting;
                    continue;
                }
                if (r.Mobility == Mobility.Unknown)
                {
                    row.Status = RowStatus.Unreadable;
                    continue;
                }
                double off = Math.Abs(Kepler.Deg(r.Orbit.Inc) - s.Inclination);
                if (off > limit)
                {
                    row.Status = RowStatus.OffPlane;
                    row.InclinationOffDeg = off;
                    continue;
                }
                var m = new Member { Row = row, In = r };
                if (r.Mobility != Mobility.Free || r.DvHave <= 0)
                {
                    m.Anchor = m.HardAnchor = true;
                    row.AnchorReason = r.Mobility == Mobility.Free ? Mobility.NoFuel : r.Mobility;
                }
                members.Add(m);
            }

            var c = new Ctx { Body = body, S = s, P = Math.Max(1, s.Planes) };
            // Each pass either ends the count, takes a relay far from its plane out (several planes) or makes one more relay an
            // anchor: at most two passes a relay.
            for (int pass = 0; pass <= 2 * relays.Count + 1; pass++)
            {
                foreach (var m in members) Reset(m);
                if (members.Count < 2)
                {
                    res.Verdict = Verdict.TooFew;
                    break;
                }
                if (!Target(c, members, res)) break;
                if (c.P > 1 && DropFar(c, members, limit)) continue;
                var movable = members.Where(x => !x.Anchor).ToList();
                // The places are chosen on the plans as they would be alone (only the hour after the count kept).
                foreach (var m in movable) Shape(m.C, m, new Busy(s.Now));
                foreach (var m in members.Where(x => x.Anchor)) AnchorPhase(m.C, m);
                if (!Assign(c, members, res)) break;
                // Then the times, relay by relay from the one that would burn first: a burn of one relay is not put within
                // the switch gap of a burn of another — it waits for the next pass of its point of the orbit. Its place stays,
                // its phase shift is counted for the time it gets.
                var busy = new Busy(s.Now);
                foreach (var m in movable.OrderBy(FirstTime).ToList())
                {
                    Shape(m.C, m, busy);
                    Phase(m.C, m, busy);
                    busy.Add(m.Row.Burns);
                }

                // Not enough Δv: the one short of it the most stands still, the rest are counted again around it.
                Member worst = null;
                double worstRatio = 1;
                foreach (var m in members.Where(x => !x.Anchor))
                {
                    double ratio = m.Row.DvNeed / Math.Max(m.In.DvHave, 1e-9);
                    if (ratio > worstRatio)
                    {
                        worstRatio = ratio;
                        worst = m;
                    }
                }
                if (worst == null) break;
                worst.Anchor = true;
                worst.Row.AnchorReason = Mobility.Free;
                worst.Row.DvLacking = worst.Row.DvNeed;
            }
            res.Members = members.Count;
            Finish(c, members, res);
            return res;
        }

        /// <summary>Several planes: the relay farthest from its plane, if farther than the limit (degrees), is left out (OffPlane, like
        /// the inclination of one plane); true — it was, the formation is counted again without it. One at a time: the grid is a
        /// compromise of all relays, without the worst one it may fit the rest (review 2026-12-17: two groups 90° apart and three
        /// polar planes 60° apart lost all six at once).</summary>
        static bool DropFar(Ctx c, List<Member> members, double limit)
        {
            Member far = null;
            double worst = limit;
            foreach (var m in members.Where(x => !x.Anchor))
            {
                double off = Kepler.Deg(Vec3.Angle(m.In.Orbit.Normal, m.C.Z));
                if (off > worst)
                {
                    worst = off;
                    far = m;
                }
            }
            if (far == null) return false;
            far.Row.Status = RowStatus.OffPlane;
            far.Row.Plane = far.Plane;
            far.Row.InclinationOffDeg = worst;
            members.Remove(far);
            return true;
        }

        static void Reset(Member m)
        {
            m.ShapeBurns.Clear();
            m.ShapeCost = 0;
            m.Shaped = false;
            m.Row.Burns.Clear();
            m.Row.DvNeed = 0;
            m.Row.Slot = -1;
            m.Row.Plane = -1;
            m.Row.PhaseShiftDeg = 0;
            m.Row.PhasingRevolutions = 0;
        }

        // ------------------------------------------------------------------ the target orbit

        static bool Target(Ctx c, List<Member> members, FormationResult res)
        {
            var s = c.S;
            var anchors = members.Where(m => m.Anchor).OrderBy(m => m.HardAnchor ? 0 : 1).ToList();
            res.AnchorName = null;
            res.FromFixed = false;
            res.Planes.Clear();
            c.Spacing = Kepler.Rad(SpacingDeg(s, c.P));
            int full = (members.Count + c.P - 1) / c.P;
            c.PhaseStep = Kepler.Rad(s.PlanePhaseDeg ?? 180.0 / Math.Max(1, full));
            if (anchors.Count > 0)
            {
                // the planes go through the first anchor's plane; the other anchors must stand in them
                var a0 = anchors[0];
                c.A = a0.In.Orbit.A;
                c.Inc = a0.In.Orbit.Inc;
                c.Lan = a0.In.Orbit.Lan;
                if (c.P > 1)
                {
                    // The anchor stands in the plane it has in the formation counted without anchors: the planes keep their
                    // numbers (the player's choices stay right), and a polar grid of 180° / P does not end with a plane before the
                    // anchor's turned by 180° — the same plane flown the other way, far from every relay meant for it (review
                    // 2026-12-17). The player's choice for an anchor itself does not count: it does not move.
                    c.Lan = BestLan(c, members);
                    SetLans(c, null);
                    Nearest(c, a0.In.Orbit.Normal, out int k);
                    c.Lan = Kepler.Wrap(a0.In.Orbit.Lan - k * c.Spacing);
                }
                SetLans(c, null);
                double t0 = a0.In.Orbit.Period(c.Mu);
                foreach (var b in anchors.Skip(1))
                {
                    double drift = Drift(c, b.In.Orbit.Period(c.Mu), t0);
                    if (drift > s.DriftPerYear)
                    {
                        res.Verdict = Verdict.AnchorsPeriod;
                        res.A = a0.Name;
                        res.B = b.Name;
                        res.Value = drift;
                        return false;
                    }
                    double plane = c.P == 1 ? Kepler.Deg(Vec3.Angle(a0.In.Orbit.Normal, b.In.Orbit.Normal)) : Kepler.Deg(Nearest(c, b.In.Orbit.Normal, out _));
                    if (plane > 2 * PlaneTolDeg)
                    {
                        res.Verdict = Verdict.AnchorsPlane;
                        res.A = a0.Name;
                        res.B = b.Name;
                        res.Value = plane;
                        return false;
                    }
                }
                res.AnchorName = a0.Name;
            }
            else if (FixedFits(c, s.Fixed, members))
            {
                c.A = s.Fixed.A;
                c.Inc = s.Fixed.Inc;
                c.Lan = s.Fixed.Lan;
                SetLans(c, s.Fixed.Lans.Count > 1 ? s.Fixed.Lans : null);
                res.FromFixed = true;
            }
            else
            {
                c.A = s.Altitude.HasValue ? c.Body.Radius + s.Altitude.Value : members.Average(m => m.In.Orbit.A);
                c.Inc = Kepler.Rad(s.Inclination);
                c.Lan = BestLan(c, members);
                SetLans(c, null);
            }
            res.PlaneSpacingDeg = Kepler.Deg(c.Spacing);
            res.PlanePhaseDeg = Kepler.Deg(c.PhaseStep);
            res.TargetA = c.A;
            res.TargetInc = c.Inc;
            res.TargetLan = c.Lan;
            if (anchors.Count == 0 && c.A < c.Body.SafeRadius)
            {
                res.Verdict = Verdict.AltitudeLow;
                res.Value = c.A;
                return false;
            }
            if (anchors.Count == 0 && c.A > c.Body.MaxRadius)
            {
                res.Verdict = Verdict.AltitudeHigh;
                res.Value = c.A;
                return false;
            }
            c.N = Math.Sqrt(c.Mu / (c.A * c.A * c.A));
            c.T = Kepler.TwoPi / c.N;
            res.TargetPeriod = c.T;
            Frame(c.Inc, c.Lan, out c.X, out c.Y, out c.Z);
            // the frames of the planes after the radius and the period: a plane is a copy of the formation
            c.Planes = c.P == 1 ? new[] { c } : c.PlaneLans.Select((lan, i) => c.Plane(i, lan)).ToArray();
            PutInPlanes(c, members, res.FromFixed ? s.Fixed : null);
            res.Verdict = Verdict.Ok;
            return true;
        }

        /// <summary>The written formation is kept when it has a place for every relay of the formation now and for no other, as
        /// many planes as now, and each relay the player put into a plane is in that plane there.</summary>
        static bool FixedFits(Ctx c, FixedFormation f, List<Member> members) =>
            f != null && f.A > 0 && f.Slots.Count == members.Count && members.All(m => m.In.Id != null && f.Slots.ContainsKey(m.In.Id))
            && f.PlaneCount == c.P
            && (c.P == 1 || members.All(m => f.PlaneOf.TryGetValue(m.In.Id, out int fp) && fp >= 0 && fp < c.P && (!Wanted(c, m, out int w) || fp == w)));

        /// <summary>Angle between the nodes of neighbouring planes, degrees: the field, or 180 / P for a polar formation (its
        /// inclination within the tolerance of 90°: polar planes 180° apart are one plane) and 360 / P for others.</summary>
        public static double SpacingDeg(Settings s, int planes)
        {
            if (s.PlaneSpacingDeg.HasValue) return s.PlaneSpacingDeg.Value;
            double limit = Math.Max(Math.Abs(s.Inclination) * s.InclinationTolerancePct / 100, 1.0);
            return (Math.Abs(s.Inclination - 90) <= limit ? 180.0 : 360.0) / Math.Max(1, planes);
        }

        /// <summary>The nodes of the planes: the written ones, or the first plane's node and the spacing.</summary>
        static void SetLans(Ctx c, IList<double> lans)
        {
            c.PlaneLans = new double[c.P];
            for (int p = 0; p < c.P; p++)
                c.PlaneLans[p] = lans != null && lans.Count == c.P ? lans[p] : c.Lan + p * c.Spacing;
        }

        /// <summary>The plane nearest to an orbit with this normal: the angle to it, radians, and its index.</summary>
        static double Nearest(Ctx c, Vec3 normal, out int index)
        {
            index = 0;
            double best = double.MaxValue;
            for (int p = 0; p < c.P; p++)
            {
                double a = Vec3.Angle(normal, NormalOf(c.Inc, c.PlaneLans[p]));
                if (a < best)
                {
                    best = a;
                    index = p;
                }
            }
            return best;
        }

        /// <summary>The plane the player chose for a relay (several planes, one of them).</summary>
        static bool Wanted(Ctx c, Member m, out int plane)
        {
            plane = 0;
            return c.P > 1 && m.In.Id != null && c.S.PlaneOf.TryGetValue(m.In.Id, out plane) && plane >= 0 && plane < c.P;
        }

        /// <summary>Each relay into its plane: an anchor — the nearest (it does not move); the others — the written formation's,
        /// the player's, or the nearest.</summary>
        static void PutInPlanes(Ctx c, List<Member> members, FixedFormation kept)
        {
            foreach (var m in members)
            {
                int p = 0;
                if (c.P == 1) p = 0;
                else if (m.Anchor) Nearest(c, m.In.Orbit.Normal, out p);
                else if (kept != null && kept.PlaneOf.TryGetValue(m.In.Id, out int kp) && kp >= 0 && kp < c.P) p = kp;
                else if (!Wanted(c, m, out p)) Nearest(c, m.In.Orbit.Normal, out p);
                m.Plane = p;
                m.C = c.Planes[p];
                m.Row.Plane = p;
            }
        }

        /// <summary>Node of the formation's plane (of its first plane) at which the relays turn least in sum (each weighted by its speed).</summary>
        static double BestLan(Ctx c, List<Member> members)
        {
            if (Math.Abs(Math.Sin(c.Inc)) < 1e-6) return 0;
            // several planes: each relay to the plane it turns to least. The player's choices are not counted here: they move a
            // relay into a plane of this grid, by the numbers the window shows (review 2026-12-17: counted here, a choice could
            // turn the whole grid and renumber the planes instead of moving the relay).
            double Cost(double lan)
            {
                double sum = 0;
                foreach (var m in members)
                {
                    double least = double.MaxValue;
                    for (int p = 0; p < c.P; p++)
                    {
                        var z = NormalOf(c.Inc, lan + p * c.Spacing);
                        least = Math.Min(least, Math.Sqrt(c.Mu / m.In.Orbit.A) * 2 * Math.Sin(Vec3.Angle(m.In.Orbit.Normal, z) / 2));
                    }
                    sum += least;
                }
                return sum;
            }
            double best = 0, bestCost = double.MaxValue;
            for (int d = 0; d < 360; d++)
            {
                double cost = Cost(Kepler.Rad(d));
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = d;
                }
            }
            double centre = best;
            for (double d = centre - 1; d <= centre + 1; d += 0.01)
            {
                double cost = Cost(Kepler.Rad(d));
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = d;
                }
            }
            double lan = Kepler.Wrap(Kepler.Rad(best));
            // A grid round the whole circle (360° / P) is the same turned by a step: only the numbers differ. The first plane is
            // the one with its node within the first step, so the numbers do not jump between counts and passes (review 2026-12-17).
            double step = Math.Abs(c.Spacing);
            if (c.P > 1 && step > 0 && Math.Abs(c.P * step - Kepler.TwoPi) < 1e-9)
                lan %= step;
            return lan;
        }

        static Vec3 NormalOf(double inc, double lan) =>
            new Vec3(Math.Sin(inc) * Math.Sin(lan), -Math.Sin(inc) * Math.Cos(lan), Math.Cos(inc));

        /// <summary>The formation's frame: X to its ascending node, Z its normal, Y along the motion at the node.</summary>
        public static void Frame(double inc, double lan, out Vec3 x, out Vec3 y, out Vec3 z)
        {
            x = new Vec3(Math.Cos(lan), Math.Sin(lan), 0);
            z = NormalOf(inc, lan);
            y = Vec3.Cross(z, x);
        }

        /// <summary>How fast an orbit of period <paramref name="t"/> drifts from one of <paramref name="target"/>, degrees a year.</summary>
        static double Drift(Ctx c, double t, double target) => 360 * c.S.Year * Math.Abs(1 / t - 1 / target);

        static double PhaseOf(Ctx c, Vec3 r) => Math.Atan2(Vec3.Dot(r, c.Y), Vec3.Dot(r, c.X));

        // ------------------------------------------------------------------ to the formation's orbit

        static Burn MakeBurn(Ctx c, BurnKind kind, State before, Vec3 newV, RelayInput r, double mass)
        {
            var dv = newV - before.V;
            return new Burn
            {
                Ut = before.Ut,
                Kind = kind,
                Duration = BurnTime(r, mass, dv.Length),
                Node = Kepler.ToNode(before, dv),
                Dv = dv.Length,
                Before = Kepler.FromState(before.R, before.V, c.Mu, before.Ut),
                After = Kepler.FromState(before.R, newV, c.Mu, before.Ut),
            };
        }

        /// <summary>Direction of the motion square to the radius in the plane of a state.</summary>
        static Vec3 Horizontal(State st) => Vec3.Cross(Vec3.Cross(st.R, st.V).Unit, st.R.Unit).Unit;

        /// <summary>Burn time at full thrust from a mass, s (0 — thrust unknown).</summary>
        static double BurnTime(RelayInput r, double mass, double dv)
        {
            if (r.Thrust <= 0 || r.Isp <= 0 || mass <= 0) return 0;
            double ve = r.Isp * G0;
            return mass * (1 - Math.Exp(-dv / ve)) * ve / r.Thrust;
        }

        static double MassAfter(RelayInput r, double mass, double dv) => r.Isp > 0 ? mass * Math.Exp(-dv / (r.Isp * G0)) : mass;

        /// <summary>Times taken: the hour after the count, and the burns of the relays given their times before, each widened
        /// by the switch gap.</summary>
        sealed class Busy
        {
            readonly double earliest;
            readonly List<(double s, double e)> spans = new List<(double, double)>();

            public Busy(double now)
            {
                earliest = now + LeadSeconds;
            }

            /// <summary>A burn centred at <paramref name="ut"/> lasting <paramref name="dur"/> fits.</summary>
            public bool Free(double ut, double dur)
            {
                double s = ut - dur / 2, e = ut + dur / 2;
                if (s < earliest) return false;
                foreach (var w in spans)
                    if (s < w.e + SwitchGapSeconds && e > w.s - SwitchGapSeconds) return false;
                return true;
            }

            /// <summary>The first centre not sooner than <paramref name="ut"/> at which a burn of <paramref name="dur"/> fits.</summary>
            public double NextFree(double ut, double dur)
            {
                for (int i = 0; i < 10000; i++)
                {
                    bool moved = false;
                    if (ut - dur / 2 < earliest)
                    {
                        ut = earliest + dur / 2;
                        moved = true;
                    }
                    foreach (var w in spans)
                        if (ut - dur / 2 < w.e + SwitchGapSeconds && ut + dur / 2 > w.s - SwitchGapSeconds)
                        {
                            ut = w.e + SwitchGapSeconds + dur / 2 + 1e-3;
                            moved = true;
                        }
                    if (!moved) return ut;
                }
                return ut;
            }

            public void Add(IEnumerable<Burn> burns)
            {
                foreach (var b in burns) spans.Add((b.Ut - b.Duration / 2, b.Ut + b.Duration / 2));
            }
        }

        /// <summary>When a relay would burn first on its plan alone (the order of giving times).</summary>
        static double FirstTime(Member m) => m.ShapeBurns.Count > 0 ? m.ShapeBurns[0].Ut : m.EntryEarliest;

        /// <summary>The burns that bring a relay to the formation's radius and plane, each at the first pass of its point
        /// of the orbit that is free; sets where the end of its plan (the entry) can start.</summary>
        static void Shape(Ctx c, Member m, Busy busy)
        {
            m.ShapeBurns.Clear();
            m.Shaped = false;
            m.Mass = m.In.Mass;
            var el = m.In.Orbit;
            double t = c.S.Now;
            double mu = c.Mu;
            double theta = Vec3.Angle(el.Normal, c.Z);
            m.Row.PlaneDeg = Kepler.Deg(theta);
            if (m.Row.PlaneDeg > PlaneTolDeg)
            {
                var line = Vec3.Cross(el.Normal, c.Z).Unit;
                State bestSt = default;
                Vec3 bestV = default;
                double bestCost = double.MaxValue;
                foreach (var dir in new[] { line, -line })
                {
                    double nu = Kepler.TrueAnomalyOfDirection(el, dir);
                    double tb = Kepler.TimeOfTrue(el, mu, nu, t);
                    var st = Kepler.StateAtTrue(el, mu, nu, tb);
                    var rh = st.R.Unit;
                    double vr = Vec3.Dot(st.V, rh);
                    double vh = (st.V - rh * vr).Length;
                    var nvDir = Vec3.Cross(c.Z, rh).Unit;
                    var nv = rh * vr + nvDir * vh;
                    double cost = (nv - st.V).Length;
                    double dur = BurnTime(m.In, m.Mass, cost);
                    // the same point a revolution later: the same burn, only later
                    for (int i = 0; i < MaxTries && !busy.Free(tb, dur); i++)
                    {
                        tb = Kepler.TimeOfTrue(el, mu, nu, tb + 1);
                        st = Kepler.StateAtTrue(el, mu, nu, tb);
                        rh = st.R.Unit;
                        vr = Vec3.Dot(st.V, rh);
                        vh = (st.V - rh * vr).Length;
                        nv = rh * vr + Vec3.Cross(c.Z, rh).Unit * vh;
                    }
                    if (Better(cost, tb, bestCost, bestSt.Ut))
                    {
                        bestCost = cost;
                        bestSt = st;
                        bestV = nv;
                    }
                }
                m.ShapeBurns.Add(MakeBurn(c, BurnKind.Plane, bestSt, bestV, m.In, m.Mass));
                m.Mass = MassAfter(m.In, m.Mass, bestCost);
                el = Kepler.FromState(bestSt.R, bestV, mu, bestSt.Ut);
                t = bestSt.Ut + BurnGapSeconds;
            }

            bool needShape = el.Periapsis < c.A * (1 - EccTol) || el.Apoapsis > c.A * (1 + EccTol);
            if (needShape)
            {
                State b1 = default;
                Vec3 v1 = default;
                Elements orbit2 = default;
                double bestCost = double.MaxValue, cost1 = 0;
                foreach (double nu in new[] { 0, Math.PI })
                {
                    double tb = Kepler.TimeOfTrue(el, mu, nu, t);
                    var st = Kepler.StateAtTrue(el, mu, nu, tb);
                    double r1 = st.R.Length;
                    var nv = Horizontal(st) * Math.Sqrt(mu * (2 / r1 - 2 / (r1 + c.A)));
                    double dv1 = (nv - st.V).Length;
                    double dur = BurnTime(m.In, m.Mass, dv1);
                    for (int i = 0; i < MaxTries && !busy.Free(tb, dur); i++)
                    {
                        tb = Kepler.TimeOfTrue(el, mu, nu, tb + 1);
                        st = Kepler.StateAtTrue(el, mu, nu, tb);
                        nv = Horizontal(st) * Math.Sqrt(mu * (2 / r1 - 2 / (r1 + c.A)));
                    }
                    var el2 = Kepler.FromState(st.R, nv, mu, tb);
                    var s2 = Kepler.StateAt(el2, mu, tb + el2.Period(mu) / 2);
                    double vfin = Math.Sqrt(mu * (2 / s2.R.Length - 1 / c.A));
                    double cost = dv1 + Math.Abs(vfin - s2.V.Length);
                    if (Better(cost, tb, bestCost, b1.Ut))
                    {
                        bestCost = cost;
                        cost1 = dv1;
                        b1 = st;
                        v1 = nv;
                        orbit2 = el2;
                    }
                }
                m.ShapeBurns.Add(MakeBurn(c, BurnKind.Shape, b1, v1, m.In, m.Mass));
                m.Mass = MassAfter(m.In, m.Mass, cost1);
                m.EntryOrbit = orbit2;
                m.EntryStep = orbit2.Period(mu);
                m.EntryEarliest = b1.Ut + m.EntryStep / 2;
                m.Shaped = true;
            }
            else
            {
                m.EntryOrbit = el;
                m.EntryStep = 0;
                m.EntryEarliest = Math.Max(t, c.S.Now + LeadSeconds);
            }
            m.ShapeCost = m.ShapeBurns.Sum(b => b.Dv);
            bool trim = Drift(c, m.EntryOrbit.Period(mu), c.T) > c.S.DriftPerYear;
            m.Touched = m.ShapeBurns.Count > 0 || trim;
            m.BurnsAtEntry = m.Shaped || trim;
            SetEntry(c, m, m.EntryEarliest);
        }

        /// <summary>The entry at a time: its state and the phases it gives.</summary>
        static void SetEntry(Ctx c, Member m, double ut)
        {
            double mu = c.Mu;
            m.Entry = Kepler.StateAt(m.EntryOrbit, mu, ut);
            m.PhaseTrue = Kepler.Wrap(PhaseOf(c, m.Entry.R) - c.N * (ut - c.S.Now));
            double nuE = Kepler.TrueAnomaly(m.EntryOrbit, mu, ut);
            double mE = Kepler.MeanAnomaly(m.EntryOrbit, mu, ut);
            m.PhaseMean = m.Shaped ? m.PhaseTrue : Kepler.Wrap(m.PhaseTrue - Kepler.WrapPi(nuE - mE));
        }

        static bool Better(double cost, double ut, double bestCost, double bestUt)
        {
            if (bestCost == double.MaxValue) return true;
            if (Math.Abs(cost - bestCost) <= Similar * Math.Max(bestCost, 1e-3)) return ut < bestUt;
            return cost < bestCost;
        }

        static void AnchorPhase(Ctx c, Member m)
        {
            var el = m.In.Orbit;
            var st = Kepler.StateAt(el, c.Mu, c.S.Now);
            double nu = Kepler.TrueAnomaly(el, c.Mu, c.S.Now), mean = Kepler.MeanAnomaly(el, c.Mu, c.S.Now);
            m.PhaseTrue = Kepler.Wrap(PhaseOf(c, st.R));
            m.PhaseMean = Kepler.Wrap(m.PhaseTrue - Kepler.WrapPi(nu - mean));
            m.Row.PlaneDeg = Kepler.Deg(Vec3.Angle(el.Normal, c.Z));
        }

        // ------------------------------------------------------------------ phases

        /// <summary>One way to shift a phase: the period of the phasing orbit, its revolutions and the Δv in and out.</summary>
        struct PhaseWay
        {
            public bool Ok;
            public double Cost, Period, Shift;
            public int Revs;
            public double VIn;
        }

        /// <summary>The cheapest way to shift the phase of a relay by <paramref name="dphi"/> (radians, plus — ahead) from
        /// its entry, within the revolutions of the settings (more, up to ten times, only if the phasing orbit would not
        /// fit between the body and the edge of its sphere otherwise).</summary>
        static PhaseWay PhaseCost(Ctx c, Member m, double dphi, int kMin = 0)
        {
            double mu = c.Mu;
            double re = m.Entry.R.Length;
            double vfin = Math.Sqrt(mu * (2 / re - 1 / c.A));
            var hd = Horizontal(m.Entry);
            var arrive = m.Entry.V;
            int k0 = Math.Max(1, c.S.Revolutions);
            for (int k = Math.Max(k0, kMin); k <= Math.Max(10 * k0, kMin); k++)
            {
                var best = new PhaseWay { Cost = double.MaxValue };
                foreach (double shift in new[] { dphi, dphi - Kepler.TwoPi * Math.Sign(dphi) })
                {
                    double tph = c.T * (1 - shift / (Kepler.TwoPi * k));
                    if (tph <= 0) continue;
                    double aph = Math.Pow(mu * (tph / Kepler.TwoPi) * (tph / Kepler.TwoPi), 1.0 / 3);
                    double other = 2 * aph - re;
                    if (other < c.Body.SafeRadius || other > c.Body.MaxRadius) continue;
                    double vin = Math.Sqrt(mu * (2 / re - 1 / aph));
                    double cost = (hd * vin - arrive).Length + Math.Abs(vfin - vin);
                    if (cost < best.Cost) best = new PhaseWay { Ok = true, Cost = cost, Period = tph, Shift = shift, Revs = k, VIn = vin };
                }
                if (best.Ok) return best;
            }
            return new PhaseWay { Ok = false, Cost = double.MaxValue };
        }

        /// <summary>Δv of the end of the plan for a phase shift (radians): the phasing, or only the burn to the formation's
        /// orbit (from a transfer, or a period off by more than the drift allows), or nothing.</summary>
        static double EndCost(Ctx c, Member m, double dphi, out bool feasible)
        {
            feasible = true;
            if (Math.Abs(Kepler.Deg(dphi)) <= Tol(m))
            {
                double re = m.Entry.R.Length;
                double vfin = Math.Sqrt(c.Mu * (2 / re - 1 / c.A));
                if (m.Shaped || Drift(c, m.EntryOrbit.Period(c.Mu), c.T) > c.S.DriftPerYear)
                    return (Horizontal(m.Entry) * vfin - m.Entry.V).Length;
                return 0;
            }
            var way = PhaseCost(c, m, dphi);
            feasible = way.Ok;
            return way.Ok ? way.Cost : 1e9;
        }

        /// <summary>The phase a relay is placed by: where it ends without a phasing. A burn at the entry makes the entry an
        /// apsis, so the relay keeps the entry's true phase; with no burn there it keeps its mean phase.</summary>
        static double AssignPhase(Member m) => m.BurnsAtEntry ? m.PhaseTrue : m.PhaseMean;

        static double Tol(Member m) => m.Touched ? FinePhaseDeg : PhaseTolDeg;

        /// <summary>
        /// Places: equal gaps in each plane. Without anchors the rings of all planes are turned together — the ring of plane p the
        /// phase shift ahead of plane p − 1's — to where it costs least (fewest relays short of Δv, then least Δv in sum), the
        /// order along the orbit kept. With anchors: in a plane with anchors the places are spread over the arcs between them
        /// (<see cref="AroundAnchors"/>); the first anchor's plane sets by the shift the rings of the planes without anchors; an
        /// anchor of another plane must stand on its ring, else there is no formation (<see cref="Verdict.AnchorsPhase"/>, false).
        /// </summary>
        static bool Assign(Ctx c, List<Member> members, FormationResult res)
        {
            var anchors = members.Where(m => m.Anchor).ToList();
            var planes = Enumerable.Range(0, c.P).Select(p => members.Where(m => m.Plane == p).ToList()).ToList();
            double phi = c.PhaseStep;
            if (anchors.Count == members.Count)
            {
                foreach (var a in anchors) a.SlotPhase = a.PhaseMean;
            }
            else if (res.FromFixed)
            {
                // the written places, moved on along the orbit to the time of the count
                foreach (var m in members.Where(x => !x.Anchor))
                    m.SlotPhase = Kepler.Wrap(c.S.Fixed.Slots[m.In.Id] + c.N * (c.S.Now - c.S.Fixed.Epoch));
            }
            else if (anchors.Count == 0)
            {
                var sorted = planes.Select(l => l.OrderBy(AssignPhase).ToList()).ToList();
                (int bad, double sum) Eval(double theta0)
                {
                    int bad = 0;
                    double sum = 0;
                    for (int p = 0; p < c.P; p++)
                        Ring(c, sorted[p], theta0 + p * phi, ref bad, ref sum);
                    return (bad, sum);
                }
                double best = 0;
                (int bad, double sum) bestVal = (int.MaxValue, double.MaxValue);
                void Try(double th)
                {
                    var v = Eval(th);
                    if (v.bad < bestVal.bad || v.bad == bestVal.bad && v.sum < bestVal.sum)
                    {
                        bestVal = v;
                        best = th;
                    }
                }
                // the place of the first relay of a plane on its own phase first: a formation already in its places stays as it is
                for (int p = 0; p < c.P; p++)
                    if (sorted[p].Count > 0) Try(AssignPhase(sorted[p][0]) - p * phi);
                for (int i = 0; i < 3600; i++) Try(Kepler.Rad(i * 0.1));
                double centre = best;
                for (int i = -100; i <= 100; i++) Try(centre + Kepler.Rad(i * 0.001));
                for (int p = 0; p < c.P; p++)
                {
                    int n = sorted[p].Count;
                    for (int i = 0; i < n; i++) sorted[p][i].SlotPhase = Kepler.Wrap(best + p * phi + i * (Kepler.TwoPi / n));
                }
            }
            else
            {
                var a0 = anchors.OrderBy(a => a.HardAnchor ? 0 : 1).First();
                double theta = a0.PhaseMean - a0.Plane * phi;   // where the ring of plane 0 starts
                for (int p = 0; p < c.P; p++)
                {
                    var ms = planes[p];
                    if (ms.Count == 0) continue;
                    var own = ms.Where(m => m.Anchor).ToList();
                    if (own.Count > 0)
                    {
                        if (p != a0.Plane)
                        {
                            double step = Kepler.TwoPi / ms.Count;
                            foreach (var b in own)
                            {
                                double off = Kepler.WrapPi(b.PhaseMean - (theta + p * phi));
                                double dev = off - step * Math.Round(off / step);
                                if (Math.Abs(Kepler.Deg(dev)) > AnchorPhaseTolDeg)
                                {
                                    res.Verdict = Verdict.AnchorsPhase;
                                    res.A = a0.Name;
                                    res.B = b.Name;
                                    res.Value = Kepler.Deg(Kepler.Wrap(b.PhaseMean - a0.PhaseMean));
                                    return false;
                                }
                            }
                        }
                        AroundAnchors(c, ms);
                    }
                    else
                    {
                        // a plane without anchors: its ring follows the first anchor's plane by the shift; the relays are given
                        // to its places at least cost, the order along the orbit kept (every turn of it tried)
                        var sorted = ms.OrderBy(AssignPhase).ToList();
                        int n = sorted.Count;
                        double step = Kepler.TwoPi / n, start = theta + p * phi, bestStart = start;
                        (int bad, double sum) bestVal = (int.MaxValue, double.MaxValue);
                        for (int k = 0; k < n; k++)
                        {
                            int bad = 0;
                            double sum = 0;
                            Ring(c, sorted, start + k * step, ref bad, ref sum);
                            if (bad < bestVal.bad || bad == bestVal.bad && sum < bestVal.sum)
                            {
                                bestVal = (bad, sum);
                                bestStart = start + k * step;
                            }
                        }
                        for (int i = 0; i < n; i++) sorted[i].SlotPhase = Kepler.Wrap(bestStart + i * step);
                    }
                }
            }

            // Place numbers along the motion in each plane, from its first anchor (or its first relay); the gaps.
            double min = double.MaxValue, max = 0;
            for (int p = 0; p < c.P; p++)
            {
                var all = planes[p].OrderBy(m => m.SlotPhase).ToList();
                var pr = new PlaneResult { Lan = c.Planes[p].Lan, Count = all.Count };
                res.Planes.Add(pr);
                if (all.Count == 0) continue;
                var first = all.Where(m => m.Anchor).OrderBy(a => a.HardAnchor ? 0 : 1).FirstOrDefault();
                int startIdx = first != null ? all.IndexOf(first) : 0;
                var placed = new List<double>();
                for (int i = 0; i < all.Count; i++)
                {
                    var m = all[(startIdx + i) % all.Count];
                    m.Row.Slot = i;
                    m.Row.SlotPhaseDeg = Kepler.Deg(m.SlotPhase);
                    placed.Add(m.SlotPhase);
                }
                placed.Sort();
                if (placed.Count < 2) continue;
                double pmin = double.MaxValue, pmax = 0;
                for (int i = 0; i < placed.Count; i++)
                {
                    double gap = Kepler.Deg(i + 1 < placed.Count ? placed[i + 1] - placed[i] : Kepler.TwoPi - placed[i] + placed[0]);
                    pmin = Math.Min(pmin, gap);
                    pmax = Math.Max(pmax, gap);
                }
                pr.MinGapDeg = pmin;
                pr.MaxGapDeg = pmax;
                min = Math.Min(min, pmin);
                max = Math.Max(max, pmax);
            }
            res.MinGapDeg = min < double.MaxValue ? min : 0;
            res.MaxGapDeg = min < double.MaxValue ? max : 0;
            return true;
        }

        /// <summary>A ring of equal places from <paramref name="theta"/> for relays sorted by phase, the i-th to the i-th place: adds
        /// the relays short of Δv (or with no phasing that fits) and the Δv in sum with the tie-break.</summary>
        static void Ring(Ctx c, List<Member> sorted, double theta, ref int bad, ref double sum)
        {
            int n = sorted.Count;
            if (n == 0) return;
            double step = Kepler.TwoPi / n;
            for (int i = 0; i < n; i++)
            {
                var m = sorted[i];
                double d = Kepler.WrapPi(theta + i * step - AssignPhase(m));
                double cost = m.ShapeCost + EndCost(c, m, d, out bool ok);
                if (!ok || cost > m.In.DvHave) bad++;
                sum += Math.Min(cost, 1e9) + ShiftWeight * Math.Abs(Kepler.Deg(d));
            }
        }

        /// <summary>A plane with anchors: they keep their phases; the places of the others are spread over the arcs between them
        /// as evenly as can be and given at least cost (every order for a few relays; for many, the order along the orbit turned).</summary>
        static void AroundAnchors(Ctx c, List<Member> ms)
        {
            var movable = ms.Where(m => !m.Anchor).ToList();
            var ring = ms.Where(m => m.Anchor).OrderBy(a => a.PhaseMean).ToList();
            foreach (var a in ring) a.SlotPhase = a.PhaseMean;
            int mc = movable.Count;
            if (mc == 0) return;
            int na = ring.Count;
            var arcs = new double[na];
            for (int i = 0; i < na; i++)
                arcs[i] = na == 1 ? Kepler.TwoPi : Kepler.Wrap(ring[(i + 1) % na].PhaseMean - ring[i].PhaseMean);
            var counts = new int[na];
            for (int k = 0; k < mc; k++)
            {
                int bi = 0;
                for (int i = 1; i < na; i++)
                    if (arcs[i] / (counts[i] + 1) > arcs[bi] / (counts[bi] + 1)) bi = i;
                counts[bi]++;
            }
            var slots = new List<double>();
            for (int i = 0; i < na; i++)
                for (int q = 1; q <= counts[i]; q++)
                    slots.Add(Kepler.Wrap(ring[i].PhaseMean + arcs[i] * q / (counts[i] + 1)));
            var cost = new double[mc, mc];
            var bad = new bool[mc, mc];
            for (int j = 0; j < mc; j++)
                for (int q = 0; q < mc; q++)
                {
                    var m = movable[j];
                    double d = Kepler.WrapPi(slots[q] - AssignPhase(m));
                    double v = m.ShapeCost + EndCost(c, m, d, out bool ok);
                    cost[j, q] = Math.Min(v, 1e9) + ShiftWeight * Math.Abs(Kepler.Deg(d));
                    bad[j, q] = !ok || v > m.In.DvHave;
                }
            int[] bestPerm = null;
            (int bad, double sum) bestVal = (int.MaxValue, double.MaxValue);
            void Consider(int[] perm)
            {
                int b = 0;
                double sum = 0;
                for (int j = 0; j < mc; j++)
                {
                    if (bad[j, perm[j]]) b++;
                    sum += cost[j, perm[j]];
                }
                if (b < bestVal.bad || b == bestVal.bad && sum < bestVal.sum)
                {
                    bestVal = (b, sum);
                    bestPerm = (int[])perm.Clone();
                }
            }
            if (mc <= MaxPermute)
                Permute(Enumerable.Range(0, mc).ToArray(), 0, Consider);
            else
            {
                // many: the order along the orbit kept, every turn of it tried
                var order = Enumerable.Range(0, mc).OrderBy(j => Kepler.Wrap(AssignPhase(movable[j]) - ring[0].PhaseMean)).ToArray();
                var slotOrder = Enumerable.Range(0, mc).OrderBy(q => Kepler.Wrap(slots[q] - ring[0].PhaseMean)).ToArray();
                for (int rot = 0; rot < mc; rot++)
                {
                    var perm = new int[mc];
                    for (int i = 0; i < mc; i++) perm[order[i]] = slotOrder[(i + rot) % mc];
                    Consider(perm);
                }
            }
            for (int j = 0; j < mc; j++) movable[j].SlotPhase = slots[bestPerm[j]];
        }

        static void Permute(int[] a, int k, Action<int[]> visit)
        {
            if (k == a.Length)
            {
                visit(a);
                return;
            }
            for (int i = k; i < a.Length; i++)
            {
                (a[k], a[i]) = (a[i], a[k]);
                Permute(a, k + 1, visit);
                (a[k], a[i]) = (a[i], a[k]);
            }
        }

        /// <summary>The end of the plan of a relay that moves: phasing in and out, or the burn to the formation's orbit — at
        /// the first entry whose burns are free (the entry waits a revolution of the transfer orbit, or, with no transfer, until
        /// the burns of the others are past; the burn out of a phasing waits a revolution of it more).</summary>
        static void Phase(Ctx c, Member m, Busy busy)
        {
            var burns = m.Row.Burns;
            burns.Clear();
            burns.AddRange(m.ShapeBurns);
            double ut = m.EntryEarliest;
            List<Burn> end = null;
            for (int attempt = 0; attempt < MaxTries; attempt++)
            {
                SetEntry(c, m, ut);
                end = EndBurns(c, m, busy, out bool entryFree, out double entryDur);
                if (end == null)
                {
                    // cannot shift at all (no phasing orbit fits): it stays as an anchor would
                    m.Row.DvNeed = double.MaxValue;
                    return;
                }
                if (entryFree) break;
                ut = m.EntryStep > 0 ? ut + m.EntryStep : busy.NextFree(ut + 1, entryDur);
            }
            burns.AddRange(end);
            // A burn of nothing is no node: the orbit before it is already the one after it (a transfer orbit that has the
            // period of the phasing, seen in the game 2026-12-05: «в фазирование 0,00 м/с»).
            burns.RemoveAll(b => b.Dv < EmptyBurn);
            m.Row.DvNeed = burns.Sum(b => b.Dv);
        }

        /// <summary>The burns at and after the entry as it is set (<see cref="SetEntry"/>): none, the burn to the formation's
        /// orbit, or a phasing in and out (the way out on the first free revolution). Null — no phasing orbit fits.</summary>
        static List<Burn> EndBurns(Ctx c, Member m, Busy busy, out bool entryFree, out double entryDur)
        {
            double mu = c.Mu;
            entryFree = true;
            entryDur = 0;
            var list = new List<Burn>();
            double re = m.Entry.R.Length;
            double vfin = Math.Sqrt(mu * (2 / re - 1 / c.A));
            var hd = Horizontal(m.Entry);
            double dMean = Kepler.WrapPi(m.SlotPhase - AssignPhase(m));
            if (Math.Abs(Kepler.Deg(dMean)) <= Tol(m))
            {
                m.Row.PhaseShiftDeg = Kepler.Deg(dMean);
                m.Row.PhasingRevolutions = 0;
                bool trim = !m.Shaped && Drift(c, m.EntryOrbit.Period(mu), c.T) > c.S.DriftPerYear;
                if (m.Shaped || trim)
                {
                    var b = MakeBurn(c, m.Shaped ? BurnKind.Circularize : BurnKind.Trim, m.Entry, hd * vfin, m.In, m.Mass);
                    entryDur = b.Duration;
                    entryFree = b.Dv < EmptyBurn || busy.Free(b.Ut, b.Duration);
                    list.Add(b);
                }
                return list;
            }
            double d = Kepler.WrapPi(m.SlotPhase - m.PhaseTrue);
            var way = PhaseCost(c, m, d);
            if (!way.Ok) return null;
            var firstWay = way;
            List<Burn> first = null;
            for (int i = 0; i < MaxTries && way.Ok; i++)
            {
                var pair = Phasing(c, m, way);
                first = first ?? pair;
                if (i == 0)
                {
                    entryDur = pair[0].Duration;
                    // the entry itself is taken: the whole plan as it is, the caller tries a later entry
                    if (pair[0].Dv >= EmptyBurn && !busy.Free(pair[0].Ut, pair[0].Duration))
                    {
                        entryFree = false;
                        break;
                    }
                }
                if (pair[1].Dv < EmptyBurn || busy.Free(pair[1].Ut, pair[1].Duration))
                {
                    m.Row.PhaseShiftDeg = Kepler.Deg(way.Shift);
                    m.Row.PhasingRevolutions = way.Revs;
                    return pair;
                }
                // out a revolution later: a phasing of one more revolution (a little less Δv)
                way = PhaseCost(c, m, d, way.Revs + 1);
            }
            // the entry is taken, or no free way out within the tries: the first way (a clash left is reported, Overlaps)
            m.Row.PhaseShiftDeg = Kepler.Deg(firstWay.Shift);
            m.Row.PhasingRevolutions = firstWay.Revs;
            return first;
        }

        /// <summary>The burn into a phasing orbit at the entry and the burn out of it after its revolutions.</summary>
        static List<Burn> Phasing(Ctx c, Member m, PhaseWay way)
        {
            double mu = c.Mu;
            var vin = Horizontal(m.Entry) * way.VIn;
            var bin = MakeBurn(c, BurnKind.PhaseIn, m.Entry, vin, m.In, m.Mass);
            var ph = Kepler.FromState(m.Entry.R, vin, mu, m.Entry.Ut);
            double tx = m.Entry.Ut + way.Revs * ph.Period(mu);
            var sx = Kepler.StateAt(ph, mu, tx);
            var bout = MakeBurn(c, BurnKind.PhaseOut, sx, Horizontal(sx) * Math.Sqrt(mu * (2 / sx.R.Length - 1 / c.A)), m.In,
                MassAfter(m.In, m.Mass, bin.Dv));
            return new List<Burn> { bin, bout };
        }

        // ------------------------------------------------------------------ the result

        static void Finish(Ctx c, List<Member> members, FormationResult res)
        {
            bool ok = res.Verdict == Verdict.Ok;
            foreach (var m in members)
            {
                var row = m.Row;
                if (ok && c.T > 0) row.DriftNowPerYear = Drift(c, m.In.Orbit.Period(c.Mu), c.T);
                if (m.Anchor)
                {
                    row.Status = RowStatus.Anchor;
                    row.Burns.Clear();
                    row.DvNeed = 0;
                }
                else if (!ok)
                    row.Status = RowStatus.NoPlan;
                else
                    row.Status = row.Burns.Count == 0 ? RowStatus.InFormation : RowStatus.Planned;
                if (!ok)
                {
                    row.Burns.Clear();
                    row.DvNeed = 0;
                    row.Slot = -1;
                    row.Plane = -1;
                }
            }
            res.Anchors = members.Count(m => m.Anchor);
            res.InFormation = res.Rows.Count(r => r.Status == RowStatus.InFormation);
            res.Planned = res.Rows.Count(r => r.Status == RowStatus.Planned);
            if (!ok)
            {
                res.Planes.Clear();
                return;
            }

            var all = members.Where(m => !m.Anchor)
                .SelectMany(m => m.Row.Burns.Select(b => (name: m.Name, b)))
                .OrderBy(x => x.b.Ut).ToList();
            for (int i = 0; i + 1 < all.Count && res.Overlaps.Count < 5; i++)
            {
                var a = all[i];
                for (int j = i + 1; j < all.Count; j++)
                {
                    var b = all[j];
                    double apart = (b.b.Ut - b.b.Duration / 2) - (a.b.Ut + a.b.Duration / 2);
                    if (apart >= SwitchGapSeconds) break;
                    if (b.name != a.name)
                    {
                        if (!res.Overlaps.Any(o => o.a == a.name && o.b == b.name || o.a == b.name && o.b == a.name))
                            res.Overlaps.Add((a.name, b.name, a.b.Ut, b.b.Ut - a.b.Ut));
                        break;
                    }
                }
            }
        }
    }
}
