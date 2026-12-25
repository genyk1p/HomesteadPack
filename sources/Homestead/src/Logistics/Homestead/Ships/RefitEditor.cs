using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.Ships.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// The editor of an edit of a ship of the store (todo/refit-tz.md Р6, Р9; rules РЕД2, РЕД22): when the editor has loaded the
    /// craft of the store, the old copies are taken once (Р6: marks cleared first — the order of our coroutine and
    /// PocketsWatch's is not set); a small window shows what is edited and the edit as it stands («спишется / вернётся», work),
    /// recounted 0,5 s after the last change from the live parts; «Строить правку» (and the editor's launch button) runs the
    /// game's tests and opens the window of the edit; «Выйти из правки» leaves an ordinary editor. Leaving the editor ends the
    /// edit; the ship of the store stays as it was.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class RefitEditor : MonoBehaviour
    {
        const float RecountAfter = 0.5f, TakeTimeout = 15f, SettleSeconds = 1f;
        /// <summary>The settle counts frames too: right after a scene's loading a frame may take a good part of a second.</summary>
        const int SettleFrames = 30;
        HsWindow window;
        TextMeshProUGUI caption, live;
        float changedAt = -1;
        static bool warnedEstimate;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Ships_" + key, args);

        void Start()
        {
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoad);
            GameEvents.onEditorShipModified.Add(OnModified);
            GameEvents.onEditorLoad.Add(OnLoad);   // «Load» of another craft: no onEditorShipModified
            if (RefitSession.Active) StartCoroutine(Take());
        }

        void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoad);
            GameEvents.onEditorShipModified.Remove(OnModified);
            GameEvents.onEditorLoad.Remove(OnLoad);
            window?.Destroy();
            window = null;
        }

        void OnSceneLoad(GameScenes scene)
        {
            if (scene != GameScenes.EDITOR) RefitSession.End("the editor is left for " + scene);
        }

        void OnModified(ShipConstruct ship) => changedAt = Time.realtimeSinceStartup;

        void OnLoad(ShipConstruct ship, KSP.UI.Screens.CraftBrowserDialog.LoadType type) => changedAt = Time.realtimeSinceStartup;

        /// <summary>A settle later the ship put over the floor is still where it was put — else a warning: something in the
        /// editor moved it back (as the loading did with a ship moved too early, 2026-11-21), or the player moved it at once.
        /// The edit goes on: the ship stands where it was stored, and «no changes» of this edit is not recognised (its snapshot
        /// holds the positions as put).</summary>
        IEnumerator CheckStays(Part root, Vector3 put)
        {
            float t0 = Time.realtimeSinceStartup;
            for (int f = 0; f < SettleFrames || Time.realtimeSinceStartup - t0 < SettleSeconds; f++) yield return null;
            if (root != null && (root.transform.position - put).sqrMagnitude > 0.01f)
                Debug.LogWarning($"[Homestead] refit: «{RefitSession.Name}» was put over the floor at y {put.y:F2} m, but its root " +
                                 $"is at y {root.transform.position.y:F2} m now — something in the editor (or the player) moved it; " +
                                 "«no changes» of this edit will not be recognised");
        }

        IEnumerator Take()
        {
            warnedEstimate = false;   // a failure of an earlier edit's estimate does not silence this one's
            float t0 = Time.realtimeSinceStartup;
            while (EditorLogic.fetch?.ship == null || EditorLogic.fetch.ship.parts.Count == 0)
            {
                if (Time.realtimeSinceStartup - t0 > TakeTimeout)
                {
                    Fail("the editor has no ship");
                    yield break;
                }
                yield return null;
            }
            // the editor's and the modules' own setup of the loaded ship first (Kerbalism configures its modules a moment later;
            // a ship moved over the floor at once stood back where it was loaded — seen in the game 2026-11-21, 0.8.51)
            float settle = Time.realtimeSinceStartup;
            for (int f = 0; f < SettleFrames || Time.realtimeSinceStartup - settle < SettleSeconds; f++) yield return null;
            if (!RefitSession.Active) yield break;
            if (!RefitSession.Taken)
            {
                bool moved = false;
                try
                {
                    // under the floor (stored before 0.8.34) or over the roof (before 0.8.51); before the snapshot below,
                    // which holds the parts' positions
                    var root = EditorLogic.RootPart;
                    moved = StorageRecovery.PutOverFloor(EditorLogic.fetch.ship);
                    if (moved && root != null) StartCoroutine(CheckStays(root, root.transform.position));
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] refit: «{RefitSession.Name}» put over the floor failed (where it stands — the line " +
                                     $"«moved to» above, or none): {e}");
                }
                if (moved)
                {
                    // the launch clamps stretch to the floor again in their next Update (their height is saved in the craft):
                    // the snapshot and the editor's undo — after it
                    yield return null;
                    yield return null;
                    if (!RefitSession.Active) yield break;
                    StorageRecovery.UndoFromHere(EditorLogic.fetch.ship);
                }
                try
                {
                    var ship = EditorLogic.fetch.ship;
                    Series.SeriesRegistry.Refresh(ship);   // the launchers' series in the prices of the old copies (the parts have started)
                    ShipCopies.ClearMarks(ship);
                    RefitSession.OpenedText = ShipCopies.RefitText(ship.SaveShip());
                    var old = ShipCopies.OldCopies(ship, RefitSession.Store, out var nodes, out string why);
                    if (old == null)
                    {
                        Fail(why);
                        yield break;
                    }
                    RefitSession.Old = old;
                    RefitSession.OldNodes = nodes;
                    RefitSession.Taken = true;
                    Debug.Log($"[Homestead] refit: «{RefitSession.Name}»: {old.Count} old copies taken");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] refit: the old copies of «{RefitSession.Name}» not taken: {e}");
                    Fail(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                    yield break;
                }
            }
            try
            {
                Build();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] refit: the window of the edit not built: {e}");
                window?.Destroy();
                window = null;
            }
            if (window == null)
            {
                // no window — no «Выйти из правки», no estimate: the edit is not left open without them
                Fail(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                yield break;
            }
            changedAt = 0;   // the first estimate at once
        }

        static void Fail(string why)
        {
            Debug.LogError($"[Homestead] refit: the edit of «{RefitSession.Name}» could not be opened: {why}");
            ScreenMessages.PostScreenMessage(L("RefitFailed", why), 8f, ScreenMessageStyle.UPPER_CENTER);
            RefitSession.End("not opened: " + why);
        }

        void Build()
        {
            if (HsCanvas.Get() == null) return;
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("refit", L("RefitTitle", RefitSession.Name), icon, HsStyle.FinanceWidth, false);
            window.Closed = () => { };
            var body = HsUi.Vertical(window.Body, "refit", HsStyle.Step);
            HsUi.Layout(body, -1, -1, 1);
            caption = HsUi.Text(body.transform, Caption(), HsStyle.SizeLabel, HsStyle.Birch);
            HsHint.On(caption, "Refit_Editor");
            live = HsUi.Text(body.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            var buttons = HsUi.Horizontal(body.transform, "buttons", HsStyle.Step * 2);
            HsButton.Create(buttons.transform, L("RefitBuild"), () => EditorLaunchDoors.Ask(null), true, 160);
            HsButton.Create(buttons.transform, L("RefitExit"), Exit, false, 160).SetTip(L("RefitExitTip"));
            window.Visible = true;
            window.FitHeight();
        }

        static string Caption() => L("RefitCaption", RefitSession.Name,
            RefitSession.Flown ? L("RefitFlown") : L("RefitNotFlown"),
            RefitSession.Flown && !RefitSession.Serviced ? L("RefitNeedsService") : L("RefitNoService"));

        void Exit()
        {
            RefitSession.End("left by the player");
            Close();
        }

        void Close()
        {
            window?.Destroy();
            window = null;
        }

        void Update()
        {
            if (window == null) return;
            if (!RefitSession.Active)
            {
                Close();
                return;
            }
            if (changedAt < 0 || Time.realtimeSinceStartup - changedAt < RecountAfter) return;
            changedAt = -1;
            Estimate();
        }

        /// <summary>РЕД22: the edit as it stands now, without writing anything.</summary>
        void Estimate()
        {
            var sc = FinanceScenario.Instance;
            var ship = EditorLogic.fetch?.ship;
            if (sc == null || ship == null || live == null) return;
            try
            {
                var r = sc.RefitPreview(ship, out _, out _);
                if (r == null)
                {
                    HsUi.Set(live, L("RefitLiveFailed"));
                    return;
                }
                string text;
                if (r.SameSet && r.Work <= 0)
                    text = L("RefitLiveSame", r.Flown ? L("RefitStaysFlown") : L("RefitStaysNotFlown"), FinanceScenario.Money(r.A - r.B));
                else if (r.PayNow > 0)
                    text = L("RefitLivePay", FinanceScenario.Money(r.PayNow), FinTab.N(r.Work, 2));
                else
                    text = L("RefitLiveBack", FinanceScenario.Money(r.Credit), FinTab.N(r.Work, 2));
                HsUi.Set(live, text);
                window.FitHeight();
            }
            catch (Exception e)
            {
                // the line must not keep the numbers of a ship that is no longer there
                HsUi.Set(live, L("RefitLiveFailed"));
                if (!warnedEstimate) Debug.LogError($"[Homestead] refit: the estimate of the edit failed: {e}");
                warnedEstimate = true;
            }
        }
    }

    /// <summary>
    /// The window «Строить правку» (Р9, РЕД22): what the edit keeps, buys, changes and scraps, the money and the work, the
    /// maintenance after, the scrap after, the comparison with a new ship, the switches «Заменить новой» for worn kept copies
    /// (a click recounts), the payday forecast; «Строить правку» queues it.
    /// </summary>
    internal static class RefitWindow
    {
        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Ships_" + key, args);
        static string F(double v) => FinTab.F(v);
        static string N(double v, int d) => FinTab.N(v, d);

        /// <summary>The part's title; a battery with a choice of cells — with the cells: another fill is another part (РЕД3, БТ-К1), and
        /// «scrapped» and «new» would read the same.</summary>
        static string Title(AvailablePart info, string type)
        {
            if (info == null) return type;
            string fill = CopyType.Fill(type);
            return fill == null ? info.title : info.title + " (" + B9Switch.Title(info, B9Switch.BatteryFill, fill) + ")";
        }

        static string Names(IEnumerable<(string title, double wear, bool critical)> copies)
        {
            var groups = copies.GroupBy(c => c.title).Select(g =>
            {
                double w = g.Max(x => x.critical ? 1 : x.wear);
                string s = g.Key + (g.Count() > 1 ? " (" + g.Count() + ")" : "");
                return w > 0.1 ? s + " " + N(w * 100, 0) + " %" : s;
            });
            return string.Join(", ", groups);
        }

        /// <summary>СЕР13, СР19: a line per copy of a launcher with new copies in the edit — its series, what it takes off the
        /// launcher's work and off the edit's time; a line per launcher piece changed in the craft (no series).</summary>
        static void SeriesLines(ShipConstruct ship, Series.SeriesRegistry.Plan series, RefitResult r, List<ShipCopies.RefitPlace> places,
            List<string> lines)
        {
            double full = r.Work + r.SeriesCut;
            foreach (var i in series.Instances)
            {
                var copies = new HashSet<Part>(i.Piece.Copies.Select(c => ship.parts[c]));
                double cut = 0;
                bool built = false;
                for (int j = 0; j < places.Count && j < r.New.Length; j++)
                    if (places[j].Part != null && copies.Contains(places[j].Part) && r.New[j].Kind == RefitKind.New)
                    {
                        built = true;
                        cut += r.New[j].SeriesCut;   // 0 for a launcher never built yet: S(0) = 1, the line says «built 0, 0 %»
                    }
                if (!built) continue;   // all its copies kept (or changed) from the old ship: nothing of it is built in the edit
                lines.Add(Localizer.Format("#LOC_Homestead_Serial_RefitLine", i.Launcher.Name, N(i.Launcher.K, 2), N((1 - i.S) * 100, 1),
                    N(full > 0 ? cut / full * 100 : 0, 1)));
            }
            var s = FinanceScenario.Instance;
            foreach (var pc in series.Changed)
                lines.Add(Localizer.Format("#LOC_Homestead_Serial_BuildChanged", s?.SeriesLauncher(pc.Key)?.Name ?? pc.Key));
        }

        /// <summary>The window of the edit; a failure is told on the screen (the window is opened from dialogs' callbacks).</summary>
        public static void Open(ShipConstruct ship)
        {
            try
            {
                OpenWindow(ship);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] refit: the window «Строить правку» failed: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        static void OpenWindow(ShipConstruct ship)
        {
            var s = FinanceScenario.Instance;
            if (s == null || ship == null) return;
            RefitResult r;
            List<RefitCopy> news;
            List<ShipCopies.RefitPlace> places;
            Series.SeriesRegistry.Plan series;
            try
            {
                series = Series.SeriesRegistry.Refresh(ship);   // the launchers' series of the new copies: their price and work (СР19)
                r = s.RefitPreview(ship, out news, out places);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] refit: the edit could not be counted: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (r == null)
            {
                ScreenMessages.PostScreenMessage(L("RefitStale"), 6f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            var old = RefitSession.Old;
            AvailablePart Info(string type) => PartLoader.getPartInfoByName(CopyType.Name(type));
            var lines = new List<string>();
            var kept = new List<(string, double, bool)>();
            var variants = new List<(string, double, bool)>();
            var added = new List<(string, double, bool)>();
            var moved = new List<(string, double, bool)>();
            var toHull = new List<(string, double, bool)>();
            for (int j = 0; j < news.Count; j++)
            {
                var rn = r.New[j];
                string t = Title(Info(news[j].Type), news[j].Type);
                if (rn.Kind == RefitKind.New) added.Add((t, 0, false));
                else
                {
                    var o = old[rn.Old];
                    (rn.Kind == RefitKind.Variant ? variants : kept).Add((t, o.Wear, o.Critical));
                    if (rn.ServiceShare > 0 && rn.AcrossLevel) moved.Add((t, o.Wear, o.Critical));
                    if (rn.AcrossLevel && o.Item && !news[j].Item) toHull.Add((t, 0, false));   // КЛВ4: an added hull part
                }
            }
            var removed = old.Where((c, i) => r.Old[i].Removed).Select(c => (Title(Info(c.Type), c.Type), c.Wear, c.Critical)).ToList();
            if (kept.Count > 0) lines.Add(L("RefitKept", Names(kept)));
            if (variants.Count > 0) lines.Add(L("RefitVariant", Names(variants), F(r.Surcharge)));
            if (added.Count > 0) lines.Add(L("RefitNew", Names(added), F(r.NewCost), N(r.NewMass, 2), r.NewParts - r.ToHull));
            if (toHull.Count > 0) lines.Add(L("RefitToHull", Names(toHull)));
            if (r.ResourcesAdded >= 0.5 || r.ResourcesBack >= 0.5)
            {
                double topUp = 0;
                try { topUp = RefitSession.Flown ? Math.Min(r.ResourcesAdded, ShipCopies.TopUp(RefitSession.Store, false)) : 0; }
                catch (Exception e) { Debug.LogWarning($"[Homestead] refit: the top-up not counted for the window: {e.Message}"); }
                lines.Add(L("RefitRes", F(r.ResourcesAdded), F(topUp), F(r.ResourcesBack)));
            }
            if (removed.Count > 0)
            {
                lines.Add(L("RefitRemoved", Names(removed), F(r.Scrap + r.RemovedResources)));
                if (!RefitSession.Flown)
                {
                    double full = old.Where((c, i) => r.Old[i].Removed)
                        .Sum(c => (double.IsNaN(c.Paid) ? Math.Max(0, c.DryToday) : c.Paid)) + r.RemovedResources;
                    lines.Add(L("RefitRemovedNotFlown", F(full)));
                }
            }
            if (r.MovedService > 0) lines.Add(L("RefitMoved", Names(moved), F(r.MovedService), N(r.MovedWork, 2)));
            if (r.PadService > 0) lines.Add(L("RefitPadService", F(r.PadService), N(r.PadWork, 2)));
            SeriesLines(ship, series, r, places, lines);

            double funds = Funding.Instance?.Funds ?? 0;
            string refusal = r.PayNow >= 0.5 ? s.QueueRefusal(r.PayNow) : null;
            if (refusal != null) lines.Add(refusal);
            else if (r.PayNow > 0) lines.Add(L("RefitPay", F(r.PayNow), F(funds - r.PayNow)));
            else if (r.Credit > 0) lines.Add(r.Work > 0 ? L("RefitCredit", F(r.Credit)) : L("RefitCreditNow", F(r.Credit)));
            double points = s.QueuePointsNow(), queue = s.Yard.Jobs.Sum(j => j.Left);
            var rules = s.ShipRules;
            if (r.NewMass + r.VariantMass > 0 || r.NewParts > 0)   // КЛ6: the work of the edit by its parts
                lines.Add(r.SeriesCut > 0   // СР19: the launchers' series taken off
                    ? L("RefitWorkPartsSeries", N(rules.RefitWorkMult, 1), N(r.NewMass + r.VariantMass, 2), r.NewParts, N(rules.ShipWorkPerPart, 1), N(r.SeriesCut, 2))
                    : L("RefitWorkParts", N(rules.RefitWorkMult, 1), N(r.NewMass + r.VariantMass, 2), r.NewParts, N(rules.ShipWorkPerPart, 1)));
            lines.Add(r.Work > 0
                ? (points > 0 ? L("RefitWork", N(r.Work, 2), N((queue + r.Work) / points, 1), N(points, 1), N(queue, 1)) : L("RefitWorkNever", N(r.Work, 2)))
                : L("RefitNoWork"));
            if (r.NeedsService) lines.Add(L("RefitServiceAfter", F(r.ServiceAfter)));
            else if (RefitSession.Flown && !RefitSession.Serviced && r.Serviced) lines.Add(L("RefitServiceZero"));
            else lines.Add(L("RefitServiceNone"));
            double scrapNow = s.ScrapValue(s.Yard.Find(RefitSession.ShipId));
            if (!r.SameSet)
            {
                double after = RefitRules.ScrapAfter(s.ShipRules, r, news, ShipCopies.UnitCosts(), ShipCopies.RecoveryFactor(RefitSession.Store));
                lines.Add(L("RefitFlownAfter", F(after), F(scrapNow)));
            }
            // КЛ13: a new ship like this — the price and the build work of the queue (dry mass and its parts); its launchers'
            // series in both, as the window «Строить» counts them (СЕР6)
            FinanceScenario.ShipNumbers(ship, out double price, out double dry, out _, out int parts);
            double newWork = rules.BuildWork(dry, parts, series.WorkAndSeries());
            lines.Add(L("RefitCompare", F(price), N(newWork, 2), points > 0 ? N((queue + newWork) / points, 1) : "?", F(scrapNow),
                N(rules.ShipWorkPerPart, 1)));
            if (r.PayNow > price - scrapNow && r.Work > newWork) lines.Add(L("RefitWorse"));
            if (EditorCrew.Now(ship)?.GetAllCrew(false).Any(k => k?.KerbalInventoryModule?.storedParts?.Count > 0) == true)
                lines.Add(L("RefitPockets"));
            if (refusal == null && r.PayNow > 0)
            {
                var p = s.PaydayPreview(funds - r.PayNow);
                var cuts = new List<string>();
                for (int i = 0; i < 3; i++)
                    if (p.Cuts[i] > 0) cuts.Add(L("AskCutDept", FinTab.DeptName((Dept)i), F(p.Cuts[i])));
                if (cuts.Count > 0) lines.Add(L("AskCut", FinTab.Date(s.NextPayday), string.Join(", ", cuts), F(p.Severance)));
                if (p.CloseFacilities) lines.Add(L("AskClosure"));
            }

            var options = new List<DialogGUIBase>();
            // РЕД17: the switches for kept copies worn above the least share or failed critically
            var worn = new HashSet<uint>();
            foreach (var c in old.Where(c => c.Id != 0 && (c.Critical || c.Wear > s.ShipRules.ServiceShare)))
            {
                if (!worn.Add(c.Id)) continue;
                uint id = c.Id;
                string label = L("RefitReplace") + ": " + Title(Info(c.Type), c.Type) + " " + N((c.Critical ? 1 : c.Wear) * 100, 0) + " %";
                options.Add(new DialogGUIToggle(RefitSession.Replace.Contains(id), label, on =>
                {
                    if (on) RefitSession.Replace.Add(id);
                    else RefitSession.Replace.Remove(id);
                    Reopen(ship);
                }));
            }
            if (refusal == null)
                options.Add(new DialogGUIButton(L("RefitBuild"), () => Build(ship), true));
            options.Add(new DialogGUIButton(L(refusal == null ? "AskCancel" : "AskClose"), () => { }, true));
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadRefit", string.Join("\n\n", lines), L("RefitTitle", RefitSession.Name), HighLogic.UISkin, 480,
                    options.ToArray()), false, HighLogic.UISkin);
        }

        static PopupDialog dialog;

        static void Reopen(ShipConstruct ship)
        {
            try
            {
                dialog?.Dismiss();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] refit: the window not closed for a recount: {e.Message}");
            }
            Open(ship);
        }

        static void Build(ShipConstruct ship)
        {
            var s = FinanceScenario.Instance;
            if (s == null) return;
            string r;
            string why;
            try
            {
                r = s.QueueRefit(ship, out why);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] refit: «Строить правку» failed: {e}");
                r = null;
                why = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            string text = r == null ? why
                : r == "no changes" ? L("RefitNoChange")
                : r == "renamed" ? L("RefitRenamed", ship.shipName)
                : r.StartsWith("done", StringComparison.Ordinal) ? L("RefitApplied", ship.shipName)
                : L("RefitQueued", ship.shipName);
            ScreenMessages.PostScreenMessage(text, 8f, ScreenMessageStyle.UPPER_CENTER);
        }
    }
}
