using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI;
using Homestead.Yard;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Верфь» of the colonies window (the old window's Yard.YardTab; todo/shipyard-roster-tz.md, Y-5, РС37): for each node
    /// with a yard (a module, or orders) one line — modules, the limit, ships in the queue and ready — and «Открыть верфь» (the
    /// window «Верфь колонии», Yard.YardWindow, at that node). None — it says a yard needs a module and where one deploys; a
    /// failure is said as a failure, not as «no yard» (the player must not go and deploy a module he has).
    /// </summary>
    public class YardTab : ColonyTab
    {
        const float ButtonWidth = 150;

        RectTransform rows;
        TextMeshProUGUI none;
        string signature;
        readonly List<string> state = new List<string>();
        readonly List<TextMeshProUGUI> texts = new List<TextMeshProUGUI>();

        public override string Id => "yard";
        public override string Name => Localizer.Format("#LOC_Homestead_YardW_Tab");

        sealed class Line
        {
            public string Body, Biome, Text;
        }

        public override void Build(Transform body)
        {
            var t = Section(body);
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            rows = (RectTransform)HsUi.Vertical(t, "yards", 0).transform;
        }

        /// <summary>The lines of the yards (the old tab's Refresh).</summary>
        static List<Line> Lines()
        {
            var lines = new List<Line>();
            var reg = Routes.Fleets.Registry;
            // the colonies not loaded is not «no yard»: the player must not go and deploy a module he has
            if (reg == null || !reg.IsLoaded) throw new InvalidOperationException("the colonies are not loaded");
            var sc = YardScenario.Instance;
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            if (reg != null)
                foreach (var d in reg.GetDepots())
                    if (Shipyard.LimitT(d) > 0) keys.Add(d.Body + ":" + d.Biome);
            foreach (var o in sc?.Orders ?? new List<YardOrder>())
                keys.Add(o.Body + ":" + o.Biome);
            double per = YardCraft.PerModuleT;
            foreach (var key in keys)
            {
                int at = key.LastIndexOf(':');
                string body = key.Substring(0, at), biome = key.Substring(at + 1);
                IDepot depot = null;
                reg?.TryGetDepot(body, biome, out depot);
                int limit = Shipyard.LimitT(depot);
                var orders = sc?.At(body, biome).ToList() ?? new List<YardOrder>();
                lines.Add(new Line
                {
                    Body = body, Biome = biome,
                    Text = Localizer.Format("#LOC_Homestead_YardW_TabLine", key, per > 0 ? (int)Math.Round(limit / per) : 0, limit,
                        orders.Count(o => !o.Built), orders.Count(o => o.Built && !o.Container)),
                });
            }
            return lines;
        }

        public override bool Refresh()
        {
            state.Clear();
            var lines = Lines();   // a failure goes to the window: logged once, the tab keeps what it showed
            string sig = string.Join("|", lines.Select(l => l.Body + ":" + l.Biome).ToArray());
            bool changed = false;
            if (sig != signature)
            {
                signature = null;
                for (int i = rows.childCount - 1; i >= 0; i--)
                {
                    var child = rows.GetChild(i).gameObject;
                    child.SetActive(false);
                    UnityEngine.Object.Destroy(child);
                }
                texts.Clear();
                for (int i = 0; i < lines.Count; i++)
                {
                    var l = lines[i];
                    var row = new HsRow(rows, i % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step).FlushRight();
                    texts.Add(row.Label("", -1));
                    HsButton.Create(row.T, Localizer.Format("#LOC_Homestead_YardW_TabOpen"), () => YardWindow.Show(l.Body, l.Biome), false, ButtonWidth);
                }
                HsUi.Set(none, lines.Count == 0 ? Localizer.Format("#LOC_Homestead_YardW_TabNone") : "");
                HsUi.Show(none, lines.Count == 0);
                signature = sig;
                changed = true;
            }
            for (int i = 0; i < lines.Count && i < texts.Count; i++)
            {
                HsUi.Set(texts[i], lines[i].Text);
                state.Add("yard " + lines[i].Text);
            }
            if (lines.Count == 0) state.Add("none: " + none.text);
            return changed;
        }

        public override string McpState() => string.Join("\n", state.ToArray());

        /// <summary>«open» body:biome — its «Открыть верфь».</summary>
        public override string McpPress(string what, string arg)
        {
            if (what != "open") return "no such word «" + what + "» (open)";
            var l = Lines().FirstOrDefault(x => x.Body + ":" + x.Biome == arg);
            if (l == null) return "no yard line «" + arg + "»";
            YardWindow.Show(l.Body, l.Biome);
            return null;
        }
    }
}
