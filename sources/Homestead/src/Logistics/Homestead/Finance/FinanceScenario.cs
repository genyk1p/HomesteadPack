using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Homestead.Finance.Core;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>One line of a month report or of the journal of operations (rules_finance.txt, section 11).</summary>
    public sealed class MoneyLine
    {
        public double Time;
        /// <summary>Article: income, upkeep, wages, evumin, bonus, launch_fee, dept_ship, dept_science, dept_construction,
        /// raise_*, severance_*, wolf, ...</summary>
        public string Article;
        public double Amount;
        public string Note = "";

        public void Save(ConfigNode n)
        {
            n.AddValue("t", Time.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("article", Article);
            n.AddValue("amount", Amount.ToString("R", CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(Note)) n.AddValue("note", Note);
        }

        public static MoneyLine Load(ConfigNode n) => new MoneyLine
        {
            Time = FinanceScenario.D(n, "t"),
            Article = n.GetValue("article") ?? "",
            Amount = FinanceScenario.D(n, "amount"),
            Note = n.GetValue("note") ?? "",
        };
    }

    /// <summary>The report of one payday (ФН2 step 7, ФН28; window section «Отчёт за месяц»).</summary>
    public sealed class MonthReport
    {
        public double Time;
        public double FundsBefore, FundsAfter, WolfDebtBefore, WolfDebtAfter, RepBefore, RepAfter;
        /// <summary>Science given to R&amp;D during the month (the history).</summary>
        public double Science;
        public bool Closed;
        public readonly List<MoneyLine> Lines = new List<MoneyLine>();
        /// <summary>Money the departments' «Задать» took during the month (a raise for the rest of the month, severance of a
        /// cut — ФН11 «строкой в отчёте»): already paid, so not in <see cref="Lines"/> and <see cref="Total"/>, which are the
        /// payday's own change of the account.</summary>
        public readonly List<MoneyLine> During = new List<MoneyLine>();
        /// <summary>What was finished during the month: science topics studied, buildings built (no money of their own).</summary>
        public readonly List<string> Done = new List<string>();

        public double Total => Lines.Sum(l => l.Amount);

        public void Save(ConfigNode n)
        {
            n.AddValue("t", Time.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("fundsBefore", FundsBefore.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("fundsAfter", FundsAfter.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("debtBefore", WolfDebtBefore.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("debtAfter", WolfDebtAfter.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("repBefore", RepBefore.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("repAfter", RepAfter.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("science", Science.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("closed", Closed);
            foreach (var l in Lines) l.Save(n.AddNode("LINE"));
            foreach (var l in During) l.Save(n.AddNode("DURING"));
            foreach (var d in Done) n.AddValue("done", d);
        }

        public static MonthReport Load(ConfigNode n)
        {
            var r = new MonthReport
            {
                Time = FinanceScenario.D(n, "t"),
                FundsBefore = FinanceScenario.D(n, "fundsBefore"),
                FundsAfter = FinanceScenario.D(n, "fundsAfter"),
                WolfDebtBefore = FinanceScenario.D(n, "debtBefore"),
                WolfDebtAfter = FinanceScenario.D(n, "debtAfter"),
                RepBefore = FinanceScenario.D(n, "repBefore"),
                RepAfter = FinanceScenario.D(n, "repAfter"),
                Science = FinanceScenario.D(n, "science"),
            };
            bool closed = false;
            n.TryGetValue("closed", ref closed);
            r.Closed = closed;
            foreach (var l in n.GetNodes("LINE")) r.Lines.Add(MoneyLine.Load(l));
            foreach (var l in n.GetNodes("DURING")) r.During.Add(MoneyLine.Load(l));
            r.Done.AddRange(n.GetValues("done"));
            return r;
        }
    }

    /// <summary>
    /// The finance module's state and clock (todo/finance-module-tz.md, Ф-2): payday every month of the home body
    /// (solar day × month_days of the model) in any scene, on warp too; departments grow by time in every scene and their
    /// work goes to the queues (science, buildings — FinanceScenario.Queues.cs). A month late (a save loaded long after, a
    /// jump of time) fires every missed payday in order. While the switch is off (<see cref="Finances.Enabled"/>) nothing
    /// is paid and the clock moves on without paying: switching back on does not charge the months it was off.
    /// The account must be allowed below zero (ФН18: wages are paid into a minus too; ФН19 WOLF debt): the module turns on the
    /// stock setting AllowNegativeCurrency of the game, with a line in KSP.log.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames,
        GameScenes.SPACECENTER, GameScenes.FLIGHT, GameScenes.TRACKSTATION, GameScenes.EDITOR)]
    public partial class FinanceScenario : ScenarioModule
    {
        public static FinanceScenario Instance { get; private set; }

        public const int ReportsKept = 24;
        const int JournalKept = 1000;
        const int InflowMonthsKept = Obligations.InflowMonths;
        const float LevelsEverySeconds = 1f;

        /// <summary>UT of the next payday; below 0 — not started yet (the first payday is a month after the start).</summary>
        public double NextPayday = -1;
        /// <summary>UT up to which the departments have grown.</summary>
        public double GrownUntil = -1;
        /// <summary>ФН19: how much of a negative account WOLF lines made (read through Payday.Debt).</summary>
        public double WolfDebt;
        /// <summary>ФН17: the Astronaut Complex, SPH and VAB are closed until the next payday.</summary>
        public bool FacilitiesClosed;
        /// <summary>ФН17: launches from a closed VAB/SPH this month (the third and later go with empty tanks).</summary>
        public int LaunchesWhileClosed;
        /// <summary>Reputation right after the last payday's decay: the next payday's inflow is counted from it (ФН20).</summary>
        public double RepAfterPayday = double.NaN;
        public readonly DeptState[] Depts =
        {
            new DeptState { Kind = Dept.Ship }, new DeptState { Kind = Dept.Science }, new DeptState { Kind = Dept.Construction },
        };
        /// <summary>Reputation inflow of the last months, oldest first (ФН20 average, window «Сводка»).</summary>
        public readonly List<double> RepInflow = new List<double>();
        public readonly List<MonthReport> Reports = new List<MonthReport>();
        public readonly List<MoneyLine> Journal = new List<MoneyLine>();
        /// <summary>The «Задать» money of the month so far; the next payday's report takes it (<see cref="MonthReport.During"/>).</summary>
        public readonly List<MoneyLine> DuringMonth = new List<MoneyLine>();

        /// <summary>Charges collected during the month, paid on payday (step 2): launch fees (Ф-8, LaunchFees).</summary>
        public double LaunchFeesMonth;

        /// <summary>Work done by a department since the queues took it: ships and construction tonnes, science units. The
        /// queues take it at once (Grow); work nobody takes is lost (ФН16), so it is not saved.</summary>
        public readonly double[] Produced = new double[3];

        readonly int[] levels = { 1, 1, 1 };
        float levelsAt = -100;
        bool? wasOn;
        bool warnedNoCurrency;
        float progressWaitSince = -1;
        bool warnedNoProgress;

        public static double D(ConfigNode n, string key)
        {
            string s = n.GetValue(key);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
        }

        /// <summary>A saved number; a value present but unreadable is reported (a corrupted save) and gives the fallback.</summary>
        public static double SavedNumber(ConfigNode n, string key, double fallback) => Saved(n, key, fallback);

        static double Saved(ConfigNode n, string key, double fallback)
        {
            string s = n.GetValue(key);
            if (s == null) return fallback;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v))
                return v;
            Debug.LogError($"[Homestead] finance: saved {key} = '{s}' is not a number — using {fallback}");
            return fallback;
        }

        public FinanceModel Model => Finances.Model;
        public DeptState State(Core.Dept d) => Depts[(int)d];

        public static double MonthSeconds
        {
            get
            {
                var home = FlightGlobals.GetHomeBody();
                double day = home != null && home.solarDayLength > 0 ? home.solarDayLength : 21600;
                return day * (Finances.Model?.MonthDays ?? 30);
            }
        }

        /// <summary>The number of the payday at <paramref name="when"/> (ДН14: from its time, Payday.NumberAt).</summary>
        public static int PaydayNumber(double when) => Payday.NumberAt(when, MonthSeconds);

        /// <summary>The number of the next payday; 1 while the module has not started its clock (NextPayday &lt; 0).</summary>
        public int NextPaydayNumber => NextPayday < 0 ? 1 : PaydayNumber(NextPayday);

        /// <summary>
        /// The game's time. In the editor the Planetarium clock is not the game's: after «Revert to VAB/SPH» it still shows
        /// the flight's last moment while the game (account, this scenario) is back at the launch — the game's own time is
        /// flightState.universalTime there (KSP sets the Planetarium only in scenes with a planetarium).
        /// </summary>
        public static double Now() =>
            HighLogic.LoadedSceneIsEditor && HighLogic.CurrentGame?.flightState != null
                ? HighLogic.CurrentGame.flightState.universalTime
                : Planetarium.GetUniversalTime();

        /// <summary>Share of the month left until the payday (ФН5 raise): 1 right after a payday, 0 at the payday.</summary>
        public double MonthShareLeft(double now) =>
            NextPayday < 0 ? 1 : Math.Max(0, Math.Min(1, (NextPayday - now) / MonthSeconds));

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
            HookEvents(true);
        }

        void OnDestroy()
        {
            HookEvents(false);
            if (Instance == this) Instance = null;
        }

        #region Persistence
        public override void OnLoad(ConfigNode node)
        {
            LoadExperience(node);   // first, guarded: a failure of the rest must not leave the counters empty (the next save would erase them)
            LoadSeries(node);   // the same for the launchers' series (todo/serial-tz.md Н-3)
            NextPayday = Saved(node, "nextPayday", -1);   // unreadable: restart the clock, never «every payday since UT 0»
            GrownUntil = Saved(node, "grownUntil", -1);
            WolfDebt = Math.Max(0, Saved(node, "wolfDebt", 0));
            RepAfterPayday = Saved(node, "repAfterPayday", double.NaN);
            LaunchFeesMonth = Saved(node, "launchFeesMonth", 0);
            ScienceUncredited = Saved(node, "scienceUncredited", 0);
            bool closed = false;
            node.TryGetValue("facilitiesClosed", ref closed);
            FacilitiesClosed = closed;
            int launches = 0;
            node.TryGetValue("launchesWhileClosed", ref launches);
            LaunchesWhileClosed = launches;
            MoneyCheckedFor = Saved(node, "moneyCheckedFor", -1);
            foreach (var dn in node.GetNodes("DEPARTMENT"))
            {
                var d = Depts.FirstOrDefault(x => Core.Depts.Id(x.Kind) == dn.GetValue("id"));
                if (d == null) continue;
                d.Sum = Math.Max(0, Saved(dn, "sum", 0));
                d.Paid = Math.Max(0, Saved(dn, "paid", 0));
                d.WorkDone = Math.Max(0, Saved(dn, "workDone", 0));
                d.WorkLost = Math.Max(0, Saved(dn, "workLost", 0));
            }
            RepInflow.Clear();
            var inflow = node.GetValue("repInflow");
            if (!string.IsNullOrEmpty(inflow))
                foreach (var s in inflow.Split(','))
                    if (double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                        RepInflow.Add(v);
            Reports.Clear();
            foreach (var rn in node.GetNodes("REPORT")) Reports.Add(MonthReport.Load(rn));
            Journal.Clear();
            var jn = node.GetNode("JOURNAL");
            if (jn != null)
                foreach (var ln in jn.GetNodes("LINE")) Journal.Add(MoneyLine.Load(ln));
            DuringMonth.Clear();
            var dmn = node.GetNode("DURING_MONTH");
            if (dmn != null)
                foreach (var ln in dmn.GetNodes("LINE")) DuringMonth.Add(MoneyLine.Load(ln));
            LoadShips(node);   // first: it guards itself, a failure of the others must not leave the paid ships unread
            try
            {
                LoadRouteDrafts(node);   // after the list: a draft without its ship is dropped
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] one-way: the drafts of one-way rockets not read — queue such rockets again: {e}");
            }
            LoadQueues(node);
            LoadRecords(node);
            LoadColonies(node);
            LoadContractMonth(node);
            LoadWages(node);
            LoadAevumin(node);
        }

        public override void OnSave(ConfigNode node)
        {
            SaveExperience(node);   // first: a failure further on must not cost the career its experience
            SaveSeries(node);   // and its launchers' series (todo/serial-tz.md Н-3)
            node.AddValue("nextPayday", NextPayday.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("grownUntil", GrownUntil.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("wolfDebt", WolfDebt.ToString("R", CultureInfo.InvariantCulture));
            if (!double.IsNaN(RepAfterPayday))
                node.AddValue("repAfterPayday", RepAfterPayday.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("launchFeesMonth", LaunchFeesMonth.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("scienceUncredited", ScienceUncredited.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("facilitiesClosed", FacilitiesClosed);
            node.AddValue("launchesWhileClosed", LaunchesWhileClosed);
            node.AddValue("moneyCheckedFor", MoneyCheckedFor.ToString("R", CultureInfo.InvariantCulture));
            foreach (var d in Depts)
            {
                var dn = node.AddNode("DEPARTMENT");
                dn.AddValue("id", Core.Depts.Id(d.Kind));
                dn.AddValue("sum", d.Sum.ToString("R", CultureInfo.InvariantCulture));
                dn.AddValue("paid", d.Paid.ToString("R", CultureInfo.InvariantCulture));
                dn.AddValue("workDone", d.WorkDone.ToString("R", CultureInfo.InvariantCulture));
                dn.AddValue("workLost", d.WorkLost.ToString("R", CultureInfo.InvariantCulture));
            }
            if (RepInflow.Count > 0)
                node.AddValue("repInflow", string.Join(", ", RepInflow.Select(v => v.ToString("R", CultureInfo.InvariantCulture))));
            foreach (var r in Reports) r.Save(node.AddNode("REPORT"));
            var jn = node.AddNode("JOURNAL");
            foreach (var l in Journal) l.Save(jn.AddNode("LINE"));
            var dm = node.AddNode("DURING_MONTH");
            foreach (var l in DuringMonth) l.Save(dm.AddNode("LINE"));
            SaveQueues(node);
            SaveRecords(node);
            SaveColonies(node);
            SaveContractMonth(node);
            SaveWages(node);
            SaveAevumin(node);
            SaveShips(node);
            SaveRouteDrafts(node);
        }
        #endregion

        #region Clock
        void Update()
        {
            WatchFunds();
            // An edit opened from the Space Center whose editor never came (refit-tz Р6): its ship is not locked for ever.
            if (Homestead.Ships.RefitSession.Active && !HighLogic.LoadedSceneIsEditor && HighLogic.LoadedScene != GameScenes.LOADING
                && Time.realtimeSinceStartup - Homestead.Ships.RefitSession.BegunAt > 30)
                Homestead.Ships.RefitSession.End("no editor came");
            // No clock in the editor: time does not run there, and the Planetarium may show a reverted flight's future
            // (paydays would fire ahead of time; review 2026-11-12).
            if (FlightGlobals.GetHomeBody() == null || HighLogic.LoadedSceneIsEditor)
            {
                // The windows show norms and forecasts in the editors too: the buildings' levels, not the 1 a scenario starts
                // with at every scene (review 2026-11-14: VAB showed the science queue's dates by an R&D of level 1).
                if (HighLogic.LoadedSceneIsEditor && Time.realtimeSinceStartup - levelsAt > LevelsEverySeconds) ReadLevels();
                return;
            }
            double now = Planetarium.GetUniversalTime();
            StartWages(now);
            bool on = Finances.Enabled;
            if (wasOn != on)
            {
                if (wasOn.HasValue)
                {
                    Debug.Log($"[Homestead] finance: module switched {(on ? "on" : "off")}");
                    BookWolfAtSwitch(now, on);   // В1: the running colony lines owe what ran while on, nothing for the time off
                }
                wasOn = on;
                KerbalismPenalties.Apply(on);   // Ф30 А: a loss costs only ФН23 while the module is on
            }
            WatchContracts(now);   // the module or their own switch: what has run belongs to the switch as it was
            if (!on)
            {
                // Off: no payday, and none piles up. The clock moves on without paying; the departments stand. The running colony
                // lines are booked when the module is switched (BookWolfAtSwitch) and at their own changes (AccrueWolf charges
                // nothing while off).
                if (NextPayday >= 0)
                    while (now >= NextPayday)
                    {
                        LookAtBookings(NextPayday);
                        NextPayday += MonthSeconds;
                        Bookings.NewMonth();   // the bookings of a month nobody paid for
                    }
                if (GrownUntil >= 0) GrownUntil = now;
                LookAtBookings(now);   // off or on, a node's life support feeds its guests: the month it is switched on again counts them
                return;
            }
            if (Funding.Instance == null || Reputation.Instance == null)
            {
                if (!warnedNoCurrency)
                    Debug.LogError("[Homestead] finance: no Funding or Reputation in a career game — no payday until they load");
                warnedNoCurrency = true;
                return;
            }
            AllowNegativeAccount();
            PayRefitRefundDue();   // Р5: what a broken save's edits had taken
            if (NextPayday < 0)
            {
                // A new game (or the module switched on in a running one): the first payday is a month away (ФН3). Once per
                // career: NextPayday is saved, and stays >= 0 while the module is off. The start sums (Ф36) need to know
                // whether the career has launched: until its progress is loaded nothing is decided and the clock does not
                // start — one act, so a save before it keeps nextPayday −1 and the load decides again (ramp-tz Р-2.1).
                // ProgressTracking makes firstLaunch in its Awake, and the game runs every scenario's OnLoad before any
                // Update: an existing firstLaunch has its saved state. A career started on Homestead 0.8.31 or older has its
                // clock running already (nextPayday >= 0) and gets no start sums, launched or not.
                var progress = ProgressTracking.Instance;
                if (progress == null || progress.firstLaunch == null)
                {
                    if (progressWaitSince < 0) progressWaitSince = Time.realtimeSinceStartup;
                    else if (!warnedNoProgress && Time.realtimeSinceStartup - progressWaitSince > 10)
                    {
                        warnedNoProgress = true;
                        Debug.LogWarning("[Homestead] finance: the career's progress is not loaded for 10 s — the finance clock waits for it");
                    }
                    return;
                }
                ReadLevels();   // before the sums: their output is the maximum at the buildings' levels
                NextPayday = now + MonthSeconds;
                GrownUntil = now;
                RepAfterPayday = Reputation.CurrentRep;
                Debug.Log($"[Homestead] finance: started, first payday at UT {NextPayday:F0}");
                GiveStartSums(progress.firstLaunch.IsReached || progress.firstLaunch.IsComplete);
                SetAlarm();
            }
            if (Time.realtimeSinceStartup - levelsAt > LevelsEverySeconds)
            {
                ReadLevels();
                CrewTick(now);
            }
            else
                CheckRetire(now, false);
            int guard = 0;
            while (now >= NextPayday && guard++ < 1000)
            {
                // The clock moves first: a payday that throws is reported and never repeated every frame.
                double when = NextPayday;
                NextPayday += MonthSeconds;
                try
                {
                    Grow(when);
                    BookWolf(when);   // В1: the running lines up to this payday, each month its own (a catch-up too)
                    BookContracts(when);   // ЗК3: and what Kerbin's contracts have earned (never throws)
                    LookAtBookings(when);
                    RunPayday(when);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] finance: payday UT {when:F0} failed: {e}");
                    ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Finance_PaydayFailed"), 10f, ScreenMessageStyle.UPPER_CENTER);
                }
                if (now < NextPayday) SetAlarm();
            }
            Grow(now);
            HomeSites.Sites.Tick();   // ФН42: what the construction department has put up on Kerbin joins its place
            LookAtBookings(now);
            CheckMoney(now);
        }

        /// <summary>ФН18, ФН19: the account goes below zero. The stock game clamps funds at zero unless AllowNegativeCurrency
        /// is on (Funding.AddFunds); it is turned on for this game with one line in KSP.log.</summary>
        void AllowNegativeAccount()
        {
            var adv = HighLogic.CurrentGame?.Parameters?.CustomParams<GameParameters.AdvancedParams>();
            if (adv == null || adv.AllowNegativeCurrency) return;
            adv.AllowNegativeCurrency = true;
            Debug.Log("[Homestead] finance: AllowNegativeCurrency turned on (ФН18: wages and upkeep are paid into a minus too)");
        }

        void ReadLevels()
        {
            levelsAt = Time.realtimeSinceStartup;
            levels[(int)Core.Dept.Ship] = Math.Max(FacilityLevels.Level("VehicleAssemblyBuilding"), FacilityLevels.Level("SpaceplaneHangar"));
            levels[(int)Core.Dept.Science] = FacilityLevels.Level("ResearchAndDevelopment");
            levels[(int)Core.Dept.Construction] = FacilityLevels.Level("Administration");
        }

        /// <summary>Building level a department's norm is taken from (ФН7): ships — the higher of VAB and SPH, science —
        /// R&amp;D, construction — Administration.</summary>
        public int Level(Core.Dept d) => levels[(int)d];

        /// <summary>The departments' sums of a new game (Ф36; Core.StartChecks.StartSums): no money moves, the journal of
        /// the career gets one «dept_sum» by «start» per department.</summary>
        void GiveStartSums(bool launchedBefore)
        {
            if (!Core.StartChecks.StartSums(Model, launchedBefore, Depts, Level))
            {
                Debug.Log("[Homestead] finance: no start sums — " + (launchedBefore ? "the career has launched before"
                    : Depts.Any(d => d.Sum != 0 || d.Paid != 0) ? "the departments have sums already" : "the model's start sum is 0"));
                return;
            }
            foreach (var d in Depts)
            {
                var st = d;
                Diagnostics.CareerEvents.Fire("dept_sum", () => Diagnostics.CareerEvents.F("dept", Core.Depts.Id(st.Kind), "by", "start",
                    "from", 0.0, "to", st.Sum, "charge", 0.0, "severance", 0.0, "paid_before", 0.0, "paid_after", st.Paid,
                    "max_after", st.Paid));
            }
            Debug.Log("[Homestead] finance: start sums " + string.Join(", ", Depts.Select(d => $"{Core.Depts.Id(d.Kind)} {d.Sum:F0}")) +
                      "; paid output " + string.Join(" / ", Depts.Select(d => d.Paid.ToString("0.###", CultureInfo.InvariantCulture))));
            Autopause.Autopauses.Changed = true;
        }

        /// <summary>Grow the departments up to <paramref name="until"/> and give their work to the queues.</summary>
        void Grow(double until)
        {
            if (GrownUntil < 0 || until <= GrownUntil)
            {
                if (GrownUntil < 0) GrownUntil = until;
                return;
            }
            double months = (until - GrownUntil) / MonthSeconds;
            var m = Model;
            foreach (var d in Depts)
            {
                double max = DeptMath.MaxOut(m, d.Kind, d.Sum, Level(d.Kind));
                // Work of the interval (paid output + duty shift along the growth, exact): ships and construction in
                // tonnes (1 point = 1 t a day), science in units.
                double work = DeptMath.Work(m, d.Kind, d.Paid, max, d.Sum, months);
                // СЕР25: the routes' reserve takes the ship department's work first, the queue gets the rest (before Advance:
                // the reserve's share runs along the same growth)
                if (d.Kind == Core.Dept.Ship) work = ShipQueueWork(d, max, months, work);
                d.Paid = DeptMath.Advance(m, d.Kind, d.Paid, max, d.Sum, months);
                Produced[(int)d.Kind] += d.Kind == Core.Dept.Science ? work : work * m.MonthDays;
            }
            GrownUntil = until;
            TakeWork();
        }
        #endregion

        #region Payday
        /// <summary>Upkeep of all buildings by their levels now (ФН4): the buildings with a base in the model that exist in
        /// this game (a missing one costs nothing, with a warning once).</summary>
        public double UpkeepNow(out List<KeyValuePair<string, int>> byBuilding)
        {
            byBuilding = new List<KeyValuePair<string, int>>();
            double sum = 0;
            foreach (var b in Model.UpkeepBase.Keys)
            {
                if (!FacilityLevels.Exists(b)) continue;
                int u = Costs.Upkeep(Model, b, FacilityLevels.Level(b));
                byBuilding.Add(new KeyValuePair<string, int>(b, u));
                sum += u;
            }
            return sum;
        }

        /// <summary>Upkeep of all buildings now, funds per month (for the window and MCP: no out parameter).</summary>
        public double UpkeepTotalNow() => UpkeepNow(out _);

        /// <summary>Wages of the crew roster (ФН4): every kerbal of type Crew but the dead and missing, as Bureaucracy
        /// (Costs.GetWageCosts).</summary>
        public double WagesNow()
        {
            double sum = 0;
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return 0;
            foreach (var k in roster.Crew)
                if (k.rosterStatus != ProtoCrewMember.RosterStatus.Dead && k.rosterStatus != ProtoCrewMember.RosterStatus.Missing)
                    sum += Costs.Wage(Model, k.experienceLevel);
            return sum;
        }

        void RunPayday(double when)
        {
            var m = Model;
            double funds = Funding.Instance.Funds;
            double rep = Reputation.CurrentRep;
            double upkeep = UpkeepNow(out var byBuilding), wages = WagesNow(), evumin = AevuminOfMonth();
            CreditScience(true);
            double bonuses = Crew.TakeBonuses();
            var input = new PaydayInput
            {
                Funds = funds, WolfDebt = WolfDebt, Reputation = rep,
                Upkeep = upkeep, Wages = wages, Evumin = evumin, Bonuses = bonuses, LaunchFees = LaunchFeesMonth,
                WolfLines = WolfMonthTotal,   // Ф-10, ФН19: after everything, below zero too
                Contracts = ContractMonthTotal,   // ЗК3: they pay the lines first, the rest is income of the day
            };
            foreach (var d in Depts) input.Sums[(int)d.Kind] = d.Sum;
            // СЕР28: the lack of money cuts the ship sum only to the routes' reserve floor — by the reserve after BookWolf
            // recounted it (СЕР26: the trips of the month first, then the new reserve)
            foreach (var d in Depts) input.Floors[(int)d.Kind] = SumFloor(d.Kind);
            reserveShortLogged = false;
            double reserveNow = ShipReserve();
            if (reserveNow > 0)   // Н-28: the reserve and the floor the payday cuts by
            {
                double floorNow = input.Floors[(int)Core.Dept.Ship];
                Diagnostics.CareerEvents.Fire("route_reserve", () => Diagnostics.CareerEvents.F("points", reserveNow, "floor", floorNow,
                    "paid", State(Core.Dept.Ship).Paid, "sum", State(Core.Dept.Ship).Sum));
            }
            var r = Payday.Run(m, input, PaydayNumber(when));   // ДН14: the base of this payday by its number

            var report = new MonthReport
            {
                Time = when, FundsBefore = funds, FundsAfter = r.FundsAfter, WolfDebtBefore = Payday.Debt(funds, WolfDebt),
                WolfDebtAfter = r.WolfDebtAfter,
                RepBefore = rep, RepAfter = r.ReputationAfter, Closed = r.CloseFacilities,
            };
            void Line(string article, double amount, string note = "")
            {
                if (amount == 0) return;
                var l = new MoneyLine { Time = when, Article = article, Amount = amount, Note = note };
                report.Lines.Add(l);
                AddJournal(l);
            }
            Line("income", r.Income, rep.ToString("F1", CultureInfo.InvariantCulture));
            foreach (var c in ContractMonth.OrderBy(kv => kv.Key)) Line("contract", c.Value, c.Key);
            foreach (var b in byBuilding) Line("upkeep", -b.Value, b.Key);
            Line("wages", -wages);
            Line("evumin", -evumin);
            Line("bonus", -bonuses);
            Line("launch_fee", -LaunchFeesMonth);
            foreach (var d in Depts)
            {
                string id = Core.Depts.Id(d.Kind);
                Line("dept_" + id, -r.Sums[(int)d.Kind]);
                if (r.Cuts[(int)d.Kind] > 0)
                    Line("severance_" + id, -r.Cuts[(int)d.Kind] * m.SeveranceMonths, "lack of money: cut " + r.Cuts[(int)d.Kind].ToString("F0"));
            }
            foreach (var w in WolfMonth.OrderBy(kv => kv.Key)) Line("wolf", -w.Value, w.Key);
            report.Science = ScienceMonth;
            report.Done.AddRange(DoneThisMonth);
            DoneThisMonth.Clear();
            report.During.AddRange(DuringMonth);

            // Money: one change of the account; the journal has the lines. Then the account is read back: a stock clamp or
            // another mod's modifier would otherwise make the report lie.
            if (Math.Abs(r.FundsAfter - funds) > 1e-6)
                OwnFunds(r.FundsAfter - funds);
            double real = Funding.Instance.Funds;
            if (Math.Abs(real - r.FundsAfter) > 0.5)
            {
                Debug.LogError($"[Homestead] finance: payday left the account at {real:F0}, not {r.FundsAfter:F0} (stock clamp or another mod)");
                report.FundsAfter = real;
            }
            foreach (var d in Depts)
            {
                double newSum = r.Sums[(int)d.Kind];
                d.Paid = DeptMath.PaidAfterSum(d.Paid, d.Sum, newSum);
                d.Sum = newSum;
            }
            WolfDebt = r.WolfDebtAfter;
            FacilitiesClosed = r.CloseFacilities;
            LaunchesWhileClosed = 0;

            // Reputation: inflow of the month, then the decay (SetReputation, no stock curve: T30).
            if (!double.IsNaN(RepAfterPayday))
            {
                RepInflow.Add(rep - RepAfterPayday);
                while (RepInflow.Count > InflowMonthsKept) RepInflow.RemoveAt(0);
            }
            Reputation.Instance.SetReputation((float)r.ReputationAfter, TransactionReasons.None);
            RepAfterPayday = Reputation.CurrentRep;

            LaunchFeesMonth = 0;
            Bookings.NewMonth();
            ScienceMonth = 0;
            WolfMonth.Clear();
            ContractMonth.Clear();
            Reports.Add(report);
            Diagnostics.CareerEvents.Fire("payday", () => Diagnostics.CareerEvents.F(
                "number", r.Number, "base", r.Base,   // money-Cr2-10: the change of the base seen in the log itself
                "funds_before", report.FundsBefore, "funds_after", report.FundsAfter, "income", r.Income, "contracts", input.Contracts,
                "rep_before", report.RepBefore, "rep_after", report.RepAfter,
                "wolf_debt_before", report.WolfDebtBefore, "wolf_debt_after", report.WolfDebtAfter,
                "expenses", r.Expenses, "sums", r.SumsTotal, "cuts", r.CutsTotal, "severance", r.Severance,
                "closed", r.CloseFacilities, "science", report.Science, "done", report.Done.Cast<object>().ToList(),
                "lines", report.Lines.Select(x => (object)Diagnostics.CareerEvents.F(
                    "article", x.Article, "amount", x.Amount, "note", x.Note, "at", x.Time)).ToList(),
                // paid during the month (raises, severances, transfers): in the report, not in this payday's money
                "during", report.During.Select(x => (object)Diagnostics.CareerEvents.F(
                    "article", x.Article, "amount", x.Amount, "note", x.Note, "at", x.Time)).ToList()));
            DuringMonth.Clear();   // after the report is kept: a failed payday leaves them for the next one
            while (Reports.Count > ReportsKept) Reports.RemoveAt(0);
            try
            {
                Announce(report, r);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: payday done, but its report was not shown: {e}");
            }
        }

        void Announce(MonthReport report, PaydayResult r)
        {
            var sb = new StringBuilder();
            sb.Append($"[Homestead] payday UT {report.Time:F0}: funds {report.FundsBefore:F0} -> {report.FundsAfter:F0}, ");
            sb.Append($"income {r.Income:F0}, contracts {report.Lines.Where(l => l.Article == "contract").Sum(l => l.Amount):F0}, step 2 {r.Expenses:F0}, sums {r.SumsTotal:F0}, cuts {r.CutsTotal:F0}, ");
            sb.Append($"severance {r.Severance:F0}, WOLF debt {report.WolfDebtBefore:F0} -> {report.WolfDebtAfter:F0}, ");
            sb.Append($"reputation {report.RepBefore:F3} -> {report.RepAfter:F3}");
            if (r.CloseFacilities) sb.Append(", Astronaut Complex, SPH and VAB closed until the next payday");
            if (report.Done.Count > 0) sb.Append("; done: " + string.Join("; ", report.Done));
            Debug.Log(sb.ToString());

            string title = Localizer.Format("#LOC_Homestead_Finance_PaydayTitle");
            var text = new StringBuilder();
            text.AppendLine(Localizer.Format("#LOC_Homestead_Finance_PaydayFunds", Money(report.FundsBefore), Money(report.FundsAfter)));
            foreach (var g in report.Lines.GroupBy(l => l.Article))
                text.AppendLine($"{ArticleName(g.Key)}: {Money(g.Sum(l => l.Amount))}");
            if (r.Cut)
                text.AppendLine(Localizer.Format("#LOC_Homestead_Finance_PaydayCut", Money(r.CutsTotal), Money(r.Severance)));
            if (r.CloseFacilities)
                text.AppendLine(Localizer.Format("#LOC_Homestead_Finance_PaydayClosed"));
            foreach (var d in report.Done) text.AppendLine(d);
            if (Finances.PaydayMessage)
                MessageSystem.Instance?.AddMessage(new MessageSystem.Message(title, text.ToString(),
                    MessageSystemButton.MessageButtonColor.YELLOW, MessageSystemButton.ButtonIcons.MESSAGE));
            // Autopause 4: the stop (by its switch) and a line in the centre, also when the report message is off.
            Autopause.Autopauses.Event(Autopause.Core.AutopauseKind.Payday,
                Localizer.Format("#LOC_Homestead_Auto_Msg_Payday", Money(report.FundsBefore), Money(report.FundsAfter)));
        }

        public static string ArticleName(string article)
        {
            string key = "#LOC_Homestead_Finance_Article_" + article;
            string s = Localizer.Format(key);
            return s == key || string.IsNullOrEmpty(s) ? article : s;
        }

        /// <summary>Whole funds as the new windows write them (NumberFormat: thousands by a no-break space, «-» for minus);
        /// the system culture gave «2,000» in a Russian game.</summary>
        public static string Money(double v) =>
            UI.Core.NumberFormat.Whole(v, Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru")) ?? "-";

        /// <summary>The window's settings changed: the payday alarm takes the warp setting again.</summary>
        public void SettingsChanged() => SetAlarm();

        void SetAlarm()
        {
            try
            {
                if (AlarmClockScenario.Instance == null) return;
                string title = Localizer.Format("#LOC_Homestead_Finance_AlarmTitle");
                foreach (var a in AlarmClockScenario.Instance.alarms.Values.ToList())
                    if (a is AlarmTypeRaw raw && raw.title == title && raw.ut <= NextPayday + 1)
                        AlarmClockScenario.DeleteAlarm(raw);
                AlarmClockScenario.AddAlarm(new AlarmTypeRaw
                {
                    title = title,
                    description = Localizer.Format("#LOC_Homestead_Finance_AlarmText"),
                    actions =
                    {
                        // The autopause driver brings the warp down before the payday at the pace of its setting (it has the
                        // payday among its events when its switch is on); the alarm's own KillWarp began earlier, at the stock
                        // pace, and took the lead — the warp-down lasted ~10 s (player's word 2026-11-15). The payday itself
                        // stops the warp (the autopause event), the alarm only reminds.
                        warp = AlarmActions.WarpEnum.DoNothing,
                        message = AlarmActions.MessageEnum.Yes,
                    },
                    ut = NextPayday,
                });
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] finance: payday alarm not set: {e}");
            }
        }
        #endregion

        /// <summary>A launch fee (rollout deposit or takeoff, LaunchFees): into the month's launch fees, paid on payday.</summary>
        public void BookLaunchFee(bool sph, int amount)
        {
            if (amount <= 0) return;
            LaunchFeesMonth += amount;
            RecordFee(amount);
            // Booked, not paid yet: the money moves on payday (line «launch_fee» of the month); here amount 0, the fee in the note,
            // so a sum of the journal by article counts it once (review 2026-11-12).
            AddJournal(new MoneyLine { Time = Now(), Article = "launch_fee_booked", Amount = 0, Note = $"{(sph ? "SPH" : "VAB")} {amount}" });
        }

        /// <summary>
        /// A rollout deposit given back (todo/rollout-refund-tz.md, Г5): the vessel was recovered before a confirmed takeoff
        /// counted it. Its payday has not come — out of the month's launch fees; it has, or not known — onto the account now.
        /// Journal line «launch_fee_refund» (amount = what reached the account; the note says where it went), the launch's fee
        /// for the line «на ракеты» goes down by it. Returns where it went.
        /// </summary>
        public DepositRefund RefundLaunchFee(string vessel, double deposit, int payday)
        {
            var r = LaunchFeeLogic.Refund(deposit, payday, NextPaydayNumber, LaunchFeesMonth);
            if (r.FromMonth > 0) LaunchFeesMonth -= r.FromMonth;
            if (r.ToAccount > 0) OwnFunds(r.ToAccount);
            UnrecordFee(r.FromMonth + r.ToAccount);
            string where = r.FromMonth > 0 ? "month" : "account";
            double amount = r.FromMonth > 0 ? r.FromMonth : r.ToAccount;
            if (amount > 0)
                AddJournal(new MoneyLine
                {
                    Time = Now(), Article = "launch_fee_refund", Amount = r.ToAccount,
                    Note = $"{where} {amount.ToString("R", CultureInfo.InvariantCulture)} {vessel}",
                });
            return r;
        }

        #region Player actions (the window, MCP through reflect_invoke)
        public void AddJournal(MoneyLine l)
        {
            Journal.Add(l);
            while (Journal.Count > JournalKept) Journal.RemoveAt(0);
            Diagnostics.CareerEvents.Fire("hs_money", () => Diagnostics.CareerEvents.F("article", l.Article, "amount", l.Amount,
                "note", l.Note, "at", l.Time));
        }

        /// <summary>
        /// Set a department's sum (ФН5, ФН9, ФН11): "ship", "science", "construction". A raise charges the rest of the month
        /// at once and is refused above funds + WOLF debt; a cut charges severance. Returns "" when done, else why not.
        /// </summary>
        public string SetSum(string dept, double sum)
        {
            if (!Finances.Enabled) return "finance module off";
            if (Funding.Instance == null) return "no Funding in this game";
            var d = Depts.FirstOrDefault(x => Core.Depts.Id(x.Kind) == dept);
            if (d == null) return "unknown department " + dept;
            if (double.IsNaN(sum) || double.IsInfinity(sum) || sum < 0) return "bad sum";
            double now = Now();
            Grow(now);
            double funds = Funding.Instance.Funds;
            var r = Sums.Set(Model, d, Level(d.Kind), sum, MonthShareLeft(now), funds, WolfDebt, SumFloor(d.Kind));   // СЕР27
            if (!r.Allowed)
            {
                Debug.Log($"[Homestead] finance: {dept} sum {sum:F0} refused: {r.Refusal} (max {r.MaxSum:F0})");
                return r.Refusal;
            }
            AllowNegativeAccount();   // a severance may take the account below zero
            double cost = r.Charge + r.Severance;
            if (cost > 0)
                OwnFunds(-cost);
            void During(string article, double amount)
            {
                var l = new MoneyLine { Time = now, Article = article + dept, Amount = amount, Note = $"{d.Sum:F0} -> {sum:F0}" };
                AddJournal(l);
                DuringMonth.Add(l);   // ФН11: severance «строкой в отчёте» — the next payday's report
            }
            if (r.Charge > 0) During("raise_", -r.Charge);
            if (r.Severance > 0) During("severance_", -r.Severance);
            Debug.Log($"[Homestead] finance: {dept} sum {d.Sum:F0} -> {sum:F0}, charge {r.Charge:F0}, severance {r.Severance:F0}, " +
                      $"paid output {r.PaidBefore:F3} -> {r.PaidAfter:F3}");
            double from = d.Sum;
            Diagnostics.CareerEvents.Fire("dept_sum", () => Diagnostics.CareerEvents.F("dept", dept, "by", "player", "from", from,
                "to", sum, "charge", r.Charge, "severance", r.Severance, "paid_before", r.PaidBefore, "paid_after", r.PaidAfter,
                "max_after", Core.DeptMath.MaxOut(Model, d.Kind, sum, Level(d.Kind))));
            d.Paid = r.PaidAfter;
            d.Sum = sum;
            Autopause.Autopauses.Changed = true;
            return "";
        }

        /// <summary>One line per department, the queues and the clock, for KSP.log and MCP.</summary>
        public string Status()
        {
            if (!Finances.Enabled) return "finance module off";
            var m = Model;
            double now = Now();
            var sb = new StringBuilder();
            sb.Append($"UT {now:F0}, next payday {NextPayday:F0} ({MonthShareLeft(now):F3} of the month left), WOLF debt {WolfDebt:F0}, ");
            sb.Append($"closed {FacilitiesClosed}; ");
            foreach (var d in Depts)
            {
                double max = DeptMath.MaxOut(m, d.Kind, d.Sum, Level(d.Kind));
                sb.Append($"{Core.Depts.Id(d.Kind)}: level {Level(d.Kind)}, sum {d.Sum:F0}, paid {d.Paid:F4}/{max:F4}, ");
                sb.Append($"duty {m[d.Kind].BasePoints:G}; ");
            }
            sb.Append($"science queue {Science.Topics.Count} topics, {Science.Left:F2} left, uncredited {ScienceUncredited:F3}; ");
            sb.Append("buildings: " + (Buildings.Jobs.Count == 0 ? "none" :
                string.Join(", ", Buildings.Jobs.Select(j => $"{j.Name} -> {j.ToLevel} {(j.Done ? "done" : $"{j.Total - j.Left:F1}/{j.Total:F1} t")}"))));
            sb.Append($"; crew {Crew.Records.Count}");
            return sb.ToString();
        }
        #endregion
    }
}
