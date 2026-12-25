using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.UI;
using Homestead.UI.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Finance
{
    /// <summary>Notes of journal and report lines in the player's language (the scenario writes them language-free).</summary>
    static class Notes
    {
        static double Num(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;

        public static string Of(MoneyLine l)
        {
            string a = l.Article ?? "", n = l.Note ?? "";
            if (a == "income") return FinTab.L("NoteRep", FinTab.N(Num(n), 1));
            if (a == "upkeep") return FinTab.Building(n);
            if (a == "contract") return Exports.KerbinContracts.Title(n);
            if (a == "launch_fee_booked")
            {
                var parts = n.Split(' ');
                return parts.Length == 2 ? FinTab.L("NoteFeeBooked", parts[0], FinTab.F(Num(parts[1]))) : n;
            }
            if (a == "launch_fee_refund")
            {
                // "month|account <amount> <vessel name>" (FinanceScenario.RefundLaunchFee)
                var parts = n.Split(new[] { ' ' }, 3);
                if (parts.Length == 3 && (parts[0] == "month" || parts[0] == "account"))
                    return FinTab.L(parts[0] == "month" ? "NoteFeeRefundMonth" : "NoteFeeRefundAccount", parts[2], FinTab.F(Num(parts[1])));
                return n;
            }
            if (n.StartsWith("lack of money: cut ", StringComparison.Ordinal))
                return FinTab.L("NoteLackCut", FinTab.F(Num(n.Substring("lack of money: cut ".Length))));
            int arrow = n.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow > 0 && (a.StartsWith("raise_", StringComparison.Ordinal) || a.StartsWith("severance_", StringComparison.Ordinal)
                              || a.StartsWith("transfer_", StringComparison.Ordinal)))
                return FinTab.L("NoteSum", FinTab.F(Num(n.Substring(0, arrow))), FinTab.F(Num(n.Substring(arrow + 4))));
            return n;
        }

        /// <summary>A report line's row: upkeep by building, contracts by good and WOLF lines by line, the rest by article.</summary>
        public static string Key(MoneyLine l) => l.Article == "upkeep" || l.Article == "wolf" || l.Article == "contract" ? l.Article + "|" + l.Note : l.Article;

        /// <summary>Rows of the report in the order of the payday (ФН2): income, contracts (ЗК3), step 2, departments, severance, WOLF lines.</summary>
        static readonly string[] Order =
        {
            "income", "contract", "upkeep", "wages", "evumin", "bonus", "launch_fee", "dept_ship", "dept_science", "dept_construction",
            "severance_ship", "severance_science", "severance_construction", "transfer_ship", "transfer_construction", "wolf",
        };

        public static int Rank(string key)
        {
            int bar = key.IndexOf('|');
            int i = Array.IndexOf(Order, bar < 0 ? key : key.Substring(0, bar));
            return i < 0 ? Order.Length : i;
        }

        public static string KeyLabel(string key)
        {
            int bar = key.IndexOf('|');
            if (bar < 0) return FinanceScenario.ArticleName(key);
            string a = key.Substring(0, bar), n = key.Substring(bar + 1);
            return a == "upkeep" ? FinTab.L("ReportUpkeep", FinTab.Building(n)) : a == "contract" ? FinTab.L("ReportContract", Exports.KerbinContracts.Title(n)) : FinTab.L("ReportWolf", WolfLine(n));
        }

        /// <summary>A colony line's name for the player (WolfLine_&lt;line&gt;: «плата за пуск маршрутов»); an unknown line — as it is.</summary>
        static string WolfLine(string line) =>
            KSP.Localization.Localizer.TryGetStringByTag("#LOC_Homestead_FinWin_WolfLine_" + line, out string s) ? s : line;
    }

    /// <summary>
    /// «Отчёт за месяц» (section 11): a row per article — income, upkeep by building, wages, Aevumin, bonuses, launch fees,
    /// departments, severance, every WOLF line — with the month before and the difference; the science topics and buildings
    /// finished. Earlier paydays — by the buttons «Раньше» / «Позже». No decisions here.
    /// </summary>
    public class ReportTab : FinTab
    {
        public override string Id => "report";
        public override string Name => L("Tab_Report");
        const float W = 96;

        int index = -1;   // -1: the latest
        TextMeshProUGUI when, empty, doneTitle, done, after, during;
        HsButton earlier, later;
        RectTransform tableRoot;
        readonly List<(HsRow row, TextMeshProUGUI label, TextMeshProUGUI a, TextMeshProUGUI b, TextMeshProUGUI d)> rows =
            new List<(HsRow, TextMeshProUGUI, TextMeshProUGUI, TextMeshProUGUI, TextMeshProUGUI)>();
        Image totalLine;
        (HsRow row, TextMeshProUGUI label, TextMeshProUGUI a, TextMeshProUGUI b, TextMeshProUGUI d) total;

        public override void Build(Transform body)
        {
            var root = Section(body);
            var nav = HsUi.Horizontal(root, "nav", HsStyle.Step * 2);
            HsUi.Layout(nav, -1, HsStyle.ButtonHeight, 1);
            earlier = HsButton.Create(nav.transform, L("Earlier"), () => Move(-1));
            when = HsUi.Text(nav.transform, "", HsStyle.SizeTable, HsStyle.Birch, false, TextAlignmentOptions.Midline, -1, false);
            later = HsButton.Create(nav.transform, L("Later"), () => Move(1));
            empty = HsUi.Text(root, "", HsStyle.SizeTable, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.Step * 2);

            tableRoot = (RectTransform)HsUi.Vertical(root, "table", 0).transform;
            var head = new HsRow(tableRoot, false);
            head.Label(L("ColArticle"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            Head(head, L("ColThisMonth"));
            Head(head, L("ColPrevMonth"));
            Head(head, L("ColDiff"));
            totalLine = HsUi.Box(tableRoot, "totalLine", HsStyle.Mist, -1, HsStyle.TotalLine);
            var tr = new HsRow(tableRoot, false);
            total = (tr, tr.Label(L("RowTotal"), -1, HsStyle.SizeTable, HsStyle.Birch, true), tr.Number(W, bold: true),
                tr.Number(W, bold: true), tr.Number(W, bold: true));
            HsUi.Gap(root, HsStyle.Step * 2);
            after = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.Step);
            during = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.GroupGap);
            doneTitle = HsUi.Text(root, L("DoneTitle"), HsStyle.SizeHeader, HsStyle.Birch, true);
            done = HsUi.Text(root, "", HsStyle.SizeTable, HsStyle.Birch);
        }

        static void Head(HsRow row, string text) => row.Number(W, HsStyle.SizeLabel, HsStyle.Lichen).text = text;

        void Move(int step)
        {
            var s = FinanceScenario.Instance;
            if (s == null || s.Reports.Count == 0) return;
            int i = index < 0 ? s.Reports.Count - 1 : index;
            i = Math.Max(0, Math.Min(s.Reports.Count - 1, i + step));
            index = i == s.Reports.Count - 1 ? -1 : i;
            if (Refresh(s)) Window?.FitHeight();
        }

        public override bool Refresh(FinanceScenario s)
        {
            bool changed = false;
            int count = s.Reports.Count;
            bool any = count > 0;
            HsUi.Show(tableRoot, any);
            HsUi.Show(after, any);
            HsUi.Show(doneTitle, any);
            HsUi.Show(done, any);
            HsUi.Show(empty, !any);
            if (!any)
            {
                HsUi.Show(during, false);
                HsUi.Set(when, "");
                earlier.SetEnabled(false, L("NoEarlier"));
                later.SetEnabled(false, L("NoLater"));
                HsUi.Set(empty, s.NextPayday < 0 ? L("PaydayNotStarted") : L("NoReports", Date(s.NextPayday)));
                return false;
            }
            int i = index < 0 || index >= count ? count - 1 : index;
            var r = s.Reports[i];
            var prev = i > 0 ? s.Reports[i - 1] : null;
            HsUi.Set(when, L("ReportOf", Date(r.Time)));
            earlier.SetEnabled(i > 0, L("NoEarlier"));
            later.SetEnabled(i < count - 1, L("NoLater"));

            var keys = new List<string> { "income" };   // the income row stays even at zero (a payday skips zero lines)
            keys.AddRange(r.Lines.Select(Notes.Key));
            if (prev != null) keys.AddRange(prev.Lines.Select(Notes.Key));
            keys = keys.Distinct().OrderBy(Notes.Rank).ToList();
            double Sum(MonthReport rep, string key) => rep == null ? double.NaN : rep.Lines.Where(l => Notes.Key(l) == key).Sum(l => l.Amount);

            while (rows.Count < keys.Count)
            {
                var row = new HsRow(tableRoot, rows.Count % 2 == 1);
                rows.Add((row, row.Label("", -1), row.Number(W), row.Number(W), row.Number(W)));
                totalLine.transform.SetAsLastSibling();
                total.row.Group.transform.SetAsLastSibling();
                changed = true;
            }
            for (int k = 0; k < rows.Count; k++)
            {
                bool on = k < keys.Count;
                if (rows[k].row.Group.gameObject.activeSelf != on) changed = true;
                HsUi.Show(rows[k].row.Group, on);
                if (!on) continue;
                double a = Sum(r, keys[k]), b = Sum(prev, keys[k]);
                HsUi.Set(rows[k].label, Notes.KeyLabel(keys[k]));
                Cells(rows[k].a, rows[k].b, rows[k].d, a, b);
            }
            double ta = r.Total, tb = prev?.Total ?? double.NaN;
            Cells(total.a, total.b, total.d, ta, tb);

            string afterText = L("ReportAfter", F(r.FundsBefore), F(r.FundsAfter), N(r.RepBefore, 1), N(r.RepAfter, 1),
                N(r.Science, 1));
            if (r.WolfDebtBefore > 0 || r.WolfDebtAfter > 0)
                afterText += " " + L("ReportDebt", F(r.WolfDebtBefore), F(r.WolfDebtAfter));
            if (r.Closed) afterText += " " + L("ReportClosed");
            HsUi.Set(after, afterText);
            // ФН11: «Задать» money of the month — paid when it was set, so apart from the payday's table
            bool hasDuring = r.During.Count > 0;
            if (during.gameObject.activeSelf != hasDuring) changed = true;
            HsUi.Show(during, hasDuring);
            if (hasDuring)
                HsUi.Set(during, L("ReportDuring", string.Join("; ", r.During.GroupBy(Notes.Key).OrderBy(g => Notes.Rank(g.Key))
                    .Select(g => Notes.KeyLabel(g.Key) + " " + F(g.Sum(l => l.Amount))))));
            HsUi.Set(done, r.Done.Count > 0 ? string.Join("\n", r.Done) : None, r.Done.Count > 0 ? HsStyle.Birch : HsStyle.Lichen);
            return changed;
        }

        static void Cells(TextMeshProUGUI a, TextMeshProUGUI b, TextMeshProUGUI d, double va, double vb)
        {
            HsUi.Set(a, F(va), HsStyle.Birch);
            HsUi.Set(b, double.IsNaN(vb) ? None : F(vb), double.IsNaN(vb) ? HsStyle.Lichen : HsStyle.Birch);
            HsUi.Set(d, double.IsNaN(vb) ? None : NumberFormat.Signed(va - vb, 0, Ru), double.IsNaN(vb) ? HsStyle.Lichen : HsStyle.Birch);
        }
    }

    /// <summary>«Журнал операций» (section 11): every income and expense with its date and reason, newest first; the filter
    /// by article is a button that steps through the articles present. No decisions here.</summary>
    public class JournalTab : FinTab
    {
        public override string Id => "journal";
        public override string Name => L("Tab_Journal");
        const int Shown = 100;
        const float WDate = 92, WArticle = 176, WAmount = 80;

        string filter;
        HsButton filterButton;
        TextMeshProUGUI empty, more;
        RectTransform list;
        readonly List<(HsRow row, TextMeshProUGUI date, TextMeshProUGUI article, TextMeshProUGUI note, TextMeshProUGUI amount)> rows =
            new List<(HsRow, TextMeshProUGUI, TextMeshProUGUI, TextMeshProUGUI, TextMeshProUGUI)>();

        public override void Build(Transform body)
        {
            var root = Section(body);
            var top = HsUi.Horizontal(root, "filter", HsStyle.Step * 2);
            HsUi.Layout(top, -1, HsStyle.ButtonHeight, 1);
            HsUi.Text(top.transform, L("Filter"), HsStyle.SizeLabel, HsStyle.Lichen, false, TextAlignmentOptions.MidlineLeft, -1, false)
                .GetComponent<LayoutElement>().flexibleWidth = -1;
            filterButton = HsButton.Create(top.transform, L("FilterAll"), NextFilter);
            HsUi.Layout(HsUi.Node(top.transform, "space"), -1, -1, 1);
            HsUi.Gap(root, HsStyle.Step * 2);
            list = (RectTransform)HsUi.Vertical(root, "list", 0).transform;
            var head = new HsRow(list, false);
            head.Label(L("ColDate"), WDate, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Label(L("ColArticle"), WArticle, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Label(L("ColReason"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(WAmount, HsStyle.SizeLabel, HsStyle.Lichen).text = L("UnitFunds");
            empty = HsUi.Text(root, L("JournalEmpty"), HsStyle.SizeLabel, HsStyle.Lichen);
            more = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
        }

        static string Group(string article) => article ?? "";

        void NextFilter()
        {
            var s = FinanceScenario.Instance;
            if (s == null) return;
            var groups = s.Journal.Select(l => Group(l.Article)).Distinct().ToList();
            int at = filter == null ? -1 : groups.IndexOf(filter);
            filter = at + 1 < groups.Count ? groups[at + 1] : null;
            filterButton.SetText(filter == null ? L("FilterAll") : FinanceScenario.ArticleName(filter));
            if (Refresh(s)) Window?.FitHeight();
        }

        public override bool Refresh(FinanceScenario s)
        {
            bool changed = false;
            var lines = new List<MoneyLine>();
            for (int i = s.Journal.Count - 1; i >= 0 && lines.Count < Shown; i--)
                if (filter == null || Group(s.Journal[i].Article) == filter)
                    lines.Add(s.Journal[i]);
            int total = filter == null ? s.Journal.Count : s.Journal.Count(l => Group(l.Article) == filter);
            while (rows.Count < lines.Count)
            {
                var row = new HsRow(list, rows.Count % 2 == 1);
                rows.Add((row, row.Label("", WDate, HsStyle.SizeLabel), row.Label("", WArticle, HsStyle.SizeLabel),
                    row.Label("", -1, HsStyle.SizeLabel, HsStyle.Lichen), row.Number(WAmount)));
                changed = true;
            }
            for (int k = 0; k < rows.Count; k++)
            {
                bool on = k < lines.Count;
                if (rows[k].row.Group.gameObject.activeSelf != on) changed = true;
                HsUi.Show(rows[k].row.Group, on);
                if (!on) continue;
                var l = lines[k];
                HsUi.Set(rows[k].date, KSPUtil.PrintDateCompact(l.Time, true));
                HsUi.Set(rows[k].article, FinanceScenario.ArticleName(l.Article));
                HsUi.Set(rows[k].note, Notes.Of(l));
                HsUi.Set(rows[k].amount, l.Amount == 0 ? "" : F(l.Amount));
            }
            HsUi.Show(list, lines.Count > 0);
            HsUi.Show(empty, lines.Count == 0);
            HsUi.Show(more, total > lines.Count);
            if (total > lines.Count) HsUi.Set(more, L("JournalMore", Shown, total));
            return changed;
        }
    }

    /// <summary>
    /// «История» (section 11): money, reputation and science by payday, one chart each (one series and one axis per chart,
    /// skill dataviz): thin bars from the zero line with a gap of 2, the exact number and date in a tooltip on each bar,
    /// only the last and the largest value written. A bar below zero (a minus on the account) is Ember. No decisions here.
    /// </summary>
    public class HistoryTab : FinTab
    {
        public override string Id => "history";
        public override string Name => L("Tab_History");
        const float ChartHeight = 70, BarGap = 2, WRange = 220;

        sealed class Chart
        {
            public TextMeshProUGUI Title, Range;
            public RectTransform Plot;
            public Image Zero;
            public readonly List<(Image bar, HsTooltipArea tip)> Bars = new List<(Image, HsTooltipArea)>();
        }

        readonly Chart[] charts = new Chart[3];
        TextMeshProUGUI empty;

        public override void Build(Transform body)
        {
            var root = Section(body);
            empty = HsUi.Text(root, "", HsStyle.SizeTable, HsStyle.Lichen);
            for (int i = 0; i < charts.Length; i++)
            {
                if (i > 0) HsUi.Gap(root, HsStyle.GroupGap);
                var c = new Chart();
                var head = new HsRow(root, false);
                c.Title = head.Label("", -1, HsStyle.SizeLabel, HsStyle.Lichen);
                c.Range = head.Number(WRange, HsStyle.SizeLabel, HsStyle.Lichen);
                var plot = HsUi.Node(root, "plot");
                HsUi.Layout(plot, -1, ChartHeight, 1);
                plot.gameObject.AddComponent<CanvasRenderer>();
                plot.gameObject.AddComponent<Image>().color = Color.clear;
                c.Plot = plot;
                var zero = HsUi.Node(plot, "zero");
                zero.gameObject.AddComponent<CanvasRenderer>();
                c.Zero = zero.gameObject.AddComponent<Image>();
                c.Zero.color = HsStyle.Mist;
                c.Zero.raycastTarget = false;
                charts[i] = c;
            }
        }

        public override bool Refresh(FinanceScenario s)
        {
            var reports = s.Reports;
            bool any = reports.Count > 0;
            HsUi.Set(empty, any ? "" : L("HistoryEmpty"));
            HsUi.Show(empty, !any);
            Draw(charts[0], L("HistFunds"), reports.Select(r => r.FundsAfter).ToList(), reports, 0, true);
            Draw(charts[1], L("HistRep"), reports.Select(r => r.RepAfter).ToList(), reports, 1, false);
            Draw(charts[2], L("HistScience"), reports.Select(r => r.Science).ToList(), reports, 1, false);
            return false;
        }

        void Draw(Chart c, string title, List<double> values, List<MonthReport> reports, int decimals, bool money)
        {
            HsUi.Set(c.Title, title);
            int n = values.Count;
            double max = n > 0 ? Math.Max(0, values.Max()) : 0, min = n > 0 ? Math.Min(0, values.Min()) : 0;
            double span = max - min;
            if (span <= 0) span = 1;
            string Value(double v) => money ? F(v) : N(v, decimals);
            HsUi.Set(c.Range, n == 0 ? "" : L("HistRange", Value(values[n - 1]), Value(values.Max())));

            // The width of the window's content (the plot's own rect is not laid out yet on the first refresh of the tab).
            float width = HsStyle.FinanceWidth - 2 * HsStyle.Pad - HsStyle.ScrollbarWidth;
            // A fixed step for all the months kept: thin bars that fill the chart from the left as the game goes on.
            float slot = width / Math.Max(n, FinanceScenario.ReportsKept);
            float barW = Mathf.Max(1, slot - BarGap);
            float zeroY = (float)(-min / span * ChartHeight);
            var zrt = c.Zero.rectTransform;
            zrt.anchorMin = new Vector2(0, 0);
            zrt.anchorMax = new Vector2(1, 0);
            zrt.pivot = new Vector2(0, 0.5f);
            zrt.sizeDelta = new Vector2(0, 1);
            zrt.anchoredPosition = new Vector2(0, zeroY);

            while (c.Bars.Count < n)
            {
                var b = HsUi.Node(c.Plot, "bar");
                b.anchorMin = b.anchorMax = Vector2.zero;
                b.gameObject.AddComponent<CanvasRenderer>();
                var img = b.gameObject.AddComponent<Image>();
                img.raycastTarget = true;
                c.Bars.Add((img, b.gameObject.AddComponent<HsTooltipArea>()));
            }
            for (int i = 0; i < c.Bars.Count; i++)
            {
                var (bar, tip) = c.Bars[i];
                bool on = i < n;
                HsUi.Show(bar, on);
                if (!on) continue;
                double v = values[i];
                float h = (float)(Math.Abs(v) / span * ChartHeight);
                var rt = bar.rectTransform;
                rt.pivot = new Vector2(0, v >= 0 ? 0 : 1);
                rt.sizeDelta = new Vector2(barW, Mathf.Max(1, h));
                rt.anchoredPosition = new Vector2(i * slot + BarGap / 2, zeroY);
                var color = v < 0 ? HsStyle.Ember : i == n - 1 ? HsStyle.Birch : HsStyle.Lichen;
                if (bar.color != color) bar.color = color;
                tip.Text = L("HistTip", Date(reports[i].Time), Value(v));
            }
        }
    }

    /// <summary>«Настройки» (section 11): the payday report message and the group «Автопаузы» (todo/autopause-tz.md) — a switch
    /// for every event that stops the time warp and the days of the money warning; the same values as the difficulty
    /// settings' page «Homestead: автопаузы». The module switch is in the difficulty settings.</summary>
    public class SettingsTab : FinTab
    {
        public override string Id => "settings";
        public override string Name => L("Tab_Settings");
        HsToggle message;
        readonly List<HsToggle> autopauses = new List<HsToggle>();
        TextMeshProUGUI days, faster;

        static readonly Autopause.Core.AutopauseKind[] Kinds =
        {
            Autopause.Core.AutopauseKind.ShipBuilt, Autopause.Core.AutopauseKind.RolledOut, Autopause.Core.AutopauseKind.BuildingBuilt,
            Autopause.Core.AutopauseKind.Payday, Autopause.Core.AutopauseKind.ScienceNode, Autopause.Core.AutopauseKind.DeptIdle,
            Autopause.Core.AutopauseKind.MoneyShort, Autopause.Core.AutopauseKind.Retired, Autopause.Core.AutopauseKind.CourseDone, Autopause.Core.AutopauseKind.TrialPassed,
        };

        static string A(string key, params object[] args) => KSP.Localization.Localizer.Format("#LOC_Homestead_Auto_" + key, args);

        public override void Build(Transform body)
        {
            var root = Section(body);
            message = HsToggle.Create(root, L("SetMessage"), () => Finances.PaydayMessage, v => Finances.PaydayMessage = v);
            HsUi.Gap(root, HsStyle.GroupGap);

            HsUi.Text(root, A("Title"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Gap(root, HsStyle.Step);
            HsUi.Text(root, A("Lead"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.Step);
            autopauses.Clear();
            foreach (var kind in Kinds)
            {
                var k = kind;
                var t = HsToggle.Create(root, A(k.ToString()), () => Autopause.Autopauses.Stops(k), v =>
                {
                    Autopause.Autopauses.Set(k, v);
                    if (k == Autopause.Core.AutopauseKind.Payday) FinanceScenario.Instance?.SettingsChanged();   // the payday alarm's warp action
                });
                HsUi.Tooltip(t, A(k + "_Tip"));
                autopauses.Add(t);
                HsUi.Gap(root, HsStyle.Step);
                if (k == Autopause.Core.AutopauseKind.MoneyShort)
                {
                    // The days of the money warning: «-» N «+», within the difficulty setting's bounds.
                    var daysRow = HsUi.Horizontal(root, "moneyDays", HsStyle.Step * 2);
                    HsUi.Layout(HsUi.Node(daysRow.transform, "indent"), HsStyle.Pad * 2);
                    HsUi.Text(daysRow.transform, A("DaysBefore"), HsStyle.SizeLabel, HsStyle.Lichen);
                    HsButton.Create(daysRow.transform, "-", () => Autopause.Autopauses.MoneyDays--, false, 28);
                    days = HsUi.Text(daysRow.transform, "", HsStyle.SizeTable, HsStyle.Birch, false, TextAlignmentOptions.Center, 28);
                    HsButton.Create(daysRow.transform, "+", () => Autopause.Autopauses.MoneyDays++, false, 28);
                    HsUi.Gap(root, HsStyle.Step);
                }
            }
            // 10а: how much faster than the stock alarm the warp comes down before an event: «-» N «+», the setting's bounds
            var fasterRow = HsUi.Horizontal(root, "warpFaster", HsStyle.Step * 2);
            HsUi.Text(fasterRow.transform, A("WarpFaster"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsButton.Create(fasterRow.transform, "-", () => Autopause.Autopauses.WarpFaster--, false, 28);
            faster = HsUi.Text(fasterRow.transform, "", HsStyle.SizeTable, HsStyle.Birch, false, TextAlignmentOptions.Center, 28);
            HsButton.Create(fasterRow.transform, "+", () => Autopause.Autopauses.WarpFaster++, false, 28);
            HsUi.Tooltip(fasterRow, A("WarpFaster_Tip"));
            HsUi.Gap(root, HsStyle.Step);
            HsUi.Text(root, A("Note"), HsStyle.SizeNote, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.GroupGap);
            HsUi.Text(root, L("SetSwitchNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.GroupGap);
            // Ф-22: the start window again (it opens by itself only once, at the first Space Center of a career).
            var row = HsUi.Horizontal(root, "startCheck", HsStyle.Step * 2);
            HsButton.Create(row.transform, L("SetStartCheck"), () => StartWindow.Instance?.Open());
            HsButton.Create(row.transform, KSP.Localization.Localizer.Format("#LOC_Homestead_Help_Start"), () => Homestead.Help.HelpWindow.Show(Homestead.Help.Core.HelpPlaces.Start));
        }

        public override bool Refresh(FinanceScenario s)
        {
            message.Refresh();
            foreach (var t in autopauses) t.Refresh();
            HsUi.Set(days, Autopause.Autopauses.MoneyDays.ToString(CultureInfo.InvariantCulture));
            HsUi.Set(faster, Autopause.Autopauses.WarpFaster.ToString(CultureInfo.InvariantCulture));
            return false;
        }
    }
}
