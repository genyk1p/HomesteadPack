using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using KSP.Localization;
using KSP.UI.Screens;
using LauncherRating.Core;
using LauncherRating.UI;
using LauncherRating.UI.Core;
using TMPro;
using UnityEngine;

namespace LauncherRating
{
    /// <summary>The launcher rating window of the VAB: the vessel in the editor is
    /// taken whole as a launch vehicle without payload; the window shows how many tonnes it puts on a circular orbit of the
    /// home world (<see cref="Ascent"/>), Δv and thrust-to-weight per stage with that payload, and saves it into
    /// Ships/VAB/rocket under the template name («Ракетоноситель_92т», «_v2»…) with the rating line in its description.
    /// Refuses only for sure: it does not reach the orbit even empty, or a payload is plainly on it
    /// (<see cref="PayloadCheck"/>). Counted again twice a second while open. Toolbar button; open or closed and the place
    /// are kept in GameData/LauncherRating/PluginData/Windows.cfg.</summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class RatingWindow : MonoBehaviour
    {
        const string WindowId = "LauncherRating";
        const float ColDv = 90, ColTwr = 60;
        const float RefreshSeconds = 0.5f;

        static RatingWindow instance;

        ApplicationLauncherButton button;
        Texture2D icon;
        HsWindow window;
        float nextAt, failUntil;
        string lastError;

        TextMeshProUGUI caption, payload, refusal, liftoff, budget, steep, nameLine, status;
        RectTransform table, rowsBox;
        HsButton saveButton;
        readonly List<(HsRow row, TextMeshProUGUI stage, TextMeshProUGUI dv, TextMeshProUGUI twr)> rows =
            new List<(HsRow, TextMeshProUGUI, TextMeshProUGUI, TextMeshProUGUI)>();

        // The last count: what the save button saves.
        Rating rating;
        Settings settings;
        PayloadCheck.Found found;
        string saveName;
        bool canSave;
        bool showOnlyWarned;
        string skippedLogged;

        /// <summary>The stock simulation has counted the vessel as it is: it keeps the stages of the vessel before a change
        /// until its new count ends (0.3–1.5 s; IsReady is never set back), so a count or a save in between would be of the old
        /// vessel. Off on the changes the stock counts again for, on when it says it finished (onDeltaVCalcsCompleted). A change
        /// the stock does not count again for leaves its stages right: after <see cref="StaleSeconds"/> without a count they
        /// are taken.</summary>
        bool simFresh = true;
        float staleSince;
        const float StaleSeconds = 3;

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string L(string key, params object[] args) => Localizer.Format("#LauncherRating_" + key, args);

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            instance = this;
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(RemoveButton);
            GameEvents.onEditorShipModified.Add(OnShipModified);
            GameEvents.onEditorLoad.Add(OnEditorLoad);
            GameEvents.onPartPriorityChanged.Add(OnPartChange);
            GameEvents.onPartResourceListChange.Add(OnPartChange);
            GameEvents.onPartCrossfeedStateChange.Add(OnPartChange);
            GameEvents.onEngineThrustPercentageChanged.Add(OnEngineChange);
            GameEvents.onPartResourceFlowStateChange.Add(OnFlowChange);
            GameEvents.onDeltaVCalcsCompleted.Add(OnCalcsCompleted);
        }

        void Stale()
        {
            simFresh = false;
            staleSince = Time.unscaledTime;
            nextAt = 0;
        }

        void OnEditorLoad(ShipConstruct ship, CraftBrowserDialog.LoadType type) => Stale();
        void OnPartChange(Part p) => Stale();
        void OnEngineChange(ModuleEngines e) => Stale();
        void OnFlowChange(GameEvents.HostedFromToAction<PartResource, bool> data) => Stale();

        void OnCalcsCompleted()
        {
            simFresh = true;
            nextAt = 0;
        }

        /// <summary>Whether the stock stages of the vessel in the editor are of it as it is now (<see cref="Fresh"/> of the
        /// window; false — no editor).</summary>
        internal static bool SimFresh => instance != null && instance.Fresh;

        /// <summary>Whether the stock stages are of the vessel as it is now (see <see cref="simFresh"/>).</summary>
        bool Fresh => simFresh || Time.unscaledTime - staleSince > StaleSeconds;

        void Start()
        {
            if (ApplicationLauncher.Ready) AddButton();
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(RemoveButton);
            GameEvents.onEditorShipModified.Remove(OnShipModified);
            GameEvents.onEditorLoad.Remove(OnEditorLoad);
            GameEvents.onPartPriorityChanged.Remove(OnPartChange);
            GameEvents.onPartResourceListChange.Remove(OnPartChange);
            GameEvents.onPartCrossfeedStateChange.Remove(OnPartChange);
            GameEvents.onEngineThrustPercentageChanged.Remove(OnEngineChange);
            GameEvents.onPartResourceFlowStateChange.Remove(OnFlowChange);
            GameEvents.onDeltaVCalcsCompleted.Remove(OnCalcsCompleted);
            RemoveButton(GameScenes.EDITOR);
            window?.Destroy();
            window = null;
            if (icon != null) Destroy(icon);
        }

        void AddButton()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            if (icon == null) icon = MakeIcon();
            button = ApplicationLauncher.Instance.AddModApplication(() => Show(true), () => Show(false), null, null, null, null,
                ApplicationLauncher.AppScenes.VAB, icon);
            // Closed the first time (it is opened to look, and saves only by its button); then as the player left it.
            if (HsPrefs.Value(WindowId, "open") == "1") button.SetTrue(true);
        }

        void RemoveButton(GameScenes scene)
        {
            if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
            button = null;
        }

        void OnShipModified(ShipConstruct ship)
        {
            Stale();
            Api.ForgetCheckErrors();
            HsUi.Set(status, "");   // a saved note belongs to the vessel as it was
        }

        void Show(bool on)
        {
            if (on && window == null) Create();
            if (window == null) return;
            window.Visible = on;
            if (on) nextAt = 0;
            if (HsPrefs.Value(WindowId, "open") != (on ? "1" : "0")) HsPrefs.SetValue(WindowId, "open", on ? "1" : "0");
        }

        void Create()
        {
            if (HsCanvas.Get() == null)
            {
                Log.Warning("no canvas for the window yet (the game's UI is not there): the button goes up, press it again");
                button?.SetFalse(false);
                return;
            }
            if (icon == null) icon = MakeIcon();
            window = new HsWindow(WindowId, L("Title"), icon, HsStyle.WindowWidth, false);
            window.Closed = () =>
            {
                button?.SetFalse(false);
                HsPrefs.SetValue(WindowId, "open", "0");
            };
            // The first time: right of the middle, clear of the staging list and the parts list.
            if (!HsPrefs.Get(WindowId).HasValue)
            {
                float scale = Mathf.Max(0.1f, HsCanvas.Get().Scale);
                window.PlaceAt(new Vector2(Screen.width / scale - HsStyle.WindowWidth - 300, -90));
            }
            try
            {
                Build();
            }
            catch (Exception e)
            {
                Log.Error($"rating window not built: {e}");
                window.Destroy();
                window = null;
                rows.Clear();
                button?.SetFalse(false);
            }
        }

        void Build()
        {
            var b = window.Body;
            caption = HsUi.Text(b, L("Caption", Km(Settings().OrbitAltitude)), HsStyle.SizeLabel, HsStyle.Lichen);
            payload = HsUi.Text(b, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            refusal = HsUi.Text(b, "", HsStyle.SizeTable, HsStyle.Ember);
            HsUi.Gap(b, HsStyle.Step * 2);

            table = (RectTransform)HsUi.Vertical(b, "table", 0).transform;
            var head = new HsRow(table, false);
            head.Label(L("ColStage"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            RightLabel(head, L("ColDv"), ColDv);
            RightLabel(head, L("ColTwr"), ColTwr);
            rowsBox = (RectTransform)HsUi.Vertical(table, "rows", 0).transform;

            HsUi.Gap(b, HsStyle.Step * 2);
            liftoff = HsUi.Text(b, "", HsStyle.SizeTable, HsStyle.Birch);
            budget = HsUi.Text(b, "", HsStyle.SizeNote, HsStyle.Lichen);
            steep = HsUi.Text(b, "", HsStyle.SizeNote, HsStyle.Ember);

            HsUi.Gap(b, HsStyle.Step * 3);
            nameLine = HsUi.Text(b, "", HsStyle.SizeTable, HsStyle.Birch);
            HsUi.Gap(b, HsStyle.Step);
            saveButton = HsButton.Create(b, L("Save"), SaveClicked, true);
            saveButton.SetTip(L("TipSave"));
            status = HsUi.Text(b, "", HsStyle.SizeNote, HsStyle.Leaf);
        }

        static void RightLabel(HsRow row, string text, float width)
        {
            var t = row.Label(text, width, HsStyle.SizeLabel, HsStyle.Lichen);
            t.alignment = TextAlignmentOptions.MidlineRight;
            t.GetComponent<HsKeepAlign>().Align = TextAlignmentOptions.MidlineRight;
        }

        // ------------------------------------------------------------------ counting

        void Update()
        {
            if (window == null || !window.Visible) return;
            float now = Time.unscaledTime;
            if (now < nextAt || now < failUntil) return;
            nextAt = now + RefreshSeconds;
            try
            {
                Recount();
            }
            catch (Exception e)
            {
                failUntil = now + 5;
                string text = e.ToString();
                if (text != lastError)
                {
                    lastError = text;
                    Log.Error($"rating not counted: {e}");
                }
                ShowOnly(L("Failed"));
            }
        }

        static Settings Settings() => Stages.Settings();

        void Recount()
        {
            settings = Settings();
            HsUi.Set(caption, L("Caption", Km(settings.OrbitAltitude)));
            var ship = EditorLogic.fetch?.ship;
            if (ship == null || ship.parts == null || ship.parts.Count == 0)
            {
                ShowOnly(L("Empty"));
                return;
            }
            if (!GameSettings.DELTAV_CALCULATIONS_ENABLED || ship.vesselDeltaV != null && !ship.vesselDeltaV.DoStockSimulation)
            {
                ShowOnly(L("NoStockDv"));   // the stages come from the stock Δv simulation: switched off, nothing to read
                return;
            }
            var home = Stages.Home();
            var burns = Stages.Read(ship, home, Fresh, out int skipped);
            if (burns == null)
            {
                ShowOnly(L("Counting"));
                return;
            }
            var r = Ascent.Rate(burns, Stages.World(home), settings);
            if (skipped > 0 && skippedLogged != ship.shipName + skipped)
            {
                skippedLogged = ship.shipName + skipped;
                Log.Warning($"«{ship.shipName}»: {skipped} burn(s) with engines left out — the stock simulation gave them no thrust or Isp");
            }
            var f = PayloadCheck.Find(ship);
            bool comma = Ru;

            // Everything counted first, painted after.
            string refuse = null;
            string other = f == null ? Api.RunSaveChecks(ship) : null;   // checks of other mods (Api.AddSaveCheck)
            if (f != null) refuse = L("RefusePayload", f.Part, f.Parts, NumberFormat.Number(f.Mass, 1, comma));
            else if (other != null) refuse = other;
            else
                switch (r.Verdict)
                {
                    case Verdict.NoEngines: refuse = L("NoEngines"); break;
                    case Verdict.NoOrbit:
                        refuse = L("RefuseNoOrbit", Km(settings.OrbitAltitude), NumberFormat.Whole(r.EmptyDeltaV, comma), NumberFormat.Whole(r.Budget, comma));
                        break;
                    case Verdict.WeakLiftoff:
                        refuse = L("RefuseWeak", NumberFormat.Number(r.EmptyLiftoffTwr, 2, comma), NumberFormat.Number(settings.MinLiftoffTwr, 1, comma));
                        break;
                    case Verdict.UnderTonne: refuse = L("RefuseUnderTonne"); break;
                }
            string name = refuse == null ? Naming.Next(Naming.Base(r.Tonnes, Ru), Saver.Existing()) : null;

            rating = r;
            found = f;
            saveName = name;
            canSave = refuse == null;

            bool lifts = refuse == null;
            HsUi.Show(caption, lifts);
            HsUi.Set(payload, lifts ? L("Tonnes", r.Tonnes) : "");
            HsUi.Show(payload, lifts);
            HsUi.Set(refusal, refuse ?? "");
            HsUi.Show(refusal, !lifts);
            // The table and the notes: with the payload of the name; without one when it is refused for the orbit or the
            // thrust (the vessel as it is), not at all for a payload on it or without engines.
            bool withTable = f == null && r.Verdict != Verdict.NoEngines;
            HsUi.Show(table, withTable);
            HsUi.Show(liftoff, withTable);
            HsUi.Show(budget, withTable);
            if (withTable)
            {
                FillRows(r, comma);
                string twr = NumberFormat.Number(r.LiftoffTwr, 2, comma), min = NumberFormat.Number(settings.MinLiftoffTwr, 1, comma);
                // the numbers are with the payload of the name whenever it lifts one — also when another mod's check refuses it
                bool rated = r.Verdict == Verdict.Lifts;
                HsUi.Set(liftoff, rated
                    ? L("Liftoff", twr, min) + (r.LimitedByLiftoff ? " " + L("LimitedByLiftoff") : "")
                    : L("LiftoffEmpty", twr, min));
                HsUi.Set(budget, L("Budget", NumberFormat.Whole(r.Budget, comma), NumberFormat.Whole(r.Ideal, comma),
                    NumberFormat.Whole(settings.Losses, comma), Km(settings.OrbitAltitude)) + (rated ? "\n\n" + L("BudgetPayload") : ""));
            }
            // a stage the stock simulation gave no numbers for is not in the rating: said, in the warning colour
            bool warn = lifts && r.SteepStage.HasValue;
            string warning = warn ? L("Steep", r.SteepStage.Value, NumberFormat.Number(r.SteepTwr, 2, comma)) : "";
            if (skipped > 0)
                warning = (warning.Length > 0 ? warning + "\n\n" : "") + L("Skipped", skipped);
            HsUi.Set(steep, warning);
            HsUi.Show(steep, warning.Length > 0);
            HsUi.Set(nameLine, name != null ? L("Name", name) : "");
            HsUi.Show(nameLine, name != null);
            HsUi.Show(saveButton, true);
            saveButton.SetEnabled(canSave, refuse);
            if (canSave) saveButton.SetTip(L("TipSave"));   // SetEnabled clears the hint of an enabled button
            window.FitHeight();
        }

        /// <summary>Only a message (no vessel, counting, failed): the rest hidden, nothing to save.</summary>
        void ShowOnly(string message)
        {
            canSave = false;
            rating = null;
            saveName = null;
            found = null;
            try
            {
                HsUi.Show(caption, false);
                HsUi.Show(payload, false);
                HsUi.Set(refusal, message);
                HsUi.Show(refusal, true);
                HsUi.Show(table, false);
                HsUi.Show(liftoff, false);
                HsUi.Show(budget, false);
                HsUi.Show(steep, false);
                HsUi.Show(nameLine, false);
                HsUi.Show(saveButton, false);
                window.FitHeight();
            }
            catch (Exception e)
            {
                // the window itself is broken: once into the log, the next message would fail the same way
                if (!showOnlyWarned) Log.Error($"rating window not painted («{message}»): {e}");
                showOnlyWarned = true;
            }
        }

        void FillRows(Rating r, bool comma)
        {
            if (rows.Count != r.Stages.Count)
            {
                for (int i = rowsBox.childCount - 1; i >= 0; i--)
                    Destroy(rowsBox.GetChild(i).gameObject);
                rows.Clear();
                for (int i = 0; i < r.Stages.Count; i++)
                {
                    var row = new HsRow(rowsBox, i % 2 == 0);
                    var stage = row.Label("");
                    var dv = row.Number(ColDv);
                    var twr = row.Number(ColTwr);
                    rows.Add((row, stage, dv, twr));
                }
                rowsBox.gameObject.SetLayerRecursive(5, 0);
            }
            for (int i = 0; i < r.Stages.Count; i++)
            {
                var s = r.Stages[i];
                HsUi.Set(rows[i].stage, L("Stage", s.Stage));
                HsUi.Set(rows[i].dv, NumberFormat.Whole(s.DeltaV, comma));
                HsUi.Set(rows[i].twr, NumberFormat.Number(s.Twr, 2, comma), s.Twr < settings.SteepTwr && i > 0 ? HsStyle.Ember : HsStyle.Birch);
            }
        }

        static string Km(double meters) => NumberFormat.Whole(meters / 1000, Ru);

        /// <summary>«год 13, день 248» in the game's language, by the calendar of the game (Kronometer's years and days):
        /// the game's own date text comes in English with Kronometer.</summary>
        internal static string GameDate(double ut)
        {
            var f = KSPUtil.dateTimeFormatter;
            double year = f?.Year ?? 0, day = f?.Day ?? 0;
            if (year <= 0 || day <= 0 || ut < 0) return KSPUtil.PrintDate(ut, false);
            int y = (int)Math.Floor(ut / year);
            int d = (int)Math.Floor((ut - y * year) / day);
            return L("Date", y + 1, d + 1);
        }

        // ------------------------------------------------------------------ saving

        void SaveClicked() => SaveNow();

        /// <summary>Saves the vessel as counted this moment; the note under the button says where, or why it was not saved. A
        /// refusal (no rating, counting, not a launcher) is in the window's refusal line, the note is cleared.</summary>
        string SaveNow()
        {
            try
            {
                Recount();   // the vessel and the folder as they are this moment (null burns while the stock counts — no save)
            }
            catch (Exception e)
            {
                Log.Error($"rating not counted for the save: {e}");
                ShowOnly(L("Failed"));
                HsUi.Set(status, L("NotSaved", e.Message), HsStyle.Ember);
                return "failed: " + e.Message;
            }
            if (!canSave || rating == null || saveName == null)
            {
                HsUi.Set(status, "");
                return "refused: " + refusal?.text;
            }
            string line = L("DescLine", rating.Tonnes, Km(settings.OrbitAltitude), GameDate(Planetarium.GetUniversalTime()));
            string description = Naming.WithLine(EditorLogic.fetch.shipDescriptionField.text, line);
            // the root to the top of the stack: «Merge» holds the saved launcher by it (todo/craft-reroot-broken-tz.md)
            RootTop.Result root;
            try
            {
                root = RootTop.Ensure(EditorLogic.fetch);
            }
            catch (Exception e)
            {
                Log.Error($"launcher root not moved to the top: {e}");
                root = new RootTop.Result { Why = RootTop.Problem.Error };
            }
            string rootNote = RootNote(root);
            if (root.Why == RootTop.Problem.Held || root.Why == RootTop.Problem.Broken)
            {
                // the move cannot go on with a part in hand; a vessel that is not one tree would be written broken
                HsUi.Set(status, L("NotSaved", rootNote), HsStyle.Ember);
                return "refused: " + rootNote;
            }
            try
            {
                var saved = Saver.Save(saveName, description);
                string name = System.IO.Path.GetFileNameWithoutExtension(saved.Path);
                Log.Info($"saved {saved.Path}: {rating.Tonnes} t (payload {rating.Payload:0.00} t, budget {rating.Budget:0} m/s)");
                string warning = saved.Warning;
                // the file is written: a listener that failed (another mod did not take the launcher in) is said with «saved, but»
                var failed = Api.FireSaved(saved.Path, EditorLogic.fetch.ship, rating.Tonnes);
                if (failed.Count > 0) warning = (warning == null ? "" : warning + "; ") + L("WarnListener", string.Join(", ", failed));
                if (root.Why != RootTop.Problem.None) warning = (warning == null ? "" : warning + "; ") + rootNote;
                string where = Saver.FolderName + "/" + name;
                string moved = root.Moved != null ? " " + L("RootMoved", Title(root.Moved)) : "";
                if (warning != null)
                    HsUi.Set(status, L("SavedBut", where, warning) + moved, HsStyle.Wheat);
                else
                    HsUi.Set(status, L("Saved", where) + moved, HsStyle.Leaf);
                nextAt = 0;
                return saved.Path + (root.Moved != null ? " | root moved to " + root.Moved.name : "") + (warning != null ? " | warning: " + warning : "");
            }
            catch (Exception e)
            {
                var cause = Saver.Unwrap(e);
                Log.Error($"launcher not saved: {e}");
                // the root has moved in the editor all the same (Ctrl+Z takes it back)
                string moved = root.Moved != null ? " " + L("RootMovedUndo", Title(root.Moved)) : "";
                HsUi.Set(status, L("NotSaved", cause.Message) + moved, HsStyle.Ember);
                return "failed: " + cause.Message + (root.Moved != null ? " | root moved to " + root.Moved.name : "");
            }
        }

        static string Title(Part p) => p == null ? "?" : p.partInfo?.title ?? p.name;

        /// <summary>Why the launcher's root is not at the top of its stack, for the note under the button; "" — it is.</summary>
        static string RootNote(RootTop.Result r)
        {
            string top = Title(r.Top), now = Title(EditorLogic.RootPart);
            switch (r.Why)
            {
                case RootTop.Problem.Held: return L("RootHeld");
                case RootTop.Problem.Broken: return L("RootBroken");
                case RootTop.Problem.Refused: return L("RootRefused", top, now);
                case RootTop.Problem.Error: return L("RootError", top, now);
                default: return "";
            }
        }

        // ------------------------------------------------------------------ MCP (tests)

        /// <summary>For tests (MCP reflect_invoke): open the window (the toolbar button pressed).</summary>
        public static bool McpOpen()
        {
            var w = instance;
            if (w == null) return false;
            if (w.button != null) w.button.SetTrue(true);
            else w.Show(true);
            w.Recount();
            return w.window != null && w.window.Visible;
        }

        /// <summary>For tests: the rating as the window shows it, in lines.</summary>
        public static string McpState()
        {
            var w = instance;
            if (w == null) return "no editor";
            if (w.window == null || !w.window.Visible) return "window closed";
            w.Recount();
            var sb = new StringBuilder();
            var r = w.rating;
            var inv = CultureInfo.InvariantCulture;
            sb.Append("payload_text=").Append(w.payload.text).Append('\n');
            sb.Append("refusal=").Append(w.refusal.gameObject.activeSelf ? w.refusal.text : "").Append('\n');
            if (r != null)
            {
                sb.Append("verdict=").Append(r.Verdict).Append(" payload=").Append(r.Payload.ToString("0.###", inv)).Append(" tonnes=").Append(r.Tonnes)
                  .Append(" ideal=").Append(r.Ideal.ToString("0.0", inv)).Append(" budget=").Append(r.Budget.ToString("0.0", inv))
                  .Append(" empty_dv=").Append(r.EmptyDeltaV.ToString("0.0", inv)).Append(" liftoff_twr=").Append(r.LiftoffTwr.ToString("0.000", inv))
                  .Append(" limited_by_liftoff=").Append(r.LimitedByLiftoff).Append(" steep=").Append(r.SteepStage?.ToString() ?? "-").Append('\n');
                foreach (var s in r.Stages)
                    sb.Append("stage ").Append(s.Stage).Append(" dv=").Append(s.DeltaV.ToString("0.0", inv)).Append(" twr=").Append(s.Twr.ToString("0.000", inv)).Append('\n');
                var burns = Stages.Read(EditorLogic.fetch?.ship, Stages.Home(), w.Fresh, out int skipped);
                sb.Append("fresh=").Append(w.Fresh).Append(" skipped=").Append(skipped).Append('\n');
                if (burns != null)
                    foreach (var b in burns)
                        sb.Append("burn ").Append(b.Stage).Append(' ').Append(b.StartMass.ToString("0.###", inv)).Append("->").Append(b.EndMass.ToString("0.###", inv))
                          .Append(" F=").Append(b.ThrustVac.ToString("0.#", inv)).Append(" isp=").Append(b.IspVac.ToString("0.##", inv)).Append('/')
                          .Append(b.IspAsl.ToString("0.##", inv)).Append('\n');
            }
            if (w.found != null) sb.Append("payload_found=").Append(w.found.Part).Append(" parts=").Append(w.found.Parts).Append(" mass=").Append(w.found.Mass.ToString("0.###", inv)).Append('\n');
            sb.Append("name=").Append(w.saveName).Append(" can_save=").Append(w.canSave).Append('\n');
            sb.Append("texts: ").Append(w.liftoff.text).Append(" | ").Append(w.budget.text).Append(" | ").Append(w.steep.gameObject.activeSelf ? w.steep.text : "")
              .Append(" | ").Append(w.nameLine.text).Append(" | status=").Append(w.status.text);
            return sb.ToString();
        }

        /// <summary>For tests: press «Save launcher»; the path saved, or why not.</summary>
        public static string McpSave() => instance?.SaveNow() ?? "no editor";

        // ------------------------------------------------------------------ icon

        /// <summary>The toolbar icon: a rocket going up with a bar above it (the orbit it reaches).</summary>
        static Texture2D MakeIcon()
        {
            const int size = 38;
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            var clear = new Color(0, 0, 0, 0);
            var white = new Color(0.95f, 0.95f, 0.95f, 1);
            var wheat = new Color(0.89f, 0.69f, 0.29f, 1);
            for (int x = 0; x < size; x++)
                for (int y = 0; y < size; y++)
                {
                    Color c = clear;
                    bool body = x >= 16 && x <= 21 && y >= 6 && y <= 24;
                    bool nose = y > 24 && y <= 30 && Math.Abs(x - 18.5f) <= (30 - y) * 0.5f + 0.5f;
                    bool fins = y >= 4 && y <= 11 && ((x >= 12 && x < 16 && x - 12 >= (y - 4) * 0.5f - 1) || (x > 21 && x <= 25 && 25 - x >= (y - 4) * 0.5f - 1));
                    if (body || nose || fins) c = white;
                    if (y >= 33 && y <= 34 && x >= 6 && x <= 31) c = wheat;
                    tex.SetPixel(x, y, c);
                }
            tex.Apply();
            return tex;
        }
    }
}
