using System;
using System.Collections.Generic;

namespace Homestead.Weather.Core
{
    /// <summary>Kerbalism's storm settings of the game (PreferencesRadiation): what the numbers below are counted from.</summary>
    public sealed class StormSettings
    {
        /// <summary>stormFrequency — the chance of a storm at a check, times the activity.</summary>
        public double Frequency;
        /// <summary>stormDurationHours — the average storm, h (it also sets how often a check comes).</summary>
        public double AvgHours;
        /// <summary>stormRadiation, rad/h — a storm's strength at activity 1, in the sun, without shielding.</summary>
        public double RadiationPerHour;
        /// <summary>shieldingEfficiency — what a habitat's full shielding takes off (0.9 — nine tenths).</summary>
        public double ShieldingEfficiency;
    }

    /// <summary>What a storm means at one activity (Kerbalism's Storm.CreateStorm and RadiationStrength, in the sun).</summary>
    public struct StormStats
    {
        /// <summary>The chance of a storm at a check (0..1).</summary>
        public double Chance;
        /// <summary>A check comes every <see cref="CheckMinHours"/> … <see cref="CheckMaxHours"/> h.</summary>
        public double CheckMinHours, CheckMaxHours;
        public double DurationHours;
        /// <summary>rad/h without shielding and with the habitat's full shielding.</summary>
        public double Strength, StrengthShielded;
        /// <summary>rad for one whole storm in the sun, without shielding and with full shielding.</summary>
        public double Dose, DoseShielded;
    }

    /// <summary>A stretch of the forecast: its start and end (UT), its mean activity and what a storm means at it.</summary>
    public struct WeatherPeriod
    {
        public double From, To, Activity;
        public StormStats Storm;
        /// <summary>The mean activity below <see cref="SpaceWeatherRules.QuietActivity"/>.</summary>
        public bool Quiet;
    }

    /// <summary>
    /// The star's cycle and its storms for planning (todo/space-weather-tz.md): Kerbalism's own formulas — RadiationBody.SolarActivity,
    /// Storm.CreateStorm (a check every 5–6 average storms, a storm with activity × stormFrequency, lasting avg/2 + avg × activity × 2,
    /// shorter by AU ÷ the distance to the star), Storm.RadiationStrength (stormRadiation × (unclamped activity / 2 + 0.5) in the sun),
    /// Radiation.ShieldingEfficiency (full shielding takes off shieldingEfficiency). Only chances and means: Kerbalism draws the
    /// storms at random, nothing here guesses its draw. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class SpaceWeatherRules
    {
        /// <summary>A period whose mean activity is below this is «quiet» (decided by the developer: about half of the cycle — 9 of its 19
        /// quarters of a year).</summary>
        public const double QuietActivity = 0.4;

        static double Turns(double ut, double cycle, double offset) => (offset + ut) / cycle;

        /// <summary>Kerbalism's activity at <paramref name="ut"/>: (−cos θ + sin 75θ / 5 + 0.9) / 2, θ = (offset + UT) / cycle × 2π;
        /// clamped to 0..1 as its body window shows it (unclamped — the storm's strength). 0 without a cycle.</summary>
        public static double Activity(double ut, double cycle, double offset, bool clamp = true)
        {
            if (!(cycle > 0)) return 0;
            double th = Turns(ut, cycle, offset) * 2 * Math.PI;
            double a = (-Math.Cos(th) + Math.Sin(th * 75) / 5 + 0.9) / 2;
            return clamp ? Clamp01(a) : a;
        }

        /// <summary>The cycle's slow wave is rising at <paramref name="ut"/> (the fast one, ±0.1 every cycle/75, left out).</summary>
        public static bool Rising(double ut, double cycle, double offset) =>
            cycle > 0 && Math.Sin(Turns(ut, cycle, offset) * 2 * Math.PI) > 0;

        /// <summary>The next peak of the slow wave after <paramref name="ut"/> (−cos θ = 1: θ = π + 2πn).</summary>
        public static double NextPeak(double ut, double cycle, double offset)
        {
            double t = Turns(ut, cycle, offset);
            double n = Math.Floor(t - 0.5) + 1;
            return (n + 0.5) * cycle - offset;
        }

        /// <summary>The next minimum of the slow wave after <paramref name="ut"/> (θ = 2πn).</summary>
        public static double NextMinimum(double ut, double cycle, double offset)
        {
            double n = Math.Floor(Turns(ut, cycle, offset)) + 1;
            return n * cycle - offset;
        }

        /// <summary>The mean of Kerbalism's activity over [<paramref name="from"/>, <paramref name="to"/>) — clamped (the chance, the
        /// duration) or not (the strength): the fast wave averaged out (<paramref name="samples"/> points).</summary>
        public static double MeanActivity(double from, double to, double cycle, double offset, int samples = 96, bool clamp = true)
        {
            if (!(to > from) || samples < 1) return Activity(from, cycle, offset, clamp);
            double sum = 0;
            for (int i = 0; i < samples; i++)
                sum += Activity(from + (to - from) * (i + 0.5) / samples, cycle, offset, clamp);
            return sum / samples;
        }

        /// <summary>What a storm means at <paramref name="activity"/> (clamped; <paramref name="unclamped"/> — for the strength, as
        /// Kerbalism has it) at <paramref name="distanceRatio"/> = AU ÷ the distance to the star (1 at the home planet).</summary>
        public static StormStats Storm(double activity, double unclamped, StormSettings s, double distanceRatio = 1)
        {
            double a = Clamp01(activity);
            double ratio = distanceRatio > 0 ? distanceRatio : 1;
            var st = new StormStats
            {
                Chance = Clamp01(a * s.Frequency),
                CheckMinHours = 5 * s.AvgHours,
                CheckMaxHours = 6 * s.AvgHours,
                DurationHours = (s.AvgHours / 2 + s.AvgHours * a * 2) / ratio,
                Strength = s.RadiationPerHour * (unclamped / 2 + 0.5),
            };
            st.StrengthShielded = st.Strength * (1 - Clamp01(s.ShieldingEfficiency));
            st.Dose = st.Strength * st.DurationHours;
            st.DoseShielded = st.StrengthShielded * st.DurationHours;
            return st;
        }

        /// <summary>The forecast from <paramref name="now"/> over one whole cycle in stretches of <paramref name="period"/> s: each with
        /// its mean activity (the fast wave averaged) and the storm at it. Empty without a cycle or a period.</summary>
        public static List<WeatherPeriod> Forecast(double now, double cycle, double offset, double period, StormSettings s)
        {
            var list = new List<WeatherPeriod>();
            if (!(cycle > 0) || !(period > 0)) return list;
            int n = (int)Math.Ceiling(cycle / period);
            for (int i = 0; i < n && i < 400; i++)
            {
                double from = now + i * period, to = Math.Min(now + (i + 1) * period, now + cycle);
                double mean = MeanActivity(from, to, cycle, offset);
                double raw = MeanActivity(from, to, cycle, offset, 96, false);
                list.Add(new WeatherPeriod
                {
                    From = from, To = to, Activity = mean, Storm = Storm(mean, raw, s), Quiet = mean < QuietActivity,
                });
            }
            return list;
        }

        static double Clamp01(double x) => x < 0 ? 0 : x > 1 ? 1 : double.IsNaN(x) ? 0 : x;
    }
}
