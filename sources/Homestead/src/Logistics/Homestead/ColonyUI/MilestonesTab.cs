using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Milestones;
using Homestead.Milestones.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Вехи» of the colonies window (the old window's Milestones.MilestonesTab; todo/scan-milestones-tz.md, СВ-5; rules_scan.txt
    /// СК15) — in the space center, flight and the tracking station of a career with SCANsat: the threshold with its «?»
    /// hint, the discovery's lines (Discovery.DiscoveryScenario.Lines), then the bodies discovered (a hidden one is not shown even
    /// scanned, ДС-1), first those with a milestone still to take and reachable. Each body: its map and resources milestones — the
    /// coverage of each scan, the state («взята» / «осталось N %» / «набрано, засчитывается» / «недоступна: атмосфера выше датчиков»,
    /// that one in Mist) and the points. A milestone covered and not taken asks the scenario for a check at once. Counted every
    /// 0,75 s (SCANsat's coverage is not cheap); the body rows are rebuilt when the bodies change.
    /// The third line of a body — the levels of its relay network (todo/comm-milestones-tz.md СВЗ-5; the tab «Связь» tells the rest), with the switch «Вехи связи» on; without SCANsat it
    /// is the only one.
    /// </summary>
    public class MilestonesTab : ColonyTab
    {
        // the coverage keeps about 300 (one line), the state wraps («недоступна: атмосфера выше датчиков» takes two)
        const float Every = 0.75f, LabelWidth = 80, StateWidth = 160, PointsWidth = 100;

        TextMeshProUGUI head, failedText, note;
        RectTransform discovery, rows;
        readonly List<TextMeshProUGUI> discoveryPool = new List<TextMeshProUGUI>();
        readonly List<TextMeshProUGUI[]> lineCells = new List<TextMeshProUGUI[]>();
        string signature, lastError;
        float countedAt = float.NegativeInfinity;
        /// <summary>The bodies whose line failed, logged once (for this window's life: a scene later it is said again).</summary>
        readonly HashSet<string> bodyFailed = new HashSet<string>();
        readonly List<string> state = new List<string>();

        public override string Id => "milestones";
        public override string Name => Localizer.Format("#LOC_Homestead_Milestones_Tab");

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Milestones_" + key, args);

        /// <summary>The tab is there: a career (its scenario is a career one) with SCANsat or with the milestones of relay networks.</summary>
        internal static bool Wanted =>
            HighLogic.CurrentGame?.Mode == Game.Modes.CAREER && (ScanSatBridge.Found || CommWatch.Wanted);

        sealed class Row
        {
            public string Name;
            public readonly List<Line> Lines = new List<Line>();
        }

        sealed class Line
        {
            public string Label, Coverage, State, Points;
            public bool Unavailable, Taken;
            /// <summary>Something is still to take here: the body goes to the top of the list.</summary>
            public bool Open;
        }

        public override void Build(Transform body)
        {
            var t = Section(body);
            head = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            failedText = HsUi.Text(t, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), HsStyle.SizeLabel, HsStyle.Ember);
            HsUi.Show(failedText, false);
            discovery = (RectTransform)HsUi.Vertical(t, "discovery", 0).transform;
            rows = (RectTransform)HsUi.Vertical(t, "bodies", 0).transform;
            HsUi.Gap(t, HsStyle.GroupGap);
            note = HsUi.Text(t, L("SitesNote"), HsStyle.SizeLabel, HsStyle.Lichen);
        }

        public override bool Refresh()
        {
            // counted again only after a pass that went through: a failed one is tried at the next refresh, so the window's
            // Ember line stays while it fails (a quick «nothing changed» would hide it)
            if (Time.realtimeSinceStartup - countedAt < Every && signature != null) return false;
            state.Clear();
            var m = Finances.Model;
            List<Row> list;
            List<string> disc;
            bool failed;
            try
            {
                list = m == null ? new List<Row>() : Count(m);
                disc = Discovery.DiscoveryScenario.Lines() ?? new List<string>();
                failed = m == null || MilestonesScenario.Instance == null;
                if (failed && lastError != "no scenario")
                {
                    lastError = "no scenario";
                    Debug.LogWarning("[Homestead] milestones: the tab has no milestones scenario or model (not a career?) — states not shown");
                }
            }
            catch (Exception e)
            {
                list = new List<Row>();
                disc = new List<string>();
                failed = true;
                if (lastError != e.Message)
                {
                    lastError = e.Message;
                    Debug.LogError($"[Homestead] milestones: the tab not counted (logged when the error changes): {e}");
                }
            }
            bool changed = false;
            if (failedText.gameObject.activeSelf != failed)
            {
                HsUi.Show(failedText, failed);
                HsUi.Show(discovery, !failed);
                HsUi.Show(rows, !failed);
                changed = true;
            }
            // the head and the note are of the survey
            HsUi.Show(head, !failed && ScanSatBridge.Found);
            HsUi.Show(note, !failed && ScanSatBridge.Found);
            if (failed)
            {
                state.Add("failed: " + lastError);
                return changed;
            }
            HsHint.Set(head, L("Head", Percent(m.ScanMilestoneCoverage)), "Milestones");
            if (ScanSatBridge.Found) state.Add("head: " + L("Head", Percent(m.ScanMilestoneCoverage)));

            while (discoveryPool.Count < disc.Count) discoveryPool.Add(HsUi.Text(discovery, "", HsStyle.SizeLabel, HsStyle.Birch));
            for (int i = 0; i < discoveryPool.Count; i++)
            {
                bool on = i < disc.Count;
                if (discoveryPool[i].gameObject.activeSelf != on) changed = true;
                HsUi.Show(discoveryPool[i], on);
                if (on)
                {
                    HsUi.Set(discoveryPool[i], disc[i]);
                    state.Add("discovery: " + disc[i]);
                }
            }

            string sig = string.Join("|", list.Select(r => r.Name + ":" + string.Join(",", r.Lines.Select(l => l.Label).ToArray())).ToArray());
            if (sig != signature)
            {
                signature = null;
                for (int i = rows.childCount - 1; i >= 0; i--)
                {
                    var child = rows.GetChild(i).gameObject;
                    child.SetActive(false);
                    UnityEngine.Object.Destroy(child);
                }
                lineCells.Clear();
                foreach (var r in list)
                {
                    HsUi.Gap(rows, HsStyle.Step * 2);
                    new HsRow(rows, false).Label(r.Name, -1, HsStyle.SizeTable, HsStyle.Birch, true);
                    for (int i = 0; i < r.Lines.Count; i++) lineCells.Add(LineRow(r.Lines[i].Label, i % 2 == 1));
                }
                signature = sig;
                changed = true;
            }
            int cell = 0;
            foreach (var r in list)
            {
                foreach (var l in r.Lines) Write(lineCells[cell++], l);
                state.Add(r.Name + ": " + string.Join("; ", r.Lines.Select(l => $"{l.Label} {l.Coverage} {l.State} {l.Points}").ToArray()));
            }
            countedAt = Time.realtimeSinceStartup;
            return changed;
        }

        TextMeshProUGUI[] LineRow(string label, bool stripe)
        {
            // as tall as its wrapped cells: the coverage and the state wrap (the reason of «недоступна» is long), never «...»
            var row = new HsRow(rows, stripe, -1);
            return new[]
            {
                row.Label("  " + label, LabelWidth, HsStyle.SizeLabel),
                HsUi.Text(row.T, "", HsStyle.SizeLabel, HsStyle.Birch, false, TMPro.TextAlignmentOptions.MidlineLeft, -1, true),
                HsUi.Text(row.T, "", HsStyle.SizeLabel, HsStyle.Birch, false, TMPro.TextAlignmentOptions.MidlineLeft, StateWidth, true),
                row.Number(PointsWidth, HsStyle.SizeLabel),
            };
        }

        static void Write(TextMeshProUGUI[] cells, Line l)
        {
            // a milestone that cannot be taken (the atmosphere above the sensors) is Mist, unless taken already
            var c = l.Unavailable && !l.Taken ? HsStyle.Mist : HsStyle.Birch;
            HsUi.Set(cells[0], cells[0].text, c);
            HsUi.Set(cells[1], l.Coverage, c);
            HsUi.Set(cells[2], l.State, c);
            HsUi.Set(cells[3], l.Points, c);
        }

        List<Row> Count(Finance.Core.FinanceModel m)
        {
            var s = MilestonesScenario.Instance;
            var list = new List<(Row row, bool open)>();
            bool ask = false;
            foreach (var b in ScanSatBridge.Bodies())
                try
                {
                    // a hidden body is not shown even when SCANsat has scanned it (ДС-1)
                    if (!ScanSatBridge.Discovered(b)) continue;
                    var row = new Row { Name = b.displayName.LocalizeRemoveGender() };
                    if (ScanSatBridge.Found)
                        foreach (var kind in new[] { MilestoneKind.Map, MilestoneKind.Resources })
                            row.Lines.Add(Make(m, s, b, kind, ScanSatBridge.Coverages(kind, b), MilestonesScenario.PerRv(m, kind), ref ask));
                    if (CommWatch.Wanted) row.Lines.Add(Link(m, s, b));
                    list.Add((row, row.Lines.Any(l => l.Open)));
                }
                catch (Exception e)
                {
                    // the body stays in the list with «error» in its lines: a body dropped would read as «nothing to take there»
                    if (bodyFailed.Add(b.name))
                        Debug.LogError($"[Homestead] milestones: the tab's line of {b.name} not counted (logged once): {e}");
                    string name;
                    try { name = b.displayName.LocalizeRemoveGender(); }
                    catch { name = b.name; }
                    var bad = new Row { Name = name };
                    bad.Lines.Add(new Line { Label = "", Coverage = "", State = ColonyWindow.L("LineFailed"), Points = "" });
                    list.Add((bad, true));
                }
            if (ask) s?.RequestCheck();
            // СК15: first the bodies with a milestone still to take and reachable, then the rest; the bodies' order kept inside (stable)
            return list.OrderBy(x => x.open ? 0 : 1).Select(x => x.row).ToList();
        }

        /// <summary>The levels of the body's relay network (СВЗ-5): what it holds now, how many are taken, the points of the next one (all taken — of the three).</summary>
        static Line Link(Finance.Core.FinanceModel m, MilestonesScenario s, CelestialBody b)
        {
            string C(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Comm_" + key, args);
            var line = new Line { Label = C("Row"), Coverage = "", State = "", Points = "" };
            string off = CommWatch.Broken ? ColonyWindow.L("LineFailed") : CommWatch.On ? null : C("Off");
            var shot = off == null ? CommWatch.Latest : null;
            int body = shot?.Bodies.IndexOf(b) ?? -1;
            if (b.isHomeWorld && (shot == null || shot.GroundStations))
            {
                line.Coverage = off ?? (shot == null ? "" : C("Stations"));
                line.Unavailable = true;
                return line;
            }
            int taken = Enumerable.Range(1, 3).Count(l => s?.IsTaken(b.name, MilestoneMath.Link(l)) == true);
            double each = MilestoneMath.Points(b.scienceValues.RecoveryValue, m.Comm.PointsPerRv);
            line.Taken = taken == 3;
            line.State = C("TakenOf", taken);
            line.Points = L("Points", MilestonesScenario.Points(line.Taken ? each * 3 : each));
            if (off != null) line.Coverage = off;
            else if (body >= 0 && !line.Taken)   // all taken — the body is counted no more
            {
                bool own = shot.Scene.Relays.Any(r => r.Body == body);
                var now = CommWatch.Find(b.name)?.Result;
                line.Coverage = !own ? C("NoRelays") : now == null ? C(TimeWarp.CurrentRate > m.Comm.MaxWarp ? "Warp" : "Counting") : C("Share", CommTab.Percent(now.Worst), CommTab.Percent(now.WithoutOne));
                line.Open = own;
                line.Unavailable = !own;
            }
            return line;
        }

        static Line Make(Finance.Core.FinanceModel m, MilestonesScenario s, CelestialBody b, MilestoneKind kind, double[] cov,
            double perRv, ref bool ask)
        {
            var scans = MilestoneMath.Scans(kind);
            var line = new Line
            {
                Label = L(kind == MilestoneKind.Map ? "Map" : "Resources"),
                Coverage = string.Join(", ", scans.Select((sc, i) => L("Percent", ScanLabel(sc), Percent(Math.Floor(cov[i] * 10) / 10))).ToArray()),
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
            line.Open = !line.Taken && !line.Unavailable;
            return line;
        }

        static string ScanLabel(int scan) =>
            L(scan == MilestoneMath.AltimetryHiRes ? "AltimetryHiRes" : scan == MilestoneMath.Biome ? "Biome" : "ResourceHiRes");

        /// <summary>A percent as the windows write numbers: «98,6» in Russian.</summary>
        static string Percent(double v) =>
            UI.Core.NumberFormat.Number(v, Math.Abs(v - Math.Round(v)) < 1e-9 ? 0 : 1, ColonyWindow.Ru) ?? "?";


        public override string McpState() => string.Join("\n", state.ToArray());

        public override string McpPress(string what, string arg) => "the tab has no buttons";
    }
}
