using System;
using System.Collections.Generic;
using System.Globalization;

namespace Homestead.Supply.Core
{
    /// <summary>One supply of a depot on Kerbin's surface (В7): so many steps of a resource a day come into its stream.</summary>
    public sealed class SupplyLine
    {
        public string Body, Biome, Resource;
        /// <summary>Steps a day (the depot's whole numbers), above 0.</summary>
        public int Steps;

        public string DepotKey => Body + ":" + Biome;
    }

    /// <summary>Why a supply cannot change as asked (<see cref="SupplyMath.Check"/>).</summary>
    public enum SupplyRefusal
    {
        None,
        /// <summary>The depot is not on Kerbin's surface (R5B-1: an orbit of Kerbin would skip the launch fee).</summary>
        NotHomeSurface,
        /// <summary>The resource is not in the supply list (Supply.cfg) or the game has no price or step for it.</summary>
        NotSold,
        /// <summary>The amount is not a number of steps the depot can take (below 0, above int).</summary>
        BadAmount,
        /// <summary>Nothing changes.</summary>
        Same,
    }

    /// <summary>
    /// The numbers of the supply by Kerbin (ECONOMY.md section 3 «Поставка по цене VAB»; В1, В7; Y-14, Y-17): a supply is a
    /// stream of whole steps a day into a depot on Kerbin's surface; it costs the resource's price of a step (unitCost × units
    /// of the game in a step) × steps a day, booked as a colony line of the month (an integral over time: the numbers stand
    /// between two bookings, every change books first). Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class SupplyMath
    {
        /// <summary>Steps a day for <paramref name="tonnesPerDay"/> of a resource whose step weighs <paramref name="stepKg"/>:
        /// the nearest whole number (0,0004 t of a 1 kg step is 0 steps), -1 — not a number, below 0 or above int.</summary>
        public static int Steps(double tonnesPerDay, double stepKg)
        {
            if (double.IsNaN(tonnesPerDay) || double.IsInfinity(tonnesPerDay) || tonnesPerDay < 0 || !(stepKg > 0) || double.IsInfinity(stepKg))
                return -1;
            double steps = Math.Round(tonnesPerDay * 1000 / stepKg, MidpointRounding.AwayFromZero);
            return steps > int.MaxValue ? -1 : (int)steps;
        }

        /// <summary>Tonnes a day of <paramref name="steps"/> steps of <paramref name="stepKg"/> kg.</summary>
        public static double Tonnes(int steps, double stepKg) => Math.Max(0, steps) * stepKg / 1000;

        /// <summary>Funds a day of all <paramref name="lines"/>: steps × the price of a step. A line whose price is unknown
        /// (<paramref name="pricePerStep"/> null: the resource left the game) costs nothing while its stream stays in the depot:
        /// the caller logs it.</summary>
        public static double FundsPerDay(IEnumerable<SupplyLine> lines, Func<string, double?> pricePerStep)
        {
            double sum = 0;
            if (lines == null) return 0;
            foreach (var l in lines)
            {
                if (l == null || l.Steps <= 0) continue;
                double? p = pricePerStep(l.Resource);
                if (p.HasValue && p.Value > 0 && !double.IsInfinity(p.Value))
                    sum += l.Steps * p.Value;
            }
            return sum;
        }

        /// <summary>Funds of <paramref name="fundsPerDay"/> from <paramref name="from"/> to <paramref name="to"/> (UT, s) at
        /// <paramref name="daySeconds"/> a day; 0 when the span is not a positive finite one.</summary>
        public static double Owed(double fundsPerDay, double from, double to, double daySeconds)
        {
            if (!(fundsPerDay > 0) || double.IsInfinity(fundsPerDay) || !(daySeconds > 0)) return 0;
            if (double.IsNaN(from) || double.IsNaN(to) || double.IsInfinity(from) || double.IsInfinity(to) || to <= from) return 0;
            return fundsPerDay * (to - from) / daySeconds;
        }

        /// <summary>
        /// May the supply of <paramref name="resource"/> go from <paramref name="had"/> to <paramref name="want"/> steps a day? In
        /// this order: the amount is a number of steps; nothing changes; the depot is on Kerbin's surface (a supply is lowered or
        /// removed anywhere — an old one of a depot that is no longer counted as home could not be undone otherwise); the
        /// resource is sold (lowering one no longer sold is allowed for the same reason). The money (В3, В4) and the depot's
        /// balance (a lowered stream must not leave a consumer short) are the caller's: they need the game.
        /// </summary>
        public static SupplyRefusal Check(int had, int want, bool homeSurface, bool sold)
        {
            if (want < 0) return SupplyRefusal.BadAmount;
            if (want == had) return SupplyRefusal.Same;
            if (want < had) return SupplyRefusal.None;
            if (!homeSurface) return SupplyRefusal.NotHomeSurface;
            if (!sold) return SupplyRefusal.NotSold;
            return SupplyRefusal.None;
        }

        /// <summary>A saved line «body», «biome», «resource», «steps» — null when a value is missing or not a whole number above 0.</summary>
        public static SupplyLine Read(string body, string biome, string resource, string steps)
        {
            if (string.IsNullOrEmpty(body) || string.IsNullOrEmpty(biome) || string.IsNullOrEmpty(resource)) return null;
            if (!int.TryParse(steps, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n <= 0) return null;
            return new SupplyLine { Body = body, Biome = biome, Resource = resource, Steps = n };
        }
    }
}
