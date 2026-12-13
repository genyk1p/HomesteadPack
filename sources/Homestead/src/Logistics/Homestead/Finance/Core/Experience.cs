using System;

namespace Homestead.Finance.Core
{
    /// <summary>
    /// Experience of parts (step 3 of the finance module, todo/finance-module-tz.md Ф-15, Ф-16; rules ФН32–ФН34, ФН40, ФН68).
    /// The price of a part is materials + work × multiplier; the multiplier falls with the pieces of the part already flown:
    /// floor + (start − floor) × exp(−n ÷ scale) — first price ×2, today's price as the limit. A piece is the share of work a
    /// copy carries: a copy in another configuration (TweakScale, a variant) counts its dry price ÷ the dry price of the part as
    /// configured, at most <see cref="FinanceModel.MaxPieceShare"/>. Pure: the game's side is Ships/ShipCopies.Experience.cs.
    /// </summary>
    public static class Experience
    {
        /// <summary>ФН32: the multiplier of work after <paramref name="pieces"/> pieces of the part have flown.</summary>
        public static double Multiplier(FinanceModel m, double pieces) =>
            m.ExpFloorMult + (m.ExpStartMult - m.ExpFloorMult) * Math.Exp(-Math.Max(0, pieces) / m.ExpScalePieces);

        /// <summary>Rules СЕР3 (круг «serial»): the multiplier of a launcher's work after <paramref name="units"/> built
        /// copies of it — floor + (1 − floor) × exp(−k ÷ scale): the first 1, then down to the floor.</summary>
        public static double Series(FinanceModel m, double units) =>
            m.SerialFloor + (1 - m.SerialFloor) * Math.Exp(-Math.Max(0, units) / m.SerialScaleUnits);

        /// <summary>ФН34: how much of a piece one copy is — its dry price ÷ one piece (a copy as the VAB places it; ShipCopies.SourceDry),
        /// in [0, max]. A part whose own dry price is not above zero counts a copy as a whole piece (Ф-15).</summary>
        public static double PieceShare(FinanceModel m, double copyDry, double sourceDry)
        {
            if (!(sourceDry > 0)) return Math.Min(1, m.MaxPieceShare);
            return Clamp(copyDry / sourceDry, m.MaxPieceShare);
        }

        /// <summary>The universal adapter (п. 43, Ф-15): the source configuration is the number ref_cost of its config, not the
        /// prefab. No ref_cost (≤ 0 or missing) — 0: no experience, the caller warns once.</summary>
        public static double AdapterPieceShare(FinanceModel m, double copyDry, double refCost) =>
            refCost > 0 ? Clamp(copyDry / refCost, m.MaxPieceShare) : 0;

        /// <summary>ФН40: the work in a copy — its work share × its dry price, never below zero.</summary>
        public static double Work(double laborShare, double dry) => laborShare * Math.Max(0, dry);

        /// <summary>ФН40, Ф-16: what the price module adds to a part in the editor — the markup of its work plus what lifts a
        /// dry price below zero to zero (a tank variant whose resources cost more than the tank: the game would sell it below
        /// its fuel).</summary>
        public static double ModuleCost(double laborShare, double dry, double mult) =>
            Work(laborShare, dry) * (mult - 1) + Math.Max(0, -dry);

        /// <summary>The markup of work alone of a copy (the model's «hole» of an item in a container, ФН68); the price module
        /// adds <see cref="ModuleCost"/> for a stored item as for an attached part (Ф-16а: the same formula, with the lift).</summary>
        public static double ItemMarkup(double laborShare, double itemDry, double mult) => Work(laborShare, itemDry) * (mult - 1);

        /// <summary>ФН34: the counter of a module of a colony is per part and recipe — a cheap recipe does not master a dear one.
        /// A part without recipes counts by its name.</summary>
        public static string Key(string partName, string recipe) =>
            string.IsNullOrEmpty(recipe) ? partName : partName + RecipeSeparator + recipe;

        /// <summary>Between a part name and a recipe in a counter key (no part name has it: names are letters, digits, «.», «-»).</summary>
        public const string RecipeSeparator = "@";

        static double Clamp(double share, double max) =>
            double.IsNaN(share) ? 0 : Math.Max(0, Math.Min(max, share));
    }
}
