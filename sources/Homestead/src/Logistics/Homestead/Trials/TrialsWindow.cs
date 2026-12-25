using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Trials.Core;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using KSP.UI.Screens;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Trials
{
    /// <summary>
    /// The window «Полевые испытания» (todo/trials-tz.md, Т9; ПИ21; skill homestead-ui): own toolbar button in the Space Center
    /// and the editors while the trials close recipes (FieldTrials.Active). Tab «Закрытые» — every group still closed: what it
    /// opens, what tests it (the sample part and its node, the processes), where, how much is made of M_min, the vessels making
    /// it and why the time stands, the science; a click on a group's row opens these. Tab «Лицензии» — the reactor licenses still
    /// closed (Т6; LicensesTab). Tab «Пройденные» — the open groups and their recipes, the licenses won. The window writes
    /// nothing but a license's release: the vessels it names are what the trial counter saw in this game's session
    /// (FieldTrials.Testers, ReactorTrials.SeenOf). Only the open tab is refreshed, twice a second.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class TrialsWindow : MonoBehaviour
    {
        const string IconPath = "Homestead/Icons/Trials";
        const string HouseIconPath = "Homestead/Icons/House";

        ApplicationLauncherButton button;
        HsWindow window;
        ClosedTrialsTab closedTab;
        LicensesTab licensesTab;
        OpenTrialsTab openTab;
        float refreshedAt = -100;
        bool failed;
        string lastError;

        static bool SceneHasWindow =>
            HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.EDITOR;

        void Start()
        {
            if (!SceneHasWindow)
            {
                Destroy(this);
                return;
            }
            // the editor steps no vessel: the testers shown there are those stepped up to leaving the Space Center
            TrialsText.SceneReal = Time.realtimeSinceStartup;
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(RemoveButton);
            if (ApplicationLauncher.Ready) AddButton();
        }

        void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(RemoveButton);
            window?.Destroy();
            window = null;
            RemoveButton(HighLogic.LoadedScene);
        }

        void AddButton()
        {
            if (button != null || !FieldTrials.Active || ApplicationLauncher.Instance == null) return;
            var icon = GameDatabase.Instance.GetTexture(IconPath, false) ?? Texture2D.whiteTexture;
            button = ApplicationLauncher.Instance.AddModApplication(Open, Hide, null, null, null, null,
                ApplicationLauncher.AppScenes.SPACECENTER | ApplicationLauncher.AppScenes.VAB | ApplicationLauncher.AppScenes.SPH, icon);
        }

        void RemoveButton(GameScenes _)
        {
            if (button == null) return;
            ApplicationLauncher.Instance?.RemoveModApplication(button);
            button = null;
        }

        void Open()
        {
            if (failed)
            {
                button?.SetFalse(false);
                ScreenMessages.PostScreenMessage(TrialsText.L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (window == null && HsCanvas.Get() == null)
            {
                button?.SetFalse(false);   // the game's UI is not up yet: the next click
                return;
            }
            try
            {
                if (window == null) Build();
                window.Visible = true;
                Refresh(true);
            }
            catch (Exception e)
            {
                failed = true;
                Debug.LogError($"[Homestead] trials window failed to open: {e}");
                ScreenMessages.PostScreenMessage(TrialsText.L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                button?.SetFalse(false);
                window?.Destroy();
                window = null;
            }
        }

        void Hide()
        {
            if (window != null) window.Visible = false;
        }

        void Build()
        {
            if (HsCanvas.Get() == null) throw new InvalidOperationException("no UI canvas yet");
            var house = GameDatabase.Instance.GetTexture(HouseIconPath, false);
            window = new HsWindow("trials", TrialsText.L("Title"), house, HsStyle.TrialsWidth);
            window.Closed = () => button?.SetFalse(false);
            closedTab = new ClosedTrialsTab();
            licensesTab = new LicensesTab();
            openTab = new OpenTrialsTab();
            window.AddTab(TrialsText.L("Tab_Closed"), "closed");
            window.AddTab(TrialsText.L("Tab_Licenses"), "licenses");
            window.AddTab(TrialsText.L("Tab_Open"), "open");
            // a group opened or closed by a click: its details filled now, not at the next refresh
            closedTab.Build(window.Body, () => Refresh(true));
            licensesTab.Build(window.Body, () => Refresh(true));
            openTab.Build(window.Body);
            window.TabChanged = i =>
            {
                HsUi.Show(closedTab.Root, i == 0);
                HsUi.Show(licensesTab.Root, i == 1);
                HsUi.Show(openTab.Root, i == 2);
                Refresh(true);
            };
            window.SelectTab(window.SavedTab);
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (!FieldTrials.Active)
            {
                window.Close();
                return;
            }
            if (Time.realtimeSinceStartup - refreshedAt >= HsStyle.RefreshSeconds) Refresh(false);
        }

        void Refresh(bool fit)
        {
            refreshedAt = Time.realtimeSinceStartup;
            try
            {
                var table = FieldTrials.Table;
                var state = FieldTrials.SeededState();
                if (table == null || state == null) return;
                var changed = window.CurrentTab == 2 ? openTab.Refresh(table, state)
                    : window.CurrentTab == 1 ? licensesTab.Refresh(table, state) : closedTab.Refresh(table, state);
                if (changed || fit) window.FitHeight();
            }
            catch (Exception e)
            {
                // logged and shown once per different error (its whole text: every NullReferenceException has one message);
                // the tab keeps its last texts
                var text = e.ToString();
                if (lastError != text)
                {
                    Debug.LogError($"[Homestead] trials window: {e}");
                    ScreenMessages.PostScreenMessage(TrialsText.L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                }
                lastError = text;
            }
        }
    }

    /// <summary>Texts and numbers of the trials window: keys #LOC_Homestead_TrialWin_* (en-us and ru), numbers by NumberFormat.</summary>
    static class TrialsText
    {
        /// <summary>Real time the scene began: in the editor (no vessel stepped) testers are judged fresh against it.</summary>
        internal static float SceneReal;

        internal static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_TrialWin_" + key, args);
        internal static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        internal static string N(double v, int decimals) => NumberFormat.Number(v, decimals, Ru) ?? L("None");

        static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
        internal static string Label(string key) => $"<color={Hex(HsStyle.Lichen)}>{L(key)}</color> ";
        internal static string Warn(string s) => $"<color={Hex(HsStyle.Ember)}>{s}</color>";

        /// <summary>A mass in the unit <paramref name="refKg"/> reads best in (TrialView.MassUnit), three significant digits of
        /// <paramref name="refKg"/>: (number, unit).</summary>
        internal static (string number, string unit) Mass(double kg, double refKg)
        {
            var (perKg, unit) = TrialView.MassUnit(refKg);
            return (N(kg * perKg, TrialView.Decimals(refKg * perKg)), L("Unit_" + unit));
        }

        internal static string Mass(double kg)
        {
            var (n, u) = Mass(kg, kg);
            return n + " " + u;
        }

        internal static string Time(double seconds) =>
            double.IsNaN(seconds) || double.IsInfinity(seconds) ? L("None") : KSPUtil.PrintTime(Math.Max(1, seconds), 2, false);

        /// <summary>The trial of the gas scoop: twelve gases, any of them.</summary>
        internal static bool AnyGas(TrialGroup g) => g.Processes.Any(p => p.Name == FieldTrials.ScoopProcess);

        /// <summary>The resources the group's processes count (its own and a process's own, ИС-К13), by the game's names.</summary>
        internal static string Resources(TrialGroup g) => AnyGas(g) ? L("AnyScoopGas") :
            string.Join(", ", g.CountedResources.Select(ResourceName).ToArray());

        /// <summary>The resource's name in the game, without the grammar mark of the Russian names («Монотопливо^n»): joined
        /// with another and given to Localizer.Format, the mark ate everything after it.</summary>
        internal static string ResourceName(string resource)
        {
            var shown = PartResourceLibrary.Instance?.GetDefinition(resource)?.displayName;
            return string.IsNullOrEmpty(shown) ? resource : Localizer.Format(shown).LocalizeRemoveGender();
        }

        internal static string Recipe(string key) =>
            Localizer.TryGetStringByTag("#LOC_Homestead_RECIPE_" + key, out var n) ? n : key;
    }

    /// <summary>The tab «Закрытые»: a row a closed group (name, % of M_min made, state), its details under it on a click.</summary>
    class ClosedTrialsTab
    {
        // Columns of the group table (their words: «выпуск, %», «нет выпуска»)
        internal const float ProgressWidth = 76, StateWidth = 104;

        public RectTransform Root;
        TextMeshProUGUI main, mainNote;
        WarningBlock counterOff;
        RectTransform list;
        Action resized;
        readonly Dictionary<string, GroupBlock> blocks = new Dictionary<string, GroupBlock>(StringComparer.Ordinal);
        readonly List<GroupBlock> order = new List<GroupBlock>();
        readonly HashSet<string> failedGroups = new HashSet<string>(StringComparer.Ordinal);

        public void Build(Transform body, Action onResize)
        {
            resized = onResize;
            var v = HsUi.Vertical(body, "closed", 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            counterOff = new WarningBlock(Root);
            main = HsUi.Text(Root, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            mainNote = HsUi.Text(Root, TrialsText.L("PassedNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(Root, HsStyle.GroupGap);
            var head = new HsRow(Root, false);
            head.Label(TrialsText.L("ColGroup"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            var progress = head.Number(ProgressWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            progress.text = TrialsText.L("ColProgress");
            HsHint.On(progress, "Trial_Progress");
            HsHint.On(head.Label(TrialsText.L("ColState"), StateWidth, HsStyle.SizeLabel, HsStyle.Lichen), "Trial_State");
            var l = HsUi.Vertical(Root, "groups", 0);
            HsUi.Layout(l, -1, -1, 1);
            list = (RectTransform)l.transform;
            HsUi.Gap(Root, HsStyle.GroupGap);
            HsUi.Text(Root, TrialsText.L("Footnote"), HsStyle.SizeNote, HsStyle.Lichen);
        }

        /// <summary>True when the rows shown or their order changed (the window fits its height).</summary>
        public bool Refresh(TrialTable table, TrialState state)
        {
            bool changed = false;
            changed |= TrialCounter.Patched ? counterOff.Hide()
                : counterOff.Set(TrialsText.L("CounterOff"), TrialsText.L("CounterOffHint"));
            HsUi.Set(main, TrialsText.L("Passed", table.Groups.Count(g => state.OpenGroups.Contains(g.Key)), table.Groups.Count));
            var now = HighLogic.LoadedScene == GameScenes.EDITOR ? TrialsText.SceneReal : Time.realtimeSinceStartup;
            foreach (var g in table.Groups)
            {
                if (!blocks.TryGetValue(g.Key, out var b))
                {
                    blocks[g.Key] = b = new GroupBlock(list, g, () => resized?.Invoke());
                    order.Add(b);
                    changed = true;
                }
                var closed = !state.OpenGroups.Contains(g.Key);
                if (b.Root.gameObject.activeSelf != closed)
                {
                    HsUi.Show(b.Root, closed);
                    changed = true;
                }
                if (!closed)
                    continue;
                try
                {
                    b.Refresh(state, now);
                }
                catch (Exception e)
                {
                    // one group's failure leaves the others refreshed; logged once a group
                    if (failedGroups.Add(g.Key))
                        Debug.LogError($"[Homestead] trials window: group {g.Key} not refreshed (its row keeps its last texts): {e}");
                }
            }
            // going first, then standing, waiting for loading, nobody, no part yet, seeding only; inside — the most made first
            var sorted = order.OrderBy(b => b.Shown).ThenByDescending(b => b.Share).ThenBy(b => b.Title, StringComparer.CurrentCulture).ToList();
            int shown = 0;
            for (int i = 0; i < sorted.Count; i++)
            {
                if (sorted[i].Root.GetSiblingIndex() != i)
                {
                    sorted[i].Root.SetSiblingIndex(i);
                    changed = true;
                }
                if (sorted[i].Root.gameObject.activeSelf)
                    sorted[i].Stripe(shown++ % 2 == 1);
            }
            return changed;
        }
    }

    /// <summary>A closed group in the tab «Закрытые»: its row and, opened by a click, what tests it, where, how much, who.</summary>
    class GroupBlock
    {
        public readonly RectTransform Root;
        public readonly string Title;
        public TrialShown Shown;
        public double Share;
        readonly TrialGroup g;
        readonly HsRow row;
        readonly TextMeshProUGUI name, progress, stateText;
        readonly RectTransform details;
        readonly TextMeshProUGUI opens, with, where, need, testers, notes, science;
        bool expanded;
        List<TrialProcess> uncounted = new List<TrialProcess>();
        AvailablePart part;
        bool partLooked;

        public GroupBlock(Transform parent, TrialGroup group, Action resized)
        {
            g = group;
            Title = FieldTrials.Title(g);
            var v = HsUi.Vertical(parent, g.Key, 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            row = new HsRow(Root, false);
            row.Group.GetComponent<Image>().raycastTarget = true;   // the whole row takes the click
            row.Group.gameObject.AddComponent<HsClick>().Click = () =>
            {
                expanded = !expanded;
                HsUi.Show(details, expanded);
                HsUi.Set(name, Name());
                resized?.Invoke();
            };
            HsUi.Tooltip(row.Group, TrialsText.L("RowTip"));
            name = row.Label(Name());
            progress = row.Number(ClosedTrialsTab.ProgressWidth);
            stateText = row.Label("", ClosedTrialsTab.StateWidth);
            var d = HsUi.Vertical(Root, "details", HsStyle.Step,
                new RectOffset(HsStyle.Pad, HsStyle.Step, HsStyle.Step, HsStyle.Step * 3));
            HsUi.Layout(d, -1, -1, 1);
            details = (RectTransform)d.transform;
            opens = Line();
            with = Line();
            where = Line();
            need = Line();
            testers = Line();
            notes = Line();
            science = Line();
            HsUi.Show(details, false);
        }

        TextMeshProUGUI Line() => HsUi.Text(details, "", HsStyle.SizeLabel, HsStyle.Birch);

        string Name() => $"<color=#{ColorUtility.ToHtmlStringRGB(HsStyle.Lichen)}>{(expanded ? "-" : "+")}</color>  {Title}";

        public void Stripe(bool on) => row.Stripe(on);

        AvailablePart Part
        {
            get
            {
                if (!partLooked)
                {
                    partLooked = true;
                    // the game loads «KSPI_ISRU_Processor» of a config as «KSPI.ISRU.Processor»
                    part = string.IsNullOrEmpty(g.Part) ? null
                        : PartLoader.getPartInfoByName(g.Part) ?? PartLoader.getPartInfoByName(g.Part.Replace('_', '.'));
                    if (part == null && !string.IsNullOrEmpty(g.Part))
                        Debug.LogWarning($"[Homestead] trials window: group {g.Key}: sample part {g.Part} not in the game (removed or " +
                                         "renamed by a patch?) — shown by its config name, its tech node not asked");
                }
                return part;
            }
        }

        static bool Researched(string tech) =>
            string.IsNullOrEmpty(tech) || ResearchAndDevelopment.GetTechnologyState(tech) == RDTech.State.Available;

        public void Refresh(TrialState state, double nowReal)
        {
            state.DoneKg.TryGetValue(g.Key, out var done);
            var fresh = TrialView.Fresh(FieldTrials.Testers(g), nowReal);
            var researched = Part == null || Researched(Part.TechRequired);
            uncounted = FieldTrials.Uncounted(g);
            var onLoadOnly = g.Processes.Count > 0 && g.Processes.All(p => p.Kind == "kspie" && g.KspieOnLoad.Contains(p.Name));
            Shown = TrialView.Shown(g, fresh, researched, uncounted.Count < g.Processes.Count, onLoadOnly);
            Share = g.MinKg > 0 ? Math.Min(1, done / g.MinKg) : 0;
            var pct = Share * 100;
            HsUi.Set(progress, TrialsText.N(pct, pct > 0 && pct < 10 ? 1 : 0));
            HsUi.Set(stateText, TrialsText.L("State_" + Shown), Shown == TrialShown.Stands ? HsStyle.Ember
                : Shown == TrialShown.Going ? HsStyle.Birch
                : Shown == TrialShown.NoOutput || Shown == TrialShown.WaitsLoading ? HsStyle.Lichen : HsStyle.Mist);
            if (expanded)
                Details(done, fresh, researched);
        }

        void Details(double done, List<TrialTester> fresh, bool researched)
        {
            HsUi.Set(opens, TrialsText.Label("Opens") + string.Join(", ", g.Recipes.Select(TrialsText.Recipe).Distinct().ToArray()) + ".");

            // what tests it: the sample part (and the node that opens it), the processes
            var partTitle = Part != null ? Part.title : g.Part;
            var w = string.IsNullOrEmpty(partTitle) ? "" : TrialsText.Label("Part") + "«" + partTitle + "»";
            if (!researched)
            {
                // an unknown node gives an empty title, not null
                var node = ResearchAndDevelopment.GetTechnologyTitle(Part.TechRequired);
                w += " " + TrialsText.L("PartAfterNode", string.IsNullOrEmpty(node) ? Part.TechRequired : Localizer.Format(node));
            }
            var procs = g.Processes.Select(p => Process(p)).Where(s => s != null).Distinct().ToArray();
            if (procs.Length > 0)
                w += (w.Length > 0 ? "\n" : "") + TrialsText.Label(g.Processes.Count == 1 ? "Proc_one" : "Proc_" + g.Mode) +
                     string.Join("; ", procs) + ".";
            HsUi.Set(with, w);
            HsUi.Show(with, w.Length > 0);

            HsUi.Set(where, TrialsText.Label("Where") + TrialsText.L("Place_" + (g.Place ?? "any")) + ".");

            // how much: made of M_min, what is left (tank units), the inputs of the whole trial
            var (doneN, unit) = TrialsText.Mass(done, g.MinKg);
            var (minN, _) = TrialsText.Mass(g.MinKg, g.MinKg);
            var remaining = Math.Max(0, g.MinKg - done);
            var (leftN, _) = TrialsText.Mass(remaining, g.MinKg);
            var n = TrialsText.L("Need", doneN, minN, unit, TrialsText.Resources(g));
            var single = g.CountedResources.Length == 1 ? g.CountedResources[0] : null;
            var perUnit = single != null ? FieldTrials.KgPerUnit(single) : 0;
            n += " " + (perUnit > 0
                ? TrialsText.L("Remaining", leftN, unit, TrialsText.N(remaining / perUnit, TrialView.Decimals(g.MinKg / perUnit)))
                : TrialsText.L("RemainingKgOnly", leftN, unit));
            if (g.InputsKg == 0)
                n += " " + TrialsText.L("InputsSurroundings");
            else if (g.InputsKg > 0)
                n += " " + TrialsText.L("Inputs", TrialsText.Mass(g.InputsKg));
            HsUi.Set(need, n);

            HsUi.Set(testers, Testers(fresh, remaining));

            var note = new List<string>();
            if (uncounted.Count > 0)
                note.Add(TrialsText.Warn(TrialsText.L(uncounted.Count == g.Processes.Count ? "UncountedAll" : "UncountedSome",
                    string.Join("; ", uncounted.Select(p => Process(p) ?? p.Name).ToArray()))));
            if (g.Processes.Any(p => p.Kind == "stock"))
                note.Add(TrialsText.L("NoteStock"));
            foreach (var p in g.Processes.Where(p => p.Kind == "kspie" && g.KspieOnLoad.Contains(p.Name)))
                note.Add(TrialsText.L("NoteOnLoad", FieldTrials.ProcessTitle(g, p) ?? p.Name));
            HsUi.Set(notes, string.Join("\n", note.ToArray()));
            HsUi.Show(notes, note.Count > 0);
            HsUi.Set(science, TrialsText.L("Science", TrialsText.N(g.Science, 0)));
        }

        string Process(TrialProcess p)
        {
            var title = FieldTrials.ProcessTitle(g, p);
            string text;
            switch (p.Kind)
            {
                case "kerbalism":
                    text = title == null ? null : TrialsText.L("ProcKerbalism", title);
                    break;
                case "stock":
                    text = TrialsText.L("ProcStock", title);
                    break;
                case "kspie" when p.Name == FieldTrials.ScoopProcess:
                    text = title;   // not of a refinery's window
                    break;
                default:
                    text = title == null ? TrialsText.L("ProcFactory") : TrialsText.L("ProcKspie", title);
                    break;
            }
            // ИС-К13: a process counting its own resource (KSPIE's Methane for LqdMethane's group) says which
            return text != null && p.Resource != null ? TrialsText.L("ProcOwnResource", text, TrialsText.ResourceName(p.Resource)) : text;
        }

        /// <summary>A line a vessel seen making the group's resource: going (rate, time to M_min, a tank full before it) or why it
        /// stands; none — «nobody makes it now».</summary>
        string Testers(List<TrialTester> fresh, double remainingKg)
        {
            if (fresh.Count == 0)
                return TrialsText.L("NoTesters", TrialsText.Resources(g));
            var lines = new List<string>();
            var ut = Planetarium.GetUniversalTime();
            // a KSPIE activity that counts only on loading has no rate worth a forecast; the others' rates add up: the trial
            // passes when all of them together have made what is left
            var onLoad = g.KspieOnLoad.Count > 0;
            var eta = onLoad ? double.NaN : TrialView.EtaSeconds(remainingKg, TrialView.GroupRate(fresh));
            foreach (var t in fresh.OrderBy(t => t.Outcome == TrialOutcome.Counted ? 0 : t.Outcome == TrialOutcome.Idle ? 2 : 1)
                         .ThenBy(t => t.VesselName, StringComparer.CurrentCulture))
            {
                switch (t.Outcome)
                {
                    case TrialOutcome.Counted:
                        var rate = onLoad ? 0 : t.KgPerSecond;
                        if (rate > 0)
                        {
                            var (r, u) = TrialsText.Mass(rate * 3600, rate * 3600);
                            lines.Add(TrialsText.L("TesterGoing", t.VesselName, r, u, TrialsText.Time(eta)));
                            var full = TrialView.TankFullFirst(t, eta);
                            if (!double.IsNaN(full))
                                lines.Add(TrialsText.Warn(TrialsText.L("TesterTank", t.VesselName, TrialsText.Time(full))));
                        }
                        else
                            lines.Add(TrialsText.L("TesterGoingShort", t.VesselName));
                        break;
                    case TrialOutcome.Full:
                        lines.Add(TrialsText.Warn(TrialsText.L(TrialsText.AnyGas(g) ? "TesterFullGas" : "TesterFull", t.VesselName, TrialsText.Resources(g))));
                        break;
                    case TrialOutcome.WrongPlace:
                        lines.Add(TrialsText.Warn(TrialsText.L(g.Place == "atmosphere" ? "TesterPlaceAir" : "TesterPlace", t.VesselName)));
                        break;
                    case TrialOutcome.Thrown:
                        lines.Add(TrialsText.Warn(TrialsText.L("TesterThrown", t.VesselName, TrialsText.Resources(g))));
                        break;
                    case TrialOutcome.NotAll:
                        lines.Add(TrialsText.Warn(TrialsText.L("TesterNotAll", t.VesselName,
                            string.Join("; ", t.Missing.Select(p => Process(p) ?? p.Name).ToArray()))));
                        break;
                    default:
                        if (g.Processes.All(p => p.Kind == "kspie" && g.KspieOnLoad.Contains(p.Name)))
                            lines.Add(TrialsText.L("TesterWaitsLoading", t.VesselName));   // its process does not run unloaded
                        else
                            // the editor's time is the save's when entered, behind the vessel's last step
                            lines.Add(TrialsText.L("TesterIdle", t.VesselName, TrialsText.Time(Math.Max(ut, t.LastUT) - t.SinceUT)));
                        break;
                }
            }
            return string.Join("\n", lines.ToArray());
        }
    }

    /// <summary>The tab «Пройденные»: the open groups and the recipes they opened.</summary>
    class OpenTrialsTab
    {
        public RectTransform Root;
        TextMeshProUGUI main, none, licenses;
        RectTransform list;
        readonly Dictionary<string, (RectTransform root, TextMeshProUGUI recipes)> rows =
            new Dictionary<string, (RectTransform, TextMeshProUGUI)>(StringComparer.Ordinal);

        public void Build(Transform body)
        {
            var v = HsUi.Vertical(body, "open", 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            main = HsUi.Text(Root, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            HsUi.Text(Root, TrialsText.L("OpenNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(Root, HsStyle.GroupGap);
            none = HsUi.Text(Root, TrialsText.L("NoneOpen"), HsStyle.SizeTable, HsStyle.Lichen);
            var l = HsUi.Vertical(Root, "groups", HsStyle.Step * 2);
            HsUi.Layout(l, -1, -1, 1);
            list = (RectTransform)l.transform;
            HsUi.Gap(Root, HsStyle.GroupGap);
            licenses = HsUi.Text(Root, "", HsStyle.SizeLabel, HsStyle.Birch);
            HsUi.Show(licenses, false);
        }

        public bool Refresh(TrialTable table, TrialState state)
        {
            bool changed = false;
            int open = 0;
            foreach (var g in table.Groups)
            {
                var on = state.OpenGroups.Contains(g.Key);
                if (on) open++;
                if (!rows.TryGetValue(g.Key, out var r))
                {
                    if (!on) continue;
                    var v = HsUi.Vertical(list, g.Key, 0);
                    HsUi.Layout(v, -1, -1, 1);
                    HsUi.Text(v.transform, FieldTrials.Title(g), HsStyle.SizeTable, HsStyle.Birch, true);
                    var recipes = HsUi.Text(v.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
                    rows[g.Key] = r = ((RectTransform)v.transform, recipes);
                    changed = true;
                }
                if (r.root.gameObject.activeSelf != on)
                {
                    HsUi.Show(r.root, on);
                    changed = true;
                }
                if (on)
                    HsUi.Set(r.recipes, string.Join(", ", g.Recipes.Select(TrialsText.Recipe).Distinct().ToArray()));
            }
            HsUi.Set(main, TrialsText.L("Passed", open, table.Groups.Count));
            if (none.gameObject.activeSelf != (open == 0))
            {
                HsUi.Show(none, open == 0);
                changed = true;
            }
            // Т6: the reactor licenses won, by their recipes
            var won = table.Licenses.Where(state.IsLicenseOpen).Select(l => TrialsText.Recipe(l.Key)).ToArray();
            if (licenses.gameObject.activeSelf != (won.Length > 0))
            {
                HsUi.Show(licenses, won.Length > 0);
                changed = true;
            }
            HsUi.Set(licenses, won.Length == 0 ? "" : TrialsText.Label("LicOpenTitle") + string.Join(", ", won) + ".");
            return changed;
        }
    }
}
