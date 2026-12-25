using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;

// Pure numbers of Kerbin's contracts for rare goods (todo/contracts-tz.md; rules_contracts.txt ЗК1–ЗК24). No KSP or Unity types in this folder: compiled
// into Homestead.Tests too. The namespace is not Homestead.Contracts: the stock game has a namespace Contracts that other files of the mod use.
namespace Homestead.Exports.Core
{
    /// <summary>A good Kerbin buys by a standing contract (ЗК7, ЗК8): its curve of the pay and its stage.</summary>
    public sealed class Good
    {
        public string Resource;
        /// <summary>Funds for the first kilogram (the market price × the multiplier of the contracts).</summary>
        public double FirstPrice;
        /// <summary>The most the good pays a month, whatever the stream; never shown to the player (ЗК2, ЗК22).</summary>
        public double Shelf;
        /// <summary>Steps of the resource a day in a stage: what a contract grows and is limited by; a rest below a stage is taken too.</summary>
        public int StageSteps;
        /// <summary>Kilograms of a step (Economy/Units.cfg): set by the game's side after the reading.</summary>
        public double StepKg;
        /// <summary>Other resources that are the same good: resource -> kg of the good in a kg of it (ЗК21; none yet).</summary>
        public readonly Dictionary<string, double> Same = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Kilograms a month at which half of the shelf is paid (and the price is half of the first).</summary>
        public double HalfKg => Shelf / FirstPrice;
    }

    /// <summary>The node HOMESTEAD_CONTRACTS (GameData/Homestead/Economy/Contracts.cfg, tools/gen_contracts.py).</summary>
    public static class GoodsTable
    {
        public const string NodeName = "HOMESTEAD_CONTRACTS";

        static FormatException Bad(string what) => new FormatException($"{NodeName}: {what}");

        static double Number(RawNode n, string key, string where)
        {
            if (!double.TryParse(n.Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !(v > 0) || double.IsInfinity(v))
                throw Bad($"{where}: {key} «{n.Get(key)}» is not a number above 0");
            return v;
        }

        /// <summary>Reads the node; throws FormatException with what is wrong.</summary>
        public static List<Good> Parse(RawNode n)
        {
            if (n == null) throw new FormatException($"no {NodeName} node");
            var goods = new List<Good>();
            foreach (var g in n.All("GOOD"))
            {
                var good = new Good { Resource = g.Get("resource") };
                string where = "GOOD " + good.Resource;
                if (string.IsNullOrEmpty(good.Resource) || goods.Any(o => o.Resource == good.Resource)) throw Bad($"{where}: no name, or twice");
                good.FirstPrice = Number(g, "firstPrice", where);
                good.Shelf = Number(g, "shelf", where);
                if (!int.TryParse(g.Get("stageSteps"), NumberStyles.Integer, CultureInfo.InvariantCulture, out good.StageSteps) || good.StageSteps < 1)
                    throw Bad($"{where}: stageSteps «{g.Get("stageSteps")}» is not a whole number above 0");
                var same = (g.Get("same") ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                if (same.Length % 2 != 0) throw Bad($"{where}: same «{g.Get("same")}» is not «resource,share,…»");
                for (int i = 0; i < same.Length; i += 2)
                {
                    if (!double.TryParse(same[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double share) || !(share > 0 && share <= 1) || good.Same.ContainsKey(same[i]))
                        throw Bad($"{where}: same «{g.Get("same")}»");
                    good.Same[same[i]] = share;
                }
                goods.Add(good);
            }
            if (goods.Count == 0) throw Bad("no GOOD");
            return goods;
        }
    }

    /// <summary>Why a contract cannot be signed as asked (<see cref="ExportMath.Check"/>).</summary>
    public enum ExportRefusal
    {
        None,
        /// <summary>Not a number of steps above 0.</summary>
        BadAmount,
        /// <summary>The resource is no good of the contracts, or the game has no step for it.</summary>
        NotBought,
        /// <summary>The base is not on Kerbin's surface (ЗК16: the cargo is handed over where it came to).</summary>
        NotHomeSurface,
        /// <summary>More than the base has free of it.</summary>
        NotFree,
        /// <summary>More than pays for its way (ЗК9).</summary>
        Loss,
    }

    /// <summary>
    /// The pay of the contracts (ЗК7): shelf × kg ÷ (kg + shelf ÷ first price), kg a month of ALL the contracts of the good — one curve for every base and every place
    /// of mining (ЗК11). The more is brought, the less a kilogram pays, and the whole pay still grows.
    /// </summary>
    public static class ExportMath
    {
        /// <summary>Funds a month for <paramref name="kgMonth"/> kilograms a month.</summary>
        public static double Pay(Good g, double kgMonth) => kgMonth > 0 ? g.Shelf * kgMonth / (kgMonth + g.HalfKg) : 0;

        /// <summary>Kilograms a month of a stream of steps a day.</summary>
        public static double Kg(Good g, double steps, double monthDays) => Math.Max(0, steps) * g.StepKg * monthDays;

        /// <summary>Funds a month for a stream of <paramref name="steps"/> a day.</summary>
        public static double PaySteps(Good g, double steps, double monthDays) => Pay(g, Kg(g, steps, monthDays));

        /// <summary>What <paramref name="add"/> steps a day more bring on top of <paramref name="have"/>, funds a month: a stage, all that is free, or the output of one
        /// more module (ЗК22, the main number). Counted whole, not as a difference of two large pays.</summary>
        public static double Gain(Good g, double have, double add, double monthDays)
        {
            double a = Kg(g, have, monthDays), b = Kg(g, Math.Max(0, have) + Math.Max(0, add), monthDays), h = g.HalfKg;
            return g.Shelf * h * (b - a) / ((a + h) * (b + h));
        }

        /// <summary>The price of a kilogram now, of the first one: 1 — nothing signed.</summary>
        public static double PriceShare(Good g, double steps, double monthDays) => 1 / (1 + Kg(g, steps, monthDays) / g.HalfKg);

        /// <summary>
        /// ЗК9: how many of the <paramref name="free"/> steps may be signed on top of <paramref name="have"/>: whole stages while a stage brings no less than its way
        /// costs (<paramref name="fundsPerKg"/>, 0 — it came by a road), then the rest below a stage by the same rule. A stage never brings more than the one before it,
        /// so the last good one is searched for by halves.
        /// </summary>
        public static int Limit(Good g, int have, int free, double fundsPerKg, double monthDays)
        {
            if (free <= 0) return 0;
            if (!(fundsPerKg > 0)) return free;
            bool Pays(int before, int piece) => Gain(g, (double)have + before, piece, monthDays) >= Kg(g, piece, monthDays) * fundsPerKg;
            int stages = free / g.StageSteps, low = 0, high = stages;
            while (low < high)
            {
                int mid = low + (high - low + 1) / 2;
                if (Pays((mid - 1) * g.StageSteps, g.StageSteps)) low = mid;
                else high = mid - 1;
            }
            int took = low * g.StageSteps, rest = free - took;
            return low == stages && rest > 0 && Pays(took, rest) ? free : took;
        }

        /// <summary>May <paramref name="add"/> steps a day be signed? Only up: a contract never goes down (ЗК10). The stream itself is the depot's.</summary>
        public static ExportRefusal Check(int add, bool bought, bool homeSurface, int free, int limit)
        {
            if (!bought) return ExportRefusal.NotBought;
            if (!homeSurface) return ExportRefusal.NotHomeSurface;
            if (add <= 0) return ExportRefusal.BadAmount;
            if (add > free) return ExportRefusal.NotFree;
            return add > limit ? ExportRefusal.Loss : ExportRefusal.None;
        }
    }
}
