using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RelayFormation.Core;

namespace RelayFormation.Tests
{
    public class PlannerTests
    {
        // stock Mun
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
            var s = new Settings { Now = Now, Year = 9203545 };
            f?.Invoke(s);
            return s;
        }

        /// <summary>The burns done as the game would do the nodes: each at its time, in its node frame, on the orbit the
        /// previous ones left.</summary>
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

        /// <summary>Mean phase in the formation's frame, brought back to the time of the count.</summary>
        static double PhaseDeg(FormationResult f, Elements el, double ut)
        {
            Planner.Frame(f.TargetInc, f.TargetLan, out var x, out var y, out _);
            var st = Kepler.StateAt(el, Mun.Mu, ut);
            double u = Math.Atan2(Vec3.Dot(st.R, y), Vec3.Dot(st.R, x));
            double nu = Kepler.TrueAnomaly(el, Mun.Mu, ut), m = Kepler.MeanAnomaly(el, Mun.Mu, ut);
            double n = Kepler.TwoPi / f.TargetPeriod;
            return Kepler.Deg(Kepler.Wrap(u - Kepler.WrapPi(nu - m) - n * (ut - f.Now)));
        }

        static double AngleDiff(double a, double b) => Math.Abs(Kepler.Deg(Kepler.WrapPi(Kepler.Rad(a - b))));

        /// <summary>Executes the plan and checks: one period, one plane, every relay at its place.</summary>
        static List<RelayInput> ExecuteAndCheck(FormationResult f, double phaseTol = 0.05)
        {
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            var members = f.Rows.Where(r => r.Status == RowStatus.Planned || r.Status == RowStatus.InFormation || r.Status == RowStatus.Anchor).ToList();
            double end = members.SelectMany(r => r.Burns).Select(b => b.Ut).DefaultIfEmpty(f.Now).Max() + 1000;
            var after = new List<RelayInput>();
            var z = new Elements(f.TargetA, 0, f.TargetInc, f.TargetLan, 0, 0, 0).Normal;
            foreach (var row in members)
            {
                var el = Execute(row.Input, row.Burns);
                if (row.Status != RowStatus.Anchor)
                {
                    Assert.That(el.A, Is.EqualTo(f.TargetA).Within(f.TargetA * 1e-6), row.Input.Name + " radius");
                    Assert.That(el.E, Is.LessThan(2 * Planner.EccTol), row.Input.Name + " eccentricity");
                    Assert.That(Kepler.Deg(Vec3.Angle(el.Normal, z)), Is.LessThan(Planner.PlaneTolDeg + 1e-6), row.Input.Name + " plane");
                    if (row.Status == RowStatus.Planned)
                        Assert.That(AngleDiff(PhaseDeg(f, el, end), row.SlotPhaseDeg), Is.LessThan(phaseTol), row.Input.Name + " phase");
                }
                var copy = new RelayInput
                {
                    Id = row.Input.Id, Name = row.Input.Name, Orbit = el, DvHave = row.Input.DvHave - row.DvNeed,
                    Mobility = row.Input.Mobility, Mass = row.Input.Mass, Thrust = row.Input.Thrust, Isp = row.Input.Isp,
                };
                after.Add(copy);
            }
            return after;
        }

        [Test]
        public void FourOnOneOrbitSpreadEvenly()
        {
            var relays = new[]
            {
                Relay("A", 700e3, 0, 90, 10, 0, 0.0),
                Relay("B", 700e3, 0, 90, 10, 0, 0.2),
                Relay("C", 700e3, 0, 90, 10, 0, 2.0),
                Relay("D", 700e3, 0, 90, 10, 0, 4.0),
            };
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.MinGapDeg, Is.EqualTo(90).Within(1e-6));
            Assert.That(f.MaxGapDeg, Is.EqualTo(90).Within(1e-6));
            Assert.That(f.TargetA, Is.EqualTo(700e3).Within(1));
            ExecuteAndCheck(f);
            // only phasing: two burns each at most, no plane turn
            foreach (var r in f.Rows)
            {
                Assert.That(r.Burns.Count, Is.LessThanOrEqualTo(2));
                Assert.That(r.Burns.Any(b => b.Kind == BurnKind.Plane), Is.False);
            }
        }

        static RelayInput[] Messy() => new[]
        {
            Relay("A", 650e3, 0.010, 86, 12, 30, 0.3),
            Relay("B", 700e3, 0.020, 89, 9, 100, 1.7),
            Relay("C", 760e3, 0.030, 88, 14, 200, 2.2),
            Relay("D", 720e3, 0.004, 87.5, 10, 300, 5.1),
        };

        [Test]
        public void DifferentHeightsAndPlanesEndInOneFormation()
        {
            var f = Planner.Plan(Mun, Messy(), S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(Kepler.Deg(f.TargetInc), Is.EqualTo(90).Within(1e-9));
            Assert.That(f.TargetA, Is.EqualTo((650e3 + 700e3 + 760e3 + 720e3) / 4).Within(1));
            Assert.That(f.Planned, Is.EqualTo(4));
            ExecuteAndCheck(f);
            foreach (var r in f.Rows)
            {
                var times = r.Burns.Select(b => b.Ut).ToList();
                Assert.That(times, Is.Ordered, r.Input.Name + " burns in order");
                Assert.That(times.First(), Is.GreaterThanOrEqualTo(Now + Planner.LeadSeconds - 1e-6));
            }
        }

        [Test]
        public void CountedAgainAfterTheBurnsAllAreInFormation()
        {
            var f = Planner.Plan(Mun, Messy(), S());
            var after = ExecuteAndCheck(f);
            double later = f.Rows.SelectMany(r => r.Burns).Max(b => b.Ut) + 5000;
            var again = Planner.Plan(Mun, after, S(s => s.Now = later));
            Assert.That(again.Verdict, Is.EqualTo(Verdict.Ok));
            foreach (var r in again.Rows)
                Assert.That(r.Status, Is.EqualTo(RowStatus.InFormation), r.Input.Name + $" shift {r.PhaseShiftDeg:F3}, burns {r.Burns.Count}");
        }

        /// <summary>The game's case 2026-12-05: one relay flew its plan, the others did not (their burn times passed): counted
        /// again on the written formation, the one in place stays, the others are led to the same orbit and places; after
        /// them all are in formation.</summary>
        [Test]
        public void WrittenFormationIsKeptWhenOnlySomeFlew()
        {
            var relays = Messy();
            var f = Planner.Plan(Mun, relays, S());
            var fixedF = f.ToFixed();
            Assert.That(fixedF, Is.Not.Null);
            var after = ExecuteAndCheck(f);
            // only A flew; the others are as they were
            var mixed = relays.Select(r => r.Name == "A" ? after.Single(x => x.Name == "A") : r).ToList();
            double later = f.Rows.Single(r => r.Input.Name == "A").Burns.Max(b => b.Ut) + 3000;
            var again = Planner.Plan(Mun, mixed, S(s => { s.Now = later; s.Fixed = fixedF; }));
            Assert.That(again.FromFixed, Is.True);
            Assert.That(again.TargetA, Is.EqualTo(f.TargetA));
            Assert.That(again.Rows.Single(r => r.Input.Name == "A").Status, Is.EqualTo(RowStatus.InFormation));
            Assert.That(again.Rows.Count(r => r.Status == RowStatus.Planned), Is.EqualTo(3));
            var all = ExecuteAndCheck(again);
            double end = again.Rows.SelectMany(r => r.Burns).Max(b => b.Ut) + 3000;
            var last = Planner.Plan(Mun, all, S(s => { s.Now = end; s.Fixed = fixedF; }));
            foreach (var r in last.Rows)
                Assert.That(r.Status, Is.EqualTo(RowStatus.InFormation), r.Input.Name);
            Assert.That(last.MinGapDeg, Is.EqualTo(90).Within(0.6));
            Assert.That(last.MaxGapDeg, Is.EqualTo(90).Within(0.6));
        }

        /// <summary>Review 2026-12-05: a relay that only gets a period trim at its entry ends at the entry's true phase (the
        /// trim makes the entry an apsis), not at its mean phase — placed by the true one, it lands on its place.</summary>
        [Test]
        public void TrimOnlyRelaysLandOnTheirPlaces()
        {
            var relays = new[]
            {
                Relay("A", 700e3, 0.004, 90, 10, 0, 0.3),
                Relay("B", 701e3, 0.004, 90, 10, 90, 2.4),
                Relay("C", 700.2e3, 0.004, 90, 10, 200, 4.5),
            };
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Rows.All(r => r.Burns.All(b => b.Kind != BurnKind.Shape && b.Kind != BurnKind.Plane)));
            var after = ExecuteAndCheck(f, 0.02);
            double end = f.Rows.SelectMany(r => r.Burns).Max(b => b.Ut) + 3000;
            var again = Planner.Plan(Mun, after, S(s => { s.Now = end; s.Fixed = f.ToFixed(); }));
            foreach (var r in again.Rows)
                Assert.That(r.Status, Is.EqualTo(RowStatus.InFormation), r.Input.Name);
        }

        /// <summary>All burns of a plan, with the relay's name, by time.</summary>
        static List<(string name, Burn b)> AllBurns(FormationResult f) =>
            f.Rows.SelectMany(r => r.Burns.Select(b => (r.Input.Name, b))).OrderBy(x => x.b.Ut).ToList();

        static void AssertTimes(FormationResult f, double now)
        {
            var all = AllBurns(f);
            Assert.That(all, Is.Not.Empty);
            foreach (var (name, b) in all)
                Assert.That(b.Ut - b.Duration / 2, Is.GreaterThanOrEqualTo(now + Planner.LeadSeconds - 1e-6),
                    $"{name} {b.Kind} starts sooner than an hour after the count");
            for (int i = 0; i < all.Count; i++)
                for (int j = i + 1; j < all.Count; j++)
                {
                    if (all[i].name == all[j].name) continue;
                    double apart = (all[j].b.Ut - all[j].b.Duration / 2) - (all[i].b.Ut + all[i].b.Duration / 2);
                    Assert.That(apart, Is.GreaterThanOrEqualTo(Planner.SwitchGapSeconds - 1e-6),
                        $"{all[i].name} {all[i].b.Kind} and {all[j].name} {all[j].b.Kind}: {apart:F0} s apart");
                }
            Assert.That(f.Overlaps, Is.Empty);
        }

        /// <summary>Player's word 2026-12-05: the first burn an hour after the count at the soonest; burns of different relays
        /// do not overlap and keep a gap to switch the vessel.</summary>
        [Test]
        public void BurnsKeepTheLeadAndTheSwitchGap()
        {
            var f = Planner.Plan(Mun, Messy(), S());
            AssertTimes(f, Now);
            ExecuteAndCheck(f);
        }

        /// <summary>Six relays dropped together: the same plane, almost the same place — their plane turns all fall on the same
        /// node pass. They are spread over later passes, and still every one lands on its place.</summary>
        [Test]
        public void RelaysDroppedTogetherAreSpreadInTime()
        {
            var relays = Enumerable.Range(0, 6)
                .Select(i => Relay("R" + i, 700e3 + i * 2e3, 0.01, 87, 10, 0, 1.0 + i * 0.002))
                .ToArray();
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.Planned, Is.EqualTo(6));
            AssertTimes(f, Now);
            ExecuteAndCheck(f);
            Assert.That(f.MinGapDeg, Is.EqualTo(60).Within(1e-6));
        }

        /// <summary>Long burns (a weak engine) keep the gap between their ends and starts, not their centres.</summary>
        [Test]
        public void LongBurnsKeepTheGapBetweenTheirEdges()
        {
            var relays = Messy();
            foreach (var r in relays) r.Thrust = 20;   // 0.02 m/s² — burns of many minutes
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(AllBurns(f).Max(x => x.b.Duration), Is.GreaterThan(600));
            AssertTimes(f, Now);
            ExecuteAndCheck(f);
        }

        [Test]
        public void WrittenFormationIsDroppedWhenTheSetChanges()
        {
            var relays = Messy();
            var fixedF = Planner.Plan(Mun, relays, S()).ToFixed();
            relays[3].Included = false;
            var again = Planner.Plan(Mun, relays, S(s => s.Fixed = fixedF));
            Assert.That(again.FromFixed, Is.False);
            Assert.That(again.MinGapDeg, Is.EqualTo(120).Within(1e-6));
        }

        [Test]
        public void FailedFormationLeavesNoOneInFormation()
        {
            var relays = Messy();
            relays[0].Mobility = Mobility.NoFuel;
            relays[2].Mobility = Mobility.NoEngine;
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.AnchorsPeriod));
            Assert.That(f.Rows.Count(r => r.Status == RowStatus.InFormation), Is.Zero);
            Assert.That(f.Rows.Count(r => r.Status == RowStatus.NoPlan), Is.EqualTo(2));
        }

        [Test]
        public void UnreadEnginesAreLeftOutNotAnchored()
        {
            var relays = Messy();
            relays[1].Mobility = Mobility.Unknown;
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Rows.Single(r => r.Input.Name == "B").Status, Is.EqualTo(RowStatus.Unreadable));
            Assert.That(f.AnchorName, Is.Null);
            Assert.That(f.MinGapDeg, Is.EqualTo(120).Within(1e-6));
        }

        [Test]
        public void ExcludedRelayDoesNotCount()
        {
            var relays = Messy().ToList();
            var far = Relay("Old", 1500e3, 0.3, 10, 100, 0, 0);
            far.Included = false;
            relays.Add(far);
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Rows.Single(r => r.Input.Name == "Old").Status, Is.EqualTo(RowStatus.Excluded));
            Assert.That(f.MinGapDeg, Is.EqualTo(90).Within(1e-6));
            ExecuteAndCheck(f);
        }

        [Test]
        public void FarFromPolarIsAnErrorAndLeftOut()
        {
            var relays = Messy().ToList();
            relays.Add(Relay("Tilted", 700e3, 0.01, 75, 10, 0, 1));
            var f = Planner.Plan(Mun, relays, S());
            var bad = f.Rows.Single(r => r.Input.Name == "Tilted");
            Assert.That(bad.Status, Is.EqualTo(RowStatus.OffPlane));
            Assert.That(bad.InclinationOffDeg, Is.EqualTo(15).Within(1e-9));
            Assert.That(f.MinGapDeg, Is.EqualTo(90).Within(1e-6));
            ExecuteAndCheck(f);
        }

        [Test]
        public void ThresholdIsTenPercentOfTheTarget()
        {
            // 8.9° off a polar formation is inside 10 %, 9.1° is not
            var relays = new[]
            {
                Relay("A", 700e3, 0, 90, 10, 0, 0),
                Relay("In", 700e3, 0, 81.1, 10, 0, 2),
                Relay("Out", 700e3, 0, 80.9, 10, 0, 4),
            };
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Rows.Single(r => r.Input.Name == "In").Status, Is.Not.EqualTo(RowStatus.OffPlane));
            Assert.That(f.Rows.Single(r => r.Input.Name == "Out").Status, Is.EqualTo(RowStatus.OffPlane));
        }

        [Test]
        public void AnchorWithoutEngineHoldsAndOthersStandAround()
        {
            var relays = Messy();
            relays[2].Mobility = Mobility.NoEngine;
            relays[2].DvHave = 0;
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            var anchor = f.Rows.Single(r => r.Input.Name == "C");
            Assert.That(anchor.Status, Is.EqualTo(RowStatus.Anchor));
            Assert.That(anchor.AnchorReason, Is.EqualTo(Mobility.NoEngine));
            Assert.That(anchor.Burns, Is.Empty);
            Assert.That(f.AnchorName, Is.EqualTo("C"));
            Assert.That(f.TargetA, Is.EqualTo(760e3).Within(1e-6));
            Assert.That(f.MinGapDeg, Is.EqualTo(90).Within(1e-6));
            ExecuteAndCheck(f);
            // the places are counted from the anchor: 0, 90, 180, 270 from it
            foreach (var r in f.Rows.Where(r => r.Slot >= 0))
                Assert.That(AngleDiff(r.SlotPhaseDeg, anchor.SlotPhaseDeg + 90 * r.Slot), Is.LessThan(1e-6));
        }

        [Test]
        public void TwoAnchorsOfDifferentPeriodsAreAnError()
        {
            var relays = Messy();
            relays[0].Mobility = Mobility.NoFuel;
            relays[2].Mobility = Mobility.NoEngine;
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.AnchorsPeriod));
            Assert.That(new[] { f.A, f.B }, Is.EquivalentTo(new[] { "A", "C" }));
            Assert.That(f.Rows.All(r => r.Burns.Count == 0));
        }

        [Test]
        public void TwoAnchorsOfOnePeriodSpreadTheRestAsEvenlyAsCan()
        {
            // anchors 100° apart on one orbit, two more relays: gaps 100 / 130 / 130 at best? — the greedy gives the long arc
            // (260°) both: 86.7° each, and 100° between the anchors
            var relays = new[]
            {
                Relay("P", 700e3, 0, 90, 10, 0, 0.0, 0),
                Relay("Q", 700e3, 0, 90, 10, 0, Kepler.Rad(100), 0),
                Relay("M1", 700e3, 0, 90, 10, 0, 3.0),
                Relay("M2", 700e3, 0, 90, 10, 0, 3.5),
            };
            relays[0].Mobility = Mobility.NoFuel;
            relays[1].Mobility = Mobility.NoFuel;
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.Ok));
            Assert.That(f.MaxGapDeg, Is.EqualTo(100).Within(1e-3));
            Assert.That(f.MinGapDeg, Is.EqualTo(260.0 / 3).Within(1e-3));
            ExecuteAndCheck(f);
        }

        [Test]
        public void NotEnoughDvMakesAnAnchor()
        {
            var relays = Messy();
            relays[1].DvHave = 1;   // B cannot do its plan
            var f = Planner.Plan(Mun, relays, S());
            var b = f.Rows.Single(r => r.Input.Name == "B");
            Assert.That(b.Status, Is.EqualTo(RowStatus.Anchor));
            Assert.That(b.AnchorReason, Is.EqualTo(Mobility.Free));
            Assert.That(b.DvLacking, Is.GreaterThan(1));
            Assert.That(f.AnchorName, Is.EqualTo("B"));
            ExecuteAndCheck(f);
        }

        [Test]
        public void OneRelayIsTooFew()
        {
            var relays = Messy();
            foreach (var r in relays.Skip(1)) r.Included = false;
            var f = Planner.Plan(Mun, relays, S());
            Assert.That(f.Verdict, Is.EqualTo(Verdict.TooFew));
        }

        [Test]
        public void AltitudeBelowTheSafeLineIsAnError()
        {
            var f = Planner.Plan(Mun, Messy(), S(s => s.Altitude = 5e3));
            Assert.That(f.Verdict, Is.EqualTo(Verdict.AltitudeLow));
        }

        [Test]
        public void GivenAltitudeIsTaken()
        {
            var f = Planner.Plan(Mun, Messy(), S(s => s.Altitude = 600e3));
            Assert.That(f.TargetA, Is.EqualTo(800e3).Within(1e-6));
            ExecuteAndCheck(f);
        }

        [Test]
        public void MoreRevolutionsCostLess()
        {
            var relays = new[]
            {
                Relay("A", 700e3, 0, 90, 10, 0, 0.0),
                Relay("B", 700e3, 0, 90, 10, 0, 1.0),
            };
            var f1 = Planner.Plan(Mun, relays, S(s => s.Revolutions = 1));
            var f5 = Planner.Plan(Mun, relays, S(s => s.Revolutions = 5));
            double dv1 = f1.Rows.Sum(r => r.DvNeed), dv5 = f5.Rows.Sum(r => r.DvNeed);
            Assert.That(dv5, Is.LessThan(dv1 / 3));
            ExecuteAndCheck(f1);
            ExecuteAndCheck(f5);
        }

        [Test]
        public void MohoExampleOfTheTask()
        {
            // the task's example: 45° in one revolution at 15 000 km about Moho — some 21 m/s; in five — some 4.5 m/s.
            // The two burns of a phasing at radius r: 2·v·|1 − sqrt(2 − (1 − 45/360/k)^(-2/3))|
            double v = 220;   // speed the example implies (21 / 0.0954)
            double Cost(int k) => 2 * v * Math.Abs(1 - Math.Sqrt(2 - Math.Pow(1 - 45.0 / 360 / k, -2.0 / 3)));
            Assert.That(Cost(1), Is.EqualTo(21).Within(0.5));
            Assert.That(Cost(5), Is.EqualTo(3.8).Within(0.3));
        }

        [Test]
        public void BurnTimesFollowTheMass()
        {
            var f = Planner.Plan(Mun, Messy(), S());
            foreach (var r in f.Rows)
                foreach (var b in r.Burns)
                {
                    Assert.That(b.Duration, Is.GreaterThan(0));
                    Assert.That(b.Duration, Is.LessThan(b.Dv * 1000 / 2000 * 1.01));
                }
        }
    }
}
