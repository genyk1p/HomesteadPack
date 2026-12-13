using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Radiation;
using Homestead.UI;
using Homestead.UI.Core;
using Homestead.Weather;
using Homestead.Weather.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Messages
{
    /// <summary>
    /// The tab «Космическая погода» of the window «Сообщения» (todo/space-weather-tz.md; skill homestead-ui): where the player sees
    /// the storms come, what the star's cycle means for planning. The main number — the star's activity now (Kerbalism's, as its
    /// body window B shows it), rising or falling, the next peak and minimum, the cycle's length; what a storm is now at the home
    /// planet (a check every 5–6 average storms, its chance, duration, strength and dose without and with full shielding, next to
    /// Kerbalism's thresholds); the forecast a whole cycle ahead by quarters of a year (the mean activity, the fast wave averaged
    /// out; «тихо» below 40 %); the storms Kerbalism announced at planets with the player's vessels; the crewed vessels whose
    /// «warn of storms» is off. Chances and means only — Kerbalism draws the storms at random (SpaceWeatherRules). Without
    /// Kerbalism's weather — one line why, the rest hidden.
    /// </summary>
    class WeatherTab
    {
        public RectTransform Root;
        TextMeshProUGUI off, main, mainNote, peak, minimum, cycleLine, stormHead, check, duration, strength, dose, thresholds,
            forecastNote, storms, unwarned;
        RectTransform content, table, forecastBox;
        readonly List<Row> rows = new List<Row>();
        bool shownContent = true;
        string failedSaid;
        static bool formulaChecked;

        const float FromWidth = 110, ActivityWidth = 70, ChanceWidth = 50, DurationWidth = 64, DoseWidth = 104, QuietWidth = 44;

        sealed class Row
        {
            public HsRow Line;
            public TextMeshProUGUI From, Activity, Chance, Duration, Dose, Quiet;
        }

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Weather_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string N(double v, int decimals) => NumberFormat.Number(v, decimals, Ru);
        static string Pct(double share) => NumberFormat.Whole(share * 100, Ru);

        public void Build(Transform body)
        {
            var v = HsUi.Vertical(body, "weather", 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            off = HsUi.Text(Root, "", HsStyle.SizeTable, HsStyle.Lichen);
            HsUi.Show(off, false);
            var c = HsUi.Vertical(Root, "content", 0);
            content = (RectTransform)c.transform;
            main = HsUi.Text(content, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            mainNote = HsUi.Text(content, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(content, HsStyle.Step * 2);
            peak = HsUi.Text(content, "", HsStyle.SizeTable, HsStyle.Birch);
            minimum = HsUi.Text(content, "", HsStyle.SizeTable, HsStyle.Birch);
            cycleLine = HsUi.Text(content, "", HsStyle.SizeTable, HsStyle.Birch);

            HsUi.Gap(content, HsStyle.SectionGap);
            stormHead = HsUi.Text(content, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            check = HsUi.Text(content, "", HsStyle.SizeTable, HsStyle.Birch);
            duration = HsUi.Text(content, "", HsStyle.SizeTable, HsStyle.Birch);
            strength = HsUi.Text(content, "", HsStyle.SizeTable, HsStyle.Birch);
            dose = HsUi.Text(content, "", HsStyle.SizeTable, HsStyle.Birch);
            thresholds = HsUi.Text(content, "", HsStyle.SizeLabel, HsStyle.Lichen);

            // the forecast is of storms: hidden when Kerbalism's storms are off
            forecastBox = (RectTransform)HsUi.Vertical(content, "forecastBox", 0).transform;
            HsUi.Gap(forecastBox, HsStyle.SectionGap);
            HsUi.Text(forecastBox, L("ForecastHead"), HsStyle.SizeHeader, HsStyle.Birch, true);
            forecastNote = HsUi.Text(forecastBox, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(forecastBox, HsStyle.Step);
            var head = new HsRow(forecastBox, false);
            head.Label(L("ColFrom"), FromWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(ActivityWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColActivity");
            head.Number(ChanceWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColChance");
            head.Number(DurationWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColDuration");
            head.Number(DoseWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColDose");
            head.Label("", QuietWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            table = (RectTransform)HsUi.Vertical(forecastBox, "forecast", 0).transform;

            HsUi.Gap(content, HsStyle.SectionGap);
            HsUi.Text(content, L("StormsHead"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Text(content, L("StormsNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            storms = HsUi.Text(content, "", HsStyle.SizeTable, HsStyle.Birch);
            HsUi.Gap(content, HsStyle.Step);
            unwarned = HsUi.Text(content, "", HsStyle.SizeLabel, HsStyle.Ember);
        }

        /// <summary>The tab now; true when its height may have changed (the window fits itself). A failure hides the numbers (none stays
        /// stale as if fresh) and says so in the tab; KSP.log gets it once a kind.</summary>
        public bool Refresh()
        {
            try
            {
                bool changed = Fill();
                failedSaid = null;
                return changed;
            }
            catch (Exception e)
            {
                var inner = KerbalismRadiation.Inner(e);
                string key = inner.GetType().Name + ": " + inner.Message;
                if (failedSaid != key)
                    Debug.LogError($"[Homestead] space weather: the tab not filled (logged again when the failure changes): {inner}");
                failedSaid = key;
                return ShowOff(L("ReadFailed"));
            }
        }

        bool Fill()
        {
            if (!KerbalismWeather.Available(out string why))
            {
                switch (KerbalismWeather.OffOf(why))
                {
                    case KerbalismWeather.Off.NoKerbalism: return ShowOff(L("OffNoKerbalism"));
                    case KerbalismWeather.Off.RadiationOff: return ShowOff(L("OffRadiation"));
                    case KerbalismWeather.Off.NotReady: return ShowOff(L("OffNotReady"));
                    default: return ShowOff(L("OffChanged"));
                }
            }
            var w = KerbalismWeather.Read();
            if (!(w.Cycle > 0))
                return ShowOff(L("NoCycle", Body(w.Star)));
            bool changed = !shownContent;
            if (!shownContent)
            {
                shownContent = true;
                HsUi.Show(off, false);
                HsUi.Show(content, true);
            }

            double now = Planetarium.GetUniversalTime();
            double day = KSPUtil.dateTimeFormatter.Day, year = KSPUtil.dateTimeFormatter.Year;
            double act = SpaceWeatherRules.Activity(now, w.Cycle, w.Offset);
            double raw = SpaceWeatherRules.Activity(now, w.Cycle, w.Offset, false);
            // the forecast is our copy of Kerbalism's formula: a Kerbalism that changed it would differ from its own window
            if (!formulaChecked)
            {
                formulaChecked = true;
                double theirs = KerbalismRadiation.Activity(w.Star);
                if (Math.Abs(theirs - raw) > 1e-6)
                    Debug.LogError($"[Homestead] space weather: Kerbalism's activity now {theirs:R}, our formula {raw:R} — Kerbalism changed its " +
                                   "cycle's formula? The forecast may be wrong (said once a session)");
            }
            HsUi.Set(main, L("Main", Pct(act)));
            HsUi.Set(mainNote, L(SpaceWeatherRules.Rising(now, w.Cycle, w.Offset) ? "NoteRising" : "NoteFalling"));
            double pk = SpaceWeatherRules.NextPeak(now, w.Cycle, w.Offset), mn = SpaceWeatherRules.NextMinimum(now, w.Cycle, w.Offset);
            HsUi.Set(peak, L("Peak", KSPUtil.PrintDate(pk, false), N((pk - now) / day, 0)));
            HsUi.Set(minimum, L("Minimum", KSPUtil.PrintDate(mn, false), N((mn - now) / day, 0)));
            HsUi.Set(cycleLine, L("Cycle", N(w.Cycle / year, 1), N(w.Cycle / day, 0)));

            string home = Body(FlightGlobals.GetHomeBody());
            HsUi.Set(stormHead, L("StormHead", home));
            var st = SpaceWeatherRules.Storm(act, raw, w.Settings);
            if (w.StormsOn)
            {
                HsUi.Set(check, L("Check", N(st.CheckMinHours, 0), N(st.CheckMaxHours, 0), N(st.Chance * 100, 1)));
                HsUi.Set(duration, L("Duration", N(st.DurationHours, 1)));
                HsUi.Set(strength, L("Strength", N(st.Strength, 1), N(st.StrengthShielded, 1)));
                // a lethal dose at the home planet is the exception worth a colour (the words say it too) — against the game's own
                // threshold only: the stock one may not be this game's
                HsUi.Set(dose, L("Dose", N(st.Dose, 1), N(st.DoseShielded, 1)),
                    w.ThresholdsRead && st.Dose >= w.Fatal ? HsStyle.Ember : HsStyle.Birch);
            }
            else
            {
                HsUi.Set(check, L("StormsOff"));
                HsUi.Set(duration, "");
                HsUi.Set(strength, "");
                HsUi.Set(dose, "");
            }
            changed |= ShowLine(duration, w.StormsOn) | ShowLine(strength, w.StormsOn) | ShowLine(dose, w.StormsOn);
            HsUi.Set(thresholds, L(w.ThresholdsRead ? "Thresholds" : "ThresholdsStock", N(w.Warning, 1), N(w.Danger, 1), N(w.Fatal, 1)));
            changed |= ShowLine(thresholds, w.StormsOn);

            changed |= ShowLine(forecastBox, w.StormsOn);
            if (w.StormsOn)
            {
                HsUi.Set(forecastNote, L("ForecastNote", N(w.Cycle / 75 / day, 0), home, Pct(SpaceWeatherRules.QuietActivity)));
                var f = SpaceWeatherRules.Forecast(now, w.Cycle, w.Offset, year / 4, w.Settings);
                changed |= FillTable(f, w.ThresholdsRead ? w.Fatal : double.PositiveInfinity);
            }

            changed |= ShowStorms(w);
            return changed;
        }

        bool ShowOff(string why)
        {
            HsUi.Set(off, why);
            if (!shownContent) return false;
            shownContent = false;
            HsUi.Show(off, true);
            HsUi.Show(content, false);
            return true;
        }

        static bool ShowLine(Component t, bool on)
        {
            if (t.gameObject.activeSelf == on) return false;
            HsUi.Show(t, on);
            return true;
        }

        /// <summary>The forecast's rows (pooled); a dose that kills unshielded (≥ <paramref name="fatal"/>) in Ember.</summary>
        bool FillTable(List<WeatherPeriod> f, double fatal)
        {
            bool changed = false;
            while (rows.Count < f.Count)
            {
                var line = new HsRow(table, rows.Count % 2 == 1);
                rows.Add(new Row
                {
                    Line = line,
                    From = line.Label("", FromWidth),
                    Activity = line.Number(ActivityWidth),
                    Chance = line.Number(ChanceWidth),
                    Duration = line.Number(DurationWidth),
                    Dose = line.Number(DoseWidth),
                    Quiet = line.Label("", QuietWidth, HsStyle.SizeTable, HsStyle.Wheat),
                });
                changed = true;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                bool on = i < f.Count;
                if (rows[i].Line.Group.gameObject.activeSelf != on)
                {
                    HsUi.Show(rows[i].Line.Group, on);
                    changed = true;
                }
                if (!on) continue;
                var p = f[i];
                var r = rows[i];
                HsUi.Set(r.From, KSPUtil.PrintDateCompact(p.From, false));
                HsUi.Set(r.Activity, Pct(p.Activity) + " %");
                HsUi.Set(r.Chance, N(p.Storm.Chance * 100, 1) + " %");
                HsUi.Set(r.Duration, N(p.Storm.DurationHours, 1));
                HsUi.Set(r.Dose, L("DoseCell", N(p.Storm.Dose, 1), N(p.Storm.DoseShielded, 1)), p.Storm.Dose >= fatal ? HsStyle.Ember : HsStyle.Birch);
                HsUi.Set(r.Quiet, p.Quiet ? L("Quiet") : "");
            }
            return changed;
        }

        bool ShowStorms(WeatherNow w)
        {
            var planets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var v in FlightGlobals.Vessels)
            {
                if (v == null || v.mainBody == null || v.vesselType == VesselType.Debris || v.vesselType == VesselType.Flag
                    || v.vesselType == VesselType.SpaceObject || v.vesselType == VesselType.Unknown) continue;
                var p = KerbalismWeather.PlanetOf(v.mainBody);
                if (p != null) planets.Add(p);
            }
            double now = Planetarium.GetUniversalTime();
            // the editors keep no vessels (FlightGlobals.Vessels is empty there): «no storms» would be a guess
            if (HighLogic.LoadedSceneIsEditor)
            {
                HsUi.Set(storms, L("StormsEditor"));
                return ShowLine(unwarned, false);
            }
            var found = KerbalismWeather.Storms(planets);
            var lines = (found ?? new List<StormAt>()).OrderBy(s => s.Start).Select(s =>
            {
                var b = FlightGlobals.GetBodyByName(s.Planet);
                string name = b != null ? Body(b) : s.Planet;
                return s.InProgress
                    ? L("StormGoing", name, N(Math.Max(0, s.Start + s.Duration - now) / 3600, 1))
                    : L("StormComing", name, N(Math.Max(0, s.Start - now) / 3600, 1), N(s.Duration / 3600, 1));
            }).ToList();
            HsUi.Set(storms, found == null ? L("StormsUnread") : lines.Count > 0 ? string.Join("\n", lines.ToArray()) : L("StormsNone"));
            // with Kerbalism's storms off every vessel has its warnings off (VesselData's default): nothing to fix
            var silent = w.StormsOn ? KerbalismWeather.Unwarned() : new List<Vessel>();
            HsUi.Set(unwarned, silent.Count > 0
                ? L("Unwarned", string.Join(", ", silent.Select(v => MsgText.Raw(v.vesselName)).ToArray()))
                : "");
            return ShowLine(unwarned, silent.Count > 0);
        }

        /// <summary>A body's name as the game shows it, without the gender mark («^N») that cuts a localized message after it.</summary>
        static string Body(CelestialBody b) => b == null ? "?" : (b.displayName ?? b.name).LocalizeRemoveGender();
    }
}
