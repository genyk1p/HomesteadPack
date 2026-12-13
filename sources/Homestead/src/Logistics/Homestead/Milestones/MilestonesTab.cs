using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Milestones.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Milestones
{
    /// <summary>
    /// Tab «Вехи» of the Homestead window (todo/scan-milestones-tz.md, СВ-5; rules_scan.txt СК15): the bodies discovered (Research
    /// Bodies) or already scanned, each with its two survey milestones — the coverage of each scan, the threshold, the state
    /// («взята» / «осталось N %» / «набрано, засчитывается» / «недоступна: атмосфера выше датчиков», the last in Mist) and the
    /// points. Drawn by IMGUI like the other tabs of this window; the rows are counted again every <see cref="Every"/> s.
    /// A milestone covered and not taken asks the scenario for a check at once (<see cref="MilestonesScenario.RequestCheck"/>).
    /// </summary>
    public class MilestonesTab
    {
        const float Every = 0.75f;

        sealed class Row
        {
            public string Body;
            public string Name;
            public Line Map, Resources;
        }

        sealed class Line
        {
            public string Coverage, State, Points;
            public bool Unavailable, Taken;
        }

        Vector2 scroll = Vector2.zero;
        List<Row> rows = new List<Row>();
        float countedAt = float.NegativeInfinity;
        /// <summary>The last count failed (no scenario, or an error): the tab says so instead of an empty list.</summary>
        bool failed;
        string lastError;
        /// <summary>The discovery's lines (Discovery/DiscoveryScenario.Lines), counted with the rows.</summary>
        List<string> discovery = new List<string>();
        static readonly HashSet<string> bodyFailed = new HashSet<string>();
        GUIStyle body, text, mist, head;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Milestones_" + key, args);

        public void Draw()
        {
            Styles();
            var m = Finances.Model;
            // counted only on the layout event: rows changing between Layout and Repaint break IMGUI's layout of the window
            if (Event.current.type == EventType.Layout && Time.realtimeSinceStartup - countedAt >= Every)
            {
                countedAt = Time.realtimeSinceStartup;
                try
                {
                    rows = m == null ? new List<Row>() : Count(m);
                    discovery = Discovery.DiscoveryScenario.Lines();
                    failed = m != null && MilestonesScenario.Instance == null;
                    if (failed && lastError != "no scenario")
                    {
                        lastError = "no scenario";
                        Debug.LogWarning("[Homestead] milestones: the tab has no milestones scenario (not a career?) — states not shown");
                    }
                }
                catch (Exception e)
                {
                    rows = new List<Row>();
                    failed = true;
                    if (lastError != e.Message)
                    {
                        lastError = e.Message;
                        Debug.LogError($"[Homestead] milestones: the tab not counted (logged when the error changes): {e}");
                    }
                }
            }
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Width(680), GUILayout.Height(560));
            GUILayout.BeginVertical();
            try
            {
                if (m == null || failed)
                {
                    GUILayout.Label(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), text);
                    return;
                }
                GUILayout.Label(new GUIContent(L("Head", Percent(m.ScanMilestoneCoverage)) + " ?", Hint(m.ScanMilestoneCoverage)), head);
                foreach (var line in discovery)
                    GUILayout.Label(line, text);
                foreach (var r in rows)
                {
                    GUILayout.Space(6);
                    GUILayout.Label(r.Name, body);
                    DrawLine(L("Map"), r.Map);
                    DrawLine(L("Resources"), r.Resources);
                }
                GUILayout.Space(8);
                GUILayout.Label(L("SitesNote"), text);
            }
            finally
            {
                GUILayout.EndVertical();
                GUILayout.EndScrollView();
            }
        }

        void DrawLine(string label, Line l)
        {
            var style = l.Unavailable && !l.Taken ? mist : text;
            GUILayout.BeginHorizontal();
            GUILayout.Label("  " + label, style, GUILayout.Width(100));
            GUILayout.Label(l.Coverage, style, GUILayout.Width(330));
            GUILayout.Label(l.State, style, GUILayout.Width(150));
            GUILayout.Label(l.Points, style, GUILayout.Width(80));
            GUILayout.EndHorizontal();
        }

        List<Row> Count(Homestead.Finance.Core.FinanceModel m)
        {
            var s = MilestonesScenario.Instance;
            var list = new List<Row>();
            bool ask = false;
            foreach (var b in ScanSatBridge.Bodies())
                try
                {
                    // a hidden body is not shown even when SCANsat has scanned it (ДС-1)
                    if (!ScanSatBridge.Discovered(b)) continue;
                    var map = ScanSatBridge.Coverages(MilestoneKind.Map, b);
                    var res = ScanSatBridge.Coverages(MilestoneKind.Resources, b);
                    var row = new Row { Body = b.name, Name = b.displayName.LocalizeRemoveGender() };
                    row.Map = Make(m, s, b, MilestoneKind.Map, map, m.ScanMapPointsPerRv, ref ask);
                    row.Resources = Make(m, s, b, MilestoneKind.Resources, res, m.ScanResourcesPointsPerRv, ref ask);
                    list.Add(row);
                }
                catch (Exception e)
                {
                    if (bodyFailed.Add(b.name))   // that body is left out, the others shown
                        Debug.LogError($"[Homestead] milestones: the tab's line of {b.name} not counted (logged once): {e}");
                }
            if (ask) s?.RequestCheck();
            // СК15: first the bodies with a milestone still to take and reachable, then the rest; the bodies' order kept inside (stable)
            bool Open(Line l) => !l.Taken && !l.Unavailable;
            return list.OrderBy(r => Open(r.Map) || Open(r.Resources) ? 0 : 1).ToList();
        }

        static Line Make(Homestead.Finance.Core.FinanceModel m, MilestonesScenario s, CelestialBody b, MilestoneKind kind, double[] cov,
            double perRv, ref bool ask)
        {
            var scans = MilestoneMath.Scans(kind);
            var line = new Line
            {
                Coverage = string.Join(", ", scans.Select((sc, i) => L("Percent", ScanLabel(sc), Percent(Math.Floor(cov[i] * 10) / 10)))),
                Unavailable = !ScanSatBridge.Available(kind, b),
            };
            var t = s?.Find(b.name, kind);
            line.Taken = t != null;
            double points = t != null && !double.IsNaN(t.Points) ? t.Points : MilestoneMath.Points(b.scienceValues.RecoveryValue, perRv);
            line.Points = L("Points", MilestonesScenario.Points(points));
            int? left = MilestoneMath.Left(cov, m.ScanMilestoneCoverage);
            if (line.Taken) line.State = L("Taken");
            else if (left == null)
            {
                line.State = L("Pending");
                ask = true;
            }
            else if (line.Unavailable) line.State = L("Unavailable");
            else line.State = L("Left", left.Value);
            return line;
        }

        static string ScanLabel(int scan) =>
            L(scan == MilestoneMath.AltimetryHiRes ? "AltimetryHiRes" : scan == MilestoneMath.Biome ? "Biome" : "ResourceHiRes");

        /// <summary>A percent as the windows write numbers: «98,6» in Russian.</summary>
        static string Percent(double v)
        {
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            return UI.Core.NumberFormat.Number(v, Math.Abs(v - Math.Round(v)) < 1e-9 ? 0 : 1, ru) ?? "?";
        }

        /// <summary>The «?» hint: the threshold put in by plain replacement — Localizer.Format with arguments would collapse the two
        /// spaces of the items (HsText, skill homestead-ui); the «\n» of the cfg decoded.</summary>
        static string Hint(double threshold)
        {
            string key = UI.HsHint.Key("Milestones");
            if (!Localizer.TryGetStringByTag(key, out string template)) return key;
            return template.Replace("\\n", "\n").Replace("<<1>>", Percent(threshold));
        }

        void Styles()
        {
            if (text != null) return;
            text = new GUIStyle(HighLogic.Skin.label) { richText = false, wordWrap = true };
            text.normal.textColor = UI.HsStyle.Birch;
            mist = new GUIStyle(text);
            mist.normal.textColor = UI.HsStyle.Mist;
            body = new GUIStyle(text) { fontStyle = FontStyle.Bold };
            head = new GUIStyle(text);
            head.normal.textColor = UI.HsStyle.Lichen;
        }
    }
}
