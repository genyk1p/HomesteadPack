using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Trials.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Trials
{
    /// <summary>What a license's row says (the order of the rows: going first).</summary>
    enum LicenseShown { Going, Stands, Nobody }

    /// <summary>
    /// The tab «Лицензии» of the trials window (todo/trials-tz.md, Т9 for Т6; ПИ21): a row a reactor license still closed — its
    /// recipe, the share of the trial's data home, the state; a click opens what tests it (reactor parts, fuel modes), the power,
    /// where, the data and its forecast, the testing vessel with its time at power, why the time stands on each vessel seen, the
    /// button «Снять с испытания», the science. Licenses this game does not introduce (ИС-К10: the fork without Т6-0) are named
    /// under the list. The window writes nothing but the release (ReactorTrials.Release).
    /// </summary>
    class LicensesTab
    {
        internal const float ProgressWidth = 76, StateWidth = 104;

        public RectTransform Root;
        TextMeshProUGUI main, notIntroduced;
        WarningBlock off;
        RectTransform list;
        Action resized;
        readonly Dictionary<string, LicenseBlock> blocks = new Dictionary<string, LicenseBlock>(StringComparer.Ordinal);
        readonly List<LicenseBlock> order = new List<LicenseBlock>();
        readonly HashSet<string> failed = new HashSet<string>(StringComparer.Ordinal);

        public void Build(Transform body, Action onResize)
        {
            resized = onResize;
            var v = HsUi.Vertical(body, "licenses", 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            off = new WarningBlock(Root);
            main = HsUi.Text(Root, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            HsUi.Text(Root, TrialsText.L("LicPassedNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(Root, HsStyle.GroupGap);
            var head = new HsRow(Root, false);
            head.Label(TrialsText.L("ColLicense"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            var data = head.Number(ProgressWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            data.text = TrialsText.L("ColData");
            head.Label(TrialsText.L("ColState"), StateWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            var l = HsUi.Vertical(Root, "list", 0);
            HsUi.Layout(l, -1, -1, 1);
            list = (RectTransform)l.transform;
            HsUi.Gap(Root, HsStyle.GroupGap);
            notIntroduced = HsUi.Text(Root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Text(Root, TrialsText.L("LicFootnote"), HsStyle.SizeNote, HsStyle.Lichen);
        }

        /// <summary>True when the rows shown or their order changed (the window fits its height).</summary>
        public bool Refresh(TrialTable table, TrialState state)
        {
            bool changed = ReactorTrials.Failed ? off.Set(TrialsText.L("LicTrialsOff"), TrialsText.L("CounterOffHint")) : off.Hide();
            HsUi.Set(main, TrialsText.L("LicPassed", table.Licenses.Count(state.IsLicenseOpen), table.Licenses.Count));
            var now = HighLogic.LoadedScene == GameScenes.EDITOR ? TrialsText.SceneReal : Time.realtimeSinceStartup;
            foreach (var lic in table.Licenses)
            {
                if (!blocks.TryGetValue(lic.Key, out var b))
                {
                    blocks[lic.Key] = b = new LicenseBlock(list, lic, () => resized?.Invoke());
                    order.Add(b);
                    changed = true;
                }
                var closed = !state.IsLicenseOpen(lic);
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
                    if (failed.Add(lic.Key))
                        Debug.LogError($"[Homestead] trials window: license {lic.Key} not refreshed (its row keeps its last texts): {e}");
                }
            }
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
            var waiting = FieldTrials.NotIntroduced;
            var text = waiting.Count == 0 ? ""
                : TrialsText.L("LicNotIntroduced", string.Join(", ", waiting.Select(w => TrialsText.Recipe(w.Key)).ToArray()));
            if (notIntroduced.gameObject.activeSelf != (text.Length > 0))
            {
                HsUi.Show(notIntroduced, text.Length > 0);
                changed = true;
            }
            HsUi.Set(notIntroduced, text);
            return changed;
        }
    }

    /// <summary>A closed license in the tab «Лицензии»: its row and, opened by a click, its details and the release button.</summary>
    class LicenseBlock
    {
        public readonly RectTransform Root;
        public readonly string Title;
        public LicenseShown Shown;
        public double Share;
        readonly TrialLicense l;
        readonly HsRow row;
        readonly TextMeshProUGUI name, progress, stateText;
        readonly RectTransform details;
        readonly TextMeshProUGUI opens, with, where, need, data, testers, science;
        readonly HsButton release;
        bool expanded;

        public LicenseBlock(Transform parent, TrialLicense license, Action resized)
        {
            l = license;
            Title = TrialsText.Recipe(l.Key);
            var v = HsUi.Vertical(parent, l.Key, 0);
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
            progress = row.Number(LicensesTab.ProgressWidth);
            stateText = row.Label("", LicensesTab.StateWidth);
            var d = HsUi.Vertical(Root, "details", HsStyle.Step,
                new RectOffset(HsStyle.Pad, HsStyle.Step, HsStyle.Step, HsStyle.Step * 3));
            HsUi.Layout(d, -1, -1, 1);
            details = (RectTransform)d.transform;
            opens = Line();
            with = Line();
            where = Line();
            need = Line();
            data = Line();
            // ВЭ8 (player's answer 2026-11-27): a trial of years outlives its parts; nothing of it is forgiven, so it is said beforehand
            HsUi.Text(details, HsText.Format("#LOC_Homestead_TrialWin_LicBreaks"), HsStyle.SizeLabel, HsStyle.Wheat);
            testers = Line();
            var buttons = HsUi.Horizontal(details, "buttons", HsStyle.Step * 2);
            release = HsButton.Create(buttons.transform, TrialsText.L("LicRelease"), () => ReactorTrials.Release(l.Key));
            release.SetTip(TrialsText.L("LicReleaseTip"));
            science = Line();
            HsUi.Show(details, false);
        }

        TextMeshProUGUI Line() => HsUi.Text(details, "", HsStyle.SizeLabel, HsStyle.Birch);

        string Name() => $"<color=#{ColorUtility.ToHtmlStringRGB(HsStyle.Lichen)}>{(expanded ? "-" : "+")}</color>  {Title}";

        public void Stripe(bool on) => row.Stripe(on);

        public void Refresh(TrialState state, double nowReal)
        {
            var progress = ReactorTrials.ProgressOf(l);
            Share = double.IsNaN(progress) ? 0 : Math.Min(1, Math.Max(0, progress));
            state.Testers.TryGetValue(l.Key, out var tester);
            var seen = ReactorTrials.SeenOf(l.Key).Where(s => nowReal - s.Real <= TrialView.StaleSeconds).ToList();
            Shown = seen.Any(s => s.Outcome == ReactorOutcome.Going) ? LicenseShown.Going
                : tester != null || seen.Count > 0 ? LicenseShown.Stands : LicenseShown.Nobody;
            var pct = Share * 100;
            HsUi.Set(this.progress, double.IsNaN(progress) ? TrialsText.L("None") : TrialsText.N(pct, pct > 0 && pct < 10 ? 1 : 0));
            HsUi.Set(stateText, TrialsText.L("Lic_" + Shown), Shown == LicenseShown.Stands ? HsStyle.Ember
                : Shown == LicenseShown.Going ? HsStyle.Birch : HsStyle.Lichen);
            if (expanded)
                Details(state, tester, seen, progress);
        }

        void Details(TrialState state, ReactorTester tester, List<ReactorTrials.ReactorSeen> seen, double progress)
        {
            HsUi.Set(opens, TrialsText.Label("Opens") + Title + ".");

            var parts = l.Parts.Select(p => (PartLoader.getPartInfoByName(p) ?? PartLoader.getPartInfoByName(p.Replace('_', '.')))?.title ?? p)
                .Distinct().Select(t => "«" + t + "»").ToArray();
            HsUi.Set(with, TrialsText.Label("LicReactor") + string.Join(", ", parts) + ".\n" +
                           TrialsText.Label("LicFuel") + string.Join(", ", ReactorTrials.FuelTitles(l)) + ".");

            HsUi.Set(where, TrialsText.Label("Where") + TrialsText.L("Place_any") + ".");

            var n = TrialsText.L("LicPower", TrialsText.N(l.CountMinMW, 1), TrialsText.N(l.TrialMW, 1));
            if (l.MinimumThrottle)
                n += "\n" + TrialsText.L("LicElectric", TrialsText.N(l.ElectricMinMW, 1));
            HsUi.Set(need, n);

            // the data: home of the volume, the flow, what is left at a constant link
            var home = double.IsNaN(progress) ? double.NaN : Math.Min(1, Math.Max(0, progress)) * l.DataMB;
            var d = TrialsText.L("LicData", TrialsText.N(home / 1000, 1), TrialsText.N(l.DataMB / 1000, 1), TrialsText.N(l.DataRate * 1000, 0));
            if (!double.IsNaN(home))
                d += " " + TrialsText.L("LicDataLeft", TrialsText.Time(Math.Max(0, l.DataMB - home) / l.DataRate));
            HsUi.Set(data, d);

            var lines = new List<string>();
            if (tester != null)
                lines.Add(TrialsText.L("LicTester", tester.Vessel, TrialsText.Time(tester.Seconds)));
            foreach (var s in seen.OrderBy(s => s.Outcome).ThenBy(s => s.Vessel, StringComparer.CurrentCulture))
                lines.Add(Seen(s, tester));
            if (lines.Count == 0)
                lines.Add(TrialsText.L("LicNobody"));
            HsUi.Set(testers, string.Join("\n", lines.ToArray()));

            HsUi.Show(release, tester != null);
            state.Credited.TryGetValue(l.Key, out var credited);
            HsUi.Set(science, TrialsText.L("LicScience", TrialsText.N(l.Science, 0), TrialsText.N(credited * l.Science, 1)));
        }

        string Seen(ReactorTrials.ReactorSeen s, ReactorTester tester)
        {
            switch (s.Outcome)
            {
                case ReactorOutcome.Going:
                    return string.IsNullOrEmpty(s.Issue) ? TrialsText.L("LicGoing", s.Vessel, TrialsText.N(s.PowerMW, 1))
                        : TrialsText.Warn(TrialsText.L("LicIssue", s.Vessel, s.Issue));
                case ReactorOutcome.LowPower:
                    return TrialsText.Warn(TrialsText.L("LicLowPower", s.Vessel, TrialsText.N(s.PowerMW, 1), TrialsText.N(l.CountMinMW, 1)));
                case ReactorOutcome.LowElectric:
                    return TrialsText.Warn(TrialsText.L("LicLowElectric", s.Vessel,
                        double.IsNaN(s.ElectricMW) ? TrialsText.L("None") : TrialsText.N(s.ElectricMW, 1), TrialsText.N(l.ElectricMinMW, 1)));
                case ReactorOutcome.WrongMode:
                    return TrialsText.Warn(TrialsText.L("LicWrongMode", s.Vessel, ReactorTrials.FuelTitle(s.Mode)));
                case ReactorOutcome.WrongPlace:
                    return TrialsText.Warn(TrialsText.L("TesterPlace", s.Vessel));
                case ReactorOutcome.OtherTester:
                    return TrialsText.L("LicOther", s.Vessel, tester?.Vessel ?? "");
                case ReactorOutcome.Released:
                    return TrialsText.L("LicReleased", s.Vessel);
                case ReactorOutcome.NoExperiment:
                    return TrialsText.Warn(TrialsText.L("LicNoExperiment", s.Vessel));
                default:
                    return TrialsText.Warn(TrialsText.L("LicOff", s.Vessel));
            }
        }
    }
}
