using System;
using System.Collections.Generic;
using Homestead.UI;
using TMPro;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// «Наука» (todo/science-queue-tab-tz.md): the whole science queue (ФН14) with a scroll — a row per topic: what is left of
    /// all that came («осталось / всего», as the departments tab had it) and in how many days it is studied at the department's
    /// sum of now (days, not a date: word of the player 2026-11-14). A name too long for its cell ends in «...», the whole of it
    /// in the cell's tooltip. Above the list the main figure — in how many days the whole queue is studied — and one phrase:
    /// topics, units, what the department studies a month. The queue's order is the order science came in; there is no «up» for science (none in the
    /// model). Topics studied leave the queue and go to the month's report (FinanceScenario.TakeWork).
    /// </summary>
    public class ScienceTab : FinTab
    {
        public override string Id => "science";
        public override string Name => L("Tab_Science");

        const float WLeft = 120, WReady = 90;
        /// <summary>Rows built at most: a longer queue says how many more (a row per topic is cheap, a thousand is not).</summary>
        const int RowsMax = 300;

        TextMeshProUGUI main, explain, empty, more;
        Transform list;
        readonly List<(HsRow row, TextMeshProUGUI name, TextMeshProUGUI left, TextMeshProUGUI ready)> rows =
            new List<(HsRow, TextMeshProUGUI, TextMeshProUGUI, TextMeshProUGUI)>();

        public override void Build(Transform body)
        {
            var root = Section(body);
            main = HsUi.Text(root, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            explain = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.GroupGap);
            list = HsUi.Vertical(root, "science", 0).transform;
            var h = new HsRow(list, false);
            h.Label(L("ColTopic"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            var left = h.Number(WLeft, HsStyle.SizeLabel, HsStyle.Lichen);
            left.text = L("ColLeftOfTotal");
            HsHint.On(left, "Sci_LeftOfTotal");
            var ready = h.Number(WReady, HsStyle.SizeLabel, HsStyle.Lichen);
            ready.text = L("ColReady");
            HsHint.On(ready, "Sci_Ready");
            empty = HsUi.Text(root, L("QueueEmpty"), HsStyle.SizeLabel, HsStyle.Lichen);
            more = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
        }

        public override bool Refresh(FinanceScenario s)
        {
            bool changed = false;
            var topics = s.Science.Topics;
            double perMonth = s.SciencePerMonth();
            if (topics.Count == 0)
            {
                HsUi.Set(main, L("ScienceMainEmpty"), HsStyle.Wheat);
                HsUi.Set(explain, L("ScienceExplainEmpty", N(perMonth, 1)));
            }
            else
            {
                double all = s.ScienceReadyUT(s.Science.Left);
                // Ember: the queue is never studied (no output and no duty shift) — the sum of the department fixes it.
                HsUi.Set(main, double.IsInfinity(all) ? L("ScienceMainNever") : L("ScienceMain", DaysFromNow(all)),
                    double.IsInfinity(all) ? HsStyle.Ember : HsStyle.Wheat);
                HsUi.Set(explain, L("ScienceExplain", topics.Count, N(s.Science.Left, 1), N(perMonth, 1)));
            }

            int n = Math.Min(RowsMax, topics.Count);
            while (rows.Count < n)
            {
                var row = new HsRow(list, rows.Count % 2 == 1);
                rows.Add((row, row.Label("", -1), row.Number(WLeft), row.Number(WReady)));
                changed = true;
            }
            double before = 0;   // units of the topics ahead: the queue is studied in order
            for (int i = 0; i < rows.Count; i++)
            {
                bool on = i < n;
                if (rows[i].row.Group.gameObject.activeSelf != on) changed = true;
                HsUi.Show(rows[i].row.Group, on);
                if (!on) continue;
                var t = topics[i];
                before += t.Left;
                double ready = s.ScienceReadyUT(before);
                if (rows[i].name.text != t.Title)
                {
                    HsUi.Set(rows[i].name, t.Title);
                    rows[i].name.raycastTarget = true;   // the hover shows the whole name of a cut one
                    HsUi.Tooltip(rows[i].name, t.Title);
                }
                HsUi.Set(rows[i].left, N(t.Left, 1) + " / " + N(t.Total, 1));
                HsUi.Set(rows[i].ready, double.IsInfinity(ready) ? L("Never") : DaysFromNow(ready));
            }
            HsUi.Show(list, n > 0);
            HsUi.Show(empty, n == 0);
            bool longer = topics.Count > n;
            if (more.gameObject.activeSelf != longer) changed = true;
            HsUi.Show(more, longer);
            if (longer) HsUi.Set(more, L("QueueMore", topics.Count - n));
            return changed;
        }

        /// <summary>The line of the departments tab instead of the list (todo/science-queue-tab-tz.md, item 2).</summary>
        public static string Line(FinanceScenario s)
        {
            var topics = s.Science.Topics;
            if (topics.Count == 0) return L("QueueEmpty");
            double all = s.ScienceReadyUT(s.Science.Left);
            return double.IsInfinity(all) ? L("ScienceLineNever", topics.Count, N(s.Science.Left, 1))
                                          : L("ScienceLine", topics.Count, N(s.Science.Left, 1), DaysFromNow(all));
        }
    }
}
