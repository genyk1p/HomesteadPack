using System;
using System.Collections.Generic;
using LauncherRating.Core;
using NUnit.Framework;

namespace LauncherRating.Tests
{
    public class AscentTests
    {
        // JNSQ Kerbin: 1 600 km, 9.81 m/s² at the surface, sidereal day ≈ 12 h.
        static readonly World Kerbin = new World { Mu = 9.81 * 1.6e6 * 1.6e6, Radius = 1.6e6, RotationPeriod = 43200 };

        static Burn B(int stage, double m0, double m1, double thrust, double ispVac, double ispAsl) =>
            new Burn { Stage = stage, StartMass = m0, EndMass = m1, ThrustVac = thrust, IspVac = ispVac, IspAsl = ispAsl };

        [Test]
        public void IdealDeltaVOfJnsqKerbin()
        {
            // ≈ 3 850 m/s without losses (todo/launcher-rating-tz.md, «Расчёт»).
            Assert.That(Ascent.IdealDeltaV(Kerbin, 100000), Is.EqualTo(3846).Within(5));
        }

        [Test]
        public void VacuumStageMatchesRocketEquation()
        {
            var s = new Settings { PressureFade = 0 };
            var burns = new List<Burn> { B(1, 10, 5, 100, 300, 300) };
            Assert.That(Ascent.DeltaV(burns, 0, s, 9.81), Is.EqualTo(300 * Ascent.G0 * Math.Log(2)).Within(1e-6));
            Assert.That(Ascent.DeltaV(burns, 5, s, 9.81), Is.EqualTo(300 * Ascent.G0 * Math.Log(15.0 / 10)).Within(1e-6));
        }

        [Test]
        public void AirLowersTheFirstBurnOnly()
        {
            var s = new Settings { PressureFade = 400 };
            var vac = new Settings { PressureFade = 0 };
            var burns = new List<Burn> { B(2, 100, 40, 2000, 320, 280), B(1, 30, 10, 300, 340, 100) };
            var withAir = new List<StageResult>();
            var noAir = new List<StageResult>();
            Ascent.DeltaV(burns, 0, s, 9.81, withAir);
            Ascent.DeltaV(burns, 0, vac, 9.81, noAir);
            Assert.That(withAir[0].DeltaV, Is.LessThan(noAir[0].DeltaV - 30));
            // The upper stage ignites after ≈ 2 700 m/s: almost vacuum, despite its poor sea level Isp.
            Assert.That(withAir[1].DeltaV, Is.EqualTo(noAir[1].DeltaV).Within(noAir[1].DeltaV * 0.01));
            // Ignition thrust-to-weight: the first at sea level, the upper one in vacuum.
            Assert.That(withAir[0].Twr, Is.EqualTo(2000 * 280.0 / 320 / (100 * 9.81)).Within(1e-9));
            Assert.That(withAir[1].Twr, Is.EqualTo(300 / (30 * 9.81)).Within(0.01));
        }

        [Test]
        public void PayloadMeetsTheBudget()
        {
            var s = new Settings { Losses = 650, PressureFade = 400 };
            var burns = new List<Burn> { B(3, 500, 200, 9000, 330, 300), B(2, 150, 40, 1500, 350, 250), B(1, 30, 8, 250, 450, 200) };
            var r = Ascent.Rate(burns, Kerbin, s);
            Assert.That(r.Verdict, Is.EqualTo(Verdict.Lifts));
            Assert.That(r.LimitedByLiftoff, Is.False);
            Assert.That(Ascent.DeltaV(burns, r.Payload, s, Kerbin.SurfaceGravity), Is.EqualTo(r.Budget).Within(0.01));
            Assert.That(r.Tonnes, Is.EqualTo((int)Math.Floor(r.Payload)));
            Assert.That(r.Stages.Count, Is.EqualTo(3));
            Assert.That(r.Stages[0].Stage, Is.EqualTo(3));
        }

        [Test]
        public void LiftoffThrustCanHoldThePayload()
        {
            // Plenty of Δv, thrust for 1.2 g only up to 220 t in all.
            var s = new Settings { Losses = 650 };
            double thrustVac = 1.2 * 220 * Kerbin.SurfaceGravity;   // sea level = vacuum here
            var burns = new List<Burn> { B(2, 200, 80, thrustVac, 350, 350), B(1, 70, 5, 900, 450, 450) };
            var r = Ascent.Rate(burns, Kerbin, s);
            Assert.That(r.LimitedByLiftoff, Is.True);
            Assert.That(r.Payload, Is.EqualTo(20).Within(1e-6));
            Assert.That(r.Tonnes, Is.EqualTo(19).Or.EqualTo(20));
            Assert.That(r.LiftoffTwr, Is.GreaterThanOrEqualTo(1.2 - 1e-9));
        }

        [Test]
        public void VerdictsWithoutPayload()
        {
            var s = new Settings();
            Assert.That(Ascent.Rate(new List<Burn>(), Kerbin, s).Verdict, Is.EqualTo(Verdict.NoEngines));
            // A small stage: ≈ 2 000 m/s.
            Assert.That(Ascent.Rate(new List<Burn> { B(1, 10, 5, 300, 300, 280) }, Kerbin, s).Verdict, Is.EqualTo(Verdict.NoOrbit));
            // Enough Δv but thrust below the weight.
            var weak = Ascent.Rate(new List<Burn> { B(1, 100, 10, 500, 400, 400) }, Kerbin, s);
            Assert.That(weak.Verdict, Is.EqualTo(Verdict.WeakLiftoff));
        }

        [Test]
        public void UnderATonneIsRefused()
        {
            // the losses set so that the budget is the Δv with half a tonne on top
            var burns = new List<Burn> { B(2, 120, 50, 3000, 320, 290), B(1, 40, 6, 400, 450, 300) };
            var probe = new Settings { PressureFade = 400 };
            double dvHalf = Ascent.DeltaV(burns, 0.5, probe, Kerbin.SurfaceGravity);
            var s = new Settings { PressureFade = 400, Losses = dvHalf - Ascent.IdealDeltaV(Kerbin, 100000) };
            var r = Ascent.Rate(burns, Kerbin, s);
            Assert.That(r.Payload, Is.EqualTo(0.5).Within(1e-6));
            Assert.That(r.Tonnes, Is.EqualTo(0));
            Assert.That(r.Verdict, Is.EqualTo(Verdict.UnderTonne));
        }

        [Test]
        public void WeakUpperStageWarns()
        {
            var s = new Settings { Losses = 650 };
            var burns = new List<Burn> { B(2, 400, 120, 9000, 320, 290), B(1, 100, 20, 300, 450, 100) };
            var r = Ascent.Rate(burns, Kerbin, s);
            Assert.That(r.Verdict, Is.EqualTo(Verdict.Lifts));
            Assert.That(r.SteepStage, Is.EqualTo(1));
            Assert.That(r.SteepTwr, Is.LessThan(0.9));
        }

        [Test]
        public void TwoBurnsOfOneStageAddUp()
        {
            // Boosters with the core, then the core alone — one stock stage each, the first in two burns here.
            var s = new Settings { PressureFade = 0 };
            var burns = new List<Burn> { B(4, 300, 200, 6000, 300, 280), B(4, 200, 150, 2000, 320, 300), B(3, 100, 30, 1500, 330, 300) };
            var stages = new List<StageResult>();
            double all = Ascent.DeltaV(burns, 0, s, 9.81, stages);
            Assert.That(stages.Count, Is.EqualTo(2));
            Assert.That(stages[0].DeltaV, Is.EqualTo(300 * Ascent.G0 * Math.Log(1.5) + 320 * Ascent.G0 * Math.Log(200.0 / 150)).Within(1e-6));
            Assert.That(stages[0].DeltaV + stages[1].DeltaV, Is.EqualTo(all).Within(1e-9));
        }
    }

    public class NamingTests
    {
        [Test]
        public void TemplateByLanguage()
        {
            Assert.That(Naming.Base(90, true), Is.EqualTo("Ракетоноситель_90т"));
            Assert.That(Naming.Base(90, false), Is.EqualTo("Launcher_90t"));
        }

        [Test]
        public void VersionsAfterTheHighest()
        {
            string b = "Ракетоноситель_90т";
            Assert.That(Naming.Next(b, new string[0]), Is.EqualTo(b));
            Assert.That(Naming.Next(b, new[] { "Ракетоноситель_80т", "Launcher_90t" }), Is.EqualTo(b));
            Assert.That(Naming.Next(b, new[] { b }), Is.EqualTo(b + "_v2"));
            Assert.That(Naming.Next(b, new[] { b, b + "_v2" }), Is.EqualTo(b + "_v3"));
            // A deleted middle version is not reused; the case of letters does not matter; other suffixes are not versions.
            Assert.That(Naming.Next(b, new[] { b + "_v4" }), Is.EqualTo(b + "_v5"));
            Assert.That(Naming.Next(b, new[] { "ракетоноситель_90Т" }), Is.EqualTo(b + "_v2"));
            Assert.That(Naming.Next(b, new[] { b + "_vx", b + "_v2a", "Ракетоноситель_900т" }), Is.EqualTo(b));
        }

        [Test]
        public void DescriptionLine()
        {
            string ru = "Выводит 90 т на круговую 100 км (оценка 1-й год)";
            string en = "Lifts 85 t to a 100 km circular orbit (estimated Y1)";
            Assert.That(Naming.WithLine("", ru), Is.EqualTo(ru));
            Assert.That(Naming.WithLine(null, ru), Is.EqualTo(ru));
            Assert.That(Naming.WithLine("Мой носитель\n", ru), Is.EqualTo("Мой носитель\n" + ru));
            // The old line is replaced where it stood, also one of the other language; the player's text is kept.
            Assert.That(Naming.WithLine("Мой носитель\n" + en + "\nсерия 2", ru), Is.EqualTo("Мой носитель\n" + ru + "\nсерия 2"));
            Assert.That(Naming.WithLine("Выводит 80 т на круговую 100 км (оценка 0)\nВыводит 70 т на круговую 100 км", ru), Is.EqualTo(ru));
            // A line of the player's own that only starts alike is not touched.
            Assert.That(Naming.WithLine("Выводит из себя", ru), Is.EqualTo("Выводит из себя\n" + ru));
        }
    }
}
