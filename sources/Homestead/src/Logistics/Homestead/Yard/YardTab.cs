using System;
using System.Collections.Generic;
using System.Linq;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// The tab «Верфь» of the colonies window (todo/shipyard-roster-tz.md, Y-5, РС37; portion 7-6г-2): there in the Space Center,
    /// the tracking station and flight, empty — it says a yard needs a module (and where one deploys). For each node with a yard
    /// (a module, or orders) — one line: modules, the limit, ships in the queue and ready; «Открыть верфь» opens the window
    /// «Верфь колонии» (YardWindow, uGUI) at that node and closes this one (IMGUI is drawn over every canvas). Drawn by IMGUI as
    /// the other tabs of this window; the lines are worked out twice a second at the layout pass.
    /// </summary>
    public class YardTab
    {
        sealed class Line
        {
            public string Body, Biome, Text;
        }

        List<Line> _lines = new List<Line>();
        float _at = -1f;
        string _failed;
        GUIStyle _text, _note;
        Vector2 _scroll;

        public void Draw()
        {
            if (_text == null)
            {
                _text = new GUIStyle(UIHelper.whiteLabelStyle) { wordWrap = true, richText = true };
                _note = new GUIStyle(UIHelper.labelStyle) { wordWrap = true, richText = true };
            }
            if (Event.current.type == EventType.Layout && (_at < 0 || Time.realtimeSinceStartup - _at >= 0.5f))
            {
                _at = Time.realtimeSinceStartup;
                Refresh();
            }
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Width(680), GUILayout.Height(760));
            // a failure is not «no yard»: the player must not go and deploy a module he has
            if (_failed != null)
                GUILayout.Label(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), _note);
            else if (_lines.Count == 0)
                GUILayout.Label(Localizer.Format("#LOC_Homestead_YardW_TabNone"), _note);
            foreach (var l in _lines)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(l.Text, _text, GUILayout.Width(500));
                if (GUILayout.Button(Localizer.Format("#LOC_Homestead_YardW_TabOpen"), UIHelper.buttonStyle, GUILayout.Width(150)))
                {
                    YardWindow.Show(l.Body, l.Biome);
                    Homestead_ScenarioMonitor.CloseAll();
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        void Refresh()
        {
            var lines = new List<Line>();
            try
            {
                var reg = Routes.Fleets.Registry;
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
                _failed = null;
            }
            catch (Exception e)
            {
                if (_failed != e.Message)
                    Debug.LogError($"[Homestead] yard: the tab «Верфь» not worked out (said once until it works again): {e}");
                _failed = e.Message;
            }
            _lines = lines;
        }
    }
}
