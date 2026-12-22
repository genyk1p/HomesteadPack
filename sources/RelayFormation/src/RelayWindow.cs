using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using KSP.Localization;
using KSP.UI.Screens;
using RelayFormation.Core;
using RelayFormation.UI;
using RelayFormation.UI.Core;
using TMPro;
using UnityEngine;

namespace RelayFormation
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class RelayWindowFlight : RelayWindow
    {
    }

    [KSPAddon(KSPAddon.Startup.TrackingStation, false)]
    public class RelayWindowTracking : RelayWindow
    {
    }

    /// <summary>
    /// The window «Relay formation» (the author's spec todo/relay-formation-tz.md): a body, its relays with a mark «in the
    /// formation» each, the fields of the formation; «Count» gives the table of the plan (<see cref="Planner"/>), «Write the
    /// maneuvers» puts its nodes and alarms into the game (<see cref="NodeWriter"/>). Toolbar button in flight, the map and
    /// the tracking station.
    /// </summary>
    public class RelayWindow : MonoBehaviour
    {
        const string WindowId = "RelayFormation";
        const float Width = 820;
        const float ColOrbit = 190, ColHave = 90, ColEngine = 190;
        const float ColPlace = 50, ColShift = 70, ColPlane = 75, ColDv = 120, ColFirst = 120, ColDrift = 75;
        /// <summary>Several planes: the plane button of a relay, the plane column of the plan.</summary>
        const float ColPlaneSel = 64, ColPlaneNo = 50;
        /// <summary>Most planes the field takes.</summary>
        const int MaxPlanes = 6;
        const float RefreshSeconds = 1f;
        const float FieldWidth = 64;

        internal static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string L(string key, params object[] args) => Localizer.Format("#RelayFormation_" + key, args);
        static string Num(double v, int d) => NumberFormat.Number(v, d, Ru);
        static string Whole(double v) => NumberFormat.Whole(v, Ru);

        ApplicationLauncherButton button;
        Texture2D icon;
        HsWindow window;
        float nextAt, failUntil;
        string lastError;

        CelestialBody body;
        List<CelestialBody> bodies = new List<CelestialBody>();
        List<RelayInfo> relays = new List<RelayInfo>();
        string relayKey;

        FormationResult result;
        List<RelayInfo> resultRelays;
        string resultKey;

        TextMeshProUGUI bodyName, gate, empty, altAuto, summary, warnings, status;
        HsButton prevBody, nextBody, countButton, writeButton, forgetButton;
        TextMeshProUGUI keptNote;
        HsField fAlt, fInc, fTol, fDrift, fRevs, fPlanes, fSpacing, fShift;
        TextMeshProUGUI planesAuto, planeHead, planeNoHead;
        RectTransform relayBox, resultTable, resultBox;
        readonly List<RelayRowUi> relayRows = new List<RelayRowUi>();
        readonly List<ResultRowUi> resultRows = new List<ResultRowUi>();
        bool loadingFields;

        sealed class RelayRowUi
        {
            public HsRow Row;
            public RelayInfo Info;
            public HsToggle Toggle;
            public TextMeshProUGUI Orbit, Have, Engine;
            public HsButton Plane;
        }

        sealed class ResultRowUi
        {
            public RelayResult Result;
            public RelayInfo Info;
            public TextMeshProUGUI First;
        }

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(RemoveButton);
        }

        void Start()
        {
            if (ApplicationLauncher.Ready) AddButton();
        }

        void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(RemoveButton);
            RemoveButton(GameScenes.FLIGHT);
            window?.Destroy();
            window = null;
            if (icon != null) Destroy(icon);
        }

        void AddButton()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            if (icon == null) icon = MakeIcon();
            button = ApplicationLauncher.Instance.AddModApplication(() => Show(true), () => Show(false), null, null, null, null,
                ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW | ApplicationLauncher.AppScenes.TRACKSTATION,
                icon);
            if (HsPrefs.Value(WindowId, "open") == "1") button.SetTrue(true);
        }

        void RemoveButton(GameScenes scene)
        {
            if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
            button = null;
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
                Log.Warning("no canvas for the window yet: the button goes up, press it again");
                button?.SetFalse(false);
                return;
            }
            if (icon == null) icon = MakeIcon();
            window = new HsWindow(WindowId, L("Title"), icon, Width, false);
            window.Closed = () =>
            {
                button?.SetFalse(false);
                HsPrefs.SetValue(WindowId, "open", "0");
            };
            try
            {
                PickBody();
                Build();
            }
            catch (Exception e)
            {
                Log.Error($"window not built: {e}");
                window.Destroy();
                window = null;
                button?.SetFalse(false);
            }
        }

        // ------------------------------------------------------------------ building

        void Build()
        {
            var b = window.Body;
            var bodyRow = HsUi.Horizontal(b, "body", HsStyle.Step * 2);
            HsUi.Layout(bodyRow, -1, HsStyle.ButtonHeight, 1);
            prevBody = HsButton.Create(bodyRow.transform, "<", () => StepBody(-1), false, 28);
            bodyName = HsUi.Text(bodyRow.transform, "", HsStyle.SizeHeader, HsStyle.Wheat, true, TextAlignmentOptions.Center, 200, false);
            nextBody = HsButton.Create(bodyRow.transform, ">", () => StepBody(1), false, 28);
            prevBody.SetTip(L("TipBody"));
            nextBody.SetTip(L("TipBody"));
            HsUi.Text(bodyRow.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            gate = HsUi.Text(b, "", HsStyle.SizeTable, HsStyle.Ember);
            HsUi.Gap(b, HsStyle.Step * 2);

            // relays of the body
            HsUi.Text(b, L("Relays"), HsStyle.SizeHeader, HsStyle.Birch, true);
            var head = new HsRow(b, false);
            head.Label(L("ColRelay"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            Right(head, L("ColOrbit"), ColOrbit, L("TipOrbit"));
            Right(head, L("ColHave"), ColHave, L("TipHave"));
            var eh = head.Label(L("ColEngine"), ColEngine, HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Tooltip(eh, L("TipEngine"));
            eh.raycastTarget = true;
            planeHead = Right(head, L("ColPlaneSel"), ColPlaneSel, L("TipPlaneSel"));
            relayBox = (RectTransform)HsUi.Vertical(b, "relays", 0).transform;
            empty = HsUi.Text(b, "", HsStyle.SizeTable, HsStyle.Lichen);
            HsUi.Gap(b, HsStyle.GroupGap);

            // fields
            HsUi.Text(b, L("Formation"), HsStyle.SizeHeader, HsStyle.Birch, true);
            var r1 = HsUi.Horizontal(b, "fields1", HsStyle.Step * 2);
            HsUi.Layout(r1, -1, HsStyle.FieldHeight, 1);
            fAlt = Field(r1.transform, L("FieldAltitude"), L("TipAltitude"), 100);
            altAuto = HsUi.Text(r1.transform, "", HsStyle.SizeLabel, HsStyle.Lichen, false, TextAlignmentOptions.MidlineLeft, -1, false);
            var r2 = HsUi.Horizontal(b, "fields2", HsStyle.Step * 2);
            HsUi.Layout(r2, -1, HsStyle.FieldHeight, 1);
            fInc = Field(r2.transform, L("FieldInclination"), L("TipInclination"), FieldWidth);
            fTol = Field(r2.transform, L("FieldTolerance"), L("TipTolerance"), FieldWidth);
            fDrift = Field(r2.transform, L("FieldDrift"), L("TipDrift"), FieldWidth);
            fRevs = Field(r2.transform, L("FieldRevs"), L("TipRevs"), FieldWidth);
            HsUi.Text(r2.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            var r3 = HsUi.Horizontal(b, "fields3", HsStyle.Step * 2);
            HsUi.Layout(r3, -1, HsStyle.FieldHeight, 1);
            fPlanes = Field(r3.transform, L("FieldPlanes"), L("TipPlanes"), FieldWidth);
            fSpacing = Field(r3.transform, L("FieldSpacing"), L("TipSpacing"), FieldWidth);
            fShift = Field(r3.transform, L("FieldPlaneShift"), L("TipPlaneShift"), FieldWidth);
            planesAuto = HsUi.Text(r3.transform, "", HsStyle.SizeLabel, HsStyle.Lichen, false, TextAlignmentOptions.MidlineLeft, -1, false);
            LoadFields();
            foreach (var f in new[] { fAlt, fInc, fTol, fDrift, fRevs, fPlanes, fSpacing, fShift }) f.Changed = FieldsChanged;
            HsUi.Gap(b, HsStyle.Step * 2);
            var br = HsUi.Horizontal(b, "count", HsStyle.Step * 3);
            HsUi.Layout(br, -1, HsStyle.ButtonHeight, 1);
            countButton = HsButton.Create(br.transform, L("Count"), Count, true);
            countButton.SetTip(L("TipCount"));
            forgetButton = HsButton.Create(br.transform, L("Forget"), Forget);
            forgetButton.SetTip(L("TipForget"));
            keptNote = HsUi.Text(br.transform, "", HsStyle.SizeLabel, HsStyle.Lichen, false, TextAlignmentOptions.MidlineLeft, -1, false);
            HsUi.Gap(b, HsStyle.GroupGap);

            // the plan
            summary = HsUi.Text(b, "", HsStyle.SizeTable, HsStyle.Birch);
            HsUi.Gap(b, HsStyle.Step * 2);
            resultTable = (RectTransform)HsUi.Vertical(b, "table", 0).transform;
            var rh = new HsRow(resultTable, false);
            rh.Label(L("ColRelay"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            planeNoHead = Right(rh, L("ColPlaneNo"), ColPlaneNo, L("TipPlaneNo"));
            Right(rh, L("ColPlace"), ColPlace, L("TipPlace"));
            Right(rh, L("ColShift"), ColShift, L("TipShift"));
            Right(rh, L("ColPlane"), ColPlane, L("TipPlane"));
            Right(rh, L("ColDv"), ColDv, L("TipDv"));
            Right(rh, L("ColFirst"), ColFirst, L("TipFirst"));
            Right(rh, L("ColDrift"), ColDrift, L("TipDrift2"));
            resultBox = (RectTransform)HsUi.Vertical(resultTable, "rows", 0).transform;
            HsUi.Gap(b, HsStyle.Step * 2);
            warnings = HsUi.Text(b, "", HsStyle.SizeNote, HsStyle.Ember);
            HsUi.Gap(b, HsStyle.Step * 2);
            var wr = HsUi.Horizontal(b, "write", HsStyle.Step * 3);
            HsUi.Layout(wr, -1, HsStyle.ButtonHeight, 1);
            writeButton = HsButton.Create(wr.transform, L("Write"), WriteClicked, true);
            HsUi.Text(wr.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            status = HsUi.Text(b, "", HsStyle.SizeNote, HsStyle.Leaf);
            HsUi.Show(resultTable, false);
            HsUi.Show(summary, false);
            HsUi.Show(warnings, false);
            Refresh();
        }

        static TextMeshProUGUI Right(HsRow row, string text, float width, string tip)
        {
            var t = row.Label(text, width, HsStyle.SizeLabel, HsStyle.Lichen);
            t.alignment = TextAlignmentOptions.MidlineRight;
            t.GetComponent<HsKeepAlign>().Align = TextAlignmentOptions.MidlineRight;
            if (tip != null)
            {
                t.raycastTarget = true;
                HsUi.Tooltip(t, tip);
            }
            return t;
        }

        static HsField Field(Transform parent, string label, string tip, float width)
        {
            var t = HsUi.Text(parent, label, HsStyle.SizeLabel, HsStyle.Lichen, false, TextAlignmentOptions.MidlineLeft, -1, false);
            HsUi.Layout(t, -1, -1, -1);
            t.raycastTarget = true;
            HsUi.Tooltip(t, tip);
            var f = HsField.Create(parent, width);
            HsUi.Tooltip(f, tip);
            return f;
        }

        // ------------------------------------------------------------------ body and fields

        void PickBody()
        {
            bodies = RelayScan.Bodies();
            var sc = FormationScenario.Instance;
            CelestialBody pick = null;
            var active = FlightGlobals.ActiveVessel;
            if (active != null && bodies.Contains(active.mainBody)) pick = active.mainBody;
            if (pick == null && sc?.LastBody != null) pick = bodies.FirstOrDefault(x => x.bodyName == sc.LastBody);
            body = pick ?? bodies.FirstOrDefault();
            if (sc != null && body != null) sc.LastBody = body.bodyName;
        }

        void StepBody(int d)
        {
            bodies = RelayScan.Bodies();
            if (bodies.Count == 0) return;
            int i = body != null ? bodies.IndexOf(body) : -1;
            i = ((i < 0 ? 0 : i + d) % bodies.Count + bodies.Count) % bodies.Count;
            body = bodies[i];
            var sc = FormationScenario.Instance;
            if (sc != null) sc.LastBody = body.bodyName;
            result = null;
            LoadFields();
            HsUi.Set(status, "");
            Refresh();
        }

        FormationScenario.BodyPrefs Prefs() =>
            FormationScenario.Instance != null && body != null ? FormationScenario.Instance.For(body.bodyName) : new FormationScenario.BodyPrefs();

        void LoadFields()
        {
            if (fAlt == null) return;
            var p = Prefs();
            loadingFields = true;
            try
            {
                fAlt.Text = p.AltitudeKm?.ToString(CultureInfo.InvariantCulture) ?? "";
                fInc.Text = p.Inclination.ToString(CultureInfo.InvariantCulture);
                fTol.Text = p.TolerancePct.ToString(CultureInfo.InvariantCulture);
                fDrift.Text = p.DriftPerYear.ToString(CultureInfo.InvariantCulture);
                fRevs.Text = p.Revolutions.ToString(CultureInfo.InvariantCulture);
                fPlanes.Text = p.Planes.ToString(CultureInfo.InvariantCulture);
                fSpacing.Text = p.SpacingDeg?.ToString(CultureInfo.InvariantCulture) ?? "";
                fShift.Text = p.PlanePhaseDeg?.ToString(CultureInfo.InvariantCulture) ?? "";
            }
            finally
            {
                loadingFields = false;
            }
            ValidateFields(out _);
        }

        static int? Read(HsField f)
        {
            string d = GroupedInput.Digits(f.Text);
            if (string.IsNullOrEmpty(d)) return null;
            return int.TryParse(d, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : (int?)null;
        }

        /// <summary>Reads the fields into the body's settings; a field out of its range is framed in Ember.</summary>
        bool ValidateFields(out string why)
        {
            why = null;
            var p = Prefs();
            int? alt = Read(fAlt), inc = Read(fInc), tol = Read(fTol), drift = Read(fDrift), revs = Read(fRevs);
            int? planes = Read(fPlanes), spacing = Read(fSpacing), shift = Read(fShift);
            bool altOk = alt == null || alt >= 1;
            bool incOk = inc != null && inc <= 180;
            bool tolOk = tol != null && tol >= 1 && tol <= 100;
            bool driftOk = drift != null && drift >= 1 && drift <= 360;
            bool revsOk = revs != null && revs >= 1 && revs <= 50;
            bool planesOk = planes != null && planes >= 1 && planes <= MaxPlanes;
            bool spacingOk = spacing == null || spacing >= 1 && spacing <= 359;
            bool shiftOk = shift == null || shift <= 359;
            fAlt.SetInvalid(!altOk);
            fInc.SetInvalid(!incOk);
            fTol.SetInvalid(!tolOk);
            fDrift.SetInvalid(!driftOk);
            fRevs.SetInvalid(!revsOk);
            fPlanes.SetInvalid(!planesOk);
            fSpacing.SetInvalid(!spacingOk);
            fShift.SetInvalid(!shiftOk);
            if (altOk) p.AltitudeKm = alt;
            if (incOk) p.Inclination = inc.Value;
            if (tolOk) p.TolerancePct = tol.Value;
            if (driftOk) p.DriftPerYear = drift.Value;
            if (revsOk) p.Revolutions = revs.Value;
            if (planesOk) p.Planes = planes.Value;
            if (spacingOk) p.SpacingDeg = spacing;
            if (shiftOk) p.PlanePhaseDeg = shift;
            if (!(altOk && incOk && tolOk && driftOk && revsOk && planesOk && spacingOk && shiftOk)) why = L("FieldsBad");
            return why == null;
        }

        void FieldsChanged()
        {
            if (loadingFields) return;
            ValidateFields(out _);
            nextAt = 0;
        }

        Settings MakeSettings()
        {
            var p = Prefs();
            var s = new Settings
            {
                Altitude = p.AltitudeKm.HasValue ? p.AltitudeKm.Value * 1000.0 : (double?)null,
                Inclination = p.Inclination,
                InclinationTolerancePct = p.TolerancePct,
                DriftPerYear = p.DriftPerYear,
                Revolutions = p.Revolutions,
                Year = KSPUtil.dateTimeFormatter.Year,
                Now = Planetarium.GetUniversalTime(),
                Planes = p.Planes,
                PlaneSpacingDeg = p.SpacingDeg,
                PlanePhaseDeg = p.PlanePhaseDeg,
            };
            foreach (var kv in p.PlaneOf)
                if (kv.Value < p.Planes) s.PlaneOf[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
            return s;
        }

        /// <summary>What the plan depends on besides time: the set, the marks and the fields.</summary>
        string Key()
        {
            var p = Prefs();
            var sb = new StringBuilder(body?.bodyName ?? "-");
            foreach (var r in relays) sb.Append('|').Append(r.Vessel.persistentId).Append(p.Excluded.Contains(r.Vessel.persistentId) ? '-' : '+');
            sb.Append('|').Append(p.AltitudeKm).Append('|').Append(p.Inclination).Append('|').Append(p.TolerancePct)
              .Append('|').Append(p.DriftPerYear).Append('|').Append(p.Revolutions)
              .Append('|').Append(p.Planes).Append('|').Append(p.SpacingDeg).Append('|').Append(p.PlanePhaseDeg);
            foreach (var r in relays)
                if (p.PlaneOf.TryGetValue(r.Vessel.persistentId, out int pl) && pl < p.Planes) sb.Append('|').Append(r.Vessel.persistentId).Append('@').Append(pl);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ refresh

        void Update()
        {
            if (window == null || !window.Visible) return;
            float now = Time.unscaledTime;
            if (now < nextAt || now < failUntil) return;
            nextAt = now + RefreshSeconds;
            try
            {
                Refresh();
            }
            catch (Exception e)
            {
                failUntil = now + 5;
                HsUi.Set(status, L("RefreshFailed"), HsStyle.Ember);
                string text = e.ToString();
                if (text != lastError)
                {
                    lastError = text;
                    Log.Error($"window not refreshed: {e}");
                }
            }
        }

        void Refresh()
        {
            if (window == null) return;
            if (body == null || !bodies.Contains(body))
            {
                var before = body;
                PickBody();
                // the fields belong to the body: never write one body's fields into another's settings
                if (body != before) LoadFields();
            }
            HsUi.Set(bodyName, body != null ? body.displayName.LocalizeRemoveGender() : L("NoBody"));
            prevBody.SetEnabled(bodies.Count > 1, L("OneBody"));
            nextBody.SetEnabled(bodies.Count > 1, L("OneBody"));

            var missing = Gate.Missing();
            HsUi.Set(gate, missing.Count > 0 ? L("Locked") + "\n" + string.Join("\n", missing.Select(m => "    " + m)) : "");
            HsUi.Show(gate, missing.Count > 0);

            var sc = FormationScenario.Instance;
            double ut = Planetarium.GetUniversalTime();
            relays = body != null ? RelayScan.Find(body, Prefs()) : new List<RelayInfo>();
            foreach (var r in relays) RelayScan.CountNodes(r, sc, ut);
            FillRelays();

            bool fieldsOk = ValidateFields(out string fieldsWhy);
            double mean = relays.Where(r => r.Input.Included && r.Input.Orbiting).Select(r => r.Input.Orbit.A).DefaultIfEmpty(0).Average();
            HsUi.Set(altAuto, body != null && mean > 0 && Prefs().AltitudeKm == null ? L("AltitudeAuto", Whole((mean - body.Radius) / 1000)) : "");

            int included = relays.Count(r => r.Input.Included);
            var pp = Prefs();
            string planesNote = "";
            if (pp.Planes > 1)
            {
                int orbiting = relays.Count(r => r.Input.Included && r.Input.Orbiting);
                int full = (Math.Max(2, orbiting) + pp.Planes - 1) / pp.Planes;
                string sp = pp.SpacingDeg.HasValue ? null : Num(Planner.SpacingDeg(MakeSettings(), pp.Planes), 1);
                string sh = pp.PlanePhaseDeg.HasValue ? null : Num(180.0 / Math.Max(1, full), 1);
                planesNote = sp != null && sh != null ? L("PlanesAutoBoth", sp, sh) : sp != null ? L("PlanesAutoSpacing", sp) : sh != null ? L("PlanesAutoShift", sh) : "";
            }
            HsUi.Set(planesAuto, planesNote);
            if (missing.Count > 0) countButton.SetEnabled(false, L("Locked") + "\n" + string.Join("\n", missing));
            else if (!fieldsOk) countButton.SetEnabled(false, fieldsWhy);
            else if (included < 2) countButton.SetEnabled(false, L("NeedTwo"));
            else
            {
                countButton.SetEnabled(true);
                countButton.SetTip(L("TipCount"));
            }
            countButton.SetText(result != null ? L("CountAgain") : L("Count"));
            var prefs = Prefs();
            HsUi.Show(forgetButton, prefs.Written != null);
            HsUi.Set(keptNote, prefs.Written == null ? ""
                : prefs.Kept != null ? L("KeptNote", KSPUtil.PrintDate(prefs.Written.Epoch, true, false))
                : L("KeptChanged"));

            bool fresh = result != null && resultKey == Key();
            if (result == null) writeButton.SetEnabled(false, L("CountFirst"));
            else if (!fresh) writeButton.SetEnabled(false, L("Stale"));
            else if (missing.Count > 0) writeButton.SetEnabled(false, L("Locked") + "\n" + string.Join("\n", missing));
            else if (result.Verdict != Verdict.Ok) writeButton.SetEnabled(false, L("NothingToWrite"));
            else
            {
                writeButton.SetEnabled(true);
                string noAlarms = Alarms.Obstacle;
                writeButton.SetTip(noAlarms != null ? L("TipWrite") + "\n\n" + L(noAlarms) : L("TipWrite"));
            }
            foreach (var row in resultRows) UpdateFirst(row, ut);
            window.FitHeight();
        }

        void FillRelays()
        {
            string key = string.Join("|", relays.Select(r => r.Vessel.persistentId));
            if (key != relayKey)
            {
                relayKey = key;
                foreach (var r in relayRows) Destroy(r.Row.Group.gameObject);
                relayRows.Clear();
                for (int i = 0; i < relays.Count; i++)
                {
                    var info = relays[i];
                    var ui = new RelayRowUi { Row = new HsRow(relayBox, i % 2 == 1), Info = info };
                    uint id = info.Vessel.persistentId;
                    ui.Toggle = HsToggle.Create(ui.Row.T, info.Input.Name, () => !Prefs().Excluded.Contains(id), on =>
                    {
                        var p = Prefs();
                        if (on) p.Excluded.Remove(id);
                        else p.Excluded.Add(id);
                        nextAt = 0;
                    });
                    HsUi.Tooltip(ui.Toggle, L("TipToggle"));
                    ui.Orbit = ui.Row.Number(ColOrbit);
                    ui.Have = ui.Row.Number(ColHave);
                    ui.Engine = ui.Row.Label("", ColEngine, HsStyle.SizeLabel, HsStyle.Lichen);
                    ui.Plane = HsButton.Create(ui.Row.T, "", () => CyclePlane(id), false, ColPlaneSel);
                    ui.Plane.SetTip(L("TipPlaneSel"));
                    relayRows.Add(ui);
                }
            }
            for (int i = 0; i < relayRows.Count; i++)
            {
                var ui = relayRows[i];
                var info = relays[i];
                ui.Info = info;
                ui.Toggle.Refresh();
                var o = info.Vessel.orbit;
                var r = body?.Radius ?? 0;
                HsUi.Set(ui.Orbit, info.Input.Orbiting
                    ? L("OrbitCell", Whole((o.PeR - r) / 1000), Whole((o.ApR - r) / 1000), Num(o.inclination, 1))
                    : L("NotOrbiting"), info.Input.Orbiting ? HsStyle.Birch : HsStyle.Ember);
                HsUi.Set(ui.Have, info.Input.Mobility == Mobility.Free ? L("Ms", Num(info.Input.DvHave, 1)) : "—");
                string eng;
                Color ec = HsStyle.Lichen;
                switch (info.Input.Mobility)
                {
                    case Mobility.NoEngine: eng = L("NoEngine"); ec = HsStyle.Ember; break;
                    case Mobility.NoFuel: eng = L("NoFuel"); ec = HsStyle.Ember; break;
                    case Mobility.NoPower: eng = L("NoPower"); ec = HsStyle.Ember; break;
                    case Mobility.Unknown: eng = L("EnginesUnread"); ec = HsStyle.Ember; break;
                    default: eng = info.Engine ?? ""; break;
                }
                if (info.OurNodes > 0)
                    eng += " · " + L("OurNodes", info.OurNodes);
                HsUi.Set(ui.Engine, eng, ec);
                var pr = Prefs();
                HsUi.Show(ui.Plane, pr.Planes > 1);
                ui.Plane.SetText(pr.PlaneOf.TryGetValue(info.Vessel.persistentId, out int pl) && pl < pr.Planes
                    ? (pl + 1).ToString(CultureInfo.InvariantCulture) : L("PlaneAuto"));
            }
            HsUi.Show(planeHead, Prefs().Planes > 1);
            HsUi.Set(empty, relays.Count == 0 ? L("NoRelays") : "");
            HsUi.Show(empty, relays.Count == 0);
        }

        internal static string HomeName() => FlightGlobals.GetHomeBody()?.displayName.LocalizeRemoveGender() ?? "Kerbin";

        /// <summary>The plane button of a relay: auto → 1 → 2 → … → auto.</summary>
        void CyclePlane(uint id)
        {
            var p = Prefs();
            int next = p.PlaneOf.TryGetValue(id, out int now) && now < p.Planes ? now + 1 : 0;
            if (next >= p.Planes) p.PlaneOf.Remove(id);
            else p.PlaneOf[id] = next;
            nextAt = 0;
        }

        // ------------------------------------------------------------------ counting

        void Count()
        {
            if (body == null) return;
            var sc = FormationScenario.Instance;
            try
            {
                relays = RelayScan.Find(body, Prefs());
                var s = MakeSettings();
                s.Fixed = Prefs().Kept;
                result = Planner.Plan(RelayScan.BodyOf(body), relays.Select(r => r.Input).ToList(), s);
                resultRelays = relays;
                CheckLinks(result, relays);
                resultKey = Key();
                HsUi.Set(status, "");
                Log.Info(Describe(result, s));
                ShowResult();
            }
            catch (Exception e)
            {
                // no old table under «count again»: it would be taken for the new one
                Log.Error($"count failed: {e}");
                result = null;
                foreach (Transform child in resultBox) Destroy(child.gameObject);
                resultRows.Clear();
                HsUi.Show(resultTable, false);
                HsUi.Show(summary, false);
                HsUi.Show(warnings, false);
                HsUi.Set(status, L("CountFailed"), HsStyle.Ember);
            }
            Refresh();
        }

        /// <summary>Relays of the plan whose link check failed (their rows say so: a missing warning is not «the line is clear»).</summary>
        readonly HashSet<RelayResult> linksUnchecked = new HashSet<RelayResult>();

        /// <summary>The warning «no link at the burn» (Comms) for every relay with a plan; a failure leaves the plan without it.</summary>
        void CheckLinks(FormationResult f, List<RelayInfo> infos)
        {
            linksUnchecked.Clear();
            foreach (var r in f.Rows.Where(x => x.Status == RowStatus.Planned))
            {
                var info = infos.FirstOrDefault(x => x.Input == r.Input);
                if (info == null) continue;
                try
                {
                    Comms.Check(body, info.Vessel, r);
                }
                catch (Exception e)
                {
                    foreach (var b in r.Burns) b.Blocked = null;
                    linksUnchecked.Add(r);
                    Log.Warning($"link check of «{info.Vessel.vesselName}» failed, its burns go without the warning: {e}");
                }
            }
        }

        string Describe(FormationResult f, Settings s)
        {
            var sb = new StringBuilder();
            sb.Append($"plan at {body.bodyName}, UT {s.Now:F0}: {f.Verdict}");
            if (f.A != null) sb.Append($" ({f.A}, {f.B}, {f.Value:F3})");
            sb.Append($"; a={f.TargetA:F0} i={Kepler.Deg(f.TargetInc):F3} lan={Kepler.Deg(f.TargetLan):F3} T={f.TargetPeriod:F1}");
            sb.Append($" anchor={f.AnchorName ?? "-"} kept={f.FromFixed} gaps {f.MinGapDeg:F3}..{f.MaxGapDeg:F3}");
            if (f.Planes.Count > 1)
            {
                sb.Append($" planes {f.Planes.Count}, spacing {f.PlaneSpacingDeg:F3}, shift {f.PlanePhaseDeg:F3}:");
                foreach (var p in f.Planes) sb.Append($" [lan {Kepler.Deg(p.Lan):F3}, {p.Count}, gaps {p.MinGapDeg:F3}..{p.MaxGapDeg:F3}]");
            }
            foreach (var r in f.Rows)
            {
                sb.Append($"\n  «{r.Input.Name}» {r.Status}");
                if (r.Status == RowStatus.Anchor) sb.Append($" ({r.AnchorReason}, lacking {r.DvLacking:F2})");
                sb.Append($" plane {r.Plane} slot {r.Slot} at {r.SlotPhaseDeg:F3} shift {r.PhaseShiftDeg:F3} plane {r.PlaneDeg:F3} dv {r.DvNeed:F3}/{r.Input.DvHave:F1} drift {r.DriftNowPerYear:F3}");
                foreach (var b in r.Burns)
                    sb.Append($"\n     {b.Kind} @{b.Ut:F1} dV({b.Node.X:F4}, {b.Node.Y:F4}, {b.Node.Z:F4}) |{b.Dv:F3}| {b.Duration:F1}s → a={b.After.A:F0} e={b.After.E:F5} i={Kepler.Deg(b.After.Inc):F3} lan={Kepler.Deg(b.After.Lan):F3}{(b.Blocked != null ? " behind " + b.Blocked : "")}");
            }
            foreach (var o in f.Overlaps) sb.Append($"\n  overlap «{o.a}» «{o.b}» {o.apart:F0}s");
            return sb.ToString();
        }

        void ShowResult()
        {
            foreach (Transform child in resultBox) Destroy(child.gameObject);
            resultRows.Clear();
            var f = result;
            HsUi.Show(summary, true);
            HsUi.Set(summary, Summary(f), f.Verdict == Verdict.Ok ? HsStyle.Birch : HsStyle.Ember);
            HsUi.Show(resultTable, f.Rows.Count > 0);
            HsUi.Show(planeNoHead, f.Planes.Count > 1);
            int i = 0;
            // the formation by its planes and places first, then the relays without a place, the errors, and those left out last
            var ordered = f.Rows.OrderBy(RowOrder).ThenBy(r => r.Plane).ThenBy(r => r.Slot).ToList();
            foreach (var r in ordered)
            {
                var info = resultRelays.FirstOrDefault(x => x.Input == r.Input);
                bool stripe = i++ % 2 == 1;
                var row = new HsRow(resultBox, stripe);
                row.Label(r.Input.Name, -1, HsStyle.SizeTable, r.Status == RowStatus.Excluded ? HsStyle.Mist : HsStyle.Birch);
                bool member = r.Slot >= 0;
                if (f.Planes.Count > 1)
                    Cell(row, ColPlaneNo, r.Plane >= 0 ? (r.Plane + 1).ToString(CultureInfo.InvariantCulture) : "", r.Status == RowStatus.OffPlane ? HsStyle.Ember : (Color?)null);
                Cell(row, ColPlace, member ? (r.Slot + 1).ToString(CultureInfo.InvariantCulture) : "");
                Cell(row, ColShift, r.Status == RowStatus.Planned ? L("Deg", NumberFormat.Signed(r.PhaseShiftDeg, 1, Ru)) : "");
                Cell(row, ColPlane, member || r.Status == RowStatus.OffPlane
                    ? L("Deg", Num(r.Status == RowStatus.OffPlane ? r.InclinationOffDeg : r.PlaneDeg, 1)) : "");
                string dv = "";
                Color dvColor = HsStyle.Birch;
                if (r.Status == RowStatus.Planned) dv = L("DvCell", Num(r.DvNeed, 1), Num(r.Input.DvHave, 1));
                else if (r.Status == RowStatus.Anchor && r.AnchorReason == Mobility.Free)
                {
                    dv = L("DvCell", Num(r.DvLacking, 1), Num(r.Input.DvHave, 1));
                    dvColor = HsStyle.Ember;
                }
                else if (member) dv = L("DvCell", "0", r.Input.Mobility == Mobility.Free ? Num(r.Input.DvHave, 1) : "0");
                Cell(row, ColDv, dv, dvColor);
                var first = Cell(row, ColFirst, "");
                string drift = "";
                if (r.Status == RowStatus.Planned) drift = L("DriftZero");
                else if (member) drift = r.DriftNowPerYear > 999 ? "> 999°" : L("Deg", Num(r.DriftNowPerYear, 1));
                Cell(row, ColDrift, drift, member && r.Status != RowStatus.Planned && r.DriftNowPerYear > MakeSettings().DriftPerYear ? HsStyle.Ember : HsStyle.Birch);
                var ui = new ResultRowUi { Result = r, Info = info, First = first };
                resultRows.Add(ui);

                string note = Note(r, info, out Color nc);
                if (!string.IsNullOrEmpty(note))
                {
                    var nr = HsUi.Vertical(resultBox, "note", 0, new RectOffset(HsStyle.Step * 4, HsStyle.Step, 0, HsStyle.Step));
                    nr.gameObject.AddComponent<CanvasRenderer>();
                    var img = nr.gameObject.AddComponent<UnityEngine.UI.Image>();
                    img.color = stripe ? HsStyle.Stripe : Color.clear;
                    img.raycastTarget = false;
                    HsUi.Text(nr.transform, note, HsStyle.SizeNote, nc);
                }
            }
            string warn = Warnings(f);
            HsUi.Set(warnings, warn);
            HsUi.Show(warnings, warn.Length > 0);
        }

        static int RowOrder(RelayResult r)
        {
            if (r.Slot >= 0) return 0;
            switch (r.Status)
            {
                case RowStatus.Anchor:
                case RowStatus.NoPlan: return 1;
                case RowStatus.Excluded: return 3;
                default: return 2;
            }
        }

        static TextMeshProUGUI Cell(HsRow row, float width, string text, Color? color = null)
        {
            var t = row.Number(width, HsStyle.SizeTable, color);
            HsUi.Set(t, text);
            return t;
        }

        void UpdateFirst(ResultRowUi ui, double now)
        {
            var r = ui.Result;
            string s = "";
            Color c = HsStyle.Birch;
            if (r.Status == RowStatus.Planned && r.Burns.Count > 0)
            {
                double t = r.Burns.Min(b => b.Ut) - now;
                if (t >= 0) s = L("In", KSPUtil.PrintDateDeltaCompact(t, true, false));
                else
                {
                    s = L("Passed");
                    c = HsStyle.Ember;
                }
            }
            else if (r.Status == RowStatus.InFormation) s = L("InFormationShort");
            HsUi.Set(ui.First, s, c);
        }

        string Summary(FormationResult f)
        {
            switch (f.Verdict)
            {
                case Verdict.TooFew: return L("VerdictTooFew");
                case Verdict.AnchorsPeriod: return L("VerdictAnchorsPeriod", f.A, f.B, Num(f.Value, 1)) + "\n" + L("VerdictWhy");
                case Verdict.AnchorsPlane: return L(f.Planes.Count > 1 || Prefs().Planes > 1 ? "VerdictAnchorsPlanes" : "VerdictAnchorsPlane", f.A, f.B, Num(f.Value, 1)) + "\n" + L("VerdictWhy");
                case Verdict.AnchorsPhase: return L("VerdictAnchorsPhase", f.A, f.B, Num(f.Value, 1), Num(f.PlanePhaseDeg, 1)) + "\n" + L("VerdictWhy");
                case Verdict.AltitudeLow: return L("VerdictLow", Whole((f.Value - body.Radius) / 1000));
                case Verdict.AltitudeHigh: return L("VerdictHigh", Whole((f.Value - body.Radius) / 1000));
            }
            var sb = new StringBuilder();
            int members = f.Rows.Count(r => r.Slot >= 0);
            sb.Append(L("SumOrbit", Whole((f.TargetA - body.Radius) / 1000), Num(Kepler.Deg(f.TargetInc), 1),
                Num(Kepler.Deg(f.TargetLan), 1), KSPUtil.PrintDateDeltaCompact(f.TargetPeriod, true, false)));
            sb.Append('\n');
            if (f.Planes.Count > 1)
            {
                sb.Append(L("SumPlanes", f.Planes.Count, Num(Math.Abs(f.PlaneSpacingDeg), 1), Num(f.PlanePhaseDeg, 1)));
                for (int p = 0; p < f.Planes.Count; p++)
                {
                    var pl = f.Planes[p];
                    sb.Append('\n').Append(pl.Count == 0 ? L("SumPlaneEmpty", p + 1, Num(Kepler.Deg(pl.Lan), 1))
                        : pl.Count == 1 ? L("SumPlaneOne", p + 1, Num(Kepler.Deg(pl.Lan), 1))
                        : Math.Abs(pl.MaxGapDeg - pl.MinGapDeg) < 0.05 ? L("SumPlane", p + 1, Num(Kepler.Deg(pl.Lan), 1), pl.Count, Num(pl.MinGapDeg, 1))
                        : L("SumPlaneUneven", p + 1, Num(Kepler.Deg(pl.Lan), 1), pl.Count, Num(pl.MinGapDeg, 1), Num(pl.MaxGapDeg, 1)));
                }
            }
            else if (Math.Abs(f.MaxGapDeg - f.MinGapDeg) < 0.05) sb.Append(L("SumGaps", members, Num(f.MinGapDeg, 1)));
            else sb.Append(L("SumGapsUneven", members, Num(f.MinGapDeg, 1), Num(f.MaxGapDeg, 1)));
            if (f.AnchorName != null) sb.Append('\n').Append(L("SumAnchor", f.AnchorName));
            else if (f.FromFixed) sb.Append('\n').Append(L("SumKept"));
            else
            {
                var p = Prefs();
                sb.Append('\n').Append(p.AltitudeKm.HasValue ? L("SumAltGiven") : L("SumAltMean"));
            }
            double total = f.Rows.Where(r => r.Status == RowStatus.Planned).Sum(r => r.DvNeed);
            int burns = f.Rows.Sum(r => r.Status == RowStatus.Planned ? r.Burns.Count : 0);
            sb.Append('\n');
            if (f.Planned == 0) sb.Append(L("SumAllIn"));
            else sb.Append(L("SumPlan", burns, f.Planned, Num(total, 1), f.InFormation));
            return sb.ToString();
        }

        string Note(RelayResult r, RelayInfo info, out Color c)
        {
            c = HsStyle.Lichen;
            var s = MakeSettings();
            switch (r.Status)
            {
                case RowStatus.Excluded: return L("NoteExcluded");
                case RowStatus.NotOrbiting:
                    c = HsStyle.Ember;
                    return L("NoteNotOrbiting");
                case RowStatus.OffPlane:
                    c = HsStyle.Ember;
                    if (r.Plane >= 0) return L("NoteOffPlaneN", r.Plane + 1, Num(r.InclinationOffDeg, 1));
                    return Math.Abs(s.Inclination - 90) < 0.5
                        ? L("NoteOffPolar", Num(r.InclinationOffDeg, 1))
                        : L("NoteOffPlane", Num(r.InclinationOffDeg, 1), Num(s.Inclination, 0));
                case RowStatus.Anchor:
                    switch (r.AnchorReason)
                    {
                        case Mobility.NoEngine: return L("NoteAnchorEngine");
                        case Mobility.NoFuel: return L("NoteAnchorFuel");
                        case Mobility.NoPower: return L("NoteAnchorPower");
                        default:
                            c = HsStyle.Ember;
                            return r.DvLacking >= double.MaxValue / 2
                                ? L("NoteAnchorPhasing")
                                : L("NoteAnchorDv", Num(r.DvLacking, 1), Num(r.Input.DvHave, 1));
                    }
                case RowStatus.NoPlan: return L("NoteNoPlan");
                case RowStatus.Unreadable:
                    c = HsStyle.Ember;
                    return L("NoteUnreadable");
                case RowStatus.InFormation:
                    c = HsStyle.Leaf;
                    return L("NoteInFormation");
                case RowStatus.Planned:
                {
                    var parts = new List<string>();
                    parts.Add(string.Join(", ", r.Burns.Select(b => NodeWriter.BurnName(b.Kind) + " " + L("Ms", Num(b.Dv, 2)))));
                    if (r.PhasingRevolutions > s.Revolutions) parts.Add(L("NoteMoreRevs", r.PhasingRevolutions));
                    if (r.Burns.Any(b => b.Dv < 0.5)) parts.Add(L("NoteSmall"));
                    if (linksUnchecked.Contains(r)) parts.Add(L("NoteLinkUnchecked"));
                    var behind = r.Burns.OrderBy(b => b.Ut).Select((b, k) => (b, k)).Where(x => x.b.Blocked != null).ToList();
                    if (behind.Count > 0)
                    {
                        c = HsStyle.Ember;
                        parts.Add(L("NoteBlocked", string.Join(", ", behind.Select(x => (x.k + 1).ToString(CultureInfo.InvariantCulture))),
                            string.Join(", ", behind.Select(x => x.b.Blocked).Distinct()), HomeName()));
                    }
                    if (info != null && info.NeedsPower)
                    {
                        double longest = r.Burns.Max(b => b.Duration);
                        if (!info.HasGenerator)
                        {
                            c = HsStyle.Ember;
                            parts.Add(L("NotePowerNoGen", Num(info.PowerRate, 1)));
                        }
                        else if (info.PowerRate > 0 && info.PowerStored < info.PowerRate * longest)
                            parts.Add(L("NotePowerShort", NodeWriter.Duration(info.PowerStored / info.PowerRate), NodeWriter.Duration(longest)));
                    }
                    return string.Join("\n", parts);
                }
            }
            return null;
        }

        string Warnings(FormationResult f)
        {
            var lines = new List<string>();
            foreach (var o in f.Overlaps)
                lines.Add(L("WarnOverlap", o.a, o.b, KSPUtil.PrintDateDeltaCompact(Math.Max(1, o.apart), true, true)));
            if (f.Verdict == Verdict.Ok && f.Planes.Count > 1 && f.Planes.Select(p => p.Count).Distinct().Count() > 1)
                lines.Add(L("WarnUneven", string.Join(", ", f.Planes.Select(p => p.Count.ToString(CultureInfo.InvariantCulture)))));
            return string.Join("\n", lines);
        }

        // ------------------------------------------------------------------ writing

        void WriteClicked()
        {
            var sc = FormationScenario.Instance;
            if (sc == null || result == null || body == null) return;
            // counted again at this moment: the burns of the table may be minutes old
            Count();
            if (result == null || result.Verdict != Verdict.Ok) return;   // null — the count failed, the window says so
            var foreign = resultRelays.Where(r => NodeWriter.Foreign(r.Vessel, sc) > 0).ToList();
            if (foreign.Count == 0)
            {
                DoWrite(false, false);
                return;
            }
            string names = string.Join("\n", foreign.Select(r => "    " + r.Input.Name + " — " + L("NodesCount", NodeWriter.Foreign(r.Vessel, sc))));
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("RelayFormationForeign", L("ForeignText", names), L("ForeignTitle"), HighLogic.UISkin,
                    new DialogGUIButton(L("ForeignReplace"), () => DoWrite(true, false)),
                    new DialogGUIButton(L("ForeignSkip"), () => DoWrite(false, true)),
                    new DialogGUIButton(L("Cancel"), () => { })),
                false, HighLogic.UISkin);
        }

        void DoWrite(bool replaceForeign, bool skipForeign)
        {
            var sc = FormationScenario.Instance;
            if (sc == null || result == null) return;
            int nodes = 0, relaysWritten = 0, skipped = 0;
            var alarms = new Alarms.Tally();
            var failed = new List<string>();
            // Each relay on its own: one that fails does not leave the rest with the old plan.
            foreach (var info in resultRelays)
            {
                var row = result.Rows.FirstOrDefault(r => r.Input == info.Input);
                if (row == null) continue;
                try
                {
                    bool hasForeign = NodeWriter.Foreign(info.Vessel, sc) > 0;
                    if (hasForeign && skipForeign)
                    {
                        // the player's nodes stay, but this window's old ones go: they belong to the old plan
                        NodeWriter.Clear(info.Vessel, sc, false);
                        if (row.Status == RowStatus.Planned) skipped++;
                        continue;
                    }
                    // a relay out of the plan loses only this window's old nodes; the player's stay
                    bool member = row.Status == RowStatus.Planned || row.Status == RowStatus.InFormation || row.Status == RowStatus.Anchor;
                    NodeWriter.Clear(info.Vessel, sc, replaceForeign && hasForeign && member);
                    if (row.Status == RowStatus.Planned)
                    {
                        alarms.Add(NodeWriter.Write(info.Vessel, row, sc));
                        nodes += row.Burns.Count;
                        relaysWritten++;
                    }
                }
                catch (Exception e)
                {
                    Log.Error($"writing «{info.Vessel.vesselName}» failed: {e}");
                    failed.Add(info.Input.Name);
                }
            }
            sc.Prune(Planetarium.GetUniversalTime());
            int kept = sc.Writes.Values.Sum(Alarms.Kept);
            if (kept > 0) Log.Info($"{kept} old alarm(s) are in a clock that is not running now: they go with the first writing after it is back");
            // The formation is kept for «count again» only when the whole plan went in.
            var prefs = Prefs();
            if (failed.Count == 0 && skipped == 0)
            {
                prefs.MarkWritten(result.ToFixed());
            }
            string msg = nodes > 0 ? L("Written", nodes, relaysWritten) : L("WrittenNone");
            if (alarms.Set > 0 && alarms.Failed == 0)
                msg += " " + L(Alarms.Current == Alarms.Clock.Kerbal ? "AlarmsAllKerbal" : "AlarmsAll");
            if (skipped > 0) msg += " " + L("WrittenSkipped", skipped);
            bool bad = failed.Count > 0 || alarms.Failed > 0;
            if (failed.Count > 0) msg += "\n" + L("WriteFailed", string.Join(", ", failed));
            if (alarms.Failed > 0)
            {
                string noAlarms = Alarms.Obstacle;
                msg += "\n" + (noAlarms != null ? L(noAlarms)
                    : alarms.Set > 0 ? L("AlarmsSome", alarms.Set, alarms.Failed)
                    : L("AlarmsFailed", alarms.Failed));
                if (noAlarms == "AlarmsKerbalOff")
                    Log.Warning("Kerbal Alarm Clock is installed but takes no alarms: it did not start in this scene (its errors are above), or its API has changed (a warning of ours is above)");
            }
            if (alarms.Late > 0) msg += "\n" + L("AlarmsLate", alarms.Late);
            HsUi.Set(status, msg, bad ? HsStyle.Ember : HsStyle.Leaf);
            ScreenMessages.PostScreenMessage(msg, 6f, ScreenMessageStyle.UPPER_CENTER);
            Log.Info(msg);
            Refresh();
        }

        /// <summary>Forgets the written formation of the body: the next count makes a new one.</summary>
        void Forget()
        {
            var p = Prefs();
            p.Written = null;
            result = null;
            HsUi.Show(resultTable, false);
            HsUi.Show(summary, false);
            HsUi.Show(warnings, false);
            HsUi.Set(status, L("Forgotten"), HsStyle.Lichen);
            Refresh();
        }

        // ------------------------------------------------------------------ icon

        /// <summary>A ring with four relays on it, one of them Wheat.</summary>
        static Texture2D MakeIcon()
        {
            const int size = 38;
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            var clear = new Color(0, 0, 0, 0);
            var white = new Color(0.95f, 0.95f, 0.95f, 1);
            var wheat = new Color(0.89f, 0.69f, 0.29f, 1);
            float cx = 18.5f, cy = 18.5f, ring = 12f;
            var dots = new[] { (cx + ring, cy), (cx, cy + ring), (cx - ring, cy), (cx, cy - ring) };
            for (int x = 0; x < size; x++)
                for (int y = 0; y < size; y++)
                {
                    Color c = clear;
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    if (Mathf.Abs(d - ring) <= 1f) c = white;
                    if (d <= 3.2f) c = white;
                    for (int i = 0; i < dots.Length; i++)
                    {
                        float dd = Mathf.Sqrt((x - dots[i].Item1) * (x - dots[i].Item1) + (y - dots[i].Item2) * (y - dots[i].Item2));
                        if (dd <= 3.4f) c = i == 0 ? wheat : white;
                    }
                    tex.SetPixel(x, y, c);
                }
            tex.Apply();
            return tex;
        }
    }
}
