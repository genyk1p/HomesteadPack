using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Homestead.Finance;
using Homestead.Milestones;
using Homestead.Milestones.Core;
using Homestead.Roads;
using Homestead.Roads.Core;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using KSP.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Связь» of the colonies window (todo/comm-milestones-tz.md СВЗ-5; rules_comm.txt СЗ14): one body — its map coloured by the share of the year a simple probe has a link to
    /// Kerbin from there, the worst place, the three levels, why the next one is not held and what to do, the hint of a height, the satellites of the network and what is with each.
    /// The body is counted while the tab is open (Milestones/Core/CommStudy, a few milliseconds a frame) and again when the network changes (looked at every 5 s); the old numbers stay
    /// until the new are ready. The switch «Вехи связи», changed in the pause menu, is read by the tab itself: the tabs are built once a scene.
    /// </summary>
    public class CommTab : ColonyTab
    {
        /// <summary>The map is two thirds of its picture: the numbers under it stay in the window, and at a scale of 1.5 it is the picture's own size.</summary>
        const float MapW = RoadCanvas.W * 2 / 3f, MapH = RoadCanvas.H * 2 / 3f, PickWidth = 200, NowWidth = 170, PointsWidth = 120, NameWidth = 250, Look = 5;

        static bool Ru => ColonyWindow.Ru;
        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Comm_" + key, args);
        static string Num(double v, int d = 0) => NumberFormat.Number(v, d, Ru) ?? "?";
        /// <summary>A share in percent, down to a tenth: 94.96 must not read as 95 (as the tab «Вехи»).</summary>
        internal static string Percent(double share)
        {
            double v = Math.Floor(share * 1000 + 1e-6) / 10;
            return Num(v, v == Math.Floor(v) ? 0 : 1);
        }
        static string Km(double m) => Num(Math.Round(m / 1000));

        internal static bool Wanted => CommWatch.Wanted;

        /// <summary>What is counted of a body, with the network it was counted for.</summary>
        sealed class Shown
        {
            public CommSnapshot Shot;
            public CommPrint Print;
            public CommStudy Study;
            /// <summary>The year is given over to the milestones.</summary>
            public bool Held;
        }

        TextMeshProUGUI head, notice, status, under, worst, gap, instead, holds, why, notCounted, hint, satsHead;
        RectTransform all, mapRow, mapRect, sats;
        HsButton bodyButton;
        RawImage map;
        readonly TextMeshProUGUI[] legend = new TextMeshProUGUI[4], levelText = new TextMeshProUGUI[3], levelNow = new TextMeshProUGUI[3], levelPoints = new TextMeshProUGUI[3];
        readonly List<TextMeshProUGUI[]> satRows = new List<TextMeshProUGUI[]>();
        readonly List<string> state = new List<string>();
        readonly RoadCanvas canvas = new RoadCanvas();
        static readonly CommNearest nearest = new CommNearest();

        /// <summary>The last whole count of each body, and the one that goes on.</summary>
        readonly Dictionary<string, Shown> done = new Dictionary<string, Shown>(StringComparer.Ordinal);
        Shown running;
        readonly CommArrays _a = new CommArrays(), _b = new CommArrays();
        /// <summary>The network as it was looked at last.</summary>
        CommSnapshot shot;
        CommPrint print;
        float lookAt, waitsFrom = float.NaN;
        /// <summary>The player's pick; the body the tab began with, kept until the ship or the camera goes to another: a level taken must not turn the page.</summary>
        string picked, began;
        string selected, painted;
        CelestialBody current;
        float paintAt;
        /// <summary>The ships of the rows, in their order.</summary>
        readonly List<string> rowShips = new List<string>();

        public override string Id => "comm";
        public override string Name => L("Tab");

        // ------------------------------------------------------------------ building

        public override void Build(Transform body)
        {
            var t = Section(body);
            head = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            notice = HsUi.Text(t, "", HsStyle.SizeTable, HsStyle.Birch);
            all = (RectTransform)HsUi.Vertical(t, "body", 0).transform;
            HsUi.Layout(all, -1, -1, 1);
            var pick = HsUi.Horizontal(all, "pick", HsStyle.Step * 2);
            bodyButton = HsButton.Create(pick.transform, "", PickBody, false, PickWidth);
            status = HsUi.Text(pick.transform, "", HsStyle.SizeLabel, HsStyle.Lichen, false, TextAlignmentOptions.MidlineLeft, -1, false);
            HsUi.Gap(all, HsStyle.Step);
            var row0 = HsUi.Horizontal(all, "mapRow", HsStyle.Step * 3);
            row0.childAlignment = TextAnchor.UpperLeft;
            mapRow = (RectTransform)row0.transform;
            mapRect = HsUi.Node(mapRow, "map");
            mapRect.gameObject.AddComponent<CanvasRenderer>();
            map = mapRect.gameObject.AddComponent<RawImage>();
            HsUi.Layout(map, MapW, MapH);
            var side = HsUi.Vertical(mapRow, "side", HsStyle.Step);
            HsUi.Layout(side, -1, -1, 1);
            for (int i = 0; i < 4; i++)
            {
                var one = HsUi.Horizontal(side.transform, "key", HsStyle.Step * 2);
                HsUi.Box(one.transform, "colour", HsStyle.CommSteps[i], 12, 12);
                legend[i] = HsUi.Text(one.transform, "", HsStyle.SizeLabel, HsStyle.Lichen, false, TextAlignmentOptions.MidlineLeft, -1, false);
            }
            HsUi.Gap(side.transform, HsStyle.Step * 2);
            worst = HsUi.Text(side.transform, "", HsStyle.SizeTable, HsStyle.Birch, true);
            gap = HsUi.Text(side.transform, "", HsStyle.SizeTable, HsStyle.Birch);
            under = HsUi.Text(all, "", HsStyle.SizeNote, HsStyle.Lichen);
            HsUi.Layout(under, -1, 16, 1);   // «—» is of another font, a little taller: the lines below must not tremble as the pointer comes and goes
            instead = HsUi.Text(all, "", HsStyle.SizeTable, HsStyle.Birch);
            HsUi.Gap(all, HsStyle.Step * 2);
            for (int l = 0; l < 3; l++)
            {
                var row = new HsRow(all, l % 2 == 1);
                levelText[l] = row.Label("");
                levelNow[l] = row.Label("", NowWidth);
                levelPoints[l] = row.Number(PointsWidth);
            }
            holds = HsUi.Text(all, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(all, HsStyle.Step * 2);
            why = HsUi.Text(all, "", HsStyle.SizeTable, HsStyle.Ember);
            notCounted = HsUi.Text(all, "", HsStyle.SizeLabel, HsStyle.Ember);
            hint = HsUi.Text(all, "", HsStyle.SizeTable, HsStyle.Birch);
            HsUi.Gap(all, HsStyle.GroupGap);
            satsHead = HsUi.Text(all, L("Satellites"), HsStyle.SizeHeader, HsStyle.Birch, true);
            sats = (RectTransform)HsUi.Vertical(all, "satellites", 0).transform;
        }

        public override void Closed()
        {
            HsDropdown.Close();
            canvas.Destroy();
            painted = null;
        }

        // ------------------------------------------------------------------ bodies

        static string BodyTitle(CelestialBody b) => b.displayName.LocalizeRemoveGender();

        List<CommShip> ShipsOf(CelestialBody b) => shot == null ? new List<CommShip>() : shot.Ships.Where(s => shot.Bodies[s.Body] == b).ToList();

        /// <summary>The bodies known: with a surface, and a planet without one if something of the player's relays there; first those with relays.</summary>
        List<CelestialBody> Bodies() =>
            (FlightGlobals.Bodies ?? new List<CelestialBody>()).Where(b => b != null && !b.isStar && ScanSatBridge.Discovered(b) && (b.pqsController != null || ShipsOf(b).Count > 0))
            .OrderBy(b => ShipsOf(b).Count > 0 ? 0 : 1).ToList();

        static int Taken(string body)
        {
            var s = MilestonesScenario.Instance;
            int n = 0;
            if (s != null)
                for (int l = 1; l <= 3; l++)
                    if (s.IsTaken(body, MilestoneMath.Link(l))) n++;
            return n;
        }

        CelestialBody Body()
        {
            var bodies = Bodies();
            var mine = bodies.FirstOrDefault(b => b.name == picked);
            if (mine != null) return mine;
            CelestialBody near = null;
            if (HighLogic.LoadedScene == GameScenes.FLIGHT) near = FlightGlobals.ActiveVessel?.mainBody;
            else if (HighLogic.LoadedScene == GameScenes.TRACKSTATION && PlanetariumCamera.fetch?.target is MapObject target && target != null)
                near = target.celestialBody ?? target.vessel?.mainBody;
            // Kerbin has no milestones under its stations: no body to open the tab with
            bool Good(CelestialBody b) => ShipsOf(b).Count > 0 && (!b.isHomeWorld || shot == null || !shot.GroundStations);
            var first = near != null && bodies.Contains(near) && Good(near) ? near
                : bodies.FirstOrDefault(b => b.name == began && Good(b))
                  ?? bodies.FirstOrDefault(b => Good(b) && b.pqsController != null && Taken(b.name) < 3) ?? bodies.FirstOrDefault(Good) ?? bodies.FirstOrDefault(b => !b.isHomeWorld) ?? bodies.FirstOrDefault();
            began = first?.name;
            return first;
        }

        void PickBody()
        {
            var bodies = Bodies();
            HsDropdown.Open((RectTransform)bodyButton.transform, bodies.Select(b => new HsDropdown.Item
            {
                Text = BodyTitle(b), Note = b.pqsController == null || Taken(b.name) == 0 && ShipsOf(b).Count == 0 ? "" : L("TakenOf", Taken(b.name)), Current = b == current,
            }).ToList(), i => Pick(bodies[i]));
        }

        void Pick(CelestialBody b)
        {
            picked = b.name;
            selected = null;
            painted = null;
            ColonyWindow.Poke();
        }

        // ------------------------------------------------------------------ the count

        static CommNumbers N => Finances.Model.Comm;
        static bool TooFast => TimeWarp.CurrentRate > N.MaxWarp;

        /// <summary>The body has milestones of the network now, so it is counted.</summary>
        bool Counted(CelestialBody b) => shot != null && b != null && CommWatch.Counts(shot, shot.Bodies.IndexOf(b));

        Shown Of(CelestialBody b) => b != null && done.TryGetValue(b.name, out var s) ? s : null;

        public override void Tick()
        {
            if (!CommWatch.On)
            {
                running = null;
                return;
            }
            var budget = Stopwatch.StartNew();
            double ms = Prospect.VeinMaps.Settings.FrameMs;
            if (!TooFast)
            {
                LookAtNetwork();
                Count(current, ms);
            }
            if (current == null || current.pqsController == null || !Counted(current)) return;
            // first the count, then the ground: the player waits for the numbers
            if (budget.Elapsed.TotalMilliseconds < ms && !nearest.Done) nearest.Step(CommGrid.Of(N.SurfacePoints), ms - budget.Elapsed.TotalMilliseconds);
            var ground = RoadGroundMap.Of(current, new GroundView { RadiusKm = current.Radius / 1000 });
            if (!ground.Done && budget.Elapsed.TotalMilliseconds < ms) ground.Step(ms - budget.Elapsed.TotalMilliseconds);
            if (Time.realtimeSinceStartup >= paintAt || painted == null)
            {
                paintAt = Time.realtimeSinceStartup + 0.25f;
                Paint(current, ground);
            }
            Hover();
        }

        void LookAtNetwork()
        {
            if (shot != null && Time.realtimeSinceStartup - lookAt <= Look) return;
            if (!CommSnapshot.Ready)
            {
                if (float.IsNaN(waitsFrom)) waitsFrom = Time.realtimeSinceStartup;
                return;
            }
            waitsFrom = float.NaN;
            lookAt = Time.realtimeSinceStartup;
            try
            {
                shot = new CommSnapshot(N);
                print = new CommPrint(shot.Scene);
            }
            catch (Exception e)
            {
                CommWatch.Fail(e);
            }
        }

        void Count(CelestialBody b, double ms)
        {
            if (shot == null || !Counted(b))
            {
                running = null;
                return;
            }
            int body = shot.Bodies.IndexOf(b);
            if (running != null && (running.Shot.Bodies[running.Study.Body] != b || !running.Print.Same(print))) running = null;
            var have = Of(b);
            bool fresh = have != null && have.Print.Same(print) && shot.Scene.Ut - have.Shot.Scene.Ut < N.RecheckDays * Routes.Fleets.DaySeconds && shot.Scene.Ut >= have.Shot.Scene.Ut - 1;
            if (running == null)
            {
                if (fresh) return;
                running = new Shown { Shot = shot, Print = print, Study = new CommStudy(shot.Scene, N, body, Routes.Fleets.DaySeconds, _a, _b) };
            }
            bool ready;
            try
            {
                ready = running.Study.Step(ms);
            }
            catch (Exception e)
            {
                running = null;
                CommWatch.Fail(e);
                return;
            }
            if (!running.Held && running.Study.Year != null)
            {
                running.Held = true;
                CommWatch.HeldByTab(running.Shot, running.Print, running.Study.Year);
            }
            if (!ready) return;
            done[b.name] = running;
            running = null;
            painted = null;
            ColonyWindow.Poke();
        }

        // ------------------------------------------------------------------ the picture

        void Paint(CelestialBody body, RoadGroundMap ground)
        {
            var s = Of(body);
            var mark = selected == null || shot == null ? null : FlightGlobals.Vessels.FirstOrDefault(v => v != null && v.id.ToString("N") == selected && v.mainBody == body);
            double lat = 0, lon = 0;
            if (mark != null) body.GetLatLonAlt(mark.GetWorldPos3D(), out lat, out lon, out _);
            string sig = FormattableString.Invariant($"{body.name}|{ground.Done}|{(ground.Done ? 0 : Time.realtimeSinceStartup):F1}|{nearest.Done}|{s?.Shot.Scene.Ut}|{selected}|{lat:F0}|{lon:F0}");
            if (painted == sig) return;
            painted = sig;
            // a copy: the colours of the ground are shared with the tab «Дороги»
            var half = (Color32[])ground.Colours().Clone();
            if (s != null && nearest.Done)
            {
                var steps = s.Study.Year.Shares.Select(x => (Color32)HsStyle.CommSteps[StepOf(x)]).ToArray();
                for (int i = 0; i < half.Length; i++) half[i] = Color32.Lerp(half[i], steps[nearest.Of[i]], HsStyle.CommShare);
            }
            canvas.Ground(half);
            var view = new GroundView { RadiusKm = body.Radius / 1000 };
            if (s != null && s.Study.Year.Worst < 1)
            {
                var p = s.Study.Year.Points[s.Study.Year.WorstPoint];
                view.Place(p.Lat, p.Lon, out double u, out double v);
                canvas.Ring(u, v, 9, HsStyle.MapEdge);
                canvas.Ring(u, v, 7.5f, HsStyle.Birch);
            }
            if (mark != null)
            {
                view.Place(lat, lon, out double u, out double v);
                canvas.Dot(u, v, 6, HsStyle.MapEdge);
                canvas.Dot(u, v, 4, HsStyle.Wheat);
            }
            canvas.Show();
            map.texture = canvas.Texture;
        }

        static int StepOf(double share) => share >= N.Level2Share - 1e-9 ? 0 : share >= N.Level1Share - 1e-9 ? 1 : share > 0 ? 2 : 3;

        static string Place(double lat, double lon) => Num(Math.Abs(lat), 1) + "° " + (lat >= 0 ? "N" : "S") + ", " + Num(Math.Abs(lon), 1) + "° " + (lon >= 0 ? "E" : "W");

        void Hover()
        {
            var cam = UIMasterController.Instance != null ? UIMasterController.Instance.uiCamera : null;
            string text = L("MapHint");
            var s = Of(current);
            if (s != null && nearest.Done && RectTransformUtility.ScreenPointToLocalPointInRectangle(mapRect, Input.mousePosition, cam, out var local))
            {
                var r = mapRect.rect;
                double u = (local.x - r.xMin) / r.width, v = (local.y - r.yMin) / r.height;
                if (u >= 0 && u < 1 && v >= 0 && v < 1)
                    text = L("At", Place(v * 180 - 90, u * 360 - 180), Percent(s.Study.Year.Shares[nearest.Of[(int)(v * RoadGroundMap.H) * RoadGroundMap.W + (int)(u * RoadGroundMap.W)]]));
            }
            HsUi.Set(under, text);
        }

        // ------------------------------------------------------------------ the texts

        /// <summary>A line of its own only while it has something to say.</summary>
        void Line(TextMeshProUGUI t, string text, string what)
        {
            HsUi.Show(t, !string.IsNullOrEmpty(text));
            HsUi.Set(t, text);
            if (!string.IsNullOrEmpty(text)) state.Add(what + ": " + text);
        }

        string wasShown;

        public override bool Refresh()
        {
            state.Clear();
            string off = !CommWatch.Wanted ? L("SwitchedOff") : CommWatch.Broken ? Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain") : !CommWatch.On ? L("Off") : null;
            if (off == null && shot == null) LookAtNetwork();   // which body to begin with depends on the ships
            current = off == null ? Body() : null;
            if (Finances.Model != null)
                HsHint.Set(head, L("Head", PartLoader.getPartInfoByName(N.PointAntenna)?.title ?? N.PointAntenna), "Comm");
            state.Add("head: " + head.text);
            Line(notice, off, "off");
            HsUi.Show(all, current != null);
            if (current != null) Write();
            // what decides the height of the window: which lines there are and how long they are
            string shown = string.Join("|", state.Select(s => s.Length.ToString()).ToArray());
            bool changed = shown != wasShown;
            wasShown = shown;
            return changed;
        }

        void Write()
        {
            HsUi.Set(bodyButton.Label, BodyTitle(current));
            state.Add("body: " + BodyTitle(current));
            bool surface = current.pqsController != null, counted = shot != null && Counted(current);
            string none = !surface ? L("NoSurface", BodyTitle(current)) : current.isHomeWorld && shot != null && !counted ? L("Stations") : null;
            var s = Of(current);
            // CommNet was switched on in the pause menu: the game makes its network with the next scene
            bool noNetwork = !float.IsNaN(waitsFrom) && Time.realtimeSinceStartup - waitsFrom > 10;
            string busy = none != null ? "" : TooFast ? L("Warp") : noNetwork ? L("NotReady") : s == null || running != null ? L("Counting") : "";
            HsUi.Set(status, busy);
            if (busy.Length > 0) state.Add("status: " + busy);
            HsUi.Show(mapRow, none == null);
            HsUi.Show(under, none == null);
            Line(instead, none, "instead");
            string whole = Percent(N.Level2Share), half = Percent(N.Level1Share);
            HsUi.Set(legend[0], L("Map1", whole));
            HsUi.Set(legend[1], L("Map2", half, whole));
            HsUi.Set(legend[2], L("Map3", half));
            HsUi.Set(legend[3], L("Map4"));

            var y = none == null ? s?.Study.Year : null;
            Line(worst, y == null || y.Worst >= 1 ? "" : y.Shares.All(x => x <= 0) ? L("Never") : L("Worst", Place(y.Points[y.WorstPoint].Lat, y.Points[y.WorstPoint].Lon), Percent(y.Worst)), "worst");
            Line(gap, y == null || y.Worst <= 0 ? "" : s.Study.Gap <= 0 ? L("NoGaps") : L("Gap", Num(s.Study.Gap / 3600, s.Study.Gap < 36000 ? 1 : 0)), "gap");

            int taken = Taken(current.name), level = y?.Level(N) ?? 0;
            string points = Localizer.Format("#LOC_Homestead_Milestones_Points", MilestonesScenario.Points(MilestoneMath.Points(current.scienceValues.RecoveryValue, N.PointsPerRv)));
            for (int l = 1; l <= 3; l++)
            {
                HsUi.Show(levelText[l - 1].transform.parent, none == null);
                if (none != null) continue;
                bool have = MilestonesScenario.Instance?.IsTaken(current.name, MilestoneMath.Link(l)) == true;
                HsUi.Set(levelText[l - 1], L("L" + l, l == 1 ? half : whole));
                HsUi.Set(levelNow[l - 1], have ? L("Taken") : y == null ? "" : L("Now", Percent(y.Deciding(l))));
                HsUi.Set(levelPoints[l - 1], points);
                state.Add($"level {l}: {levelText[l - 1].text}; {levelNow[l - 1].text}; {points}");
            }
            // the ship it all hangs on — once the second level is there and the third is not
            Line(holds, y != null && level == 2 && y.HoldsOn >= 0 && y.WithoutOne < y.Worst ? L("HoldsOn", NameOf(s, y.HoldsOn), Percent(y.WithoutOne)) : "", "holds");
            Line(why, y == null || s.Study.Reason == null ? "" : Why(s), "why");
            var own = none == null ? ShipsOf(current) : new List<CommShip>();
            int idle = own.Count(x => x.State != CommShipState.Works);
            Line(notCounted, idle > 0 ? L("NotCounted", idle, own.Count) : "", "not counted");
            Line(hint, none == null && taken < 3 && level < 3 && shot != null ? Hint() : "", "hint");
            Satellites(none == null ? s : null);
        }

        string Hint()
        {
            var b = shot.Scene.Bodies[shot.Bodies.IndexOf(current)];
            double from = SignalMath.HintAxis(b, N) - b.Radius;
            var strong = shot.Scene.Relays.Where(r => shot.Bodies[r.Body] == current).Select(r => r.Power).ToList();
            double power = strong.Count > 0 ? strong.Max() : shot.HintPower;
            double? top = power > 0 ? SignalMath.TopHeight(b, shot.Scene.PointPower, power, N.MinSignal) : null;
            double to = Math.Min(top ?? 0, b.Soi - b.Radius);
            return to > from ? L("Hint", Km(from), Km(to)) : L("HintFrom", Km(from));
        }

        string Why(Shown s)
        {
            var r = s.Study.Reason;
            var scene = s.Shot.Scene;
            var b = scene.Bodies[s.Study.Body];
            string hintKm = Km(SignalMath.HintAxis(b, N) - b.Radius);
            switch (r.Why)
            {
                case CommWhy.None: return "";
                case CommWhy.NoOwn: return L("WhyNoOwn");
                case CommWhy.TooFar:
                    bool top = ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.TrackingStation) >= 1;
                    return L(top ? "WhyTooFarTop" : "WhyTooFar", NameOf(s, r.Relay), Percent(r.Share));
                case CommWhy.OneGate: return L("WhyOneGate", NameOf(s, r.Relay));
                case CommWhy.Drift: return L("WhyDrift", Percent(r.Share), Percent(r.YearShare));
                case CommWhy.WeakAntenna: return r.Height == null ? L("WhyWeakNone", NameOf(s, r.Relay)) : L("WhyWeak", NameOf(s, r.Relay), Km(r.Height.Value), hintKm);
                case CommWhy.TooHigh: return L("WhyTooHigh", Km(r.Height ?? 0));
                case CommWhy.TooLow: return L("WhyTooLow", Km(r.Height ?? 0), hintKm);
                case CommWhy.FewSatellites: return L("WhyFew");
                default: throw new ArgumentOutOfRangeException(nameof(r.Why), r.Why, "a reason with no text");
            }
        }

        // ------------------------------------------------------------------ the satellites

        static string NameOf(Shown s, int relay) => NameOf(s.Shot, s.Shot.Ships.First(x => x.Relay == relay));

        /// <summary>The ship's name; one of several — with its body and height.</summary>
        static string NameOf(CommSnapshot shot, CommShip ship) =>
            shot.Ships.Count(x => x.Name == ship.Name) < 2 ? ship.Name : L("Named", ship.Name, BodyTitle(shot.Bodies[ship.Body]), Km(ship.Height));

        /// <summary>The ships as they are now — one that does not count is no part of the network's fingerprint, so its state would grow old in the count —, their shares of the year from the count.</summary>
        void Satellites(Shown s)
        {
            var ships = new List<CommShip>();
            var counted = new Dictionary<string, int>();
            if (s != null)
                foreach (var x in s.Shot.Ships)
                    if (x.Relay >= 0) counted[x.Id] = x.Relay;
            if (shot != null && current.pqsController != null && Counted(current))
                ships.AddRange(shot.Ships.Where(x => shot.Bodies[x.Body] == current || counted.TryGetValue(x.Id, out int r) && s.Study.Year.Participates[r])
                    .OrderBy(x => shot.Bodies[x.Body] == current ? 0 : 1).ThenBy(x => x.Name));
            HsUi.Show(satsHead, ships.Count > 0);
            rowShips.Clear();
            while (satRows.Count < ships.Count) satRows.Add(SatRow(satRows.Count));
            for (int i = 0; i < satRows.Count; i++)
            {
                HsUi.Show(satRows[i][0].transform.parent, i < ships.Count);
                if (i >= ships.Count) continue;
                rowShips.Add(ships[i].Id);
                string text = StateOf(ships[i], s?.Study.Year, counted.TryGetValue(ships[i].Id, out int relay) ? relay : -1, out bool bad);
                HsUi.Set(satRows[i][0], NameOf(shot, ships[i]), ships[i].Id == selected ? HsStyle.Wheat : HsStyle.Birch);
                HsUi.Set(satRows[i][1], text, bad ? HsStyle.Ember : HsStyle.Birch);
                state.Add($"satellite {i}: {satRows[i][0].text}: {text}");
            }
        }

        TextMeshProUGUI[] SatRow(int index)
        {
            var row = new HsRow(sats, index % 2 == 1, -1);
            var name = HsUi.Text(row.T, "", HsStyle.SizeLabel, HsStyle.Birch, false, TextAlignmentOptions.MidlineLeft, NameWidth, true);
            var text = HsUi.Text(row.T, "", HsStyle.SizeLabel, HsStyle.Birch, false, TextAlignmentOptions.MidlineLeft, -1, true);
            row.T.GetComponent<Image>().raycastTarget = true;
            row.T.gameObject.AddComponent<HsClick>().Click = () => Select(index);
            return new[] { name, text };
        }

        void Select(int index)
        {
            if (index >= rowShips.Count) return;
            selected = selected == rowShips[index] ? null : rowShips[index];
            painted = null;
            ColonyWindow.Poke();
        }

        /// <summary>What is with a ship: the first that fits (СВЗ-5).</summary>
        /// <param name="counted">Its index among the relays of the count; −1 — it was not one of them yet.</param>
        string StateOf(CommShip ship, CommResult year, int counted, out bool bad)
        {
            bad = true;
            switch (ship.State)
            {
                case CommShipState.NotInOrbit: return L("StOrbit");
                case CommShipState.NoPower: return L("StNoPower");
                case CommShipState.Folded: return L("StFolded");
                case CommShipState.Broken: return L("StBroken");
                case CommShipState.Unread: return ColonyWindow.L("LineFailed");
            }
            bad = false;
            if (year == null || counted < 0) return L("Counting");
            bad = true;
            double link = year.LinkShare[counted], range = year.RangeShare[counted], leaves = year.Leaves[counted];
            if (!double.IsInfinity(leaves)) return L("StLeaves", Num(Math.Max(0, Math.Floor((leaves - Planetarium.GetUniversalTime()) / Routes.Fleets.DaySeconds))));
            if (link <= 0) return L(range <= 0 ? "StTooFar" : "StHidden");
            var relay = shot.Scene.Relays[ship.Relay];
            var b = shot.Scene.Bodies[ship.Body];
            // the height is for the places of its own body only: a relay in between is heard by other satellites
            if (relay.Orbit != null && shot.Bodies[ship.Body] == current)
            {
                double? top = SignalMath.TopHeight(b, shot.Scene.PointPower, relay.Power, N.MinSignal);
                if (top == null || relay.Orbit.Apoapsis - b.Radius > top.Value)
                    return top == null || top.Value < SignalMath.HintAxis(b, N) - b.Radius ? L("StWeakAntenna") : L("StHigh", Km(top.Value));
            }
            if (range < 1) return L("StWeak", Percent(Math.Max(0.001, 1 - range)));
            bad = false;
            return L("StWorks", Percent(link));
        }

        // ------------------------------------------------------------------ MCP

        public override string McpState() => string.Join("\n", state.ToArray()) + $"\ncounting {running != null}, map {nearest.Done}, shown of {string.Join(" ", done.Keys.ToArray())}";

        public override string McpPress(string what, string arg)
        {
            if (what == "body")
            {
                var b = Bodies().FirstOrDefault(x => x.name == arg);
                if (b == null) return "no such body in the list: " + string.Join(", ", Bodies().Select(x => x.name).ToArray());
                Pick(b);
                return null;
            }
            if (what == "sat" && int.TryParse(arg, out int i) && i >= 0 && i < rowShips.Count)
            {
                Select(i);
                return null;
            }
            return "body <name>, sat <number of the row>";
        }
    }

    /// <summary>Which of the places counted is the nearest to each texel of a map of a whole body: the same for all bodies, found once, in portions.</summary>
    internal sealed class CommNearest
    {
        const int W = RoadGroundMap.W, H = RoadGroundMap.H;
        public readonly int[] Of = new int[W * H];
        int _next;
        float[] _at;
        public bool Done => _next >= W * H;

        public void Step(CommVec[] places, double ms)
        {
            if (_at == null)
            {
                _at = new float[places.Length * 3];
                for (int p = 0; p < places.Length; p++)
                {
                    _at[p * 3] = (float)places[p].X;
                    _at[p * 3 + 1] = (float)places[p].Y;
                    _at[p * 3 + 2] = (float)places[p].Z;
                }
            }
            var watch = Stopwatch.StartNew();
            while (!Done)
            {
                var d = CommVec.Of(((_next / W) + 0.5) / H * 180 - 90, ((_next % W) + 0.5) / W * 360 - 180);
                float x = (float)d.X, y = (float)d.Y, z = (float)d.Z, best = -2;
                for (int p = 0; p < _at.Length; p += 3)
                {
                    float dot = x * _at[p] + y * _at[p + 1] + z * _at[p + 2];
                    if (dot <= best) continue;
                    best = dot;
                    Of[_next] = p / 3;
                }
                if (++_next % 64 == 0 && watch.Elapsed.TotalMilliseconds >= ms) return;
            }
        }
    }
}
