using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// «Отделы» (section 11): a row per department — sum, norm of the level, output now and the paid maximum, the duty shift,
    /// price of a point at the sum, the queue and its term, the forecast (ФН13), the idle threshold (ФН11); under the table
    /// the line «на ракеты» (ФН67). Decisions: the sum field and «Задать» (a raise not above funds + WOLF debt, ФН5; a cut
    /// shows the severance and the output before it is set, ФН12), the order of the building queue (ФН15), «Перевести в
    /// космос» at the ship and construction departments (ФН26: grey with the number that stops it; a question with the
    /// output, the sum, the severance and the brigade before it is done). The two queues of work as tables: construction with
    /// «Выше» and «Отменить» (Ф40: the work done is lost, a question first when there is some), ships with «Выше» and «Отменить»
    /// by the rules of the ships window (Ф41); the store and the ships' own buttons stay in that window (Ф-12).
    /// </summary>
    public class DepartmentsTab : FinTab
    {
        public override string Id => "departments";
        public override string Name => L("Tab_Departments");

        // Column widths (sum with the gaps fits HsStyle.FinanceWidth): the department table, the queue lists.
        const float WName = 96, WSum = 92, WNorm = 46, WOut = 92, WQueue = 56, WPrice = 70, WLeft = 120, WUp = 60, WCancel = 84;

        sealed class Row
        {
            public Dept Kind;
            public HsField Field;
            public TextMeshProUGUI Norm, Out, Queue, Price, Detail, Forecast;
            public WarningBlock Warning;
            public HsButton Transfer;
            public double SyncedSum = -1;
        }

        readonly List<Row> rows = new List<Row>();
        HsButton setButton, cancelButton;
        TextMeshProUGUI status;
        WarningBlock rocketWarning;
        KeyValueTable rockets;
        Transform buildingList;
        TextMeshProUGUI scienceLine, buildingEmpty;
        readonly List<QueueRow> buildingRows = new List<QueueRow>();
        readonly List<string> buildingIds = new List<string>();
        FinanceScenario scenario;

        public override void Build(Transform body)
        {
            var root = Section(body);
            var h1 = new HsRow(root, false);
            // «?» hints on the header (todo/ui-hints-tz.md, item 1: the player asked for these six).
            HsHint.On(h1.Label(L("ColDept"), WName, HsStyle.SizeLabel, HsStyle.Lichen), "Fin_Dept_Dept");
            HsHint.On(HeaderCell(h1, L("ColSum"), WSum), "Fin_Dept_Sum");
            HsHint.On(HeaderCell(h1, L("ColNorm"), WNorm), "Fin_Dept_Norm");
            HsHint.On(HeaderCell(h1, L("ColOut"), WOut), "Fin_Dept_Out");
            HsHint.On(HeaderCell(h1, L("ColQueue"), WQueue), "Fin_Dept_Queue");
            HsHint.On(HeaderCell(h1, L("ColPrice"), WPrice), "Fin_Dept_Price");
            var h2 = new HsRow(root, false, HsStyle.RowHeight - HsStyle.Step);
            h2.Label("", WName);
            HeaderCell(h2, L("UnitPerMonth"), WSum);
            HeaderCell(h2, L("UnitPointsShort"), WNorm);
            HeaderCell(h2, L("UnitNowMax"), WOut);
            HeaderCell(h2, L("UnitMonths"), WQueue);
            HeaderCell(h2, L("UnitFunds"), WPrice);

            foreach (var d in Depts.All)
            {
                var r = new Row { Kind = d };
                var line = new HsRow(root, rows.Count % 2 == 1, HsStyle.FieldHeight + HsStyle.Step);
                line.Label(DeptName(d), WName);
                r.Field = HsField.Create(line.T, WSum);
                r.Field.Changed = () => Changed(r);
                r.Norm = line.Number(WNorm);
                r.Out = line.Number(WOut);
                r.Queue = line.Number(WQueue);
                r.Price = line.Number(WPrice);
                var detail = HsUi.Vertical(root, "detail", HsStyle.Step / 2,
                    new RectOffset(HsStyle.Step, HsStyle.Step, HsStyle.Step / 2, HsStyle.Step * 2));
                r.Detail = HsUi.Text(detail.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
                r.Forecast = HsUi.Text(detail.transform, "", HsStyle.SizeLabel, HsStyle.Birch);
                r.Warning = new WarningBlock(detail.transform);
                if (Transfers.Sends(d))
                {
                    var tb = HsUi.Horizontal(detail.transform, "transfer", 0);
                    r.Transfer = HsButton.Create(tb.transform, L("Transfer"), () => AskTransfer(r.Kind), false, 200);
                }
                rows.Add(r);
            }

            var buttons = HsUi.Horizontal(root, "buttons", HsStyle.Step * 2);
            buttons.childAlignment = TextAnchor.MiddleRight;
            HsUi.Layout(buttons, -1, HsStyle.ButtonHeight + HsStyle.Step * 2, 1);
            HsUi.Layout(HsUi.Node(buttons.transform, "space"), -1, -1, 1);
            cancelButton = HsButton.Create(buttons.transform, L("Cancel"), Cancel);
            setButton = HsButton.Create(buttons.transform, L("Set"), Apply, true);
            status = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);

            HsUi.Gap(root, HsStyle.GroupGap);
            rocketWarning = new WarningBlock(root);
            rockets = new KeyValueTable(root, L("Rockets"), L("UnitPerMonth"));

            // The science queue is long (a topic per experiment and place): its own tab «Наука», here one line and the way there
            // (todo/science-queue-tab-tz.md, item 2).
            HsUi.Gap(root, HsStyle.SectionGap);
            HsUi.Text(root, L("ScienceQueue"), HsStyle.SizeHeader, HsStyle.Birch, true);
            scienceLine = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            var sb0 = HsUi.Horizontal(root, "science", 0);
            HsButton.Create(sb0.transform, L("ScienceOpen"), () => Window?.SelectTab(FinanceWindow.ScienceTab), false, 160);

            HsUi.Gap(root, HsStyle.GroupGap);
            HsUi.Text(root, L("BuildingQueue"), HsStyle.SizeHeader, HsStyle.Birch, true);
            buildingList = QueueTable(root, "buildings", L("ColBuilding"), "Fin_BuildQueue");
            buildingEmpty = HsUi.Text(root, L("BuildingQueueEmpty"), HsStyle.SizeLabel, HsStyle.Lichen);
            // ФН42: what the department puts up on Kerbin's surface stands in the same queue; its window is of the Space Center
            var kb = HsUi.Horizontal(root, "kerbin", 0);
            kerbinButton = HsButton.Create(kb.transform, L("KerbinOpen"), Homestead.HomeSites.SitesWindow.Open, false, 160);

            // Ф41: the ship department's queue as a table, as the buildings' (the window «Корабли» keeps its own list with the
            // days; the store and the ships' buttons stay there, Ф-12).
            HsUi.Gap(root, HsStyle.GroupGap);
            HsUi.Text(root, L("ShipQueue"), HsStyle.SizeHeader, HsStyle.Birch, true);
            shipList = QueueTable(root, "ships", L("ColShipJob"), "Ships_Queue");
            shipEmpty = HsUi.Text(root, L("ShipQueueEmpty"), HsStyle.SizeLabel, HsStyle.Lichen);
            shipStore = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            var sb = HsUi.Horizontal(root, "ships", 0);
            shipsButton = HsButton.Create(sb.transform, L("ShipsOpen"), Homestead.Ships.ShipsWindow.Show, false, 160);
        }

        Transform shipList;
        TextMeshProUGUI shipEmpty, shipStore;
        HsButton shipsButton, kerbinButton;
        readonly List<QueueRow> shipRows = new List<QueueRow>();
        readonly List<Homestead.Ships.Core.ShipJob> shipJobs = new List<Homestead.Ships.Core.ShipJob>();

        /// <summary>A line of a queue table: the work, left / total, «Выше», «Отменить».</summary>
        sealed class QueueRow
        {
            public HsRow Row;
            public TextMeshProUGUI Name, Left;
            public HsButton Up, Cancel;
        }

        /// <summary>A queue table's list with its header (the work, «осталось / всего, т» with its hint, room for the two
        /// buttons). The rows end in buttons: no margin at the right (HsRow.FlushRight), the header so too.</summary>
        static Transform QueueTable(Transform root, string name, string firstColumn, string hint)
        {
            var list = HsUi.Vertical(root, name, 0).transform;
            var head = new HsRow(list, false).FlushRight();
            head.Label(firstColumn, -1, HsStyle.SizeLabel, HsStyle.Lichen);
            HsHint.On(HeaderCell(head, L("ColTonnes"), WLeft), hint);
            HsUi.Layout(HsUi.Node(head.T, "space"), WUp + HsStyle.ColGap + WCancel);
            return list;
        }

        static QueueRow AddQueueRow(Transform list, int index, Action<int> up, Action<int> cancel)
        {
            var row = new HsRow(list, index % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            var q = new QueueRow { Row = row, Name = row.Label("", -1), Left = row.Number(WLeft) };
            q.Up = HsButton.Create(row.T, L("Up"), () => up(index), false, WUp);
            q.Cancel = HsButton.Create(row.T, L("Cancel"), () => cancel(index), false, WCancel);
            return q;
        }

        static TextMeshProUGUI HeaderCell(HsRow row, string text, float width)
        {
            var t = row.Number(width, HsStyle.SizeLabel, HsStyle.Lichen);
            t.text = text;
            return t;
        }

        static string SumText(double sum) => Math.Round(sum).ToString("0", CultureInfo.InvariantCulture);

        static bool Parse(string text, out double sum)
        {
            sum = 0;
            if (string.IsNullOrEmpty(text)) return false;
            // The field splits thousands by U+00A0 (HsField: only digits and U+00A0 get in); plain spaces too, in case.
            text = text.Replace(Homestead.UI.Core.NumberFormat.Nbsp.ToString(), "").Replace(" ", "");
            if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) || v < 0) return false;
            sum = v;
            return true;
        }

        void Changed(Row r)
        {
            if (scenario != null && Refresh(scenario)) Window?.FitHeight();
        }

        /// <summary>What a pending new sum does (ФН5, ФН9, ФН11, ФН12, ФН13), checked in order with the money the earlier
        /// rows would take.</summary>
        sealed class Pending
        {
            public Row Row;
            public double NewSum;
            public SetResult Result;
            public bool Valid;
        }

        List<Pending> PendingChanges(FinanceScenario s, out bool anyInvalid)
        {
            var list = new List<Pending>();
            anyInvalid = false;
            double now = FinanceScenario.Now(), share = s.MonthShareLeft(now);
            double funds = Funding.Instance?.Funds ?? 0, debt = s.WolfDebt;
            // Cuts first: their severance comes before the raises' charges, as «Задать» applies them.
            foreach (var r in rows.OrderBy(x => Parse(x.Field.Text, out double v) && v < s.State(x.Kind).Sum ? 0 : 1))
            {
                var st = s.State(r.Kind);
                if (!Parse(r.Field.Text, out double sum))
                {
                    anyInvalid = true;
                    list.Add(new Pending { Row = r, Valid = false });
                    continue;
                }
                if (Math.Abs(sum - st.Sum) < 0.5) continue;
                var res = Sums.Set(s.Model, st, s.Level(r.Kind), sum, share, funds, debt, s.SumFloor(r.Kind));   // СЕР27
                var p = new Pending { Row = r, NewSum = sum, Result = res, Valid = res.Allowed };
                if (!res.Allowed) anyInvalid = true;
                else funds -= res.Charge + res.Severance;
                list.Add(p);
            }
            return list;
        }

        void Apply()
        {
            var s = FinanceScenario.Instance;
            if (s == null) return;
            var pending = PendingChanges(s, out bool invalid);
            if (invalid || pending.Count == 0) return;
            var done = new List<string>();
            foreach (var p in pending)
            {
                string why = s.SetSum(Depts.Id(p.Row.Kind), p.NewSum);
                if (why != "")
                {
                    // The ones before are set and charged already: say both.
                    string text = L("SetRefused", DeptName(p.Row.Kind), why);
                    if (done.Count > 0) text = L("SetDone", string.Join(", ", done)) + " " + text;
                    HsUi.Set(status, text, HsStyle.Ember);
                    Resync(s, true);
                    return;
                }
                done.Add(L("SetOne", DeptName(p.Row.Kind), F(p.NewSum)));
            }
            HsUi.Set(status, L("SetDone", string.Join(", ", done)), HsStyle.Lichen);
            Resync(s, true);
            Refresh(s);
        }

        void Cancel()
        {
            var s = FinanceScenario.Instance;
            if (s == null) return;
            Resync(s, true);
            HsUi.Set(status, "");
            Refresh(s);
        }

        /// <summary>Put the department sums into the fields; a field the player is editing is left alone unless forced.</summary>
        void Resync(FinanceScenario s, bool force)
        {
            foreach (var r in rows)
            {
                double sum = s.State(r.Kind).Sum;
                bool edited = Parse(r.Field.Text, out double typed) ? Math.Abs(typed - r.SyncedSum) >= 0.5 : r.Field.Text != "";
                if (force || (!r.Field.Focused && !edited) || r.SyncedSum < 0)
                {
                    r.Field.Text = SumText(sum);
                    r.SyncedSum = sum;
                }
            }
        }

        public override bool Refresh(FinanceScenario s)
        {
            scenario = s;
            var m = s.Model;
            bool changed = false;
            Resync(s, false);
            var pending = PendingChanges(s, out bool invalid);
            var o = s.Summary();
            double funds = Funding.Instance?.Funds ?? 0;
            // ДНВ4, ДН-К2: how long the money lasts with all the allowed new sums together (room after their charges and
            // severances, the month's balance with the new sums) — Overview.MonthsLeftAt, the summary's own function.
            double roomAfter = o.Room, balanceAfter = o.Balance;
            foreach (var q in pending)
                if (q.Valid && q.Result != null && q.Result.Allowed)
                {
                    roomAfter -= q.Result.Charge + q.Result.Severance;
                    balanceAfter += s.State(q.Row.Kind).Sum - q.NewSum;
                }
            double moneyAfter = Overview.MonthsLeftAt(m, roomAfter, balanceAfter, Reputation.CurrentRep, s.NextPaydayNumber);

            foreach (var r in rows)
            {
                var st = s.State(r.Kind);
                int level = s.Level(r.Kind);
                var dm = m[r.Kind];
                double max = DeptMath.MaxOut(m, r.Kind, st.Sum, level);
                HsUi.Set(r.Norm, N(dm.NormAt(level), 0));
                HsUi.Set(r.Out, N(st.Paid, 1) + " / " + N(max, 1));
                HsUi.Set(r.Price, max > 0 && st.Sum > 0 ? F(st.Sum / max) : None);
                double reserve = r.Kind == Dept.Ship ? s.ShipReserve() : 0;   // СЕР25: the routes' reserve before the queue
                HsUi.Set(r.Queue, QueueMonths(s, r.Kind, st.Paid, max, st.Sum, reserve));

                var fc = DeptMath.Forecast(m, r.Kind, st.Paid, st.Sum, st.Sum, level);
                string detail = L("Detail", N(dm.BasePoints, 1), N(fc.AfterMonth, 1), N(fc.AfterYear, 1));  // paid output, duty apart
                if (st.Sum > 0)
                    detail += " " + L("DetailIdle", Months(DeptMath.IdleThresholdMonths(m, r.Kind, st.Sum, level, st.Paid, out _, out _)));
                if (reserve > 0)   // Н-20
                    detail += "\n" + L("DetailReserve", N(reserve, 2), F(Math.Ceiling(s.SumFloor(r.Kind))));
                HsHint.Set(r.Detail, detail, "Fin_Dept_Detail");

                if (r.Transfer != null)
                {
                    var t = s.TransferCheck(r.Kind);
                    r.Transfer.SetEnabled(t.Allowed, TransferWhyNot(t));
                    r.Transfer.SetTip(L("TransferTip", F(t.Severance), N(t.PaidBefore, 1), N(t.PaidAfter, 1), F(t.SumAfter)));
                }

                var p = pending.FirstOrDefault(x => x.Row == r);
                bool unparsable = p != null && p.Result == null;
                r.Field.SetInvalid(p != null && !p.Valid);
                if (p == null)
                {
                    HsUi.Show(r.Forecast, false);
                    changed |= r.Warning.Hide();
                    continue;
                }
                HsUi.Show(r.Forecast, true);
                if (unparsable)
                {
                    HsUi.Set(r.Forecast, L("FcBadNumber"), HsStyle.Ember);
                    changed |= r.Warning.Hide();
                    continue;
                }
                var res = p.Result;
                var f = DeptMath.Forecast(m, r.Kind, st.Paid, st.Sum, p.NewSum, level);
                double sumsAfter = o.Sums - st.Sum + p.NewSum;
                double allowedAfter = Obligations.Allowed(m, Reputation.CurrentRep, o.RepInflowAvg, o.Upkeep + o.Wages + o.Evumin, sumsAfter, contracts: o.Contracts);
                string text = L("Fc", N(f.Now, 1), N(f.AfterMonth, 1), N(f.AfterYear, 1), N(f.Max, 1),
                    f.Max > 0 ? F(f.PriceAtMax) : None) + " " + L("FcColonies", F(allowedAfter));
                if (res.Allowed)
                {
                    // ДНВ2, ДН-К1: the queue at this sum, the department growing towards its maximum — the column's function
                    double amount = QueueAmount(s, r.Kind);
                    double n = DeptMath.MonthsForAmount(m, r.Kind, DeptMath.PaidAfterSum(st.Paid, st.Sum, p.NewSum), f.Max, p.NewSum, amount,
                        reserve);
                    text += " " + (amount <= 0 ? L("FcQueueEmpty") : double.IsInfinity(n) || double.IsNaN(n) ? L("FcQueueNever") : L("FcQueue", Months(n)));
                    text += " " + (double.IsInfinity(moneyAfter) ? L("FcMoneyCovered") : L("FcMoney", Months(moneyAfter)));
                }
                if (reserve > 0)   // Н-20: the floor now and at the new sum (a raise lifts it at once, ФН5 + СЕР27)
                    text += " " + L("FcReserve", N(reserve, 2), F(Math.Ceiling(res.Floor)),
                        F(Math.Ceiling(Core.Reserve.Floor(p.NewSum, DeptMath.PaidAfterSum(st.Paid, st.Sum, p.NewSum), reserve))));
                if (!res.Allowed && res.BelowFloor)
                    HsUi.Set(r.Forecast, L("FcBelowFloor", F(Math.Ceiling(res.Floor))) + " " + text, HsStyle.Ember);
                else if (!res.Allowed)
                    HsUi.Set(r.Forecast, L("FcTooMuch", F(Math.Max(st.Sum, Math.Floor(res.MaxSum)))) + " " + text, HsStyle.Ember);
                else if (res.Charge > 0)
                    HsUi.Set(r.Forecast, L("FcRaise", F(res.Charge)) + " " + text, HsStyle.Birch);
                else
                    HsUi.Set(r.Forecast, text, HsStyle.Birch);
                if (res.Allowed && res.Severance > 0)
                    changed |= r.Warning.Set(L("FcCut1", F(res.Severance), F(st.Sum - p.NewSum)),
                        res.MonthsBack < 0.05   // «0,0 months» in the window: a department a hair below its maximum, a cut of 10 %
                            ? L("FcCut2Now", N(res.PaidBefore, 1), N(res.PaidAfter, 1))
                            : L("FcCut2", N(res.PaidBefore, 1), N(res.PaidAfter, 1), Months(res.MonthsBack)));
                else
                    changed |= r.Warning.Hide();
            }

            if (pending.Count == 0)
            {
                setButton.SetEnabled(false, L("SetNothing"));
                cancelButton.SetEnabled(false, L("SetNothing"));
            }
            else
            {
                cancelButton.SetEnabled(true);
                if (invalid) setButton.SetEnabled(false, L("SetInvalid", F(funds + Payday.Debt(funds, s.WolfDebt))));
                else setButton.SetEnabled(true);
            }
            changed |= pending.Count > 0;   // the forecast lines come and go

            changed |= SummaryTab.RocketLines(o.Rockets, m, rocketWarning, rockets);
            HsUi.Set(scienceLine, ScienceTab.Line(s));
            changed |= BuildingQueue(s);
            changed |= ShipQueue(s);
            int ready = s.Yard.Ships.Count(x => x.State != Homestead.Ships.Core.ShipState.Building);
            HsUi.Set(shipStore, L("ShipStoreLine", ready));
            bool here = HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.EDITOR;
            shipsButton.SetEnabled(here, L("ShipsOnlyKsc"));
            kerbinButton.SetEnabled(Homestead.HomeSites.SitesWindow.Here, Localizer.Format("#LOC_Homestead_KSite_OnlyCenter"));
            return changed;
        }

        /// <summary>Why «Перевести в космос» is grey, with the number that stops it (ФН26).</summary>
        string TransferWhyNot(TransferResult t)
        {
            switch (t.Refusal)
            {
                case TransferRefusal.Output: return L("TransferNoOutput", N(t.PaidBefore, 1), N(scenario.Model.TransferPointsLost, 0));
                case TransferRefusal.Reserve:   // СЕР29
                    return L("TransferNoReserve", N(t.PaidBefore, 1), N(scenario.Model.TransferPointsLost, 0), N(scenario.ShipReserve(), 2));
                case TransferRefusal.Complex: return L("TransferNoRoom", Transfers.Brigade.Length, t.ComplexRoom);
                case TransferRefusal.Money: return L("TransferNoMoney", F(t.Severance), F(t.Room));
                default: return null;
            }
        }

        /// <summary>The question before the transfer: what the department loses, the severance, the brigade (ФН26).</summary>
        void AskTransfer(Dept d)
        {
            var s = FinanceScenario.Instance;
            if (s == null) return;
            var t = s.TransferCheck(d);
            double funds = Funding.Instance?.Funds ?? 0;
            var lines = new List<string>
            {
                L("TransferAsk1", DeptName(d), N(t.PaidBefore, 1), N(t.PaidAfter, 1), F(t.SumBefore), F(t.SumAfter)),
                L("TransferAsk2", F(t.Severance), F(funds), F(funds - t.Severance)),
                L("TransferAsk3"),
            };
            if (!t.Allowed) lines.Add(TransferWhyNot(t));
            var missing = FinanceScenario.MissingBrigadeTraits();
            if (missing.Count > 0) lines.Add(L("TransferNoTraits", string.Join(", ", missing)));
            var options = new List<DialogGUIBase>();
            if (t.Allowed && missing.Count == 0)
                options.Add(new DialogGUIButton(L("Transfer"), () =>
                {
                    string why;
                    try
                    {
                        why = s.TransferToSpace(Depts.Id(d));
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] finance: transfer of {Depts.Id(d)} failed: {e}");
                        why = L("TransferError");
                    }
                    if (why != "")
                    {
                        // Refused since the question opened (a payday between): the reason in the player's language.
                        var now = s.TransferCheck(d);
                        if (!now.Allowed) why = TransferWhyNot(now);
                    }
                    HsUi.Set(status, why == "" ? L("TransferDone", DeptName(d), F(t.Severance)) : L("TransferFailed", why),
                        why == "" ? HsStyle.Lichen : HsStyle.Ember);
                    Resync(s, true);
                    Refresh(s);
                }, true));
            options.Add(new DialogGUIButton(L("Cancel"), () => { }, true));
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadTransfer", string.Join("\n\n", lines), L("TransferTitle"), HighLogic.UISkin, 420,
                    options.ToArray()), false, HighLogic.UISkin);
        }

        /// <summary>The department's queue in the units of DeptMath.MonthsForAmount (it divides the tonnes by the month days
        /// itself — not divided here, money-Cr2-4): ships — the work left of the yard's jobs, t; construction — of the upgrades
        /// not done, t; science — the units left.</summary>
        static double QueueAmount(FinanceScenario s, Dept d)
        {
            if (d == Dept.Science) return s.Science.Left;
            if (d == Dept.Construction) return s.Buildings.Jobs.Where(j => !j.Done).Sum(j => j.Left);
            return s.Yard.Jobs.Sum(j => j.Left);
        }

        /// <summary>The column «Очередь» (ФН13, ДН-К1): months of the queue at the sum of now, the output growing towards the
        /// maximum of that sum, duty shift included — DeptMath.MonthsForAmount, the function the autopause «queue done» uses
        /// (FinanceScenario.WorkUT), so the column, the forecast line and the autopause agree.</summary>
        static string QueueMonths(FinanceScenario s, Dept d, double paid, double max, double sum, double reserve)
        {
            double amount = QueueAmount(s, d);
            if (amount <= 0) return N(0, 0);
            double months = DeptMath.MonthsForAmount(s.Model, d, paid, max, sum, amount, reserve);
            return double.IsInfinity(months) || double.IsNaN(months) ? L("Never") : Months(months);
        }

        bool BuildingQueue(FinanceScenario s)
        {
            bool changed = false;
            var jobs = s.Buildings.Jobs;
            while (buildingRows.Count < jobs.Count)
            {
                buildingRows.Add(AddQueueRow(buildingList, buildingRows.Count, MoveUp, AskCancelUpgrade));
                changed = true;
            }
            buildingIds.Clear();
            for (int i = 0; i < buildingRows.Count; i++)
            {
                var q = buildingRows[i];
                bool on = i < jobs.Count;
                if (q.Row.Group.gameObject.activeSelf != on) changed = true;
                HsUi.Show(q.Row.Group, on);
                if (!on) continue;
                var j = jobs[i];
                buildingIds.Add(j.FacilityId);
                var site = j as Core.SiteJob;
                HsUi.Set(q.Name, site != null ? Homestead.HomeSites.Sites.Title(site) + (j.Done ? " " + L("JobSiteWaits") : "")
                    : L("JobName", Building(j.FacilityId), j.ToLevel) + (j.Done ? " " + L("JobHeld") : ""));
                HsUi.Set(q.Left, N(j.Left, 1) + " / " + N(j.Total, 1));
                q.Up.SetEnabled(i > 0, L("UpFirst"));
                q.Cancel.SetEnabled(!j.Done || site != null, L("CancelBuilt"));
            }
            HsUi.Show(buildingList, jobs.Count > 0);
            HsUi.Show(buildingEmpty, jobs.Count == 0);
            return changed;
        }

        void MoveUp(int index)
        {
            var s = FinanceScenario.Instance;
            if (s == null || index >= buildingIds.Count) return;
            s.MoveUpgradeUp(buildingIds[index]);
            Refresh(s);
        }

        /// <summary>Ф40: «Отменить» of an upgrade. With work done on it — first a question with the number (it is lost);
        /// without — at once. The job is the one shown at the last refresh: gone or built since — said, nothing cancelled.</summary>
        void AskCancelUpgrade(int index)
        {
            var s = FinanceScenario.Instance;
            if (s == null) return;
            var j = index < buildingIds.Count ? s.Buildings.Jobs.Find(x => x.FacilityId == buildingIds[index]) : null;
            if (j == null)
            {
                Say(L("CancelGone"));
                Refresh(s);
                return;
            }
            if (j is Core.SiteJob)   // paid when queued: its own question, with the money that comes back
            {
                Homestead.HomeSites.SitesWindow.AskCancel(j.FacilityId, () =>
                {
                    Refresh(s);
                    Window?.FitHeight();
                });
                return;
            }
            if (j.Done)   // the work ended after the last refresh: the button was not grey yet
            {
                Say(L("CancelBuilt"));
                Refresh(s);
                return;
            }
            double done = Core.BuildingQueue.WorkDone(j);
            if (done < 0.05)   // «0,0 т» in the question says nothing: cancel at once
            {
                CancelUpgrade(s, j);
                return;
            }
            string what = L("JobName", Building(j.FacilityId), j.ToLevel);
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadCancelUpgrade", L("CancelAsk", what, N(done, 1), N(j.Total, 1)), L("CancelTitle"),
                    HighLogic.UISkin, 380,
                    new DialogGUIButton(L("CancelYes"), () => CancelUpgrade(s, j), true),
                    new DialogGUIButton(L("CancelNo"), () => { }, true)), false, HighLogic.UISkin);
        }

        /// <summary>Cancel the very job the player saw (the dialog is not modal and time runs: by the time of «Отменить
        /// улучшение» the job may be built, or the next level of the building queued in its place). A KSP dialog button is
        /// not guarded like HsButton: an exception here would leave the dialog open with nothing said.</summary>
        void CancelUpgrade(FinanceScenario s, Core.BuildingJob shown)
        {
            try
            {
                var now = s.Buildings.Jobs.Find(x => x.FacilityId == shown.FacilityId);
                string why = now != shown ? L("CancelGone") : s.CancelUpgrade(shown.FacilityId);
                if (why != "") Say(why);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: cancel of the upgrade {shown?.FacilityId} failed: {e}");
                Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            try
            {
                Refresh(s);
                Window?.FitHeight();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: refresh after a cancel failed: {e}");
            }
        }

        /// <summary>A refusal of a queue button: on the screen — the status line of the tab is far above the queues.</summary>
        static void Say(string text) => ScreenMessages.PostScreenMessage(text, 6f, ScreenMessageStyle.UPPER_CENTER);

        /// <summary>Ф41: the ship department's jobs as a table, in queue order: the job as the window «Корабли» names it,
        /// left / total t, «Выше», «Отменить» (by the rules of that window: a pad's reconditioning is not cancelled).</summary>
        bool ShipQueue(FinanceScenario s)
        {
            bool changed = false;
            var jobs = s.Yard.Jobs;
            while (shipRows.Count < jobs.Count)
            {
                shipRows.Add(AddQueueRow(shipList, shipRows.Count, MoveShipUp, CancelShipJob));
                changed = true;
            }
            shipJobs.Clear();
            for (int i = 0; i < shipRows.Count; i++)
            {
                var q = shipRows[i];
                bool on = i < jobs.Count;
                if (q.Row.Group.gameObject.activeSelf != on) changed = true;
                HsUi.Show(q.Row.Group, on);
                if (!on) continue;
                var j = jobs[i];
                shipJobs.Add(j);
                HsUi.Set(q.Name, Homestead.Ships.ShipsWindow.JobText(j));
                HsUi.Set(q.Left, N(j.Left, 1) + " / " + N(j.Total, 1));
                q.Up.SetEnabled(i > 0, L("UpFirst"));
                q.Cancel.SetEnabled(j.Kind != Homestead.Ships.Core.ShipJobKind.Recondition, L("CancelRecondition"));
            }
            HsUi.Show(shipList, jobs.Count > 0);
            HsUi.Show(shipEmpty, jobs.Count == 0);
            return changed;
        }

        /// <summary>«Выше» of the job shown in this row at the last refresh (up to 0,5 s ago; under warp jobs end and pad
        /// work comes in ahead of the builds meanwhile): found by the object, not by the row's number; gone — said.</summary>
        void MoveShipUp(int index)
        {
            var s = FinanceScenario.Instance;
            if (s == null) return;
            int at = index < shipJobs.Count ? s.Yard.Jobs.IndexOf(shipJobs[index]) : -1;
            if (at < 0) Say(L("ShipJobGone"));
            else s.MoveShipJobUp(at);
            Refresh(s);
        }

        void CancelShipJob(int index)
        {
            var s = FinanceScenario.Instance;
            if (s == null) return;
            var job = index < shipJobs.Count ? shipJobs[index] : null;
            if (job == null || !s.Yard.Jobs.Contains(job)) Say(L("ShipJobGone"));
            else if (job.ShipId != null)   // a pad's reconditioning has no cancel: its button is grey
            {
                string why = s.CancelShip(job.ShipId);
                if (why != null) Say(why);
            }
            Refresh(s);
            Window?.FitHeight();
        }
    }
}
