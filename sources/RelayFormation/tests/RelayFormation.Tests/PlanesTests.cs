using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RelayFormation.Core;

namespace RelayFormation.Tests
{
    /// <summary>Stage 2 (todo/relay-formation-tz.md, «Этап 2»): several planes of one orbit.</summary>
    public class PlanesTests
    {
        static readonly BodyInput Mun = new BodyInput { Mu = 6.5138398e10, Radius = 200e3, SafeRadius = 220e3, MaxRadius = 2.0e6 };
        const double Now = 1_000_000;

        static RelayInput Relay(string name, double a, double e, double inc, double lan, double arg, double m0, double dv = 500)
            => new RelayInput
            {
                Id = name,
                Name = name,
                Orbit = new Elements(a, e, Kepler.Rad(inc), Kepler.Rad(lan), Kepler.Rad(arg), m0, Now - 5000),
                DvHave = dv,
                Mass = 1000,
                Thrust = 2000,
                Isp = 4200,
            };

        static Settings S(Action<Settings> f = null)
        {
            var s = new Settings { Now = Now, Year = 9203545, Planes = 2 };
            f?.Invoke(s);
            return s;
        }

        /// <summary>Six relays near two polar planes about 90° apart: different heights, phases, inclinations 85–89°.</summary>
        static List<RelayInput> TwoPlanes() => new List<RelayInput>
        {
            Relay("A1", 650e3, 0.01, 86, 12, 0, 0.3),
            Relay("A2", 700e3, 0.00, 89, 9, 0, 2.0),
            Relay("A3", 760e3, 0.02, 87, 14, 40, 4.4),
            Relay("B1", 720e3, 0.01, 85, 101, 10, 1.0),
            Relay("B2", 690e3, 0.00, 88, 96, 0, 3.3),
            Relay("B3", 710e3, 0.01, 89, 104, 0, 5.5),
        };

        static Elements Execute(RelayInput r, IEnumerable<Burn> burns)
        {
            var el = r.Orbit;
            foreach (var b in burns.OrderBy(x => x.Ut))
            {
                var st = Kepler.StateAt(el, Mun.Mu, b.Ut);
                var dv = Kepler.FromNode(st, b.Node);
                el = Kepler.FromState(st.R, st.V + dv, Mun.Mu, b.Ut);
            }
            return el;
        }

        /// <summary>Mean phase in a plane's frame, brought back to the time of the count.</summary>
        static double PhaseDeg(FormationResult f, int plane, Elements el, double ut)
        {
            Planner.Frame(f.TargetInc, f.Planes[plane].Lan, out var x, out var y, out _);
            var st = Kepler.StateAt(el, Mun.Mu, ut);
            double u = Math.Atan2(Vec3.Dot(st.R, y), Vec3.Dot(st.R, x));
            double nu = Kepler.TrueAnomaly(el, Mun.Mu, ut), m = Kepler.MeanAnomaly(el, Mun.Mu, ut);
            double n = Kepler.TwoPi / f.TargetPeriod;
            return Kepler.Deg(Kepler.Wrap(u - Kepler.WrapPi(nu - m) - n * (ut - f.Now)));
        }

        static double AngleDiff(double a, double b) => Math.Abs(Kepler.Deg(Kepler.WrapPi(Kepler.Rad(a - b))));

        /// <summary>Executes the plan and checks: one period, every relay in its plane and at its place.</summary>
        static List<RelayInput> ExecuteAndCheck(FormationResult f)
        {
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            var members = f.Rows.Where(r => r.Slot >= 0).ToList();
            double end = members.SelectMany(r => r.Burns).Select(b => b.Ut).DefaultIfEmpty(f.Now).Max() + 1000;
            var after = new List<RelayInput>();
            foreach (var row in members)
            {
                var el = Execute(row.Input, row.Burns);
                if (row.Status != RowStatus.Anchor)
                {
                    var z = new Elements(f.TargetA, 0, f.TargetInc, f.Planes[row.Plane].Lan, 0, 0, 0).Normal;
                    Assert.That(el.A, Is.EqualTo(f.TargetA).Within(f.TargetA * 1e-6), row.Input.Name + " radius");
                    Assert.That(el.E, Is.LessThan(2 * Planner.EccTol), row.Input.Name + " eccentricity");
                    Assert.That(Kepler.Deg(Vec3.Angle(el.Normal, z)), Is.LessThan(Planner.PlaneTolDeg + 1e-6), row.Input.Name + " plane");
                    if (row.Status == RowStatus.Planned)
                        Assert.That(AngleDiff(PhaseDeg(f, row.Plane, el, end), row.SlotPhaseDeg), Is.LessThan(0.05), row.Input.Name + " phase");
                }
                after.Add(new RelayInput
                {
                    Id = row.Input.Id, Name = row.Input.Name, Orbit = el, DvHave = row.Input.DvHave - row.DvNeed,
                    Mobility = row.Input.Mobility, Mass = row.Input.Mass, Thrust = row.Input.Thrust, Isp = row.Input.Isp,
                });
            }
            return after;
        }

        static int PlaneOf(FormationResult f, string name) => f.Rows.Single(r => r.Input.Name == name).Plane;

        [Test]
        public void SixRelaysInTwoPolarPlanes()
        {
            var f = Planner.Plan(Mun, TwoPlanes(), S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.Planes.Count, Is.EqualTo(2));
            // polar: 180° / 2 between the nodes; the shift — half of the gap of a full plane (3 relays: 60°)
            Assert.That(f.PlaneSpacingDeg, Is.EqualTo(90).Within(1e-9));
            Assert.That(f.PlanePhaseDeg, Is.EqualTo(60).Within(1e-9));
            Assert.That(AngleDiff(Kepler.Deg(f.Planes[1].Lan - f.Planes[0].Lan), 90), Is.LessThan(1e-6));
            // the relays went to the planes they are near, three in each
            foreach (var n in new[] { "A1", "A2", "A3" }) Assert.That(PlaneOf(f, n), Is.EqualTo(PlaneOf(f, "A1")), n);
            foreach (var n in new[] { "B1", "B2", "B3" }) Assert.That(PlaneOf(f, n), Is.EqualTo(PlaneOf(f, "B1")), n);
            Assert.That(PlaneOf(f, "A1"), Is.Not.EqualTo(PlaneOf(f, "B1")));
            foreach (var p in f.Planes)
            {
                Assert.That(p.Count, Is.EqualTo(3));
                Assert.That(p.MinGapDeg, Is.EqualTo(120).Within(1e-6));
                Assert.That(p.MaxGapDeg, Is.EqualTo(120).Within(1e-6));
            }
            // the ring of plane 1 is the shift ahead of plane 0's (modulo the gap)
            var ring0 = f.Rows.Where(r => r.Plane == 0).Select(r => r.SlotPhaseDeg).ToList();
            var ring1 = f.Rows.Where(r => r.Plane == 1).Select(r => r.SlotPhaseDeg).ToList();
            foreach (double q in ring1)
                Assert.That(ring0.Min(p => AngleDiff(q - 60, p)), Is.LessThan(1e-6), "plane 1 place " + q);
            ExecuteAndCheck(f);
        }

        [Test]
        public void CountedAgainAfterTheBurnsAllAreInFormation()
        {
            var f = Planner.Plan(Mun, TwoPlanes(), S());
            var fixedF = f.ToFixed();
            Assert.That(fixedF.Lans.Count, Is.EqualTo(2));
            Assert.That(fixedF.PlaneOf.Count, Is.EqualTo(6));
            var after = ExecuteAndCheck(f);
            double later = f.Rows.SelectMany(r => r.Burns).Max(b => b.Ut) + 5000;
            // as a new formation and as the written one: nothing to do either way
            foreach (var kept in new[] { null, fixedF })
            {
                var again = Planner.Plan(Mun, after, S(s => { s.Now = later; s.Fixed = kept; }));
                Assert.That(again.Verdict, Is.EqualTo(Verdict.Ok));
                Assert.That(again.FromFixed, Is.EqualTo(kept != null));
                foreach (var r in again.Rows)
                    Assert.That(r.Status, Is.EqualTo(RowStatus.InFormation), r.Input.Name + $" shift {r.PhaseShiftDeg:F3}, burns {r.Burns.Count}");
            }
        }

        [Test]
        public void OnePlaneIsTheFormationOfStageOne()
        {
            var relays = TwoPlanes().Take(3).ToList();
            var one = Planner.Plan(Mun, relays, new Settings { Now = Now, Year = 9203545 });
            var again = Planner.Plan(Mun, relays, S(s => s.Planes = 1));
            Assert.That(again.TargetLan, Is.EqualTo(one.TargetLan));
            Assert.That(again.Planes.Count, Is.EqualTo(1));
            for (int i = 0; i < 3; i++)
            {
                Assert.That(again.Rows[i].SlotPhaseDeg, Is.EqualTo(one.Rows[i].SlotPhaseDeg));
                Assert.That(again.Rows[i].DvNeed, Is.EqualTo(one.Rows[i].DvNeed));
            }
        }

        [Test]
        public void ThePlayersPlaneFarFromTheRelayIsAnError()
        {
            int other = PlaneOf(Planner.Plan(Mun, TwoPlanes(), S()), "B1");
            var s = S();
            s.PlaneOf["A2"] = other;   // A2 put by the player into the B plane, 90° from its orbit
            var f = Planner.Plan(Mun, TwoPlanes(), s);
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            var row = f.Rows.Single(r => r.Input.Name == "A2");
            int a = PlaneOf(f, "A1");
            Assert.That(row.Status, Is.EqualTo(RowStatus.OffPlane));
            Assert.That(row.Plane, Is.EqualTo(other));
            Assert.That(row.InclinationOffDeg, Is.GreaterThan(80));
            Assert.That(f.Planes[a].Count, Is.EqualTo(2), "A1 and A3 left in their plane");
        }

        [Test]
        public void FarFromEveryPlaneIsLeftOut()
        {
            // C flies between the planes, 45° from both: left out, the planes are not moved for it
            var relays = TwoPlanes().Where(r => r.Name != "B3").ToList();
            relays.Add(Relay("C", 705e3, 0, 88, 52, 0, 5.0));
            var s = S();
            var f = Planner.Plan(Mun, relays, s);
            var c = f.Rows.Single(r => r.Input.Name == "C");
            Assert.That(c.Status, Is.EqualTo(RowStatus.OffPlane), "45° from both planes");
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.Members, Is.EqualTo(5));
            Assert.That(f.Rows.Where(r => r.Input.Name != "C").All(r => r.Slot >= 0), "only C is left out");
            s = S();
            s.PlaneOf["A3"] = PlaneOf(f, "B1");
            f = Planner.Plan(Mun, relays.Where(r => r.Name != "C").ToList(), s);
            Assert.That(f.Rows.Single(r => r.Input.Name == "A3").Status, Is.EqualTo(RowStatus.OffPlane), "the player's plane is 90° off: an error, not moved");
        }

        [Test]
        public void AnchorsInTwoPlanesMustStandOnTheirRings()
        {
            var relays = TwoPlanes();
            var free = Planner.Plan(Mun, relays, S());
            // A2 has no engine: the others stand around it, the B plane's ring follows by the shift
            relays.Single(r => r.Name == "A2").Mobility = Mobility.NoEngine;
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.AnchorName, Is.EqualTo("A2"));
            var a2 = f.Rows.Single(r => r.Input.Name == "A2");
            Assert.That(a2.Status, Is.EqualTo(RowStatus.Anchor));
            foreach (var r in f.Rows.Where(r => r.Plane == a2.Plane && r.Slot >= 0))
                Assert.That(AngleDiff(r.SlotPhaseDeg, a2.SlotPhaseDeg + 120 * r.Slot), Is.LessThan(1e-6), r.Input.Name);
            foreach (var r in f.Rows.Where(r => r.Plane != a2.Plane))
                Assert.That(Enumerable.Range(0, 3).Min(k => AngleDiff(r.SlotPhaseDeg, a2.SlotPhaseDeg + 60 + 120 * k)), Is.LessThan(1e-6), r.Input.Name);
            var after = ExecuteAndCheck(f);

            // a second anchor in the other plane: where the plan put B1 it fits (counted again after the burns) …
            double later = f.Rows.SelectMany(r => r.Burns).Max(b => b.Ut) + 5000;
            after.Single(r => r.Name == "B1").Mobility = Mobility.NoFuel;
            var ok = Planner.Plan(Mun, after, S(s => s.Now = later));
            Assert.That(ok.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(ok.Rows.Where(r => r.Slot >= 0 && r.Status != RowStatus.Anchor).All(r => r.Status == RowStatus.InFormation));
            // … but 30° off its ring it does not: the error names both
            var off = after.Single(r => r.Name == "B1");
            off.Orbit = new Elements(off.Orbit.A, off.Orbit.E, off.Orbit.Inc, off.Orbit.Lan, off.Orbit.ArgPe, off.Orbit.M0 + Kepler.Rad(30), off.Orbit.Epoch);
            var bad = Planner.Plan(Mun, after, S(s => s.Now = later));
            Assert.That(bad.Verdict, Is.EqualTo(Verdict.AnchorsPhase));
            Assert.That(new[] { bad.A, bad.B }, Is.EquivalentTo(new[] { "A2", "B1" }));
            Assert.That(bad.Rows.All(r => r.Burns.Count == 0));
            Assert.That(free.Verdict, Is.EqualTo(Verdict.Ok));
        }

        /// <summary>Review 2026-12-17: the first anchor in the later polar plane — the planes still go through both groups (not a plane
        /// before it turned by 180°), and the planes keep the numbers of the formation counted without anchors.</summary>
        [TestCase("B2")]
        [TestCase("A2")]
        public void AnAnchorInAnyPlaneKeepsThePlanes(string anchor)
        {
            var free = Planner.Plan(Mun, TwoPlanes(), S());
            var relays = TwoPlanes();
            relays.Single(r => r.Name == anchor).Mobility = Mobility.NoEngine;
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.AnchorName, Is.EqualTo(anchor));
            Assert.That(f.Rows.Where(r => r.Status == RowStatus.OffPlane), Is.Empty);
            Assert.That(f.Planes.Select(p => p.Count), Is.EqualTo(new[] { 3, 3 }));
            foreach (var r in f.Rows)
                Assert.That(r.Plane, Is.EqualTo(PlaneOf(free, r.Input.Name)), r.Input.Name + " keeps its plane number");
            ExecuteAndCheck(f);
        }

        /// <summary>Review 2026-12-17: a relay short of Δv becomes an anchor during the count — the player's plane choice of another
        /// relay still means the same plane.</summary>
        [Test]
        public void ThePlayersChoiceSurvivesAnAnchor()
        {
            var free = Planner.Plan(Mun, TwoPlanes(), S());
            int a = PlaneOf(free, "A1");
            var relays = TwoPlanes();
            relays.Single(r => r.Name == "B2").DvHave = 0.5;   // short of Δv: an anchor after the first pass
            var s = S();
            s.PlaneOf["A1"] = a;
            var f = Planner.Plan(Mun, relays, s);
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.Rows.Single(r => r.Input.Name == "B2").Status, Is.EqualTo(RowStatus.Anchor));
            var a1 = f.Rows.Single(r => r.Input.Name == "A1");
            Assert.That(a1.Status, Is.Not.EqualTo(RowStatus.OffPlane));
            Assert.That(a1.Plane, Is.EqualTo(a));
            Assert.That(f.Rows.Where(r => r.Status == RowStatus.OffPlane), Is.Empty);
        }

        /// <summary>Review 2026-12-17: two hard anchors, one in each plane, standing on their rings — the verdict does not depend on
        /// the order of the relays.</summary>
        [Test]
        public void TheOrderOfTheRelaysDoesNotMatter()
        {
            var f = Planner.Plan(Mun, TwoPlanes(), S());
            var after = ExecuteAndCheck(f);
            double later = f.Rows.SelectMany(r => r.Burns).Max(b => b.Ut) + 5000;
            after.Single(r => r.Name == "A2").Mobility = Mobility.NoEngine;
            after.Single(r => r.Name == "B1").Mobility = Mobility.NoFuel;
            var straight = Planner.Plan(Mun, after, S(s => s.Now = later));
            after.Reverse();
            var reversed = Planner.Plan(Mun, after, S(s => s.Now = later));
            foreach (var g in new[] { straight, reversed })
            {
                Assert.That(g.Verdict, Is.EqualTo(Verdict.Ok));
                Assert.That(g.Rows.Where(r => r.Status == RowStatus.OffPlane), Is.Empty);
                Assert.That(g.Rows.Where(r => r.Slot >= 0 && r.Status != RowStatus.Anchor).All(r => r.Status == RowStatus.InFormation));
            }
        }

        /// <summary>Three planes of an inclined formation, 120° apart: places, the shift, and an anchor in each of the planes.</summary>
        [Test]
        public void ThreeInclinedPlanes()
        {
            List<RelayInput> Six() => new List<RelayInput>
            {
                Relay("P1", 700e3, 0, 45, 1, 0, 0.1), Relay("P2", 705e3, 0, 45.5, 3, 0, 3.0),
                Relay("Q1", 695e3, 0, 45, 120, 0, 1.0), Relay("Q2", 700e3, 0, 44.5, 122, 0, 4.0),
                Relay("R1", 710e3, 0, 45, 240, 0, 2.0), Relay("R2", 700e3, 0, 45, 242, 0, 5.2),
            };
            Settings S3() => S(s => { s.Planes = 3; s.Inclination = 45; });
            var f = Planner.Plan(Mun, Six(), S3());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.Planes.Count, Is.EqualTo(3));
            Assert.That(Math.Abs(f.PlaneSpacingDeg), Is.EqualTo(120).Within(1e-9));
            Assert.That(f.PlanePhaseDeg, Is.EqualTo(90).Within(1e-9));
            foreach (var p in f.Planes) Assert.That(p.Count, Is.EqualTo(2));
            int pp = PlaneOf(f, "P1");
            int far = (pp + 2) % 3;
            var ring0 = f.Rows.Where(r => r.Plane == pp).Select(r => r.SlotPhaseDeg).ToList();
            foreach (double q in f.Rows.Where(r => r.Plane == far).Select(r => r.SlotPhaseDeg))
                Assert.That(ring0.Min(x => AngleDiff(q - 90 * ((far - pp + 3) % 3), x)), Is.LessThan(1e-6), "plane " + far);
            ExecuteAndCheck(f);
            foreach (var anchor in new[] { "P2", "Q1", "R2" })
            {
                var relays = Six();
                relays.Single(r => r.Name == anchor).Mobility = Mobility.NoEngine;
                var g = Planner.Plan(Mun, relays, S3());
                Assert.That(g.Verdict, Is.EqualTo(Verdict.Ok), anchor);
                Assert.That(g.Rows.Where(r => r.Status == RowStatus.OffPlane), Is.Empty, anchor);
                foreach (var r in g.Rows)
                    Assert.That(r.Plane, Is.EqualTo(PlaneOf(f, r.Input.Name)), anchor + ": " + r.Input.Name + " keeps its plane number");
                ExecuteAndCheck(g);
            }
        }

        /// <summary>The player moves a relay into another plane: the written formation is not kept, the relay is far from it.</summary>
        [Test]
        public void MovingARelayDropsTheWrittenFormation()
        {
            var f = Planner.Plan(Mun, TwoPlanes(), S());
            var fixedF = f.ToFixed();
            int other = 1 - PlaneOf(f, "A1");
            var s = S(x => x.Fixed = fixedF);
            s.PlaneOf["A1"] = other;
            var g = Planner.Plan(Mun, TwoPlanes(), s);
            Assert.That(g.FromFixed, Is.False);
            var a1 = g.Rows.Single(r => r.Input.Name == "A1");
            Assert.That(a1.Status, Is.EqualTo(RowStatus.OffPlane));
            Assert.That(a1.Plane, Is.EqualTo(other));
        }

        /// <summary>Review 2026-12-17: three polar planes 60° apart for two groups 90° apart — the far ones leave one by one, a group
        /// stays in the formation.</summary>
        [Test]
        public void TheFarLeaveOneByOne()
        {
            var f = Planner.Plan(Mun, TwoPlanes(), S(s => s.Planes = 3));
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.Rows.Count(r => r.Slot >= 0), Is.GreaterThanOrEqualTo(3));
        }

        /// <summary>A relay short of Δv in the other plane, off the ring the first anchor sets: no formation, both named.</summary>
        [Test]
        public void AShortRelayOffItsRingIsAnError()
        {
            var relays = TwoPlanes();
            relays.Single(r => r.Name == "A2").Mobility = Mobility.NoEngine;
            var b2 = relays.Single(r => r.Name == "B2");
            b2.Orbit = new Elements(700e3, 0, Kepler.Rad(89), Kepler.Rad(99), 0, 3.3, Now - 5000);
            b2.DvHave = 0.5;
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.AnchorsPhase));
            Assert.That(new[] { f.A, f.B }, Is.EquivalentTo(new[] { "A2", "B2" }));
            Assert.That(f.Rows.All(r => r.Burns.Count == 0));
        }

        [Test]
        public void SpacingAndShiftAreTheFieldsWhenGiven()
        {
            var f = Planner.Plan(Mun, TwoPlanes(), S(s => { s.PlaneSpacingDeg = 92; s.PlanePhaseDeg = 30; }));
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(AngleDiff(Kepler.Deg(f.Planes[1].Lan - f.Planes[0].Lan), 92), Is.LessThan(1e-6));
            var ring0 = f.Rows.Where(r => r.Plane == 0).Select(r => r.SlotPhaseDeg).ToList();
            foreach (double q in f.Rows.Where(r => r.Plane == 1).Select(r => r.SlotPhaseDeg))
                Assert.That(ring0.Min(p => AngleDiff(q - 30, p)), Is.LessThan(1e-6));
            // not polar: 360° / planes
            Assert.That(Planner.SpacingDeg(new Settings { Inclination = 45 }, 3), Is.EqualTo(120));
            Assert.That(Planner.SpacingDeg(new Settings { Inclination = 90 }, 3), Is.EqualTo(60));
        }

        [Test]
        public void UnevenPlanesAreCounted()
        {
            var relays = TwoPlanes().Where(r => r.Name != "B3").ToList();
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.Planes.Select(p => p.Count).OrderBy(x => x), Is.EqualTo(new[] { 2, 3 }));
            Assert.That(f.Planes.Single(p => p.Count == 2).MinGapDeg, Is.EqualTo(180).Within(1e-6));
            ExecuteAndCheck(f);
        }
    }
}
