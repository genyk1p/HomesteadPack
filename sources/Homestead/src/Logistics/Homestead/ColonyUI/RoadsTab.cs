using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Bases;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Roads;
using Homestead.Roads.Core;
using Homestead.UI;
using Homestead.Yard;
using KSP.Localization;
using KSP.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Дороги» of the colonies window, in flight and in the tracking station (todo/roads-tz.md, ДО-6; rules ТС40, ТС41): the map of a body by its heights with its bases and the
    /// ways between them, the ships' routes and the power lines under them; below it — what is picked:
    ///   nothing — the networks of the body (yards, t·km taken and given, «кто занял») and their ways;
    ///   a base — its yard and post, its hauls, «Соединить», «Отправить груз» (the window «Перевозки»);
    ///   a way — what goes over it, «Снять»; one being built — its materials and flows, «Отменить»; one left half-way — «Достроить»;
    ///   a plan — «Соединить» a base with another: the way is looked for over the ground (Roads/Core/RoadPath, a few milliseconds a frame), the player's points by clicks, the days, shifts and
    ///   materials, the flows, «Строить».
    /// The setting «Дороги» off — a line instead (ТС44). The panel is built anew when its set of rows changes, else its texts are written over twice a second.
    /// </summary>
    public class RoadsTab : ColonyTab
    {
        const float MapW = RoadCanvas.W, MapH = RoadCanvas.H, NameWidth = 300, NumberWidth = 110, ButtonWidth = 130, WideButton = 190, PickWidth = 230, FieldWidth = 80, UnitWidth = 46;
        /// <summary>How near a click must be to a base or a point of the plan, to a way, px of the map.</summary>
        const float NearBase = 12, NearWay = 7;
        const int MostVia = 3;

        static bool Ru => ColonyWindow.Ru;
        static string L(string key, params object[] args) => RoadBuilds.L(key, args);
        static string N(double v, int d = 0) => RoadBuilds.N(v, d);
        static string Base(string body, string biome) => RoadBuilds.Base(body, biome);

        TextMeshProUGUI none, under;
        HsButton bodyButton;
        RectTransform top, mapRect, panel;
        RawImage map;
        readonly RoadCanvas canvas = new RoadCanvas();
        /// <summary>The names of the bases, each over a dark copy of itself: read on any ground.</summary>
        readonly List<TextMeshProUGUI> labels = new List<TextMeshProUGUI>(), shades = new List<TextMeshProUGUI>();
        readonly List<Action> refreshers = new List<Action>();
        readonly Dictionary<string, HsField> fields = new Dictionary<string, HsField>(StringComparer.Ordinal);
        readonly Dictionary<HsField, string> written = new Dictionary<HsField, string>();
        readonly List<string> state = new List<string>();
        string signature, painted;
        float paintAt;
        /// <summary>The body of the plan, and of the way just ordered: the tab stays with it, wherever the ship or the camera goes (null — none).</summary>
        string planBody;
        /// <summary>The body the picks below were made on.</summary>
        string picksOf;
        /// <summary>The body shown, as the last refresh found it.</summary>
        CelestialBody current;
        PopupDialog dialog;

        /// <summary>The player's picks: the body (null — the one flown at or looked at, if it has bases), the view, a base or a way.</summary>
        string pickedBody, viewOf, selBase;
        GroundView view;
        int selPiece;
        bool who;
        /// <summary>The haul whose way the map lights up (0 — none).</summary>
        int shownHaul;
        static bool showRoutes = HsPrefs.Get("roads.routes")?.tab != 2, showLines = HsPrefs.Get("roads.lines")?.tab != 2;

        // the plan
        bool planning;
        string planA, planB, planBuilder;
        WayKind planKind;
        readonly List<double[]> via = new List<double[]>();
        RoadPath path;
        RoadPiece unfinished;
        RoadBuilds.Plan plan;
        float planAt = -100;
        /// <summary>The flows the player typed into the plan, as text by material: they outlive the rows built anew; none — «Авто».</summary>
        readonly Dictionary<string, string> typedFlows = new Dictionary<string, string>(StringComparer.Ordinal);

        public override string Id => "roads";
        public override string Name => L("Tab");

        // ------------------------------------------------------------------ what there is

        sealed class Spot
        {
            public string Biome, Title;
            public double Lat, Lon;
            public IDepot Depot;
        }

        /// <summary>The founded bases of the body with a place on the ground.</summary>
        static List<Spot> Spots(string body)
        {
            var list = new List<Spot>();
            foreach (var d in Routes.Fleets.Registry?.GetDepots() ?? Enumerable.Empty<IDepot>())
                if (d.Body == body && d.IsEstablished && PowerLines.PointOf(body, d.Biome, out double lat, out double lon))
                    list.Add(new Spot { Biome = d.Biome, Title = Base(body, d.Biome), Lat = lat, Lon = lon, Depot = d });
            return list.OrderBy(s => s.Title, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>The bodies with a base on the ground, in the game's order.</summary>
        static List<CelestialBody> Bodies()
        {
            var with = new HashSet<string>((Routes.Fleets.Registry?.GetDepots() ?? Enumerable.Empty<IDepot>())
                .Where(d => d.IsEstablished && PowerLines.PointOf(d.Body, d.Biome, out _, out _)).Select(d => d.Body), StringComparer.Ordinal);
            return (FlightGlobals.Bodies ?? new List<CelestialBody>()).Where(b => b != null && with.Contains(b.name)).ToList();
        }

        CelestialBody Body()
        {
            var bodies = Bodies();
            var picked = bodies.FirstOrDefault(b => b.name == (planBody ?? pickedBody));
            if (picked != null) return picked;
            CelestialBody near = null;
            if (HighLogic.LoadedScene == GameScenes.FLIGHT) near = FlightGlobals.ActiveVessel?.mainBody;
            else if (PlanetariumCamera.fetch?.target is MapObject target && target != null) near = target.celestialBody ?? target.vessel?.mainBody;
            // the tracking station looks at the home world by itself: that is no pick of the player's
            if (near != null && bodies.Contains(near) && (!near.isHomeWorld || HighLogic.LoadedScene == GameScenes.FLIGHT || RoadNets.Has(near.name))) return near;
            // where there are ways already, then where there is something to join
            return bodies.FirstOrDefault(b => RoadNets.Has(b.name)) ?? bodies.OrderByDescending(b => b.isHomeWorld ? 0 : Spots(b.name).Count).FirstOrDefault();
        }

        static string BodyTitle(CelestialBody b) => b.displayName.LocalizeRemoveGender();

        // ------------------------------------------------------------------ building

        public override void Build(Transform body)
        {
            var t = Section(body);
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            top = (RectTransform)HsUi.Vertical(t, "top", 0).transform;
            HsUi.Layout(top, -1, -1, 1);
            var pick = HsUi.Horizontal(top, "pick", HsStyle.Step);
            bodyButton = HsButton.Create(pick.transform, "", PickBody, false, PickWidth - 60);
            HsButton.Create(pick.transform, L("ZoomIn"), () => Zoom(1), false, 34).SetTip(L("ZoomTip"));
            HsButton.Create(pick.transform, L("ZoomOut"), () => Zoom(-1), false, 34);
            HsButton.Create(pick.transform, L("ToBases"), () => { viewOf = null; RefreshNow(); }, false, 80);
            HsUi.Layout(HsToggle.Create(pick.transform, L("ShowRoutes"), () => showRoutes, on => { showRoutes = on; HsPrefs.Set("roads.routes", 0, 0, on ? 1 : 2); painted = null; }), 170, HsStyle.RowHeight, 0);
            HsUi.Layout(HsToggle.Create(pick.transform, L("ShowLines"), () => showLines, on => { showLines = on; HsPrefs.Set("roads.lines", 0, 0, on ? 1 : 2); painted = null; }), 90, HsStyle.RowHeight, 0);
            HsUi.Gap(top, HsStyle.Step);
            var node = HsUi.Node(top, "map");
            node.gameObject.AddComponent<CanvasRenderer>();
            map = node.gameObject.AddComponent<RawImage>();
            map.raycastTarget = true;
            HsUi.Layout(map, MapW, MapH);
            mapRect = node;
            node.gameObject.AddComponent<RoadMapClick>().Tab = this;
            node.gameObject.AddComponent<RectMask2D>();   // the names of the bases do not leave the map
            under = HsUi.Text(top, "", HsStyle.SizeNote, HsStyle.Lichen);
            HsUi.Gap(top, HsStyle.Step);
            panel = (RectTransform)HsUi.Vertical(t, "panel", 0).transform;
            HsUi.Layout(panel, -1, -1, 1);
        }

        void PickBody()
        {
            var bodies = Bodies();
            var now = Body();
            HsDropdown.Open((RectTransform)bodyButton.transform, bodies.Select(b => new HsDropdown.Item { Text = BodyTitle(b), Note = L("BodyBases", Spots(b.name).Count), Current = b == now }).ToList(), i =>
            {
                pickedBody = bodies[i].name;
                Deselect();
                RefreshNow();
            });
        }

        void RefreshNow() => ColonyWindow.Poke();

        void Deselect()
        {
            planning = false;
            planBody = null;
            selBase = null;
            selPiece = 0;
            who = false;
            path = null;
            plan = null;
            unfinished = null;
            via.Clear();
            typedFlows.Clear();
            shownHaul = 0;
        }

        void Zoom(int by, double? lat = null, double? lon = null)
        {
            var body = Body();
            if (body == null || view == null) return;
            int zoom = Mathf.Clamp(view.Zoom + by, 0, GroundView.MaxZoom(view.RadiusKm));
            var to = view.Copy();
            if (view.Zoom == 0 && zoom > 0 && lat == null)
            {
                // from the whole body — to what is picked, else to the bases, not to 0, 0
                var spots = Spots(body.name).Where(s => s.Biome == selBase || planning && (s.Biome == planA || s.Biome == planB) || RoadsScenario.Piece(selPiece)?.Touches(s.Biome) == true).ToList();
                if (spots.Count == 0) spots = Cluster(body.name);
                var around = GroundView.Around(view.RadiusKm, spots.Select(s => new[] { s.Lat, s.Lon }).ToList(), 1);
                to.Lat = around.Zoom > 0 ? around.Lat : spots.Count > 0 ? spots[0].Lat : 0;
                to.Lon = around.Zoom > 0 ? around.Lon : spots.Count > 0 ? spots[0].Lon : 0;
            }
            to.Zoom = zoom;
            if (lat != null)
            {
                to.Lat = lat.Value;
                to.Lon = lon.Value;
            }
            view = to;
            painted = null;
        }

        /// <summary>The map is dragged, px from where the drag began: the picture as it is moves with the pointer, the ground of the new view is counted once it is let go.</summary>
        internal void Drag(Vector2 by, bool done)
        {
            if (done) EndDrag();
            if (view == null || view.Zoom == 0) return;
            dragged = !done;
            if (!done) map.uvRect = new Rect(-by.x / MapW, -by.y / MapH, 1, 1);
            if (!done)
            {
                foreach (var t in labels.Concat(shades)) HsUi.Show(t, false);
                return;
            }
            view.At(0.5 - by.x / MapW, 0.5 - by.y / MapH, out double lat, out double lon);
            view = view.Copy();
            view.Lat = Math.Max(-90, Math.Min(90, lat));
            view.Lon = lon;
            painted = null;
        }

        bool dragged;

        /// <summary>The picture back in its place, drawn anew: the drag is over, or it was cut short (another tab, the window closed).</summary>
        internal void EndDrag()
        {
            dragged = false;
            painted = null;
            if (map != null) map.uvRect = new Rect(0, 0, 1, 1);
        }

        internal void Wheel(float by, Vector2 local)
        {
            if (view == null || dragged) return;   // the shift is of this view
            // closer — to what is under the pointer; the first step out of the whole body too
            if (by > 0 && view.Zoom < GroundView.MaxZoom(view.RadiusKm))
            {
                // what is under the pointer stays there
                At(local, out double u, out double v);
                view.At((u + 0.5) / 2, (v + 0.5) / 2, out double lat, out double lon);
                Zoom(1, lat, lon);
            }
            else if (by < 0 && view.Zoom > 1)
            {
                At(local, out double u, out double v);
                view.At(1 - u, 1 - v, out double lat, out double lon);
                Zoom(-1, lat, lon);
            }
            else if (by < 0) Zoom(-1);
        }

        bool At(Vector2 local, out double u, out double v)
        {
            var r = mapRect.rect;
            u = (local.x - r.xMin) / r.width;
            v = (local.y - r.yMin) / r.height;
            return u >= 0 && u <= 1 && v >= 0 && v <= 1;
        }

        internal RectTransform MapRect => mapRect;

        // ------------------------------------------------------------------ clicks

        internal void Click(Vector2 local)
        {
            if (At(local, out double u, out double v)) ClickAt(u, v);
        }

        void ClickAt(double u, double v)
        {
            var body = Body();
            if (body == null || view == null) return;
            double Far(double lat, double lon) => view.Place(lat, lon, out double a, out double b) ? Math.Sqrt((a - u) * (a - u) * MapW * MapW + (b - v) * (b - v) * MapH * MapH) : double.MaxValue;
            var spot = Spots(body.name).OrderBy(s => Far(s.Lat, s.Lon)).FirstOrDefault();
            if (spot != null && Far(spot.Lat, spot.Lon) > NearBase) spot = null;
            if (planning && unfinished == null)
            {
                if (spot != null)
                {
                    if (spot.Biome != planA) SetEnd(body, spot.Biome);
                }
                else if (planB != null)
                {
                    int at = via.FindIndex(p => Far(p[0], p[1]) <= NearBase);
                    if (at >= 0) via.RemoveAt(at);
                    else if (via.Count >= MostVia)
                    {
                        Messenger.DisplayMessage(L("ViaMost", MostVia));
                        return;
                    }
                    else
                    {
                        view.At(u, v, out double lat, out double lon);
                        via.Add(new[] { lat, lon });
                        // the points in the order they are passed from the first base
                        if (PowerLines.PointOf(body.name, planA, out double la, out double lo))
                            via.Sort((x, y) => Bases.Core.BaseGeometry.SurfaceDistance(la, lo, x[0], x[1], body.Radius).CompareTo(Bases.Core.BaseGeometry.SurfaceDistance(la, lo, y[0], y[1], body.Radius)));
                    }
                    Search(body);
                }
                RefreshNow();
                return;
            }
            if (planning) return;
            who = false;
            shownHaul = 0;
            selPiece = 0;
            selBase = spot?.Biome;
            if (spot == null)
            {
                double best = NearWay;
                foreach (var p in RoadsScenario.Pieces.Where(p => p.Body == body.name))
                    foreach (var q in Dense(Track(p)))
                    {
                        double far = Far(q[0], q[1]);
                        if (far >= best) continue;
                        best = far;
                        selPiece = p.Id;
                    }
            }
            RefreshNow();
        }

        /// <summary>The track with places between its points: a click between two far points finds it.</summary>
        static IEnumerable<double[]> Dense(List<double[]> track)
        {
            for (int i = 1; i < track.Count; i++)
                foreach (var p in RoadCanvas.Arc(track[i - 1][0], track[i - 1][1], track[i][0], track[i][1], 12)) yield return p;
        }

        // ------------------------------------------------------------------ the plan

        void Connect(CelestialBody body, string from)
        {
            Deselect();
            planBody = body.name;
            planning = true;
            planA = planBuilder = from;
            planB = null;
            planKind = RoadSites.Rules?.Allowed(WayKind.Road, body.GeeASL) == true ? WayKind.Road : WayKind.Line;
            var net = RoadNets.Of(body.name);
            // a network with ropeway yards only leads ropeways
            if (net != null && planKind == WayKind.Road && net.Have(WayKind.Road, from) <= 0 && net.Have(WayKind.Line, from) > 0) planKind = WayKind.Line;
        }

        void SetEnd(CelestialBody body, string to)
        {
            planB = to;
            via.Clear();
            typedFlows.Clear();
            planBuilder = Builders(body).FirstOrDefault() ?? planA;
            var ends = Spots(body.name).Where(s => s.Biome == planA || s.Biome == planB).ToList();
            if (!ends.All(InView)) Look(body, ends);
            Search(body);
        }

        /// <summary>ТС9: the bases that may build it — a yard of the kind in their network, joined with an end; those with brigades first, then the ends.</summary>
        List<string> Builders(CelestialBody body)
        {
            var net = RoadNets.Of(body.name);
            if (net == null || planB == null) return new List<string>();
            return Spots(body.name).Select(s => s.Biome).Where(b => net.Have(planKind, b) > 0 && net.Component(b) is HashSet<string> near && (near.Contains(planA) || near.Contains(planB)))
                .OrderByDescending(b => Brigades.CpHere(body.name, b) > 0).ThenByDescending(b => b == planA).ThenByDescending(b => b == planB).ToList();
        }

        void Search(CelestialBody body)
        {
            plan = null;
            path = null;
            planAt = -100;
            if (unfinished != null || planB == null || RoadSites.Rules == null) return;
            // the reasons that need no way first: a search for nothing
            if (RoadBuilds.Closed(body.name, planBuilder, planA, planB, planKind, false) != null) return;
            PowerLines.PointOf(body.name, planA, out double la, out double lo);
            PowerLines.PointOf(body.name, planB, out double lb, out double lob);
            var points = new List<double[]> { new[] { la, lo } };
            points.AddRange(via);
            points.Add(new[] { lb, lob });
            path = new RoadPath(RoadSites.Rules, planKind, RoadSites.Ground(body), points);
        }

        void Finish(CelestialBody body, RoadPiece p)
        {
            Deselect();
            planBody = body.name;
            planning = true;
            unfinished = p;
            planA = p.A;
            planB = p.B;
            planKind = p.Kind;
            planBuilder = Builders(body).FirstOrDefault() ?? planA;
        }

        static int StepsOf(string name, string text) =>
            YardWindow.Steps(long.TryParse(UI.Core.GroupedInput.Digits(text), NumberStyles.Integer, CultureInfo.InvariantCulture, out long kg) ? kg : 0, YardWindow.StepKg(name));

        /// <summary>The plan of the order as it stands: the materials the player typed no flow for go as «Авто» gives them now.</summary>
        RoadBuilds.Plan Planned(CelestialBody body)
        {
            var auto = RoadBuilds.Check(body.name, planBuilder, planA, planB, planKind, path, via, unfinished, null);
            if (typedFlows.Count == 0 || auto.Reserve == null) return auto;
            var flows = new Dictionary<string, int>(auto.Reserve, StringComparer.Ordinal);
            foreach (string name in auto.Reserve.Keys)
                if (typedFlows.TryGetValue(name, out string text)) flows[name] = StepsOf(name, text);
            return RoadBuilds.Check(body.name, planBuilder, planA, planB, planKind, path, via, unfinished, flows);
        }

        void Check(CelestialBody body, bool now)
        {
            if (!planning || planB == null || !now && Time.realtimeSinceStartup - planAt < 1) return;
            planAt = Time.realtimeSinceStartup;
            if (path != null && !path.Done) return;
            plan = path == null && unfinished == null
                ? new RoadBuilds.Plan { Body = body.name, A = planA, B = planB, Builder = planBuilder, Kind = planKind,
                                        Refusal = RoadBuilds.Closed(body.name, planBuilder, planA, planB, planKind, false) ?? L("Searching") }
                : Planned(body);
            // what closed it is gone (a yard is up): look for the way now
            if (path == null && unfinished == null && RoadBuilds.Closed(body.name, planBuilder, planA, planB, planKind, false) == null) Search(body);
        }

        void BuildIt(CelestialBody body)
        {
            Check(body, true);
            if (plan == null) return;
            string said = RoadBuilds.Queue(plan, out var job);
            Messenger.DisplayMessage(said);
            if (job != null)
            {
                int id = job.Way.PieceId;
                Deselect();
                planBody = body.name;
                selPiece = id;
            }
            RefreshNow();
        }

        // ------------------------------------------------------------------ every frame

        public override void Tick()
        {
            var body = current;
            if (!RoadSites.On || !RoadsScenario.IsLoaded || body == null) return;
            See(body);
            double ms = Prospect.VeinMaps.Settings.FrameMs;
            bool due = Time.realtimeSinceStartup >= paintAt, searching = planning && path != null && !path.Done;
            // the way first: the player waits for it
            if (searching && path.Step(ms))
            {
                Check(body, true);
                painted = null;
            }
            if (dragged) return;   // the picture is moved as it is
            var ground = RoadGroundMap.Of(body, view);
            if (!ground.Done)
            {
                if (!searching) ground.Step(ms);
                if (due) painted = null;
            }
            else if (ground.LookAgain()) painted = null;
            // what the picture is made of is looked at a few times a second, a press — at once
            if (painted == null || due)
            {
                paintAt = Time.realtimeSinceStartup + 0.25f;
                Paint(body, ground);
            }
            Hover(body, ground);
        }

        void See(CelestialBody body)
        {
            if (view != null && viewOf == body.name) return;
            viewOf = body.name;
            Look(body, Cluster(body.name));
        }

        void Look(CelestialBody body, IEnumerable<Spot> spots)
        {
            double radius = body.Radius / 1000;
            view = GroundView.Around(radius, spots.Select(s => new[] { s.Lat, s.Lon }).ToList(), Math.Max(1, GroundView.MaxZoom(radius) - 2));
            painted = null;
        }

        /// <summary>The bases to look at first: those the ways join; no ways — the base with the most others within a way's reach, and these.</summary>
        static List<Spot> Cluster(string body)
        {
            var spots = Spots(body);
            var joined = spots.Where(s => RoadsScenario.Pieces.Any(p => p.Body == body && p.Touches(s.Biome))).ToList();
            if (joined.Count > 0 || spots.Count == 0) return joined;
            double reach = RoadSites.Rules?.PieceKm ?? 500;
            List<Spot> Near(Spot s) => spots.Where(x => x == s || PowerLines.Way(body, s.Biome, x.Biome) <= reach).ToList();
            return spots.Select(Near).OrderByDescending(n => n.Count).First();
        }

        bool InView(Spot s) => view != null && view.Place(s.Lat, s.Lon, out double u, out double v) && u > 0.03 && u < 0.97 && v > 0.03 && v < 0.97;

        void Hover(CelestialBody body, RoadGroundMap ground)
        {
            var cam = UIMasterController.Instance != null ? UIMasterController.Instance.uiCamera : null;
            string text = L("MapHint");
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(mapRect, Input.mousePosition, cam, out var local) && At(local, out double u, out double v) && ground.Done)
            {
                view.At(u, v, out double lat, out double lon);
                double h = ground.HeightAt(u, v, out bool seen);
                string at = L("At", N(Math.Abs(lat), 1) + "° " + (lat >= 0 ? "N" : "S"), N(Math.Abs(lon), 1) + "° " + (lon >= 0 ? "E" : "W"));
                text = at + ", " + (!seen ? L("AtUnknown") : body.ocean && h < 0 ? L("AtSea") : L("AtHeight", N(h)));
            }
            HsUi.Set(under, text);
        }

        // ------------------------------------------------------------------ the picture

        /// <summary>How full the busier side of the way is, 0–1.</summary>
        static double Full(RoadNet net, RoadPiece p)
        {
            var n = net?.Piece(p.Id);
            return n == null ? 0 : Math.Min(1, Math.Max(net.SideKg(n, true), net.SideKg(n, false)) / (RoadSites.Rules.CapOf(p.Kind, p.Km, p.Lanes) * 1000));
        }

        static Color Load(RoadNet net, RoadPiece p) => Color.Lerp(HsStyle.MapFree, HsStyle.MapFull, (float)Full(net, p));

        /// <summary>Its track; one that did not read — straight from base to base.</summary>
        static List<double[]> Track(RoadPiece p) =>
            p.Path.Count > 1 || !PowerLines.PointOf(p.Body, p.A, out double a, out double b) || !PowerLines.PointOf(p.Body, p.B, out double c, out double d) ? p.Path : RoadCanvas.Arc(a, b, c, d);

        static bool HasYard(IDepot depot) => RoadRules.Kinds.Any(k => RoadNets.Given(depot, k) > 0);

        void Paint(CelestialBody body, RoadGroundMap ground)
        {
            var net = RoadNets.Of(body.name);
            var pieces = RoadsScenario.Pieces.Where(p => p.Body == body.name).ToList();
            var spots = Spots(body.name);
            string sig = FormattableString.Invariant($"{body.name}|{view.Zoom}|{view.Lat:F5}|{view.Lon:F5}|{selBase}|{selPiece}|{planning}|{planA}|{planB}|{(path != null && path.Done ? 1 : 0)}|{via.Count}|{showRoutes}|{showLines}|")
                         + string.Join(",", pieces.Select(p => FormattableString.Invariant($"{p.Id}:{p.Ready}:{p.Lanes}:{RoadBuilds.ShareOf(p):F2}:{Full(net, p):F2}")).ToArray()) + "|" + (RoadsScenario.Hauls.FirstOrDefault(h => h.Id == shownHaul) is RoadHaul onMap ? NetStep.Write(onMap.Way) : "") + "|"
                         + string.Join(",", spots.Select(s => s.Biome + (HasYard(s.Depot) ? "y" : "") + (RoadPosts.Of(body.name, s.Biome) != null ? "p" : "")).ToArray()) + "|"
                         + (showLines ? ConstructionScenario.AllLines.Count(l => l.Body == body.name) : 0) + "|"
                         + (showRoutes ? string.Join(",", ShipRoutes(body.name).Select(r => r.Key.CargoKg.ToString("F0", CultureInfo.InvariantCulture)).ToArray()) : "");
            if (painted == sig) return;
            painted = sig;
            canvas.Ground(ground.Colours());
            if (showRoutes)
                foreach (var r in ShipRoutes(body.name))
                    canvas.Line(view, RoadCanvas.Arc(r.Value[0], r.Value[1], r.Value[2], r.Value[3]), 1,
                                Color.Lerp(HsStyle.MapRoute, HsStyle.MapFull, r.Key.Payload > 0 ? (float)Math.Min(1, r.Key.CargoKg / r.Key.Payload) : 0), 5);
            if (showLines)
                foreach (var l in ConstructionScenario.AllLines.Where(l => l.Body == body.name))
                    if (PowerLines.PointOf(body.name, l.A, out double a1, out double a2) && PowerLines.PointOf(body.name, l.B, out double b1, out double b2))
                        canvas.Line(view, RoadCanvas.Arc(a1, a2, b1, b2), 1, HsStyle.MapPower);
            var haul = RoadsScenario.Hauls.FirstOrDefault(h => h.Id == shownHaul);
            foreach (var p in pieces.OrderBy(p => p.Id == selPiece))
            {
                float width = (p.Kind == WayKind.Road ? 3 : 2) + Math.Min(2, p.Lanes - 1);
                bool lit = p.Id == selPiece || haul != null && haul.Way.Any(s => s.Piece == p.Id);
                var track = Track(p);
                canvas.Line(view, track, width + (lit ? 4 : 2), lit ? HsStyle.Wheat : HsStyle.MapEdge);
                canvas.Line(view, track, width, p.Ready ? Load(net, p) : HsStyle.MapBuilding, p.Ready ? 0 : 6);
                foreach (var d in p.Digs)
                {
                    if (view.Place(d.Lat1, d.Lon1, out double u1, out double v1)) canvas.Dot(u1, v1, 2, d.Tunnel ? HsStyle.MapEdge : HsStyle.MapSea);
                    if (view.Place(d.Lat2, d.Lon2, out double u2, out double v2)) canvas.Dot(u2, v2, 2, d.Tunnel ? HsStyle.MapEdge : HsStyle.MapSea);
                }
            }
            if (planning)
            {
                if (path != null && path.Verdict == PathVerdict.Ok) canvas.Line(view, path.Track, 3, HsStyle.MapPlan);
                // too long: about here a base is needed
                if (path?.Verdict == PathVerdict.TooLong && path.Where != null && view.Place(path.Where[0], path.Where[1], out double wu, out double wv))
                {
                    canvas.Ring(wu, wv, 9, HsStyle.MapFull);
                    canvas.Dot(wu, wv, 2, HsStyle.MapFull);
                }
                foreach (var p in via)
                    if (view.Place(p[0], p[1], out double u, out double v))
                    {
                        canvas.Dot(u, v, 5, HsStyle.MapEdge);
                        canvas.Dot(u, v, 3.5f, HsStyle.MapPlan);
                    }
            }
            foreach (var s in spots)
            {
                if (!view.Place(s.Lat, s.Lon, out double u, out double v)) continue;
                bool chosen = s.Biome == selBase || planning && (s.Biome == planA || s.Biome == planB);
                canvas.Dot(u, v, chosen ? 8 : 6.5f, chosen ? HsStyle.MapPlan : HsStyle.MapEdge);
                canvas.Dot(u, v, 5, HasYard(s.Depot) ? HsStyle.MapYard : HsStyle.MapBase);
                if (RoadPosts.Of(body.name, s.Biome) != null) canvas.Dot(u, v, 2, HsStyle.MapEdge);
            }
            canvas.Show();
            map.texture = canvas.Texture;
            Labels(spots);
        }

        TextMeshProUGUI Label(Color c)
        {
            var t = HsUi.Text(mapRect, "", HsStyle.SizeLabel, c, true, TextAlignmentOptions.Left, -1, false);
            t.raycastTarget = false;
            var rt = (RectTransform)t.transform;
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.sizeDelta = new Vector2(200, 16);
            return t;
        }

        void Labels(List<Spot> spots)
        {
            var taken = new List<Vector2>();
            for (int i = 0; i < Math.Max(spots.Count, labels.Count); i++)
            {
                if (i >= labels.Count)
                {
                    shades.Add(Label(HsStyle.MapEdge));
                    labels.Add(Label(HsStyle.Birch));
                }
                double u = 0, v = 0;
                bool on = i < spots.Count && view.Place(spots[i].Lat, spots[i].Lon, out u, out v) && u > 0 && u < 1 && v > 0 && v < 1;
                bool left = u > 0.8;
                // two bases side by side: the second name goes under the first
                var place = new Vector2((float)u * MapW + (left ? -10 : 10), (float)v * MapH + 1);
                while (on && taken.Any(p => Math.Abs(p.x - place.x) < 110 && Math.Abs(p.y - place.y) < 12)) place.y -= 13;
                if (on) taken.Add(place);
                foreach (var t in new[] { shades[i], labels[i] })
                {
                    HsUi.Show(t, on);
                    if (!on) continue;
                    HsUi.Set(t, spots[i].Title);
                    var at = (RectTransform)t.transform;
                    at.pivot = new Vector2(left ? 1 : 0, 0.5f);
                    t.alignment = left ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
                    var keep = t.GetComponent<HsKeepAlign>();
                    if (keep != null) keep.Align = t.alignment;   // else the text goes back to the left when the tab is shown again
                    float off = t == labels[i] ? 0 : 1;
                    at.anchoredPosition = place + new Vector2(off, -off);
                }
            }
        }

        /// <summary>The cargo routes of ships between two bases of the body, each pair once: the ends' places.</summary>
        static List<KeyValuePair<Route, double[]>> ShipRoutes(string body)
        {
            var list = new List<KeyValuePair<Route, double[]>>();
            foreach (var r in (Routes.Fleets.Registry?.GetRoutes() ?? new List<IRoute>()).OfType<Route>())
                if (r.OriginBody == body && r.DestinationBody == body && !list.Any(x => x.Key.OriginBiome == r.DestinationBiome && x.Key.DestinationBiome == r.OriginBiome)
                    && PowerLines.PointOf(body, r.OriginBiome, out double a, out double b) && PowerLines.PointOf(body, r.DestinationBiome, out double c, out double d))
                    list.Add(new KeyValuePair<Route, double[]>(r, new[] { a, b, c, d }));
            return list;
        }

        // ------------------------------------------------------------------ refresh

        public override bool Refresh()
        {
            state.Clear();
            var body = Body();
            string why = !RoadSites.On ? L("Off") : !RoadsScenario.IsLoaded || !ConstructionScenario.IsLoaded || Routes.Fleets.Registry == null ? Localizer.Format("#LOC_Homestead_Store_TabNotLoaded")
                : RoadSites.Rules == null ? L("NoRules") : body == null ? L("NoBases") : null;
            HsUi.Set(none, why ?? "");
            bool shown = why == null, changed = top.gameObject.activeSelf != shown;
            HsUi.Show(none, !shown);
            HsUi.Show(top, shown);
            HsUi.Show(panel, shown);
            if (!shown)
            {
                state.Add("none: " + why);
                signature = null;
                current = null;
                return changed;
            }
            // another body by itself (the ship flown, the one the map looks at): the picks were of the other one, and bases of two bodies have the same names
            if (picksOf != null && picksOf != body.name) Deselect();
            picksOf = body.name;
            current = body;
            See(body);
            bodyButton.SetText(BodyTitle(body));
            state.Add($"body: {body.name}, zoom {view.Zoom}, centre {N(view.Lat, 1)} {N(view.Lon, 1)}, base {selBase ?? "-"}, way {selPiece}, planning {planning} {planA} - {planB} by {planBuilder} {RoadRules.IdOf(planKind)}, via {via.Count}");
            // what was picked may be gone
            if (shownHaul != 0 && !RoadsScenario.Hauls.Any(h => h.Id == shownHaul && h.Body == body.name)) shownHaul = 0;
            if (selPiece != 0 && RoadsScenario.Piece(selPiece)?.Body != body.name) selPiece = 0;
            if (selBase != null && !Spots(body.name).Any(s => s.Biome == selBase)) selBase = null;
            if (planning && (!Spots(body.name).Any(s => s.Biome == planA) || unfinished != null && !RoadsScenario.Pieces.Contains(unfinished))) Deselect();
            // nothing picked any more: the tab follows the ship or the camera again
            if (!planning && selPiece == 0 && selBase == null) planBody = null;
            Check(body, false);

            string sig = Signature(body);
            if (sig != signature)
            {
                // the signature only after a rebuild that went through
                signature = null;
                HsDropdown.Close();
                refreshers.Clear();
                fields.Clear();
                written.Clear();
                for (int i = panel.childCount - 1; i >= 0; i--)
                {
                    var child = panel.GetChild(i).gameObject;
                    child.SetActive(false);
                    UnityEngine.Object.Destroy(child);
                }
                if (planning) PlanPanel(body);
                else if (selPiece != 0) PiecePanel(body, RoadsScenario.Piece(selPiece));
                else if (selBase != null) BasePanel(body, selBase);
                else NetPanel(body);
                signature = sig;
                changed = true;
            }
            foreach (var r in refreshers) r();
            return changed | sizeChanged;
        }

        bool sizeChanged;

        /// <summary>What rows the panel has: another one — it is built anew.</summary>
        string Signature(CelestialBody body)
        {
            sizeChanged = false;
            var pieces = RoadsScenario.Pieces.Where(p => p.Body == body.name).ToList();
            string s = $"{body.name}|{planning}|{selBase}|{selPiece}|{who}|";
            if (planning)
                return s + $"{planA}|{planB}|{planBuilder}|{planKind}|{unfinished?.Id}|{(plan == null ? "-" : plan.Order == null ? "no" : string.Join(",", plan.Order.Stocks.Keys.ToArray()))}";
            if (selPiece != 0)
            {
                var p = RoadsScenario.Piece(selPiece);
                var j = RoadBuilds.WorkOf(selPiece);
                return s + $"{p.Ready}|{p.Lanes}|{p.LaneDone > 0}|{j?.Id}";
            }
            if (selBase != null)
                return s + string.Join(",", HaulsOf(body.name, selBase).Select(h => h.Key + string.Join("+", h.Resources.Keys.ToArray())).ToArray()) + "|"
                       + string.Join(",", RoadNets.Of(body.name)?.Component(selBase).OrderBy(b => b, StringComparer.Ordinal).ToArray() ?? new string[0]) + "|" + (Spots(body.name).Count > 1);
            return s + string.Join(",", pieces.Select(p => $"{p.Id}{(p.Ready ? "r" : RoadBuilds.WorkOf(p.Id) != null ? "w" : "h")}").ToArray()) + "|"
                   + string.Join(";", Networks(body.name).Select(n => string.Join(",", n.ToArray())).ToArray()) + "|" + RoadsScenario.Hauls.Any(h => h.Body == body.name) + (RoadNets.Of(body.name)?.Flows.Any() == true);
        }

        static IEnumerable<RoadHaul> HaulsOf(string body, string biome) => RoadsScenario.Hauls.Where(h => h.Body == body && (h.From == biome || h.To == biome));

        /// <summary>The networks of the body: joined bases, or one with a yard.</summary>
        static List<List<string>> Networks(string body)
        {
            var net = RoadNets.Of(body);
            var list = new List<List<string>>();
            if (net == null) return list;
            foreach (var s in Spots(body))
            {
                if (list.Any(n => n.Contains(s.Biome))) continue;
                var near = net.Component(s.Biome);
                if (near.Count > 1 || RoadRules.Kinds.Any(k => net.Have(k, s.Biome) > 0)) list.Add(near.OrderBy(b => b, StringComparer.Ordinal).ToList());
            }
            return list;
        }

        /// <summary>«Кто занял»: all that goes over the roads of the body with its t·km (its own, the return trip not taken off), the largest first.</summary>
        static List<KeyValuePair<string, double>> Takers(string body)
        {
            var net = RoadNets.Of(body);
            var list = new List<KeyValuePair<string, double>>();
            foreach (var f in net?.Flows ?? Enumerable.Empty<NetFlow>())
                list.Add(new KeyValuePair<string, double>(NameOf(f.Owner), (net.KmOf(f.Way) + f.LostKm) * f.Kg / 1000));
            return list.OrderByDescending(x => x.Value).ToList();
        }

        static string NameOf(object owner) => owner is RoadHaul h ? L("TakerHaul", Base(h.Body, h.From), Base(h.Body, h.To), string.Join(", ", h.Resources.Keys.ToArray()))
            : owner is ParcelRecord p ? L("TakerParcel", Parcels.TitleOf(p), Base(p.ToBody, p.ToBiome)) : L("TakerUnread");

        static List<KeyValuePair<string, double>> Over(string body, RoadPiece p) =>
            (RoadNets.Of(body)?.Flows ?? Enumerable.Empty<NetFlow>()).Where(f => f.Way.Any(s => s.Piece == p.Id)).Select(f => new KeyValuePair<string, double>(NameOf(f.Owner), f.Kg)).ToList();

        // ------------------------------------------------------------------ the panels

        TextMeshProUGUI Text(string s, Color c, float size = HsStyle.SizeLabel, bool bold = false) => HsUi.Text(panel, UI.Core.TextLayout.Indented(s), size, c, bold);

        /// <summary>A text written over at every refresh; empty — not shown.</summary>
        void Live(Func<string> text, Func<Color> colour = null, float size = HsStyle.SizeLabel)
        {
            var t = HsUi.Text(panel, "", size, HsStyle.Birch);
            refreshers.Add(() =>
            {
                string s = text() ?? "";
                if (t.gameObject.activeSelf != s.Length > 0 || t.text.Count(c => c == '\n') != s.Count(c => c == '\n')) sizeChanged = true;
                HsUi.Set(t, UI.Core.TextLayout.Indented(s), colour?.Invoke() ?? HsStyle.Birch);
                HsUi.Show(t, s.Length > 0);
                if (s.Length > 0) state.Add(s);
            });
        }

        void Head(string s)
        {
            Text(s, HsStyle.Birch, HsStyle.SizeHeader, true);
            state.Add("# " + s);
            HsUi.Gap(panel, HsStyle.Step);
        }

        HorizontalLayoutGroup Buttons()
        {
            HsUi.Gap(panel, HsStyle.Step);
            return HsUi.Horizontal(panel, "buttons", HsStyle.Step);
        }

        void Press(Action what)
        {
            try
            {
                what();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] roads tab: a press failed: {e}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            RefreshNow();
        }

        HsButton Button(HorizontalLayoutGroup row, string text, Action what, bool main = false, float width = ButtonWidth) => HsButton.Create(row.transform, text, () => Press(what), main, width);

        void NetPanel(CelestialBody body)
        {
            string b = body.name;
            var nets = Networks(b);
            var pieces = RoadsScenario.Pieces.Where(p => p.Body == b).ToList();
            if (nets.Count == 0)
            {
                Text(L("FirstYard"), HsStyle.Birch);
                Text(L(RoadSites.Rules.Allowed(WayKind.Road, body.GeeASL) ? "BodyBoth" : "BodyLine", N(body.GeeASL, 2)), HsStyle.Lichen);
            }
            foreach (var n in nets)
            {
                string at = n[0];
                Text(L("Net", string.Join(", ", n.Select(x => Base(b, x)).ToArray())), HsStyle.Birch, HsStyle.SizeTable, true);
                Live(() =>
                {
                    var net = RoadNets.Of(b);
                    if (net == null) return "";
                    var lines = RoadRules.Kinds.Where(k => net.Have(k, at) > 0 || net.Used(k, at) > 0).Select(k => L("NetTaken_" + RoadRules.IdOf(k), N(net.Used(k, at)), N(net.Have(k, at)),
                        n.Sum(x => Valve.DebtValve.DepotOf(b, x) is IDepot d ? RoadNets.Given(d, k) : 0) / Math.Max(1, RoadSites.YardHaul(k)))).ToList();
                    if (lines.Count == 0) lines.Add(L("NetNoYard"));
                    var hauls = RoadsScenario.Hauls.Where(h => h.Body == b && n.Contains(h.From)).ToList();
                    if (hauls.Count > 0) lines.Add(L("NetHauls", hauls.Count, RoadBuilds.T(hauls.Sum(h => h.Kg) / 1000)));
                    return string.Join("\n", lines.Select(l => "  " + l).ToArray());
                }, () => RoadNets.Of(b) is RoadNet net && RoadRules.Kinds.Any(k => net.Used(k, at) > net.Have(k, at)) ? HsStyle.Ember : HsStyle.Birch);
                Live(() => string.Join("\n", n.Where(x => RoadPosts.IsShort(b, x)).Select(x => "  " + L("PostShort", Base(b, x), N(RoadSites.Rules.PostKW))).ToArray()), () => HsStyle.Ember);
            }
            bool hauled = RoadsScenario.Hauls.Any(h => h.Body == b);
            // parcels alone may hold the yards too
            if (RoadNets.Of(b)?.Flows.Any() == true)
            {
                Live(() => RoadHauls.Better(b, out int count, out double saves) ? L("BetterWays", count, N(Math.Floor(saves))) : "", () => HsStyle.Wheat);
                var row = Buttons();
                Button(row, L(who ? "WhoHide" : "Who"), () => who = !who);
                if (hauled)
                {
                    var all = Button(row, L("ReleadAll"), () => Messenger.DisplayMessage(RoadHauls.ReleadAll(b)), false, WideButton);
                    refreshers.Add(() => all.SetEnabled(RoadHauls.Better(b, out _, out _), L("ReleadNoneAll")));
                }
                if (who) Live(() => string.Join("\n", Takers(b).Select(t => "  " + L("Taker", t.Key, N(t.Value, t.Value < 10 ? 1 : 0))).ToArray()), () => HsStyle.Lichen);
            }
            if (pieces.Count > 0)
            {
                HsUi.Gap(panel, HsStyle.GroupGap);
                var head = new HsRow(panel, false).FlushRight();
                head.Label(L("ColWay"), NameWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColLoad");
                head.Label(L("ColState"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
                head.Label("", 80);
                int i = 0;
                foreach (var p in pieces.OrderBy(p => p.Ready).ThenBy(p => p.Id))
                {
                    var row = new HsRow(panel, i++ % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
                    row.Label(L("WayRow_" + RoadRules.IdOf(p.Kind), Base(b, p.A), Base(b, p.B), N(p.Km)), NameWidth);
                    var load = row.Number(NumberWidth);
                    var how = row.Label("", -1);
                    HsButton.Create(row.T, L("Open"), () => Press(() => { selPiece = p.Id; selBase = null; shownHaul = 0; }), false, 80);
                    refreshers.Add(() =>
                    {
                        var net = RoadNets.Of(b);
                        var q = net?.Piece(p.Id);
                        HsUi.Set(load, q == null || !p.Ready ? "" : L("LoadOf", N(Math.Max(net.SideKg(q, true), net.SideKg(q, false)) / 1000, 1), N(RoadSites.Rules.CapOf(p.Kind, p.Km, p.Lanes))));
                        var j = RoadBuilds.WorkOf(p.Id);
                        string s = p.Ready ? j != null ? L("StateLane", N(Math.Floor(RoadBuilds.ShareOf(p) * 100))) : L("StateReady") : j != null ? L("StateWork", N(Math.Floor(RoadBuilds.ShareOf(p) * 100)), Base(b, j.Biome)) : L("StateHalf", N(Math.Floor(p.Done * 100)));
                        HsUi.Set(how, s, p.Ready ? HsStyle.Lichen : HsStyle.Birch);
                        state.Add($"way {p.Id} {p.A} - {p.B}: {load.text} {s}");
                    });
                }
            }
            HsUi.Gap(panel, HsStyle.Step);
            Text(L(pieces.Count == 0 && Spots(b).Count < 2 ? "OneBase" : "HowTo"), HsStyle.Lichen, HsStyle.SizeNote);
        }

        void BasePanel(CelestialBody body, string biome)
        {
            string b = body.name;
            Head(Base(b, biome));
            Live(() =>
            {
                var depot = Valve.DebtValve.DepotOf(b, biome);
                var net = RoadNets.Of(b);
                if (depot == null || net == null) return "";
                var lines = RoadRules.Kinds.Where(k => RoadNets.Given(depot, k) > 0).Select(k => L("BaseYard_" + RoadRules.IdOf(k), N(net.YardGives(RoadNets.Given(depot, k))))).ToList();
                if (lines.Count == 0) lines.Add(L("BaseNoYard"));
                if (RoadPosts.HeldAt(b, biome) > 0) lines.Add(L("BasePost", RoadPosts.HeldAt(b, biome)));
                else if (RoadPosts.IsShort(b, biome)) lines.Add(L("PostShort", Base(b, biome), N(RoadSites.Rules.PostKW)));
                return string.Join("\n", lines.ToArray());
            });
            var near = RoadNets.Of(b)?.Component(biome).Where(x => x != biome).OrderBy(x => x, StringComparer.Ordinal).ToList() ?? new List<string>();
            var row = Buttons();
            Button(row, L("Connect"), () => Connect(body, biome), true).SetEnabled(Spots(b).Count > 1, L("OneBase"));
            HsButton send = null;
            send = HsButton.Create(row.transform, L("SendCargo"), () =>
            {
                if (near.Count == 1) OpenPair(b, biome, near[0]);
                else HsDropdown.Open((RectTransform)send.transform, near.Select(x => new HsDropdown.Item { Text = Base(b, x), Note = N(RoadNets.Of(b).Path(biome, x, 0).Km) + " " + L("Km") }).ToList(), i => OpenPair(b, biome, near[i]));
            }, false, ButtonWidth);
            send.SetEnabled(near.Count > 0, L("NoWaysHere"));
            Button(row, L("Back"), Deselect);
            var hauls = HaulsOf(b, biome).ToList();
            if (hauls.Count == 0) return;
            HsUi.Gap(panel, HsStyle.GroupGap);
            int n = 0;
            foreach (var h in hauls)
            {
                var r = new HsRow(panel, n++ % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
                r.Label(L("HaulRow", Base(b, h.From), Base(b, h.To), string.Join(", ", h.Resources.Keys.ToArray())), -1);
                var kg = r.Number(NumberWidth);
                HsButton.Create(r.T, L("OnMap"), () => Press(() => shownHaul = shownHaul == h.Id ? 0 : h.Id), false, 80);
                HsButton.Create(r.T, L("Open"), () => TransfersWindow.Toggle(h.Key), false, 80);
                refreshers.Add(() =>
                {
                    HsUi.Set(kg, L("PerDay", RoadBuilds.T(h.Kg / 1000)));
                    state.Add($"haul {h.Id} {h.From} -> {h.To}: {kg.text}");
                });
            }
        }

        static void OpenPair(string body, string from, string to) =>
            TransfersWindow.Toggle(RoadsScenario.Hauls.FirstOrDefault(h => h.Body == body && h.From == from && h.To == to)?.Key ?? RoadOffer.KeyOf(body, from, to));

        void PiecePanel(CelestialBody body, RoadPiece p)
        {
            string b = body.name;
            Head(RoadBuilds.Title(p));
            var job = RoadBuilds.WorkOf(p.Id);
            if (p.TunnelKm > 0 || p.BridgeKm > 0) Text(Digs(p.TunnelKm, p.BridgeKm), HsStyle.Lichen);
            if (p.Ready)
            {
                foreach (bool forward in new[] { true, false })
                    Live(() =>
                    {
                        var net = RoadNets.Of(b);
                        var q = net?.Piece(p.Id);
                        return q == null ? "" : L("Side", Base(b, forward ? p.A : p.B), Base(b, forward ? p.B : p.A), N(net.SideKg(q, forward) / 1000, 1), N(Math.Max(0, net.FreeKg(q, forward)) / 1000, 1));
                    });
                Text(L("Lanes", p.Lanes, RoadBuilds.T(RoadBuilds.CapOf(p))), HsStyle.Lichen);
                Live(() => string.Join("\n", Over(b, p).Select(f => "  " + L("Taker2", f.Key, RoadBuilds.T(f.Value / 1000))).ToArray()), () => HsStyle.Lichen);
            }
            if (job != null)
            {
                Live(() => RoadBuilds.WorkOf(p.Id) is JobRecord j ? L(p.Ready ? "WorkLane" : "Work", N(Math.Floor(RoadBuilds.ShareOf(p) * 100), 0), Base(b, j.Biome)) + "\n" + (j.State ?? "") : "");
                StockRows(job);
            }
            else if (!p.Ready) Text(L("Half", N(Math.Floor(p.Done * 100))), HsStyle.Birch);
            else if (p.LaneDone > 0) Text(L("LaneHalf", N(Math.Floor(p.LaneDone * 100))), HsStyle.Birch);
            var row = Buttons();
            if (job != null)
            {
                Button(row, L("Auto"), () => Messenger.DisplayMessage(AutoWork(p.Id) ?? L("AutoSet"))).SetTip(L("AutoTip"));
                Button(row, L("SetFlows"), () => SetFlows(p.Id), true, WideButton);
                Button(row, L("CancelWork"), () => Ask(RoadBuilds.CancelText(job), L("CancelWork"), () => Messenger.DisplayMessage(Jobs.Cancel(job.Id))), false, WideButton);
            }
            else
            {
                if (!p.Ready) Button(row, L("Finish"), () => Finish(body, p), true);
                else Button(row, L(p.LaneDone > 0 ? "FinishLane" : "MoreLane"), () => Finish(body, p), false, WideButton).SetTip(L(p.LaneDone > 0 ? "FinishLaneTip" : "MoreLaneTip", RoadBuilds.T(RoadSites.Rules?.CapOf(p.Kind, p.Km, 1) ?? 0)));
                if (p.Ready && p.Lanes > 1)
                {
                    var less = Button(row, L("LessLane"), () => Ask(L("LessLaneText", RoadBuilds.Title(p), p.Lanes - 1), L("LessLane"), () => Messenger.DisplayMessage(RoadBuilds.DropLane(p.Id))));
                    refreshers.Add(() =>
                    {
                        string no = RoadBuilds.DropLaneRefusal(p);
                        less.SetEnabled(no == null, no);
                        if (no != null) state.Add("lane off: " + no);
                    });
                }
                var drop = Button(row, L("TakeOff"), () => Ask(L("DropText", RoadBuilds.Title(p)), L("TakeOff"), () => Messenger.DisplayMessage(RoadBuilds.Drop(p.Id))));
                refreshers.Add(() =>
                {
                    string no = RoadBuilds.DropRefusal(p);
                    drop.SetEnabled(no == null, no);
                    if (no != null) state.Add("take off: " + no);
                });
            }
            Button(row, L("Back"), Deselect);
        }

        static string Digs(double tunnel, double bridge) =>
            string.Join(", ", new[] { tunnel > 0 ? L("Tunnels", N(tunnel, 1)) : null, bridge > 0 ? L("Bridges", N(bridge, 1)) : null }.Where(s => s != null).ToArray());

        /// <summary>The materials of a way being built: gathered, needed, the flow a day (a field), the days.</summary>
        void StockRows(JobRecord job)
        {
            HsUi.Gap(panel, HsStyle.Step);
            Columns();
            int n = 0;
            foreach (string name in job.Way.Stocks.Keys.ToList())
            {
                var row = MaterialRow(name, "work|" + name, n++ % 2 == 1, out var amount, out var field, out var term);
                double step = YardWindow.StepKg(name);
                refreshers.Add(() =>
                {
                    if (!job.Way.Stocks.TryGetValue(name, out var s)) return;
                    HsUi.Set(amount, L("GotOf", YardOrders.Amount(job.Way, s, s.Got), YardOrders.Amount(job.Way, s, s.Need)));
                    Follow(field, s.In ? "" : YardWindow.KgText(s.Flow, step));
                    int steps = Typed(field) ? YardWindow.Steps(YardWindow.Kg(field), step) : s.Flow;
                    Term(term, s.In ? 0 : steps > 0 && s.PerStep > 0 ? s.Left / (steps * s.PerStep) : double.PositiveInfinity);
                    state.Add($"material {name}: {amount.text}, flow {field.Text}, {term.text}");
                });
            }
        }

        void Columns()
        {
            var head = new HsRow(panel, false).FlushRight();
            head.Label(L("ColMaterial"), 170, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(170, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColNeed");
            head.Label(L("ColFlow"), FieldWidth + HsStyle.ColGap + UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColTerm");
            head.Label("", -1);
        }

        HsRow MaterialRow(string name, string key, bool stripe, out TextMeshProUGUI amount, out HsField field, out TextMeshProUGUI term)
        {
            var row = new HsRow(panel, stripe, HsStyle.FieldHeight + HsStyle.Step / 2).FlushRight();
            row.Label(YardOrders.ResTitle(name), 170);
            amount = row.Number(170);
            field = fields[key] = HsField.Create(row.T, FieldWidth);
            row.Label(L("PerDayUnit", YardWindow.Unit(YardWindow.Grams(YardWindow.StepKg(name)))), UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            term = row.Number(NumberWidth);
            row.Label("", -1);
            return row;
        }

        bool Typed(HsField f) => written.TryGetValue(f, out string s) && f.Text != s;

        /// <summary>The field shows the number while the player has not typed another.</summary>
        void Follow(HsField f, string text)
        {
            if (f.Focused || Typed(f)) return;
            f.Text = text;
            written[f] = f.Text;
        }

        static void Term(TextMeshProUGUI t, double days) =>
            HsUi.Set(t, double.IsInfinity(days) || double.IsNaN(days) ? L("NoFlow") : days <= 0 ? L("AllIn") : Jobs.Days(days), double.IsInfinity(days) ? HsStyle.Ember : HsStyle.Birch);

        /// <summary>«Авто» of a way being built; the fields show it, whatever was typed. Null — done.</summary>
        string AutoWork(int piece)
        {
            if (!(RoadBuilds.WorkOf(piece) is JobRecord j)) return L("Gone");
            string why = YardOrders.SetAutoOf(j.Way, j.Left);
            if (why == null) written.Clear();
            return why;
        }

        void SetFlows(int piece)
        {
            var j = RoadBuilds.WorkOf(piece);
            if (j == null) return;
            var said = new List<string>();
            foreach (var kv in fields.Where(f => f.Key.StartsWith("work|", StringComparison.Ordinal)).ToList())
            {
                string name = kv.Key.Substring(5);
                if (!Typed(kv.Value) || !j.Way.Stocks.TryGetValue(name, out var s) || s.In) continue;
                double step = YardWindow.StepKg(name);
                int steps = YardWindow.Steps(YardWindow.Kg(kv.Value), step);
                string why = YardOrders.SetFlowOf(j.Way, name, steps);
                if (why == null && s.Flow < steps) why = L("FlowCut", YardOrders.ResTitle(name), YardWindow.KgText(s.Flow, step) + " " + YardWindow.Unit(YardWindow.Grams(step)));
                if (why != null) said.Add(why);
                kv.Value.Text = YardWindow.KgText(s.Flow, step);
                written[kv.Value] = kv.Value.Text;
            }
            Messenger.DisplayMessage(said.Count > 0 ? string.Join("\n", said.ToArray()) : L("AutoSet"));
        }

        void PlanPanel(CelestialBody body)
        {
            string b = body.name;
            Head(planB == null ? L("PlanFrom", Base(b, planA)) : L(unfinished == null ? "PlanHead" : unfinished.Ready ? "PlanLane" : "PlanFinish", Base(b, planA), Base(b, planB)));
            var row = HsUi.Horizontal(panel, "picks", HsStyle.Step);
            var spots = Spots(b).Where(s => s.Biome != planA).OrderBy(s => PowerLines.Way(b, planA, s.Biome)).ToList();
            if (unfinished == null)
            {
                HsButton to = null;
                to = HsButton.Create(row.transform, planB == null ? L("PickEnd") : Base(b, planB), () => HsDropdown.Open((RectTransform)to.transform,
                    spots.Select(s => new HsDropdown.Item { Text = s.Title, Note = N(PowerLines.Way(b, planA, s.Biome)) + " " + L("Km"), Current = s.Biome == planB }).ToList(), i => Press(() => SetEnd(body, spots[i].Biome))), planB == null, PickWidth);
                HsButton kind = null;
                kind = HsButton.Create(row.transform, L("Kind_" + RoadRules.IdOf(planKind)), () => HsDropdown.Open((RectTransform)kind.transform,
                    RoadRules.Kinds.Select(k => new HsDropdown.Item { Text = L("Kind_" + RoadRules.IdOf(k)), Current = k == planKind }).ToList(), i => Press(() => SetKind(body, RoadRules.Kinds.ElementAt(i)))), false, 130);
            }
            if (planB != null)
            {
                var builders = Builders(body);
                if (!builders.Contains(planBuilder)) builders.Insert(0, planBuilder);
                HsButton by = null;
                by = HsButton.Create(row.transform, L("BuiltBy", Base(b, planBuilder)), () => HsDropdown.Open((RectTransform)by.transform,
                    builders.Select(x => new HsDropdown.Item { Text = Base(b, x), Note = L("BrigadesHere", N(Brigades.CpHere(b, x))), Current = x == planBuilder }).ToList(), i => Press(() => SetBuilder(body, builders[i]))), false, PickWidth + 40);
            }
            HsUi.Gap(panel, HsStyle.Step);
            if (planB == null) Text(L("PickEndHint"), HsStyle.Lichen);
            else
            {
                Live(() => path != null && !path.Done ? L("Searching2") : plan == null || plan.Cost.Work <= 0 ? "" : PlanText(body, plan));
                Live(() => path != null && !path.Done ? "" : plan?.Refusal, () => HsStyle.Ember);
                if (unfinished == null) Text(L("ViaHint", MostVia), HsStyle.Lichen, HsStyle.SizeNote);
                if (plan?.Order != null)
                {
                    HsUi.Gap(panel, HsStyle.Step);
                    Columns();
                    int n = 0;
                    foreach (string name in plan.Order.Stocks.Keys.ToList())
                    {
                        MaterialRow(name, "plan|" + name, n++ % 2 == 1, out var amount, out var field, out var term);
                        double step = YardWindow.StepKg(name);
                        if (typedFlows.TryGetValue(name, out string was)) field.Text = was;
                        field.Changed = () =>
                        {
                            if (!field.Focused) return;
                            typedFlows[name] = field.Text;
                            planAt = -100;
                        };
                        refreshers.Add(() =>
                        {
                            if (plan?.Order == null || !plan.Order.Stocks.TryGetValue(name, out var s)) return;
                            HsUi.Set(amount, YardOrders.Amount(plan.Order, s, s.Need));
                            // what the order would take: no more than is free, a step at least — the days are by it, not by the number typed
                            int steps = plan.Reserve != null && plan.Reserve.TryGetValue(name, out int r) ? r : 0;
                            if (!typedFlows.ContainsKey(name)) Follow(field, YardWindow.KgText(steps, step));
                            Term(term, steps > 0 && s.PerStep > 0 ? s.Need / (steps * s.PerStep) : double.PositiveInfinity);
                            state.Add($"material {name}: {amount.text}, flow {field.Text}, {term.text}");
                        });
                    }
                    Live(() => plan?.Reserve == null ? "" : string.Join("\n", typedFlows.Where(t => plan.Reserve.TryGetValue(t.Key, out int r) && r != StepsOf(t.Key, t.Value))
                        .Select(t => L("FlowGoes", YardOrders.ResTitle(t.Key), YardWindow.KgText(plan.Reserve[t.Key], YardWindow.StepKg(t.Key)) + " " + YardWindow.Unit(YardWindow.Grams(YardWindow.StepKg(t.Key))))).ToArray()),
                        () => HsStyle.Ember);
                }
            }
            var buttons = Buttons();
            if (planB != null)
            {
                var build = Button(buttons, L("Build"), () => BuildIt(body), true);
                refreshers.Add(() => build.SetEnabled(plan != null && plan.Refusal == null && (path == null || path.Done), plan?.Refusal ?? L("Searching")));
                if (plan?.Order != null) Button(buttons, L("Auto"), () => { AutoPlan(body); }).SetTip(L("AutoTip"));
            }
            Button(buttons, L("Back"), Deselect);
        }

        void AutoPlan(CelestialBody body)
        {
            typedFlows.Clear();
            written.Clear();
            Check(body, true);
        }

        void SetKind(CelestialBody body, WayKind kind)
        {
            planKind = kind;
            typedFlows.Clear();
            if (planB != null) planBuilder = Builders(body).FirstOrDefault() ?? planA;
            Search(body);
        }

        void SetBuilder(CelestialBody body, string biome)
        {
            if (biome == planBuilder) return;
            planBuilder = biome;
            typedFlows.Clear();
            if (path == null) Search(body);
            planAt = -100;
        }

        /// <summary>ТС41: what the player reads before «Строить».</summary>
        static string PlanText(CelestialBody body, RoadBuilds.Plan p)
        {
            var rules = RoadSites.Rules;
            var lines = new List<string>();
            double days = p.Cost.Days(rules, 1), cp = Brigades.CpHere(body.name, p.Builder);
            int shifts = p.Cost.Shifts(rules, p.ShiftDays);
            lines.Add(L("PlanKm_" + RoadRules.IdOf(p.Kind), N(p.Km), N(PowerLines.Way(body.name, p.A, p.B))));
            lines.Add(shifts < 0 ? L("PlanDaysNever", Jobs.Days(days), Base(body.name, p.Builder)) : shifts > 1 ? L("PlanDaysShifts", Jobs.Days(days), shifts) : L("PlanDays", Jobs.Days(days)));
            if (cp > 0 && Math.Abs(cp - rules.BrigadeCp) > 0.5) lines.Add(L("PlanDaysNow", N(cp), Jobs.Days(p.Cost.Work / cp)));
            double tunnel = p.Unfinished?.TunnelKm ?? p.Path?.TunnelKm ?? 0, bridge = p.Unfinished?.BridgeKm ?? p.Path?.BridgeKm ?? 0;
            if (tunnel > 0 || bridge > 0) lines.Add(Digs(tunnel, bridge));
            if (p.Km > rules.Of(p.Kind).FarKm) lines.Add(L("PlanFar", N(rules.Of(p.Kind).FarKm), N(rules.CapOf(p.Kind, p.Km, p.Order?.Lanes ?? 1))));
            foreach (string post in p.Posts) lines.Add(L("PlanPost", Base(body.name, post), rules.PostKW));
            if (!RoadsScenario.Pieces.Any(x => x.Body == body.name && x.Ready))
                lines.Add(p.Kind == WayKind.Road ? L("PlanFirstRoad", Jobs.Days(cp > 0 ? p.Cost.Work / cp : days)) : L("PlanFirstLine"));
            return string.Join("\n", lines.ToArray());
        }

        void Ask(string text, string button, Action yes)
        {
            CloseDialog();
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadRoads", text, Name, HighLogic.UISkin, new DialogGUIButton(button, () => Press(yes)), new DialogGUIButton(L("Keep"), () => { })), false, HighLogic.UISkin);
        }

        void CloseDialog()
        {
            if (dialog != null) dialog.Dismiss();
            dialog = null;
        }

        public override void Closed()
        {
            CloseDialog();
            canvas.Destroy();
            EndDrag();
        }

        // ------------------------------------------------------------------ MCP

        public override string McpState() => string.Join("\n", state.ToArray());

        /// <summary>«body» name; «click» «u,v» of the map (0–1 from the lower left) or a base's name; «at» «lat,lon» — a click on that place; «zoom» 1 / -1; «bases» — the view on the bases;
        /// «way» id; «connect» base; «to» base; «kind» road / line; «by» base; «flow» «resource=kg»; «auto»; «build»; «finish» (of a ready way — one lane more); «setflows»; «cancelwork»; «takeoff»; «lessLane»; «who»; «releadall»; «back».
        /// What asks a question asks it (dialog_choose «HomesteadRoads»).</summary>
        public override string McpPress(string what, string arg)
        {
            var body = Body();
            if (what == "body")
            {
                pickedBody = arg;
                Deselect();
                return Body()?.name == arg ? null : "no bases on " + arg;
            }
            if (body == null) return "no body";
            current = body;
            See(body);
            double[] Pair() => arg.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            var p = RoadsScenario.Piece(selPiece);
            switch (what)
            {
                case "click":
                    var s = Spots(body.name).FirstOrDefault(x => x.Biome == arg);
                    double u, v;
                    if (s != null) view.Place(s.Lat, s.Lon, out u, out v);
                    else
                    {
                        u = Pair()[0];
                        v = Pair()[1];
                    }
                    ClickAt(u, v);
                    return null;
                case "at":
                    if (!view.Place(Pair()[0], Pair()[1], out u, out v)) return "not in the view";
                    ClickAt(u, v);
                    return null;
                case "zoom": Zoom(int.Parse(arg, CultureInfo.InvariantCulture)); return null;
                // the pointer of the player: px from the middle of the map
                case "wheel": Wheel((float)Pair()[0], mapRect.rect.center + new Vector2((float)Pair()[1], (float)Pair()[2])); return null;
                case "drag": case "drop": Drag(new Vector2((float)Pair()[0], (float)Pair()[1]), what == "drop"); return null;
                case "bases": viewOf = null; return null;
                case "way": Deselect(); selPiece = int.Parse(arg, CultureInfo.InvariantCulture); return null;
                case "connect": Connect(body, arg); return null;
                case "to": if (!planning) return "no plan"; SetEnd(body, arg); return Wait(body);
                case "kind": if (!planning || !RoadRules.TryKind(arg, out var k)) return "no plan or kind"; SetKind(body, k); return Wait(body);
                case "by": if (!planning) return "no plan"; SetBuilder(body, arg); return Wait(body);
                case "wait": return Wait(body);
                case "flow":
                    var kv = arg.Split('=');
                    if (!fields.TryGetValue((planning ? "plan|" : "work|") + kv[0], out var f)) return "no field";
                    f.Text = kv[1];
                    if (planning) typedFlows[kv[0]] = f.Text;
                    Check(body, true);
                    return null;
                case "auto": if (planning) { AutoPlan(body); return null; } return AutoWork(selPiece);
                case "build": if (plan == null) return "no plan"; BuildIt(body); return null;
                case "finish": if (p == null) return "no way"; Finish(body, p); return null;
                case "setflows": SetFlows(selPiece); return null;
                case "cancelwork": if (!(RoadBuilds.WorkOf(selPiece) is JobRecord w)) return "no work"; Ask(RoadBuilds.CancelText(w), L("CancelWork"), () => Messenger.DisplayMessage(Jobs.Cancel(w.Id))); return null;
                case "takeoff": if (p == null) return "no way"; string no = RoadBuilds.DropRefusal(p); if (no != null) return no; Ask(L("DropText", RoadBuilds.Title(p)), L("TakeOff"), () => Messenger.DisplayMessage(RoadBuilds.Drop(p.Id))); return null;
                case "lessLane": if (p == null) return "no way"; string held = RoadBuilds.DropLaneRefusal(p); if (held != null) return held; Ask(L("LessLaneText", RoadBuilds.Title(p), p.Lanes - 1), L("LessLane"), () => Messenger.DisplayMessage(RoadBuilds.DropLane(p.Id))); return null;
                case "who": who = !who; return null;
                case "releadall": return RoadHauls.ReleadAll(body.name);
                case "back": Deselect(); return null;
                default: return "no such word «" + what + "»";
            }
        }

        /// <summary>A test does not wait for the frames: the search to its end.</summary>
        string Wait(CelestialBody body)
        {
            while (path != null && !path.Step(1000)) { }
            Check(body, true);
            painted = null;
            return null;
        }
    }

    /// <summary>The pointer on the map of the roads: a click picks, a drag moves the view, the wheel zooms.</summary>
    public class RoadMapClick : MonoBehaviour, IPointerClickHandler, IDragHandler, IBeginDragHandler, IEndDragHandler, IScrollHandler
    {
        internal RoadsTab Tab;
        Vector2 first;

        bool Local(PointerEventData e, out Vector2 local) => RectTransformUtility.ScreenPointToLocalPointInRectangle(Tab.MapRect, e.position, e.pressEventCamera ?? e.enterEventCamera, out local);

        void Try(Action what)
        {
            try
            {
                what();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] roads tab: the map did not take a click: {ex}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left && !e.dragging && Local(e, out var at)) Try(() => Tab.Click(at));
        }

        public void OnBeginDrag(PointerEventData e) => Local(e, out first);

        public void OnEndDrag(PointerEventData e)
        {
            if (Local(e, out var at)) Try(() => Tab.Drag(at - first, true));
            else Tab.EndDrag();
        }

        // hidden while it is dragged: no end of the drag comes
        void OnDisable() => Tab?.EndDrag();

        public void OnDrag(PointerEventData e)
        {
            if (Local(e, out var at)) Try(() => Tab.Drag(at - first, false));
        }

        public void OnScroll(PointerEventData e)
        {
            if (Local(e, out var at)) Try(() => Tab.Wheel(e.scrollDelta.y, at));
        }
    }
}
