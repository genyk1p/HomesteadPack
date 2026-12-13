using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using FlightSheet.UI;
using FlightSheet.UI.Core;
using KERBALISM;
using KSP.Localization;
using KSP.UI.Screens;
using MuMech;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FlightSheet
{
    /// <summary>
    /// The flight sheet window (toolbar button in flight and map view): experiments on board, the orbits and the landing
    /// biomes with the most science left for them, and a button that gives MechJeb a landing target in a biome.
    /// Everything is counted when the window opens, on "Refresh", and when the vessel, its body or its type changes.
    /// Drawn with the window kit of Homestead (src/UI, todo/flightsheet-ui-tz.md; skill homestead-ui): the game's UI scale,
    /// the style file's palette and sizes, numbers by NumberFormat. The content is rebuilt after each count and after a click
    /// that folds or unfolds a part — not every frame. Position and folded parts — GameData/FlightSheet/PluginData/Windows.cfg.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class FlightSheetWindow : MonoBehaviour
    {
        private enum LandingState { NotLander, NoSurface, NoBiomes, LowCoverage, NothingLeft, Ok }
        private enum CurrentState { NotInSpace, Suborbital, Escape, Ok }

        private const string WindowId = "FlightSheet";
        // Columns of the tables (inside the window 450 of 480): the experiment's name takes the rest.
        private const float ColLeftOf = 120, ColScience = 52, ColTime = 84, ColButton = 104, ColDv = 76;

        private ApplicationLauncherButton _button;
        private Texture2D _icon;
        private HsWindow _window;
        private bool _dirty = true;
        private bool _showExps, _showUnusable;
        private readonly HashSet<int> _openOrbits = new HashSet<int> { 0 };
        private readonly HashSet<int> _openBiomes = new HashSet<int> { 0 };

        private Vessel _vessel;
        private CelestialBody _body;
        private VesselType _type;
        private BodyModel _model;
        private readonly List<ShipExperiment> _usable = new List<ShipExperiment>();
        private readonly List<UnavailableExperiment> _unusable = new List<UnavailableExperiment>();
        private List<Plan> _orbits = new List<Plan>();
        private Plan _current;
        private CurrentState _currentState;
        private List<Plan> _biomes = new List<Plan>();
        private Dictionary<int, BiomeArea> _areas;
        private readonly Dictionary<int, Spot> _lastSpot = new Dictionary<int, Spot>();
        private readonly HashSet<int> _noSpot = new HashSet<int>();
        private LandingState _landing;
        private double _coverage;
        private double _freeData, _freeSample;
        private bool _isSun, _hasMechJeb;
        // The move to each listed orbit (only on a closed orbit: no move from the ground) — the option Kerbalism's panel would
        // weigh for that band (Planner.Options), its Δv with the reserve — and the vessel's Δv
        private readonly Dictionary<Plan, OrbitOption> _orbitMove = new Dictionary<Plan, OrbitOption>();
        private double _shipDv = double.NaN;
        private float _dvPollAt;
        private string _error;

        private static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        private static string L(string key, params object[] args) => Localizer.Format("#FlightSheet_" + key, args);

        // ------------------------------------------------------------------ lifecycle

        /// <summary>The window of this flight scene (for a click in Kerbalism's panel), null outside flight.</summary>
        private static FlightSheetWindow _instance;

        /// <summary>A click on the advice in Kerbalism's panel (KerbalismPanel, only in flight, the active vessel): the window
        /// opens as from its toolbar button, the button pressed too.</summary>
        internal static void OpenFromPanel()
        {
            FlightSheetWindow w = _instance;
            if (w == null)
                return;
            if (w._button != null)
                w._button.SetTrue(true);
            else
                w.Show(true);
        }

        public void Awake()
        {
            _instance = this;
            Settings.Load();
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(RemoveButton);
            GameEvents.onVesselChange.Add(OnVesselChange);
            GameEvents.onDominantBodyChange.Add(OnBodyChange);
        }

        public void OnDestroy()
        {
            if (_instance == this)
                _instance = null;
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(RemoveButton);
            GameEvents.onVesselChange.Remove(OnVesselChange);
            GameEvents.onDominantBodyChange.Remove(OnBodyChange);
            RemoveButton(GameScenes.FLIGHT);
            _window?.Destroy();
            _window = null;
            if (_icon != null)
                Destroy(_icon);
        }

        private void AddButton()
        {
            if (_button != null || ApplicationLauncher.Instance == null)
                return;
            if (_icon == null)
                _icon = MakeIcon();
            _button = ApplicationLauncher.Instance.AddModApplication(
                () => Show(true), () => Show(false),
                null, null, null, null,
                ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW, _icon);
        }

        private void RemoveButton(GameScenes scene)
        {
            if (_button != null && ApplicationLauncher.Instance != null)
                ApplicationLauncher.Instance.RemoveModApplication(_button);
            _button = null;
        }

        private void OnVesselChange(Vessel v) => _dirty = true;

        private void OnBodyChange(GameEvents.FromToAction<CelestialBody, CelestialBody> change) => _dirty = true;

        /// <summary>Open or close the window (the toolbar button; MCP for the tests).</summary>
        public void Show(bool on)
        {
            if (on && _window == null)
                Create();
            if (_window == null)
                return;
            if (on)
                _dirty = true;
            _window.Visible = on;
        }

        public bool Visible => _window != null && _window.Visible;

        private void Create()
        {
            if (HsCanvas.Get() == null)
                return;   // the game's UI is not there yet
            if (_icon == null)
                _icon = MakeIcon();
            _window = new HsWindow(WindowId, L("Title"), _icon, HsStyle.SheetWidth, false);
            _window.Closed = () => _button?.SetFalse(false);
            _showExps = HsPrefs.Value(WindowId, "experiments") == "1";
            _showUnusable = HsPrefs.Value(WindowId, "unusable") == "1";
            ReadSet(_openOrbits, "orbits");
            ReadSet(_openBiomes, "biomes");
        }

        public void Update()
        {
            if (!Visible)
                return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null && (v != _vessel || v.mainBody != _body || v.vesselType != _type))
                _dirty = true;
            if (!_dirty)
            {
                // The game's Δv count of the active vessel is not ready in the first frames (after a load, a switch, a
                // decoupling): asked again once a second, and the window redrawn when it comes.
                if (_currentState == CurrentState.Ok && double.IsNaN(_shipDv) && UnityEngine.Time.unscaledTime >= _dvPollAt)
                {
                    _dvPollAt = UnityEngine.Time.unscaledTime + 1f;
                    if (!double.IsNaN(ShipDv.Get(_vessel, out _)))
                    {
                        RecomputeDv();
                        Rebuild();
                    }
                }
                return;
            }
            Recompute();
            Rebuild();
        }

        // ------------------------------------------------------------------ counting

        private void Recompute()
        {
            _dirty = false;
            _error = null;
            // states of the last count off first: a count that fails half way must not leave «Ok» over emptied lists
            _landing = LandingState.NotLander;
            _currentState = CurrentState.NotInSpace;
            _vessel = FlightGlobals.ActiveVessel;
            if (_vessel == null)
                return;
            _body = _vessel.mainBody;
            _type = _vessel.vesselType;
            _isSun = Lib.IsSun(_body);
            _orbits = new List<Plan>();
            _current = null;
            _currentState = CurrentState.NotInSpace;
            _biomes = new List<Plan>();
            _hasMechJeb = _vessel.GetMasterMechJeb() != null;
            if (_isSun)
                return;
            var watch = Stopwatch.StartNew();
            try
            {
                if (_model == null || _model.Body != _body)
                {
                    _model = new BodyModel(_body);
                    Planner.ClearCache();
                    _areas = null;
                    _lastSpot.Clear();
                    _noSpot.Clear();
                }
                ShipExperiments.Collect(_vessel, _body, _usable, _unusable);
                _orbits = Planner.Orbits(_model, _usable);
                RecomputeCurrent();
                RecomputeDv();
                Storage();
                RecomputeLanding();
                Log.Info($"{_vessel.vesselName} at {_body.bodyName}: {_usable.Count} experiments usable, {_unusable.Count} not; " +
                    $"current orbit {_currentState} {(_current != null ? _current.Science : 0.0):0.#} science, {_orbits.Count} orbits, landing {_landing} ({_biomes.Count} biomes, biome scan {_coverage:0.#}%), {watch.ElapsedMilliseconds} ms");
            }
            catch (Exception e)
            {
                _error = e.Message;
                Log.Error($"counting failed: {e}");
            }
        }

        private void RecomputeCurrent()
        {
            _current = null;
            Vessel.Situations sit = _vessel.situation;
            if (sit != Vessel.Situations.ORBITING && sit != Vessel.Situations.SUB_ORBITAL && sit != Vessel.Situations.ESCAPING)
            {
                _currentState = CurrentState.NotInSpace;
                return;
            }
            Orbit orbit = _vessel.orbit;
            if (!(orbit.eccentricity < 1.0))
            {
                _currentState = CurrentState.Escape;
                return;
            }
            double floor = Math.Max(_body.atmosphere ? _body.atmosphereDepth : 0.0, 0.0);
            if (orbit.PeA < floor)
            {
                _currentState = CurrentState.Suborbital;
                return;
            }
            _current = Planner.Current(_model, orbit, _usable);
            _currentState = _current != null ? CurrentState.Ok : CurrentState.Escape;
        }

        /// <summary>
        /// The move to every listed orbit: of the options of Kerbalism's panel (Planner.Options — each piece of a band between
        /// the experiments' altitude limits at its height nearest the current orbit, the inclinations that give science) inside
        /// the listed orbit's altitude range, the cheapest that gives at least the listed orbit's science (0.5 less allowed:
        /// the list counts at the range's example height); none — straight to the range's height nearest the current orbit
        /// at the plan's inclination (any — the current one). The orbit the panel advises is the one with the most science:
        /// as a rule the window shows the same move there. Δv with the reserve.
        /// </summary>
        private void RecomputeDv()
        {
            _orbitMove.Clear();
            _shipDv = double.NaN;
            if (_currentState != CurrentState.Ok)
                return;
            _shipDv = ShipDv.Get(_vessel, out _);
            Orbit orbit = _vessel.orbit;
            List<OrbitOption> options = Planner.Options(_model, _usable, orbit, _current);
            foreach (Plan plan in _orbits)
            {
                OrbitOption pick = null;
                foreach (OrbitOption o in options)
                    if (Planner.Inside(o.Band, plan.Band) && o.Plan.Science >= plan.Science - 0.5
                        && (pick == null || o.Dv < pick.Dv))
                        pick = o;
                if (pick == null)
                {
                    double alt = Planner.TargetAltitude(plan.Band, orbit);
                    double inc = plan.AnyInclination ? orbit.inclination : plan.Inclination;
                    pick = new OrbitOption { Plan = plan, Band = plan.Band, Altitude = alt, Inclination = inc,
                                             Dv = Planner.DeltaV(_model, orbit, alt, inc) };
                }
                _orbitMove[plan] = pick;
            }
        }

        private void RecomputeLanding()
        {
            _coverage = 0.0;
            if (_type != VesselType.Lander) { _landing = LandingState.NotLander; return; }
            if (!_body.hasSolidSurface) { _landing = LandingState.NoSurface; return; }
            if (!_model.HasBiomes) { _landing = LandingState.NoBiomes; return; }
            _coverage = Landing.Coverage(_body);
            if (_coverage < Settings.MinBiomeCoverage) { _landing = LandingState.LowCoverage; return; }

            Dictionary<int, BiomeArea> old = _areas;
            _areas = Landing.Areas(_model);
            if (old != null)
                foreach (KeyValuePair<int, BiomeArea> pair in old)
                    if (_areas.TryGetValue(pair.Key, out BiomeArea area))
                        area.Used.AddRange(pair.Value.Used);
            var plans = new List<Plan>();
            foreach (BiomeArea area in _areas.Values)
            {
                Plan plan = Planner.Landing(_model, area.Biome, _usable);
                if (plan.Science > 0.01)
                    plans.Add(plan);
            }
            plans.Sort(Planner.Better);
            if (plans.Count > Settings.TopBiomes)
                plans.RemoveRange(Settings.TopBiomes, plans.Count - Settings.TopBiomes);
            _biomes = plans;
            _landing = plans.Count > 0 ? LandingState.Ok : LandingState.NothingLeft;
        }

        private void Storage()
        {
            _freeData = 0.0;
            _freeSample = 0.0;
            foreach (Drive drive in Drive.GetDrives(_vessel, true))
            {
                _freeData = drive.dataCapacity < 0.0 ? double.PositiveInfinity : _freeData + drive.FileCapacityAvailable();
                _freeSample = drive.sampleCapacity < 0 ? double.PositiveInfinity : _freeSample + drive.SampleCapacityAvailable();
            }
        }

        /// <summary>The landing target of the biome's next spot into MechJeb; the button says the same as the message after.</summary>
        private void SetTarget(Plan plan)
        {
            if (_areas == null || !_areas.TryGetValue(plan.Biome, out BiomeArea area))
                return;
            MechJebCore core = _vessel.GetMasterMechJeb();
            if (core == null)
            {
                _hasMechJeb = false;
                Message(L("NoMechJeb"));
                Rebuild();
                return;
            }
            Spot spot;
            try { spot = Landing.Next(_model, area); }
            catch (Exception e)
            {
                Log.Error($"spot search failed: {e}");
                Message(L("SpotFailed"));
                return;
            }
            if (spot == null)
            {
                _noSpot.Add(plan.Biome);
                Message(L("NoSpot", plan.BiomeTitle));
                Rebuild();
                return;
            }
            core.Target.SetPositionTarget(_body, spot.Lat, spot.Lon);
            area.Used.Add(spot);
            _lastSpot[plan.Biome] = spot;
            Message(L("TargetSet", plan.BiomeTitle, LatLon(spot), Num(spot.Slope, 1)));
            Log.Info($"landing target: {_body.bodyName} {plan.BiomeTitle} {spot.Lat:F4}, {spot.Lon:F4}, slope {spot.Slope:F1}°, alt {spot.Altitude:F0} m");
            Rebuild();
        }

        private static void Message(string text)
        {
            ScreenMessages.PostScreenMessage(text, 6f, ScreenMessageStyle.UPPER_CENTER);
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>The window's content made again from the counted state.</summary>
        private void Rebuild()
        {
            if (_window == null)
                return;
            RectTransform body = _window.Body;
            for (int i = body.childCount - 1; i >= 0; i--)
            {
                GameObject old = body.GetChild(i).gameObject;
                old.SetActive(false);   // out of the layout now; Destroy waits for the end of the frame
                Destroy(old);
            }
            HsTooltip.Instance?.Hide();
            if (_vessel == null)
                return;
            try
            {
                DrawTop(body);
                if (_error != null)
                    Line(body, L("Error", _error), HsStyle.Ember);
                if (_isSun)
                    Line(body, L("Sun"), HsStyle.Birch);
                else
                {
                    DrawExperiments(body);
                    DrawCurrent(body);
                    DrawOrbits(body);
                    DrawLanding(body);
                }
            }
            catch (Exception e)
            {
                Log.Error($"window not drawn: {e}");
                Line(body, L("Error", e.Message), HsStyle.Ember);
            }
            body.gameObject.SetLayerRecursive(5, 0);
            _window.FitHeight();
        }

        private void DrawTop(Transform body)
        {
            var row = HsUi.Horizontal(body, "top", HsStyle.ColGap);
            HsUi.Layout(row, -1, HsStyle.ButtonHeight, 1);
            HsUi.Text(row.transform, _body.displayName.LocalizeRemoveGender(), HsStyle.SizeHeader, HsStyle.Birch, true,
                TextAlignmentOptions.MidlineLeft, -1, false);
            HsButton.Create(row.transform, L("Refresh"), () => _dirty = true);
        }

        // Experiments on board and those that cannot run: folded lists.
        private void DrawExperiments(Transform body)
        {
            HsUi.Gap(body, HsStyle.GroupGap);
            Fold(body, L("ExpsHead", _usable.Count.ToString()), _showExps, () => { _showExps = !_showExps; Keep("experiments", _showExps); });
            if (_showExps)
            {
                if (_usable.Count == 0)
                    Line(body, L("NoExps"), HsStyle.Lichen);
                else
                {
                    var head = new HsRow(body, false);
                    head.Label(L("ColExp"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
                    Right(head, L("ColLeftOf"), ColLeftOf, HsStyle.Lichen, HsStyle.SizeLabel);
                    bool stripe = true;
                    foreach (ShipExperiment exp in _usable)
                    {
                        var row = WrapRow(body, stripe);
                        stripe = !stripe;
                        string done = exp.BodyRemaining < 0.01 ? " " + Tint(L("Done"), HsStyle.Lichen) : string.Empty;
                        Cell(row, exp.Title + done, -1, TextAlignmentOptions.TopLeft);
                        Cell(row, Sci(exp.BodyRemaining) + " / " + Sci(exp.BodyMax), ColLeftOf, TextAlignmentOptions.TopRight);
                        Notes(body, exp.Notes);
                    }
                }
            }
            if (_unusable.Count > 0)
            {
                Fold(body, L("UnusableHead", _unusable.Count.ToString()), _showUnusable,
                    () => { _showUnusable = !_showUnusable; Keep("unusable", _showUnusable); });
                if (_showUnusable)
                    foreach (UnavailableExperiment exp in _unusable)
                        Line(body, TextLayout.Indented(exp.Title + "\n  " + Tint(exp.Reason, HsStyle.Lichen)), HsStyle.Birch);
            }
        }

        private void DrawCurrent(Transform body)
        {
            if (_currentState == CurrentState.NotInSpace)
                return;
            HsUi.Gap(body, HsStyle.SectionGap);
            Header(body, L("Current"));
            if (_currentState == CurrentState.Suborbital || _currentState == CurrentState.Escape)
            {
                Line(body, L(_currentState == CurrentState.Suborbital ? "CurrentSuborbital" : "CurrentEscape"), HsStyle.Lichen);
                return;
            }
            Plan plan = _current;
            bool nothing = plan.Science < 0.01;
            Main(body, Sci(plan.Science), L(nothing ? "CurrentNothingNote" : "CurrentMainNote"));
            Line(body, L("CurrentOrbit", Km(plan.Pe), Km(plan.Ap), Num(plan.Inclination, 1)), HsStyle.Lichen);
            if (!nothing)
                DrawPlanBody(body, plan, orbit: true);
        }

        private void DrawOrbits(Transform body)
        {
            HsUi.Gap(body, HsStyle.SectionGap);
            var header = Header(body, L("Orbits"));
            HsUi.Tooltip(header, TextLayout.Indented(L("OrbitTimeNote")));
            header.raycastTarget = true;
            header.text += Mark;
            if (_orbits.Count == 0)
            {
                Line(body, L("NoOrbits"), HsStyle.Lichen);
                return;
            }
            Main(body, Sci(_orbits[0].Science), L("OrbitsMainNote"));
            bool withDv = _orbitMove.Count > 0;
            if (withDv)
            {
                var head = new HsRow(body, false);
                head.Label(L("ColOrbit"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
                Right(head, L("ColScience"), ColScience, HsStyle.Lichen, HsStyle.SizeLabel);
                Right(head, L("ColDv"), ColDv, HsStyle.Lichen, HsStyle.SizeLabel);
            }
            for (int i = 0; i < _orbits.Count; i++)
            {
                int index = i;
                Plan plan = _orbits[i];
                bool open = _openOrbits.Contains(i);
                var row = WrapRow(body, i % 2 == 0, () => { Toggle(_openOrbits, index); Keep("orbits", _openOrbits); Rebuild(); });
                Cell(row, Sign(open) + (i + 1) + ". " + Planner.OrbitTitle(plan) + ", " + Planner.InclinationText(plan), -1,
                    TextAlignmentOptions.TopLeft);
                Cell(row, Sci(plan.Science), ColScience, TextAlignmentOptions.TopRight);
                bool hasDv = _orbitMove.TryGetValue(plan, out OrbitOption move) && !double.IsNaN(move.Dv);
                double dv = hasDv ? Core.Advice.WithReserve(move.Dv, Settings.DvReserve) : double.NaN;
                bool shortDv = hasDv && !double.IsNaN(_shipDv) && dv > _shipDv;
                if (withDv)
                {
                    var dvCell = Cell(row, hasDv ? Num(dv, 0) + (shortDv ? "\n" + L("DvShortWord") : "") : L("None"), ColDv,
                        TextAlignmentOptions.TopRight);
                    if (shortDv)
                        dvCell.color = HsStyle.Ember;
                }
                if (!open)
                    continue;
                Band b = plan.Band;
                Line(body, L("Altitude", Km(b.AltMin), Km(b.AltMax), Km(b.AltRep)), HsStyle.Lichen);
                if (hasDv)
                {
                    string target = L("DvTarget", Km(move.Altitude), Num(move.Inclination, 0));
                    Line(body, double.IsNaN(_shipDv) ? L("DvLineUnknown", Num(dv, 0), Num(Settings.DvReserve, 0), target)
                            : L(shortDv ? "DvLineShort" : "DvLineEnough", Num(dv, 0), Num(Settings.DvReserve, 0), Num(_shipDv, 0), target),
                        shortDv ? HsStyle.Ember : HsStyle.Lichen);
                }
                DrawPlanBody(body, plan, orbit: true);
            }
        }

        private void DrawLanding(Transform body)
        {
            HsUi.Gap(body, HsStyle.SectionGap);
            Header(body, L("Landing"));
            switch (_landing)
            {
                case LandingState.NotLander:
                    Line(body, L("NotLander"), HsStyle.Lichen);
                    return;
                case LandingState.NoSurface:
                    Line(body, L("NoSurface"), HsStyle.Lichen);
                    return;
                case LandingState.NoBiomes:
                    Line(body, L("NoBiomes"), HsStyle.Lichen);
                    return;
                case LandingState.LowCoverage:
                    // rounded down: 89.96 % is not «90 %, at least 90 % needed»
                    Line(body, L("LowCoverage", Pct(Math.Floor(_coverage * 10.0) / 10.0), Settings.MinBiomeCoverage.ToString("0")), HsStyle.Ember);
                    return;
                case LandingState.NothingLeft:
                    Line(body, L("NothingOnGround"), HsStyle.Lichen);
                    return;
            }
            if (_biomes.Count == 0)
                return;
            Main(body, Sci(_biomes[0].Science), L("LandingMainNote"));
            Line(body, L("Coverage", Pct(_coverage)), HsStyle.Lichen);
            for (int i = 0; i < _biomes.Count; i++)
            {
                int index = i;
                Plan plan = _biomes[i];
                bool open = _openBiomes.Contains(i);
                var row = WrapRow(body, i % 2 == 0, () => { Toggle(_openBiomes, index); Keep("biomes", _openBiomes); Rebuild(); });
                row.Group.childAlignment = TextAnchor.MiddleLeft;
                Cell(row, Sign(open) + (i + 1) + ". " + plan.BiomeTitle, -1, TextAlignmentOptions.MidlineLeft);
                Cell(row, Sci(plan.Science), ColScience, TextAlignmentOptions.MidlineRight);
                var button = HsButton.Create(row.T, L("SetTarget"), () => SetTarget(plan), false, ColButton);
                if (!_hasMechJeb)
                    button.SetEnabled(false, L("NoMechJebTip"));
                else if (_areas != null && _areas.TryGetValue(plan.Biome, out BiomeArea area) && area.LandCells.Count == 0)
                    button.SetEnabled(false, L("NoHiResBiome", plan.BiomeTitle));
                else if (_noSpot.Contains(plan.Biome))
                    button.SetEnabled(false, L("NoSpot", plan.BiomeTitle));
                if (_lastSpot.TryGetValue(plan.Biome, out Spot spot))
                    Line(body, L("SpotLine", LatLon(spot), Num(spot.Slope, 1), Km(spot.Altitude)), HsStyle.Lichen);
                if (open)
                    DrawPlanBody(body, plan, orbit: false);
            }
        }

        /// <summary>A plan: the time, the room on board, and a table of its experiments.</summary>
        private void DrawPlanBody(Transform body, Plan plan, bool orbit)
        {
            var box = HsUi.Vertical(body, "plan", 0, new RectOffset(HsStyle.Pad, 0, HsStyle.Step, HsStyle.Step * 2));
            Transform t = box.transform;
            if (plan.TAll > 0.0)
                Line(t, orbit ? L("TimeOrbit", Time(plan.T90), Time(plan.TAll)) : L("TimeGround", Time(plan.TAll)), HsStyle.Birch);
            if (plan.Data > 0.0)
                Line(t, plan.Data > _freeData
                        ? L("DataShort", DataSize(plan.Data), Free(_freeData, false))
                        : L("DataNeed", DataSize(plan.Data), Free(_freeData, false)),
                    plan.Data > _freeData ? HsStyle.Ember : HsStyle.Birch);
            if (plan.Sample > 0.0)
                Line(t, plan.Sample > _freeSample
                        ? L("SampleShort", SampleSize(plan.Sample), Free(_freeSample, true))
                        : L("SampleNeed", SampleSize(plan.Sample), Free(_freeSample, true)),
                    plan.Sample > _freeSample ? HsStyle.Ember : HsStyle.Birch);
            if (plan.Lines.Count == 0)
                return;
            HsUi.Gap(t, HsStyle.Step);
            var head = new HsRow(t, false);
            head.Label(L("ColExp"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            Right(head, L("ColScience"), ColScience, HsStyle.Lichen, HsStyle.SizeLabel);
            if (orbit)
                Right(head, L("Col90"), ColTime, HsStyle.Lichen, HsStyle.SizeLabel);
            Right(head, L("ColAll"), ColTime, HsStyle.Lichen, HsStyle.SizeLabel);
            bool stripe = true;
            foreach (PlanLine line in plan.Lines)
            {
                var row = WrapRow(t, stripe);
                stripe = !stripe;
                string name = line.Exp.Title + (line.Subjects > 1 ? " " + Tint(L("Subjects", line.Subjects.ToString()), HsStyle.Lichen) : "");
                Cell(row, name, -1, TextAlignmentOptions.TopLeft);
                Cell(row, Sci(line.Science), ColScience, TextAlignmentOptions.TopRight);
                bool two = orbit && !line.Exp.Instant && line.TAll > line.T90 * 1.01 + 1.0;
                string all = line.Exp.Instant ? L("Instant") : Time(line.TAll);
                if (orbit)
                    Cell(row, line.Exp.Instant ? L("Instant") : two ? Time(line.T90) : all, ColTime, TextAlignmentOptions.TopRight);
                Cell(row, all, ColTime, TextAlignmentOptions.TopRight);

                var notes = new List<string>();
                var warn = new List<string>();
                if (line.Exp.Instant && line.Subjects > 1)
                    notes.Add(L("InstantMany"));
                if (line.Exp.IsSample)
                    notes.Add(L("FlagSample"));
                if (line.SampleShort)
                    warn.Add(L("FlagSampleShort"));
                if (line.Exp.Where.HasIncLimit && orbit)
                    notes.Add(L("FlagInc", line.Exp.Where.IncMin.ToString("0"), line.Exp.Where.IncMax.ToString("0")));
                notes.AddRange(line.Exp.Notes);
                notes.AddRange(line.Exp.Where.Notes);
                Notes(t, notes);
                foreach (string w in warn)
                    Line(t, TextLayout.Indented("  " + w), HsStyle.Ember);
            }
        }

        // ------------------------------------------------------------------ parts of the window

        /// <summary>The «?» after a header with a hint (as Homestead's HsHint.Mark).</summary>
        private static string Mark => " <size=85%><color=#" + ColorUtility.ToHtmlStringRGB(HsStyle.Mist) + ">?</color></size>";

        private static TextMeshProUGUI Header(Transform parent, string s) =>
            HsUi.Text(parent, s, HsStyle.SizeHeader, HsStyle.Birch, true);

        /// <summary>A wrapped line of text, the whole width.</summary>
        private static TextMeshProUGUI Line(Transform parent, string s, Color color) =>
            HsUi.Text(parent, s, HsStyle.SizeTable, color);

        /// <summary>The one main figure of a part (Wheat, 22) and under it what it is.</summary>
        private static void Main(Transform parent, string figure, string what)
        {
            HsUi.Gap(parent, HsStyle.Step);
            HsUi.Text(parent, figure, HsStyle.SizeMain, HsStyle.Wheat, true);
            HsUi.Text(parent, what, HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(parent, HsStyle.Step * 2);
        }

        /// <summary>Notes of an experiment, each on its own line one step in (Lichen: they say what to do, not what is wrong).</summary>
        private static void Notes(Transform parent, List<string> notes)
        {
            foreach (string note in notes)
                Line(parent, TextLayout.Indented("  " + note), HsStyle.Lichen);
        }

        /// <summary>A part that folds: «+» closed, «-» open, a click flips it.</summary>
        private void Fold(Transform parent, string title, bool open, Action flip)
        {
            var row = WrapRow(parent, false, () => { flip(); Rebuild(); });
            Cell(row, Sign(open) + title, -1, TextAlignmentOptions.MidlineLeft, HsStyle.SizeHeader, true);
        }

        private static string Sign(bool open) => Tint(open ? "-  " : "+  ", HsStyle.Lichen);

        /// <summary>A table row whose cells wrap (its height follows the tallest); a click on it when <paramref name="click"/>.</summary>
        private static HsRow WrapRow(Transform parent, bool stripe, Action click = null)
        {
            var row = new HsRow(parent, stripe, -1);
            row.Group.childAlignment = TextAnchor.UpperLeft;
            row.Group.padding = new RectOffset(HsStyle.Step, HsStyle.Step, 2, 2);
            if (click != null)
            {
                row.Group.GetComponent<Image>().raycastTarget = true;
                row.Group.gameObject.AddComponent<HsClick>().Click = click;
            }
            return row;
        }

        private static TextMeshProUGUI Cell(HsRow row, string s, float width, TextAlignmentOptions align,
                                            float size = HsStyle.SizeTable, bool bold = false) =>
            HsUi.Text(row.T, s, size, HsStyle.Birch, bold, align, width, true);

        private static void Right(HsRow row, string s, float width, Color color, float size) =>
            HsUi.Text(row.T, s, size, color, false, TextAlignmentOptions.MidlineRight, width, false);

        private static string Tint(string s, Color c) => "<color=#" + ColorUtility.ToHtmlStringRGB(c) + ">" + s + "</color>";

        private static void Toggle(HashSet<int> set, int i)
        {
            if (!set.Remove(i))
                set.Add(i);
        }

        private static void Keep(string key, bool on) => HsPrefs.SetValue(WindowId, key, on ? "1" : "0");

        private static void Keep(string key, HashSet<int> set) =>
            HsPrefs.SetValue(WindowId, key, string.Join(",", set.OrderBy(i => i)));

        private static void ReadSet(HashSet<int> set, string key)
        {
            string s = HsPrefs.Value(WindowId, key);
            if (s == null)
                return;
            set.Clear();
            foreach (string part in s.Split(','))
                if (int.TryParse(part.Trim(), out int i) && i >= 0)
                    set.Add(i);
        }

        // ------------------------------------------------------------------ formatting

        private static string Num(double v, int decimals) => NumberFormat.Number(v, decimals, Ru) ?? L("None");

        private static string Sci(double v) => Num(v, v < 10.0 ? 1 : 0);

        private static string Pct(double v) => Num(v, Math.Abs(v - Math.Round(v)) < 0.05 ? 0 : 1);

        private static string Km(double metres)
        {
            double km = metres / 1000.0;
            return Num(km, km < 10.0 ? 1 : 0);
        }

        private static string Time(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds))
                return L("None");
            if (seconds < 1.0)
                return L("Now");
            if (seconds < 60.0)
                return L("UnderMinute");
            // The two biggest units in the game's calendar (KSPUtil.PrintDateDeltaCompact writes «145d, 9h, 36m» in English
            // in every language): «145 сут 9 ч», «1 г 20 сут», «2 ч 5 мин».
            IDateTimeFormatter f = KSPUtil.dateTimeFormatter;
            double year = f.Year, day = f.Day;
            double y = Math.Floor(seconds / year), rest = seconds - y * year;
            double d = Math.Floor(rest / day);
            rest -= d * day;
            double h = Math.Floor(rest / 3600.0), m = Math.Floor((rest - h * 3600.0) / 60.0);
            string Part(string key, double v) => L(key, v.ToString("0"));
            if (y > 0) return d > 0 ? Part("TimeY", y) + " " + Part("TimeD", d) : Part("TimeY", y);
            if (d > 0) return h > 0 ? Part("TimeD", d) + " " + Part("TimeH", h) : Part("TimeD", d);
            if (h > 0) return m > 0 ? Part("TimeH", h) + " " + Part("TimeM", m) : Part("TimeH", h);
            return Part("TimeM", m);
        }

        /// <summary>Kerbalism's sizes («12.3 Mb») with the decimal comma of the Russian windows.</summary>
        private static string Comma(string s) => Ru && s != null ? s.Replace('.', ',') : s;

        private static string DataSize(double v) => Comma(Lib.HumanReadableDataSize(v));

        private static string SampleSize(double v) => Comma(Lib.HumanReadableSampleSize(v));

        private static string Free(double v, bool sample)
        {
            if (double.IsPositiveInfinity(v))
                return L("Unlimited");
            return sample ? SampleSize(v) : DataSize(v);
        }

        private static string LatLon(Spot s)
        {
            string ns = L(s.Lat >= 0 ? "N" : "S");
            string ew = L(s.Lon >= 0 ? "E" : "W");
            return $"{Num(Math.Abs(s.Lat), 3)}° {ns}, {Num(Math.Abs(s.Lon), 3)}° {ew}";
        }

        /// <summary>Toolbar icon drawn in code: a sheet with lines and an orbit ring.</summary>
        private static Texture2D MakeIcon()
        {
            const int size = 38;
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            var clear = new Color(0f, 0f, 0f, 0f);
            var white = new Color(0.95f, 0.95f, 0.95f, 1f);
            var line = new Color(0.25f, 0.55f, 0.9f, 1f);
            for (int x = 0; x < size; x++)
                for (int y = 0; y < size; y++)
                {
                    Color c = clear;
                    bool sheet = x >= 8 && x <= 29 && y >= 4 && y <= 33;
                    bool border = sheet && (x <= 9 || x >= 28 || y <= 5 || y >= 32);
                    if (sheet)
                        c = border ? white : new Color(1f, 1f, 1f, 0.15f);
                    if (sheet && !border && x >= 12 && x <= 25 && (y == 26 || y == 21 || y == 16))
                        c = white;
                    float dx = x - 21f, dy = y - 9f;
                    float ring = Mathf.Sqrt(dx * dx / 2.2f + dy * dy);
                    if (ring > 3.2f && ring < 4.4f)
                        c = line;
                    tex.SetPixel(x, y, c);
                }
            tex.Apply();
            return tex;
        }
    }
}
