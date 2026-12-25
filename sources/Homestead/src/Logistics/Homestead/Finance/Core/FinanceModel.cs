using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Colonies.Core;
using Homestead.Milestones.Core;

// Pure logic of the finance module (todo/finance-module-tz.md, step 1; rules — tools/wolf_economy/economy/rules_finance.txt,
// ФН1–ФН30). No KSP or Unity types here: these files are also compiled into Homestead.Tests and tested without the game.
namespace Homestead.Finance.Core
{
    /// <summary>
    /// A config node without KSP: values and child nodes, in file order. The game fills it from KSP's ConfigNode, the tests
    /// from the generated GameData/Homestead/Finance/Model.cfg, so the same model numbers reach both.
    /// </summary>
    public sealed class RawNode
    {
        public readonly List<KeyValuePair<string, string>> Values = new List<KeyValuePair<string, string>>();
        public readonly List<KeyValuePair<string, RawNode>> Nodes = new List<KeyValuePair<string, RawNode>>();

        public string Get(string key) => Values.FirstOrDefault(v => v.Key == key).Value;
        public IEnumerable<RawNode> All(string name) => Nodes.Where(n => n.Key == name).Select(n => n.Value);
    }

    /// <summary>The three departments (ФН5). The numeric order is the order of arrays indexed by department.</summary>
    public enum Dept
    {
        Ship = 0,
        Science = 1,
        Construction = 2,
    }

    public static class Depts
    {
        public static readonly Dept[] All = { Dept.Ship, Dept.Science, Dept.Construction };

        /// <summary>ФН17: when money runs out the sums are cut in this order — construction, then science, then ships.</summary>
        public static readonly Dept[] CutOrder = { Dept.Construction, Dept.Science, Dept.Ship };

        public static string Id(Dept d) => d == Dept.Ship ? "ship" : d == Dept.Science ? "science" : "construction";
    }

    /// <summary>Numbers of one department, balance.toml [finance_departments.&lt;id&gt;].</summary>
    public sealed class DeptModel
    {
        public Dept Kind;
        /// <summary>Funds per month for one point of output at a sum not above the norm (ФН6, ФН7).</summary>
        public double PointPrice;
        /// <summary>Normal output by building level, level 1 first (ФН7).</summary>
        public double[] NormPoints;
        /// <summary>Duty shift: output on top of the paid one, never cut (ФН10).</summary>
        public double BasePoints;
        /// <summary>Lower bound of growth, points per month (ФН8): 0 since Ф36 (economy round «ramp»), the key is kept for the
        /// model file; the code's lower-bound branches (Department.cs) work only for a model with it above 0.</summary>
        public double MinGrowth;

        /// <summary>Normal output at a building level; a level beyond the table takes its last row.</summary>
        public double NormAt(int level) => NormPoints[Math.Max(1, Math.Min(level, NormPoints.Length)) - 1];

        public double NormSumAt(int level) => NormAt(level) * PointPrice;
    }

    /// <summary>
    /// The economy model's numbers for the finance module, as tools/gen_finance.py writes them into
    /// GameData/Homestead/Finance/Model.cfg (node HOMESTEAD_FINANCE_MODEL). Parse throws on a missing, unreadable or senseless
    /// number: a model the module cannot use must not run on a silent 0 or NaN.
    /// </summary>
    public sealed class FinanceModel
    {
        public const string NodeName = "HOMESTEAD_FINANCE_MODEL";

        /// <summary>Days of the home body in a month (ФН2); the game multiplies by the solar day length.</summary>
        public double MonthDays;
        public double StartFunds;
        /// <summary>Each department's sum on the first day of a new game, funds a month (Ф36; ФН3): its output starts at the
        /// maximum of this sum, the first month is part of the start and is not charged (Р1 = Б). See Core/StartChecks.StartSums.</summary>
        public double DeptStartSum;
        public double RepIncomePerPoint, BaseIncome, RepDecay, RepMax;
        /// <summary>Круг «money» (ДНВ1, ДНВ3, ДН14): the base of the first <see cref="BaseIncomeStartPaydays"/> paydays of a game
        /// (a grace of the start) — <see cref="BaseIncome"/> after them (Payday.BaseAt).</summary>
        public double BaseIncomeStart;
        public int BaseIncomeStartPaydays;
        public double CrewBaseWage, WageZeroStarFactor, ContractFundsPerRep, DeadKerbalRepPercent;
        /// <summary>SCANsat survey milestones (todo/scan-milestones-tz.md, СВ-6; rules_scan.txt СК9): coverage of each scan, %, and
        /// points per unit of the body's recoveryValue of the milestones «map» and «resources».</summary>
        public double ScanMilestoneCoverage, ScanMapPointsPerRv, ScanResourcesPointsPerRv;
        /// <summary>Milestones of relay networks (todo/comm-milestones-tz.md СВЗ-6; balance.toml comm_milestones). Read by Milestones/, not by the
        /// finance module.</summary>
        public readonly CommNumbers Comm = new CommNumbers();
        public double RetireTermMinYears, RetireTermMaxYears;
        /// <summary>Long-flight bonus, funds per whole day and per whole year of a flight; the term grows by this share of
        /// a flight's time (ФН30).</summary>
        public double BonusPerDay, BonusPerYear, RetireExtension;
        /// <summary>Launch fee = base + per tonne × wet mass, at the VAB and at the SPH (runway) rate (ФН29, rules Г1–Г9).</summary>
        public double LaunchVabBase, LaunchVabPerTonne, LaunchSphBase, LaunchSphPerTonne;
        public double OverNormPower, RampHalfMonths, SeveranceMonths;
        /// <summary>A department has «grown» when its paid output is at least this share of the maximum of its sum (РМ2 = В):
        /// without the lower bound the maximum itself is never reached; the line «the old output comes back in N months» counts to
        /// the old output, but not beyond this share of the old sum's maximum (Р2 = Б).</summary>
        public double RampDoneOfMax;
        /// <summary>Cuts for lack of money are rounded up to this many funds (ФН17).</summary>
        public double RoundSum;
        public double FeeAvgMonths, WindowMonths;
        /// <summary>Share of the payout that new WOLF obligations may take (ФН20, В4).</summary>
        public double PayoutShare;
        public double TransferPointsLost, TransferSeveranceMonths;
        /// <summary>Step 2 (Ф-12): pad work per tonne of full mass, its mass cap and the rollout's share (ФН37); the least
        /// share of maintenance on Kerbin and the share of a critical copy (Q9 B, ДВ3 Б); refund share of a flown copy (ФН35).</summary>
        public double PadWorkPerTonne, PadCapTonnes, PadRolloutShare, ServiceShare, ServiceCriticalShare, FlownRefundShare;
        /// <summary>An edit of a ship of the store (todo/refit-tz.md, РЕД11; КЛ6): its work, t = this × (the dry mass of its new
        /// copies and of the mass a variant adds + ShipWorkPerPart × its new hull parts).</summary>
        public double RefitWorkMult;
        /// <summary>Круг «careerlog» (КЛВ1): build work of a ship, t = dry mass + this × its parts (ShipRules.BuildWork); an edit
        /// counts it per new hull part (КЛ6).</summary>
        public double ShipWorkPerPart;
        /// <summary>Experience of parts (step 3): multiplier of work at 0 pieces and its floor, the scale in pieces (ФН32); the
        /// work share of a part outside the tables (ФН40); the most a copy in another configuration counts for (ФН34).</summary>
        public double ExpStartMult, ExpFloorMult, ExpScalePieces, DefaultLaborShare, MaxPieceShare;
        /// <summary>Круг «serial» (todo/serial-tz.md Н-9): a launcher's series — S(k) = SerialFloor + (1 − SerialFloor) ×
        /// exp(−k ÷ SerialScaleUnits) (СЕР3), an edit keeps k × max(0, 1 − SerialResetPerShare × s) (СЕР7), a copy's dry price
        /// and mass are the same within the share SerialFpTol (СЕР11).</summary>
        public double SerialFloor, SerialScaleUnits, SerialResetPerShare, SerialFpTol;
        /// <summary>СЕР9: modules a launcher may not hold (СР16 = А; a stock base class counts its heirs); СЕР11: fairings and
        /// shrouds — compared without price and mass. Module names, as the game's config has them.</summary>
        public string[] SerialPayloadModules = new string[0], SerialFairingModules = new string[0];
        /// <summary>Reputation for a crew kerbal settling into a node outside the home world, once per name (Ф-18; А6, ФН52,
        /// КРБ-7; balance.toml rep_rewards). Read by the colonies' code (Colonies/Residents.cs), not by the finance module.</summary>
        public double SettleRepPerName;
        /// <summary>КРБ-6, ФН54 (balance.toml finance_crew): a kerbal settles into a node with at least this share of his service term left; once
        /// Aevumin works — with more than this many years of Kerbin.</summary>
        public double SettleMinTermShare, SettleMinYears;
        /// <summary>Rewards of depots (А6, ФН44, КРБ-3; balance.toml rep_rewards rows «первое депо биома вне Кербина», «второе и
        /// следующие депо биома», «депо на поверхности Кербина», «депо на орбите Кербина»). Read by Colonies/DepotRewards.cs.</summary>
        public DepotRewardRow DepotFirst, DepotRepeat, DepotHomeSurface, DepotHomeOrbit;
        /// <summary>Work share of each part (labor_cost ÷ dry_cost of the model's tables; GameData/Homestead/Finance/
        /// LaborShare.cfg), by the game's part name. Filled by <see cref="ParseLabor"/>.</summary>
        public readonly Dictionary<string, double> LaborShares = new Dictionary<string, double>();
        public int UpkeepFirstLevelNum, UpkeepFirstLevelDen;
        /// <summary>Building -> base upkeep, funds per month (ФН4). Buildings not listed cost nothing (launch pad, runway).</summary>
        public readonly Dictionary<string, int> UpkeepBase = new Dictionary<string, int>();
        readonly DeptModel[] depts = new DeptModel[3];

        public DeptModel this[Dept d] => depts[(int)d];

        public static FinanceModel Parse(RawNode n)
        {
            var missing = new List<string>();
            double D(RawNode node, string key, string where = "")
            {
                string s = node.Get(key);
                if (s != null && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                    && !double.IsNaN(v) && !double.IsInfinity(v))
                    return v;
                missing.Add(where + key);
                return double.NaN;
            }
            double[] List(RawNode node, string key, string where = "")
            {
                string s = node.Get(key);
                var parts = s?.Split(',');
                if (parts == null || parts.Length == 0)
                {
                    missing.Add(where + key);
                    return new double[0];
                }
                var r = new double[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out r[i])
                        || double.IsNaN(r[i]) || double.IsInfinity(r[i]))
                    {
                        missing.Add(where + key);
                        return new double[0];
                    }
                return r;
            }

            var m = new FinanceModel
            {
                MonthDays = D(n, "month_days"),
                StartFunds = D(n, "start_funds"),
                DeptStartSum = D(n, "dept_start_sum"),
                RepIncomePerPoint = D(n, "rep_income_per_point"),
                BaseIncome = D(n, "base_income"),
                BaseIncomeStart = D(n, "base_income_start"),
                RepDecay = D(n, "rep_decay"),
                RepMax = D(n, "rep_max"),
                CrewBaseWage = D(n, "crew_base_wage"),
                WageZeroStarFactor = D(n, "wage_zero_star_factor"),
                ContractFundsPerRep = D(n, "contract_funds_per_rep"),
                ScanMilestoneCoverage = D(n, "scan_milestone_coverage"),
                ScanMapPointsPerRv = D(n, "scan_map_points_per_rv"),
                ScanResourcesPointsPerRv = D(n, "scan_resources_points_per_rv"),
                DeadKerbalRepPercent = D(n, "dead_kerbal_rep_percent"),
                OverNormPower = D(n, "over_norm_power"),
                RampHalfMonths = D(n, "ramp_half_months"),
                RampDoneOfMax = D(n, "ramp_done_of_max"),
                SeveranceMonths = D(n, "severance_months"),
                RoundSum = D(n, "round_sum"),
                FeeAvgMonths = D(n, "fee_avg_months"),
                WindowMonths = D(n, "window_months"),
                PayoutShare = D(n, "payout_share"),
                TransferPointsLost = D(n, "transfer_points_lost"),
                TransferSeveranceMonths = D(n, "transfer_severance_months"),
                BonusPerDay = D(n, "bonus_per_day"),
                BonusPerYear = D(n, "bonus_per_year"),
                RetireExtension = D(n, "retire_extension"),
                LaunchVabBase = D(n, "launch_vab_base"),
                LaunchVabPerTonne = D(n, "launch_vab_per_t"),
                LaunchSphBase = D(n, "launch_sph_base"),
                LaunchSphPerTonne = D(n, "launch_sph_per_t"),
                PadWorkPerTonne = D(n, "pad_work_per_t"),
                PadCapTonnes = D(n, "pad_cap_t"),
                PadRolloutShare = D(n, "pad_rollout_share"),
                ServiceShare = D(n, "service_share"),
                ServiceCriticalShare = D(n, "service_critical_share"),
                FlownRefundShare = D(n, "flown_refund_share"),
                RefitWorkMult = D(n, "refit_work_mult"),
                ShipWorkPerPart = D(n, "ship_work_per_part"),
                ExpStartMult = D(n, "exp_start_mult"),
                ExpFloorMult = D(n, "exp_floor_mult"),
                ExpScalePieces = D(n, "exp_scale_pieces"),
                DefaultLaborShare = D(n, "default_labor_share"),
                MaxPieceShare = D(n, "max_piece_share"),
                SerialFloor = D(n, "serial_floor"),
                SerialScaleUnits = D(n, "serial_scale_units"),
                SerialResetPerShare = D(n, "serial_reset_per_share"),
                SerialFpTol = D(n, "serial_fp_tol"),
                SettleRepPerName = D(n, "settle_rep_per_name"),
                SettleMinTermShare = D(n, "settle_min_term_share"),
                SettleMinYears = D(n, "settle_min_years"),
            };
            // a whole number of paydays (ДН14): «1.5» or «-1» refused, as a missing key
            double paydays = D(n, "base_income_start_paydays");
            if (!double.IsNaN(paydays))
            {
                if (paydays < 0 || paydays != Math.Floor(paydays) || paydays > int.MaxValue)
                    missing.Add("base_income_start_paydays: a whole number >= 0");
                else
                    m.BaseIncomeStartPaydays = (int)paydays;
            }
            DepotRewardRow Reward(string prefix) =>
                new DepotRewardRow(D(n, prefix + "_funds"), D(n, prefix + "_rep"), D(n, prefix + "_science"));
            m.DepotFirst = Reward("depot_first");
            m.DepotRepeat = Reward("depot_repeat");
            m.DepotHomeSurface = Reward("depot_home_surface");
            m.DepotHomeOrbit = Reward("depot_home_orbit");
            m.UpkeepFirstLevelNum = (int)D(n, "upkeep_first_level_num");
            m.UpkeepFirstLevelDen = (int)D(n, "upkeep_first_level_den");
            string[] Names(string key)
            {
                var r = (n.Get(key) ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                if (r.Length == 0) missing.Add(key);
                return r;
            }
            m.SerialPayloadModules = Names("serial_payload_modules");
            m.SerialFairingModules = Names("serial_fairing_modules");
            string OneName(string key)
            {
                var r = Names(key);
                if (r.Length > 1) missing.Add(key + " (one name)");
                return r.FirstOrDefault();
            }
            int Whole(string key)
            {
                double v = D(n, key);
                if (double.IsNaN(v)) return 0;
                if (v >= 1 && v == Math.Floor(v) && v <= 1e6) return (int)v;
                missing.Add(key + ": a whole number >= 1");
                return 0;
            }
            m.Comm.PointsPerRv = D(n, "comm_points_per_rv");
            m.Comm.Level1Share = D(n, "comm_level1_share");
            m.Comm.Level2Share = D(n, "comm_level2_share");
            m.Comm.MinSignal = D(n, "comm_min_signal");
            m.Comm.HorizonDays = D(n, "comm_horizon_days");
            m.Comm.TimeSamples = Whole("comm_time_samples");
            m.Comm.SurfacePoints = Whole("comm_surface_points");
            m.Comm.RecheckDays = D(n, "comm_recheck_days");
            m.Comm.MaxWarp = D(n, "comm_max_warp");
            m.Comm.HintRadii = D(n, "comm_hint_radii");
            m.Comm.HintSoiShare = D(n, "comm_hint_soi_share");
            m.Comm.PointAntenna = OneName("comm_point_antenna");
            m.Comm.HintAntenna = OneName("comm_hint_antenna");
            var term = List(n, "retire_term_years");
            if (term.Length == 2)
            {
                m.RetireTermMinYears = term[0];
                m.RetireTermMaxYears = term[1];
            }
            else if (term.Length != 0)
                missing.Add("retire_term_years (need two numbers)");

            var upkeep = n.All("UPKEEP").ToList();
            if (upkeep.Count != 1)
                missing.Add("UPKEEP (need exactly one node)");
            else
                foreach (var kv in upkeep[0].Values)
                    if (int.TryParse(kv.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) && b >= 0)
                        m.UpkeepBase[kv.Key] = b;
                    else
                        missing.Add("UPKEEP." + kv.Key);

            foreach (var dn in n.All("DEPARTMENT"))
            {
                string id = dn.Get("id");
                var kind = Depts.All.Where(d => Depts.Id(d) == id).Cast<Dept?>().FirstOrDefault();
                if (kind == null)
                {
                    missing.Add("DEPARTMENT id " + (id ?? "?"));
                    continue;
                }
                if (m.depts[(int)kind.Value] != null)
                {
                    missing.Add($"DEPARTMENT {id} (twice)");
                    continue;
                }
                string w = $"DEPARTMENT {id}: ";
                m.depts[(int)kind.Value] = new DeptModel
                {
                    Kind = kind.Value,
                    PointPrice = D(dn, "point_price", w),
                    NormPoints = List(dn, "norm_points", w),
                    BasePoints = D(dn, "base_points", w),
                    MinGrowth = D(dn, "min_growth", w),
                };
            }
            foreach (var d in Depts.All)
                if (m.depts[(int)d] == null)
                    missing.Add("DEPARTMENT " + Depts.Id(d));

            // Numbers that parse but make no sense would give NaN, a division by zero or free work: refuse them too.
            if (missing.Count == 0)
            {
                if (m.MonthDays <= 0) missing.Add("month_days > 0");
                if (m.RampHalfMonths <= 0) missing.Add("ramp_half_months > 0");
                if (m.RampDoneOfMax <= 0 || m.RampDoneOfMax >= 1) missing.Add("ramp_done_of_max in (0, 1)");
                if (m.DeptStartSum < 0) missing.Add("dept_start_sum >= 0");
                if (m.OverNormPower <= 0 || m.OverNormPower > 1) missing.Add("over_norm_power in (0, 1]");
                if (m.RepDecay < 0 || m.RepDecay >= 1) missing.Add("rep_decay in [0, 1)");
                if (m.RoundSum <= 0) missing.Add("round_sum > 0");
                if (m.UpkeepFirstLevelDen <= 0) missing.Add("upkeep_first_level_den > 0");
                if (m.SeveranceMonths < 0) missing.Add("severance_months >= 0");
                if (m.ExpScalePieces <= 0) missing.Add("exp_scale_pieces > 0");
                if (m.ExpFloorMult <= 0 || m.ExpStartMult < m.ExpFloorMult) missing.Add("exp_start_mult >= exp_floor_mult > 0");
                if (m.DefaultLaborShare < 0 || m.DefaultLaborShare > 1) missing.Add("default_labor_share in [0, 1]");
                if (m.MaxPieceShare <= 0) missing.Add("max_piece_share > 0");
                if (m.SettleRepPerName < 0) missing.Add("settle_rep_per_name >= 0");
                if (m.SettleMinTermShare < 0 || m.SettleMinTermShare > 1) missing.Add("settle_min_term_share in [0, 1]");
                if (m.SettleMinYears < 0) missing.Add("settle_min_years >= 0");
                if (m.BaseIncomeStart < 0) missing.Add("base_income_start >= 0");
                if (m.ShipWorkPerPart < 0) missing.Add("ship_work_per_part >= 0");
                if (m.SerialFloor <= 0 || m.SerialFloor > 1) missing.Add("serial_floor in (0, 1]");
                if (m.SerialScaleUnits <= 0) missing.Add("serial_scale_units > 0");
                if (m.SerialResetPerShare < 0) missing.Add("serial_reset_per_share >= 0");
                if (m.SerialFpTol < 0 || m.SerialFpTol >= 1) missing.Add("serial_fp_tol in [0, 1)");
                var c = m.Comm;
                if (c.PointsPerRv < 0) missing.Add("comm_points_per_rv >= 0");
                if (c.Level1Share <= 0 || c.Level2Share > 1 || c.Level2Share < c.Level1Share)
                    missing.Add("0 < comm_level1_share <= comm_level2_share <= 1");
                if (c.MinSignal <= 0 || c.MinSignal >= 1) missing.Add("comm_min_signal in (0, 1)");
                if (c.HorizonDays <= 0) missing.Add("comm_horizon_days > 0");
                if (c.RecheckDays <= 0) missing.Add("comm_recheck_days > 0");
                if (c.MaxWarp < 1) missing.Add("comm_max_warp >= 1");
                if (c.HintRadii <= 1) missing.Add("comm_hint_radii > 1");
                if (c.HintSoiShare <= 0 || c.HintSoiShare >= 1) missing.Add("comm_hint_soi_share in (0, 1)");
                foreach (var (name, row) in new[] { ("depot_first", m.DepotFirst), ("depot_repeat", m.DepotRepeat),
                             ("depot_home_surface", m.DepotHomeSurface), ("depot_home_orbit", m.DepotHomeOrbit) })
                    if (row.Funds < 0 || row.Rep < 0 || row.Science < 0) missing.Add(name + "_funds, _rep, _science >= 0");
                foreach (var d in Depts.All)
                {
                    var dm = m[d];
                    if (dm.PointPrice <= 0) missing.Add($"DEPARTMENT {Depts.Id(d)}: point_price > 0");
                    if (dm.NormPoints.Length == 0 || dm.NormPoints.Any(p => p <= 0))
                        missing.Add($"DEPARTMENT {Depts.Id(d)}: norm_points > 0");
                    if (dm.BasePoints < 0 || dm.MinGrowth < 0)
                        missing.Add($"DEPARTMENT {Depts.Id(d)}: base_points, min_growth >= 0");
                }
            }
            if (missing.Count > 0)
                throw new FormatException("Homestead finance model (" + NodeName + "): missing or bad " +
                                          string.Join(", ", missing));
            return m;
        }

        public const string LaborNodeName = "HOMESTEAD_LABOR_SHARE";

        /// <summary>Reads the work shares (node <see cref="LaborNodeName"/>): part name = share in [0, 1]. A bad value refuses
        /// the whole table (FormatException), as a bad model number does.</summary>
        public void ParseLabor(RawNode n)
        {
            var bad = new List<string>();
            LaborShares.Clear();
            foreach (var kv in n.Values)
                if (double.TryParse(kv.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0 && v <= 1)
                    LaborShares[kv.Key.Trim()] = v;
                else
                    bad.Add(kv.Key);
            if (bad.Count > 0)
                throw new FormatException($"Homestead work shares ({LaborNodeName}): bad value of " + string.Join(", ", bad.Take(10)) +
                                          (bad.Count > 10 ? $" and {bad.Count - 10} more" : ""));
            if (LaborShares.Count == 0)
                throw new FormatException($"Homestead work shares ({LaborNodeName}): empty");
        }

        /// <summary>Work share of a part (ФН40): from the tables, else <see cref="DefaultLaborShare"/>.</summary>
        public double LaborShare(string partName) =>
            partName != null && LaborShares.TryGetValue(partName, out double v) ? v : DefaultLaborShare;
    }
}
