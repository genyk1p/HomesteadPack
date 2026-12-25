using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance.Core;
using Homestead.UI.Core;

namespace Homestead.Help.Core
{
    /// <summary>What the numbers of the pages are read from, filled by the game's side (Help/HelpWindow) from the mod's own rules. Null or NaN — not there now.</summary>
    public sealed class HelpSources
    {
        public FinanceModel Finance;
        /// <summary>The setting «Нужное покрытие скана», %.</summary>
        public double? BaseScan;
        public double? SurveyHours, CampT, SlabDays, LineKW, NeedsFirst, SettlementKm, YardT, RoadKm, GuestRest;
    }

    /// <summary>The numbers a page may name, «{payday_days}»: each is taken where the mod itself takes it, none is written in a page or here.</summary>
    public static class HelpNumbers
    {
        static readonly Dictionary<string, Func<HelpSources, double?>> Table = new Dictionary<string, Func<HelpSources, double?>>(StringComparer.Ordinal)
        {
            { "payday_days", s => s.Finance?.MonthDays },
            { "base_income", s => s.Finance?.BaseIncome },
            { "grace_income", s => s.Finance?.BaseIncomeStart },
            { "grace_paydays", s => s.Finance?.BaseIncomeStartPaydays },
            { "rep_decay", s => s.Finance?.RepDecay * 100 },
            { "contract_rep", s => s.Finance?.ContractFundsPerRep },
            { "death_rep", s => s.Finance?.DeadKerbalRepPercent },
            { "ramp_months", s => s.Finance?.RampHalfMonths },
            { "flown_back", s => s.Finance?.FlownRefundShare * 100 },
            { "launch_base", s => s.Finance?.LaunchVabBase },
            { "launch_per_t", s => s.Finance?.LaunchVabPerTonne },
            { "plane_base", s => s.Finance?.LaunchSphBase },
            { "plane_per_t", s => s.Finance?.LaunchSphPerTonne },
            { "depot_funds", s => s.Finance?.DepotFirst.Funds },
            { "depot_rep", s => s.Finance?.DepotFirst.Rep },
            { "settle_rep", s => s.Finance?.SettleRepPerName },
            { "colony_share", s => s.Finance?.PayoutShare * 100 },
            { "comm_1", s => s.Finance?.Comm.Level1Share * 100 },
            { "comm_2", s => s.Finance?.Comm.Level2Share * 100 },
            { "scan", s => s.Finance?.ScanMilestoneCoverage },
            { "site/scan", s => s.BaseScan },   // the page about the place of a base: the setting, not the milestones' share
            { "survey_hours", s => s.SurveyHours },
            { "camp_t", s => s.CampT },
            { "slab_days", s => s.SlabDays },
            { "line_kw", s => s.LineKW },
            { "needs_1", s => s.NeedsFirst },
            { "settle_km", s => s.SettlementKm },
            { "yard_t", s => s.YardT },
            { "road_km", s => s.RoadKm },
            { "guest_rest", s => s.GuestRest },
        };

        public static bool Knows(string name) => Table.ContainsKey(name);

        /// <summary>The number <paramref name="name"/> on the page <paramref name="page"/> («part/page»): thousands split, no zeros after the point; null — unknown or not there now.</summary>
        public static string Text(string page, string name, HelpSources from, bool ru)
        {
            string id = (page ?? "").Split('/').Last();
            if (!Table.TryGetValue(id + "/" + name, out var of) && !Table.TryGetValue(name, out of)) return null;
            if (!(of(from) is double v) || double.IsNaN(v) || double.IsInfinity(v)) return null;
            int decimals = 0;
            while (decimals < 2 && Math.Abs(v - Math.Round(v, decimals)) > 1e-6) decimals++;
            return NumberFormat.Number(v, decimals, ru);
        }
    }
}
