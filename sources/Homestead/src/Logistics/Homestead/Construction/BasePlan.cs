using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>A square a module of a batch gets (BasePlan.Pick): its cell (none — a node without a plan), whether it stands on a
    /// slab, the slab to cast there (t; 0 — none, or it stands on one already: <see cref="CellId"/>).</summary>
    internal sealed class PickedSquare
    {
        public bool HasCell;
        public GridCell Cell;
        public bool NeedsSlab;
        public double SlabT;
        /// <summary>The new slab's long side, degrees (SlabRules.Angle).</summary>
        public double Angle;
        /// <summary>7.5: the other cells the module holds (AreaRules.Field).</summary>
        public List<GridCell> Field = new List<GridCell>();
        public int CellId;
        public string Title = "";
        /// <summary>8.5: the module's recipe, and what it is to the reactors' zones (BaseZones); null — not told.</summary>
        public string Key = "";
        public ZoneKind Kind;

        public string Where => HasCell ? Cell.ToString() : "-";
    }

    /// <summary>A module that wants a square: its title, its recipe, whether it stands on a slab, what it is to the reactors' zones.</summary>
    internal sealed class SquareWant
    {
        public readonly string Title, Key;
        public readonly bool Slab;
        public readonly ZoneKind Kind;

        public SquareWant(JoiningModule m, bool slab)
        {
            Title = m.LongTitle;
            Key = m.Key ?? "";
            Slab = slab;
            Kind = BaseZones.KindOf(m);
        }
    }

    /// <summary>
    /// The plan of a base (ECONOMY_draft.txt 24.11, Р87–Р90; stage 7, portion 7.2) as the game sees it: the base's circle cut into 10 m
    /// cells round its centre (Core/PlanGrid), the ground under a cell's slab (25 points, Core/SlabRules — a cell's tonnes, or that its
    /// ground did not read, are kept for the session: the ground does not change), what holds a cell — a module or a slab of the plan (PlanCell), a work's square, the
    /// depot's zone, the landing pads, a vessel (loaded — by its parts, unloaded — by its place and the size recorded while it was loaded, Р89;
    /// flags and kerbals on EVA do not count),
    /// and the squares a batch gets (Р33 «партия одной кнопкой»; the player moves them in the plan's window, BasePlanWindow). A node with no base of coordinates has no plan: its squares have no cell.
    /// </summary>
    internal static class BasePlan
    {
        /// <summary>Р33: a module on a slab takes the flattest of so many free cells nearest the depot (решено разработчиком, 7.2: about
        /// a ring of 45 m).</summary>
        const int Candidates = 60;
        /// <summary>A loaded vessel's part holds the cells round it within this, m (its own size).</summary>
        const double PartM = 2.5;
        /// <summary>An unloaded vessel with no size recorded (not loaded on the ground since 0.8.93) holds the cells round its place
        /// within this, m.</summary>
        const double UnloadedM = 5;

        /// <summary>The ground of each base's cells, t (NaN — did not read), by the base (its body, name and centre) and the cell: the
        /// plan's window looks thousands of cells up a frame — by the cell, without building a key.</summary>
        static readonly Dictionary<string, Dictionary<GridCell, double>> Grounds = new Dictionary<string, Dictionary<GridCell, double>>(StringComparer.Ordinal);
        /// <summary>The ground under a point of a node with no plan, t.</summary>
        static readonly Dictionary<string, double> PointTonnes = new Dictionary<string, double>(StringComparer.Ordinal);
        static readonly HashSet<string> Said = new HashSet<string>(StringComparer.Ordinal);

        static void SayOnce(string key, string text)
        {
            if (Said.Add(key)) Debug.LogError(text);
        }

        /// <summary>The slab's numbers (Economy/Construction.cfg); null — not read (CampSites said why).</summary>
        public static SlabNumbers Numbers => CampSites.Rules?.Slab;

        static bool IsOrbit(string biome) => biome != null && biome.StartsWith("Orbit");

        /// <summary>Р58, Р65: a brigade sets the modules of this node on slabs — «Стройка базы» on, a ground node off Kerbin's (Р9: the
        /// space center's staff).</summary>
        public static bool Slabs(string body, string biome) => CampSites.Binds(body, biome) && !IsOrbit(biome);

        /// <summary>The base of the node; null — no plan (bases with coordinates off, an orbit).</summary>
        public static BaseSite SiteOf(string body, string biome) =>
            BasesOptions.IsOn && !IsOrbit(biome) ? BasesScenario.Catalog.Get(body, biome) : null;

        /// <summary>Whether a module of this recipe stands on a slab when a brigade sets it at this node.</summary>
        public static bool NeedsSlab(string body, string biome, string recipeKey) =>
            Slabs(body, biome) && CampSites.Rules?.NeedsSlab(recipeKey) == true;

        // ------------------------------------------------------------------ the ground

        /// <summary>Р90: the slab of a cell, t — by the ground at its 25 points; NaN — the ground did not read (KSP.log says once).</summary>
        public static double SlabTonnes(CelestialBody body, BaseSite site, GridCell cell)
        {
            var n = Numbers;
            if (n == null || body == null || site == null)
            {
                SayOnce("ground none", $"[Homestead] plan: no slab counted — {(n == null ? "the slab's numbers not read" : body == null ? "no body" : "no base")}");
                return double.NaN;
            }
            var ground = GroundOf(body, site);
            if (ground.TryGetValue(cell, out double t)) return t;
            var (me, mn) = PlanGrid.Middle(cell);
            t = Ground(body, n, (e, no) => PlanGrid.At(site.Latitude, site.Longitude, me + e, mn + no, body.Radius),
                () => $"{body.name}:{site.Name} cell {cell}", out double angle);
            ground[cell] = t;   // NaN too: a ground that did not read is not read again twice a second
            if (angle != 0) AnglesOf(body, site)[cell] = angle;
            return t;
        }

        /// <summary>A new slab of a cell counted: its concrete and how it lies.</summary>
        static void CountSlab(PickedSquare sq, CelestialBody body, BaseSite site)
        {
            sq.SlabT = SlabTonnes(body, site, sq.Cell);
            sq.Angle = AnglesOf(body, site).TryGetValue(sq.Cell, out double a) ? a : 0;
        }

        static string GroundKey(CelestialBody body, BaseSite site) => $"{body.name}|{site.Name}|{site.Latitude:R}|{site.Longitude:R}";

        static Dictionary<GridCell, double> AnglesOf(CelestialBody body, BaseSite site)
        {
            string key = GroundKey(body, site);
            if (!Angles.TryGetValue(key, out var d)) Angles[key] = d = new Dictionary<GridCell, double>();
            return d;
        }

        /// <summary>How the slabs of the counted cells lie (SlabRules.Angle), by the base and the cell; a cell not there — along the
        /// meridian. Kept for the session, as the ground.</summary>
        static readonly Dictionary<string, Dictionary<GridCell, double>> Angles = new Dictionary<string, Dictionary<GridCell, double>>(StringComparer.Ordinal);
        static readonly Dictionary<string, double> PointAngles = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>The kept ground of a base's cells: tonnes by the cell, NaN — did not read; a cell not there is not counted yet (the
        /// plan's window counts a few a frame).</summary>
        public static Dictionary<GridCell, double> GroundOf(CelestialBody body, BaseSite site)
        {
            string key = GroundKey(body, site);
            if (!Grounds.TryGetValue(key, out var d)) Grounds[key] = d = new Dictionary<GridCell, double>();
            return d;
        }

        /// <summary>Р90: the slab under a point (a node with no plan: the ground under the vessel that queues), t; NaN — not read.</summary>
        public static double SlabTonnesAt(CelestialBody body, double lat, double lon) => SlabTonnesAt(body, lat, lon, out _);

        /// <summary>The same, and how the slab lies (<paramref name="angle"/>, SlabRules.Angle).</summary>
        public static double SlabTonnesAt(CelestialBody body, double lat, double lon, out double angle)
        {
            angle = 0;
            var n = Numbers;
            if (n == null || body == null) return double.NaN;
            string key = $"{body.name}|{lat:R}|{lon:R}";
            if (PointTonnes.TryGetValue(key, out double t))
            {
                angle = PointAngles.TryGetValue(key, out double a) ? a : 0;
                return t;
            }
            t = Ground(body, n, (e, no) => PlanGrid.At(lat, lon, e, no, body.Radius), () => key, out angle);
            PointTonnes[key] = t;
            PointAngles[key] = angle;
            return t;
        }

        /// <summary>The slab over the ground at a place: how it lies by the slope there, then its concrete by the 25 points under the foot
        /// so turned (Р90; Д-build-8 — the player's answer). NaN — the ground did not read (said once).</summary>
        static double Ground(CelestialBody body, SlabNumbers n, Func<double, double, (double Lat, double Lon)> at, Func<string> where, out double angle)
        {
            angle = 0;
            try
            {
                double Height((double East, double North) p)
                {
                    var (lat, lon) = at(p.East, p.North);
                    return body.TerrainAltitude(lat, lon, true);
                }
                var slope = SlabRules.SlopePoints();
                double lies = SlabRules.Angle(slope, slope.Select(Height).ToList());
                var heights = SlabRules.Points(n, double.IsNaN(lies) ? 0 : lies).Select(Height).ToList();
                if (!double.IsNaN(lies)) angle = lies;
                double t = SlabRules.Tonnes(n, heights);
                if (double.IsNaN(t))
                {
                    string key = where();
                    SayOnce("ground " + key, $"[Homestead] plan: the ground under {key} did not read (a height NaN) — no slab there");
                }
                return t;
            }
            catch (Exception e)
            {
                string key = where();
                SayOnce("ground " + key, $"[Homestead] plan: the ground under {key} did not read — no slab there: {e}");
                return double.NaN;
            }
        }

        // ------------------------------------------------------------------ what holds the cells

        /// <summary>What holds the cells of a base: modules, slabs, works, the depot's zone and the pads (<see cref="Held"/>), the
        /// slabs no module stands on and no work holds (<see cref="EmptySlabs"/>), the vessels (<see cref="Vessels"/>, a cell — the
        /// first vessel's name).</summary>
        internal sealed class Taken
        {
            public readonly HashSet<GridCell> Held = new HashSet<GridCell>();
            public readonly Dictionary<GridCell, PlanCell> EmptySlabs = new Dictionary<GridCell, PlanCell>();
            public readonly Dictionary<GridCell, string> Vessels = new Dictionary<GridCell, string>();
            /// <summary>The cells of the marks of landing places. They hold nothing — a building or a pad may be set there and the mark goes —;
            /// only what the mod sets by itself goes round them.</summary>
            public readonly HashSet<GridCell> Marks = new HashSet<GridCell>();
            /// <summary>8.5: the reactors' zones round the base; null — not in force.</summary>
            public ZoneMap Zones;

            public bool Free(GridCell c) => !Held.Contains(c) && !EmptySlabs.ContainsKey(c) && !Vessels.ContainsKey(c);
        }

        /// <summary>What holds the cells of the base of body:biome now.</summary>
        /// <paramref name="except"/> — a vessel that does not count (the one vanishing into the depot as its modules are placed).
        public static Taken TakenOf(string body, string biome, BaseSite site, CelestialBody b, Guid? except = null)
        {
            var t = new Taken();
            if (site == null) return t;
            t.Zones = BaseZones.MapOf(site, b);
            Hold(t, body, biome, site, b);
            if (b != null)
                foreach (var m in Passengers.PassengersScenario.MarksOf(body, biome)) t.Marks.UnionWith(SquareOf(site, b, m.Latitude, m.Longitude));
            if (b != null)
                foreach (var v in VesselsOn(b, site, except))
                    foreach (var c in v.Cells)
                        if (!t.Vessels.ContainsKey(c)) t.Vessels[c] = v.Name;
            return t;
        }

        /// <summary>The cells something of the base's own holds — modules with their fields, slabs, works, the pads with their ramps —, without the
        /// depot's square: a power line goes over none of them (SiteLines). Not the marks: a line may go over one.</summary>
        internal static HashSet<GridCell> BuiltCells(string body, string biome, BaseSite site, CelestialBody b)
        {
            var t = new Taken();
            Hold(t, body, biome, site, b);
            t.Held.UnionWith(t.EmptySlabs.Keys);
            t.Held.RemoveWhere(PlanGrid.DepotZone);
            return t.Held;
        }

        /// <summary>The middles of the landing places of a base on its plan, m: the pads, those being built, the marks.</summary>
        internal static List<(double E, double N)> PlacesOf(BaseSite site, CelestialBody b) =>
            Passengers.PassengersScenario.PadsOf(site.Body, site.Name).Select(p => (p.Latitude, p.Longitude))
                .Concat(ConstructionScenario.JobsOf(site.Body, site.Name).Where(j => j.IsPadPour).Select(j => (j.PadLat, j.PadLon)))
                .Concat(Passengers.PassengersScenario.MarksOf(site.Body, site.Name).Select(m => (m.Latitude, m.Longitude)))
                .Select(p => PlanGrid.Local(site.Latitude, site.Longitude, p.Item1, p.Item2, b.Radius)).Where(p => !double.IsNaN(p.East)).Select(p => (p.East, p.North)).ToList();

        /// <summary>The cells of the plan under the square of a landing place.</summary>
        internal static List<GridCell> SquareOf(BaseSite site, CelestialBody b, double lat, double lon)
        {
            var (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, lat, lon, b.Radius);
            return double.IsNaN(e) ? new List<GridCell>() : PadPlaces.SquareCells(e, n);
        }

        /// <summary>How far the north at a place of the base is turned to the east from the plan's, degrees — nothing but near a pole.</summary>
        internal static double TurnAt(BaseSite site, CelestialBody b, double lat, double lon)
        {
            var (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, lat, lon, b.Radius);
            var (la, lo) = PlanGrid.At(lat, lon, 0, 100, b.Radius);
            var (e1, n1) = PlanGrid.Local(site.Latitude, site.Longitude, la, lo, b.Radius);
            return double.IsNaN(e) || double.IsNaN(e1) ? 0 : Math.Atan2(e1 - e, n1 - n) * 180 / Math.PI;
        }

        /// <summary>ПЛ2: something is set on <paramref name="cells"/> — the marks of landing places there go, and the player is told.</summary>
        internal static void DropMarks(string body, string biome, IEnumerable<GridCell> cells)
        {
            var marks = Passengers.PassengersScenario.MarksOf(body, biome);
            var site = marks.Count == 0 ? null : SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            if (site == null || b == null) return;
            var set = new HashSet<GridCell>(cells);
            // the names first: they are by the order among those that are there
            var gone = marks.Where(m => SquareOf(site, b, m.Latitude, m.Longitude).Any(set.Contains)).Select(m => (Mark: m, Name: Passengers.PassengersScenario.NameOf(m))).ToList();
            foreach (var (mark, name) in gone)
            {
                if (!Passengers.PassengersScenario.RemoveMark(mark)) continue;
                Debug.Log($"[Homestead] pads: mark #{mark.Id} of {body}:{biome} goes: something is set in its square");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Pad_MarkDropped", name, site.Name));
            }
        }

        /// <summary>What is the base's own put in <paramref name="t"/>: all but the vessels and the zones.</summary>
        static void Hold(Taken t, string body, string biome, BaseSite site, CelestialBody b)
        {
            for (int y = -PlanGrid.DepotZoneCells; y <= PlanGrid.DepotZoneCells; y++)
                for (int x = -PlanGrid.DepotZoneCells; x <= PlanGrid.DepotZoneCells; x++)
                    if (PlanGrid.DepotZone(new GridCell(x, y))) t.Held.Add(new GridCell(x, y));
            var heldSlabs = new HashSet<int>();
            foreach (var j in ConstructionScenario.JobsOf(body, biome))
            {
                if (j.IsSlab && j.HasCell) t.Held.Add(j.Cell);
                t.Held.UnionWith(j.PadCells);
                foreach (var q in j.Squares)
                {
                    foreach (var c in q.Cells) t.Held.Add(c);
                    if (q.CellId > 0) heldSlabs.Add(q.CellId);
                }
            }
            foreach (var c in ConstructionScenario.CellsOf(body, biome).Where(c => c.HasCell))
            {
                if (c.HasModule)
                    foreach (var f in c.Field) t.Held.Add(f);
                if (c.HasModule || heldSlabs.Contains(c.Id)) t.Held.Add(c.Cell);
                else if (c.HasSlab && !t.Held.Contains(c.Cell)) t.EmptySlabs[c.Cell] = c;
            }
            if (b != null)
                foreach (var pad in Passengers.PassengersScenario.PadsOf(body, biome))
                    if (pad.Cells.Count > 0) t.Held.UnionWith(pad.Cells);
                    else t.Held.UnionWith(SquareOf(site, b, pad.Latitude, pad.Longitude));   // its ground was not felt yet: the square alone
        }

        /// <summary>A vessel on the ground of a base (VesselsOn): its id and name, the cells it holds; whether kerbals are aboard, it
        /// is loaded, it is the active vessel, it floats.</summary>
        internal sealed class PlanVessel
        {
            public Guid Id;
            public string Name = "";
            public List<GridCell> Cells = new List<GridCell>();
            public bool Crewed, Loaded, Active, Splashed;
            public double Lat, Lon;

            /// <summary>ПЛ16: its box comes into the very square of 20 × 20 m of a landing place there (not into the cells round it).</summary>
            public bool Takes(CelestialBody b, double lat, double lon)
            {
                Passengers.Core.TerminalRules.Offset(lat, lon, Lat, Lon, b.Radius, out double n, out double e);
                return ConstructionScenario.SizeOf(Id) is Footprint f ? PadPlaces.InSquare(e, n, f) : PadPlaces.InSquare(e, n, UnloadedM);
            }
        }

        /// <summary>Р89: the vessels on the ground of the base and the cells each holds — an unloaded one by its place (the live
        /// Vessel's) and the size recorded while it was loaded (none — a disc of 5 m); a loaded one by its parts and the box of its size
        /// as well (the same cells whether it is loaded or not: «Отнести» must not see it leave a square when it unloads). A loaded
        /// vessel off the ground (landing, flying, thrown by a teleport) holds nothing; flags and kerbals on EVA do not count. The save's
        /// snapshots are read only where the game has no live vessels (a snapshot of one destroyed or docked this flight is a ghost).</summary>
        public static List<PlanVessel> VesselsOn(CelestialBody b, BaseSite site, Guid? except = null)
        {
            var list = new List<PlanVessel>();
            if (b == null || site == null) return list;
            double reach = (site.Radius + 50) * (site.Radius + 50);
            var seen = new HashSet<Guid>();
            if (except != null) seen.Add(except.Value);
            var active = FlightGlobals.fetch != null ? FlightGlobals.ActiveVessel : null;
            foreach (var v in Loaded())
            {
                if (v == null || !seen.Add(v.id)) continue;
                if (v.mainBody != b || v.isEVA || v.vesselType == VesselType.Flag || !v.LandedOrSplashed) continue;
                var cells = new HashSet<GridCell>();
                foreach (var p in v.parts)
                {
                    if (p == null) continue;
                    var pos = p.transform.position;
                    var (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, b.GetLatitude(pos), b.GetLongitude(pos), b.Radius);
                    if (double.IsNaN(e) || e * e + n * n > reach) continue;
                    foreach (var c in PlanGrid.Covered(e, n, PartM)) cells.Add(c);
                }
                if (cells.Count == 0) continue;
                Record(v);
                if (ConstructionScenario.SizeOf(v.id) is Footprint f)
                {
                    var (ve, vn) = PlanGrid.Local(site.Latitude, site.Longitude, v.latitude, v.longitude, b.Radius);
                    foreach (var c in CarryRules.Covered(ve, vn, f)) cells.Add(c);
                }
                list.Add(new PlanVessel
                {
                    Id = v.id, Name = v.vesselName ?? "", Lat = v.latitude, Lon = v.longitude, Cells = cells.ToList(), Crewed = v.GetCrewCount() > 0, Loaded = true, Active = v == active,
                    Splashed = v.Splashed,
                });
            }
            // the live vessels on rails (their place follows the game; a snapshot of the save may be older)
            if (FlightGlobals.fetch != null)
                foreach (var v in FlightGlobals.Vessels ?? new List<Vessel>())
                {
                    // seen whatever it is: its snapshot (a flight ago) must not put a flying one back on the ground
                    if (v == null || !seen.Add(v.id) || v.loaded) continue;
                    if (v.mainBody != b || v.vesselType == VesselType.Flag || v.vesselType == VesselType.EVA || !OnGround(v.situation)) continue;
                    var (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, v.latitude, v.longitude, b.Radius);
                    if (double.IsNaN(e) || e * e + n * n > reach) continue;
                    list.Add(new PlanVessel
                    {
                        Id = v.id, Name = v.vesselName ?? "", Lat = v.latitude, Lon = v.longitude, Cells = HeldUnloaded(e, n, v.id), Crewed = (v.protoVessel?.GetVesselCrew()?.Count ?? 0) > 0,
                        Active = v == active, Splashed = v.situation == Vessel.Situations.SPLASHED,
                    });
                }
            var protos = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (protos == null || LiveVessels) return list;
            foreach (var pv in protos)
            {
                if (pv == null || !seen.Add(pv.vesselID) || pv.vesselRef != null && pv.vesselRef.loaded) continue;
                if (pv.vesselType == VesselType.Flag || pv.vesselType == VesselType.EVA || !OnGround(pv.situation)) continue;
                if (BodyOf(pv) != b) continue;
                var (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, pv.latitude, pv.longitude, b.Radius);
                if (double.IsNaN(e) || e * e + n * n > reach) continue;
                list.Add(new PlanVessel
                {
                    Id = pv.vesselID, Name = pv.vesselName ?? "", Lat = pv.latitude, Lon = pv.longitude, Cells = HeldUnloaded(e, n, pv.vesselID), Crewed = (pv.GetVesselCrew()?.Count ?? 0) > 0,
                    Splashed = pv.situation == Vessel.Situations.SPLASHED,
                });
            }
            return list;
        }

        /// <summary>The game has its vessels live (flight, the space centre, the tracking station): a vessel not among them is no more —
        /// its snapshot in the save (till the next save) is a ghost.</summary>
        static bool LiveVessels => FlightGlobals.fetch != null && (FlightGlobals.Vessels?.Count ?? 0) > 0;

        /// <summary>The loaded vessels; none where the game has no flight's globals.</summary>
        internal static List<Vessel> Loaded() =>
            FlightGlobals.fetch != null ? FlightGlobals.VesselsLoaded ?? new List<Vessel>() : new List<Vessel>();

        static CelestialBody BodyOf(ProtoVessel pv)
        {
            int i = pv.orbitSnapShot?.ReferenceBodyIndex ?? -1;
            var bodies = FlightGlobals.Bodies;
            return bodies != null && i >= 0 && i < bodies.Count ? bodies[i] : null;
        }

        /// <summary>Р89: the cells an unloaded vessel at <paramref name="e"/>, <paramref name="n"/> of the plane holds — the box of its
        /// recorded size, or a disc of 5 m.</summary>
        static List<GridCell> HeldUnloaded(double e, double n, Guid id) =>
            ConstructionScenario.SizeOf(id) is Footprint f ? CarryRules.Covered(e, n, f) : PlanGrid.Covered(e, n, UnloadedM);

        /// <summary>
        /// Р89 «размер, записанный при выгрузке»: a loaded vessel on the ground has its size recorded — the box of its parts' places
        /// round its own point (its latitude and longitude), a disc of 2,5 m round each (as the loaded check holds cells). Asked when
        /// it goes on rails, at every save and whenever the plan looks at it; a failure is said once a vessel (its older record stays).
        /// </summary>
        internal static void Record(Vessel v)
        {
            if (v == null || !v.loaded || v.isEVA || v.vesselType == VesselType.Flag || !v.LandedOrSplashed || v.mainBody == null || !ConstructionScenario.IsLoaded)
                return;
            try
            {
                var b = v.mainBody;
                var places = new List<(double, double)>(v.parts.Count);
                foreach (var p in v.parts)
                {
                    if (p == null) continue;
                    var pos = p.transform.position;
                    places.Add(PlanGrid.Local(v.latitude, v.longitude, b.GetLatitude(pos), b.GetLongitude(pos), b.Radius));
                }
                var f = Footprint.Of(places, PartM);
                if (f != null) ConstructionScenario.SetSize(v.id, f.Value);
                else if (places.Count > 0)
                    SayOnce("record bad " + v.id, $"[Homestead] plan: the size of «{v.vesselName}» does not read ({places.Count} parts, a place not " +
                                                  $"finite or a box over {Footprint.MaxSideM} m: {string.Join(" ", places.Take(8).Select(x => $"{x.Item1:0.#},{x.Item2:0.#}").ToArray())}) — " +
                                                  "not recorded, its older size stays (logged once a vessel)");
            }
            catch (Exception e)
            {
                SayOnce("record " + v.id, $"[Homestead] plan: the size of «{v.vesselName}» not recorded (logged once a vessel): {e}");
            }
        }

        static bool OnGround(Vessel.Situations s) =>
            s == Vessel.Situations.LANDED || s == Vessel.Situations.SPLASHED || s == Vessel.Situations.PRELAUNCH;

        /// <summary>Р92: the first vessel standing in one of these cells; null — none.</summary>
        public static PlanVessel VesselIn(string body, string biome, IEnumerable<GridCell> cells)
        {
            var site = SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            if (site == null || b == null) return null;
            var want = new HashSet<GridCell>(cells);
            if (want.Count == 0) return null;
            return VesselsOn(b, site).FirstOrDefault(v => v.Cells.Any(want.Contains));
        }

        /// <summary>Р91, Р92: the cells of the works of body:biome — their squares, their slabs' and those under the landing pads («за стройкой» from
        /// the queueing).</summary>
        public static HashSet<GridCell> WorkCells(string body, string biome)
        {
            var cells = new HashSet<GridCell>();
            foreach (var j in ConstructionScenario.JobsOf(body, biome))
            {
                if (j.IsSlab && j.HasCell) cells.Add(j.Cell);
                cells.UnionWith(j.PadCells);
                foreach (var q in j.Squares) cells.UnionWith(q.Cells);
            }
            return cells;
        }

        /// <summary>ПЛ16: the vessel is where the brigades carry vessels from — in the cells of a work, or in the square of a landing pad or of a mark.</summary>
        internal static bool InTheWay(string body, string biome, PlanVessel v)
        {
            if (v.Cells.Any(WorkCells(body, biome).Contains)) return true;
            var b = FlightGlobals.GetBodyByName(body);
            return b != null && Passengers.PassengersScenario.PadsOf(body, biome).Select(p => (p.Latitude, p.Longitude))
                .Concat(Passengers.PassengersScenario.MarksOf(body, biome).Select(m => (m.Latitude, m.Longitude))).Any(p => v.Takes(b, p.Item1, p.Item2));
        }

        /// <summary>A flag or a kerbal outside on the ground within <paramref name="reach"/> m of the square of a landing place, loaded or not (its name);
        /// null — none. They do not take a cell (<see cref="VesselsOn"/> passes them by), but a hard pad would come out round them.</summary>
        internal static string LooseOn(CelestialBody b, double lat, double lon, double reach)
        {
            if (b == null) return null;
            bool Near(double la, double lo)
            {
                Passengers.Core.TerminalRules.Offset(lat, lon, la, lo, b.Radius, out double n, out double e);
                return PadPlaces.InSquare(e, n, 1 + reach);
            }
            bool Loose(VesselType t) => t == VesselType.Flag || t == VesselType.EVA;
            if (LiveVessels)
                return FlightGlobals.Vessels.Where(v => v != null && v.mainBody == b && (Loose(v.vesselType) || v.isEVA) && v.state != Vessel.State.DEAD
                                                        && (v.loaded ? v.LandedOrSplashed : OnGround(v.situation)) && Near(v.latitude, v.longitude)).Select(v => v.vesselName ?? "").FirstOrDefault();
            return (HighLogic.CurrentGame?.flightState?.protoVessels ?? new List<ProtoVessel>())
                .Where(p => p != null && Loose(p.vesselType) && OnGround(p.situation) && BodyOf(p) == b && Near(p.latitude, p.longitude)).Select(p => p.vesselName ?? "").FirstOrDefault();
        }

        /// <summary>
        /// 7.5 (Р88; the economy's answer to Д-build-7): how many cells besides its own a module of this recipe holds at the base — a reactor's
        /// radiators by its power, a solar station's panels by the body; at a pole (AreaRules.PoleLatitude) a station is a mast, one cell.
        /// 0 — a module of one cell.
        /// </summary>
        public static int FieldCells(BaseSite site, string recipeKey)
        {
            var rules = CampSites.Rules;
            if (site == null || rules == null || string.IsNullOrEmpty(recipeKey)) return 0;
            if (rules.Zones.TryGetValue(recipeKey, out var zone)) return zone.FieldCells;
            if (!Solar.SolarSites.IsStation(recipeKey, out bool tracking) || Math.Abs(site.Latitude) >= AreaRules.PoleLatitude) return 0;
            var cells = rules.StationOn(site.Body);
            return Math.Max(0, (tracking ? cells.Tracking : cells.Fixed) - 1);
        }

        /// <summary>Why a module found no room for its field.</summary>
        static string NoField(BaseSite site, string title, int cells) => Localizer.Format("#LOC_Homestead_Plan_NoField", title, cells, site.Name);

        // ------------------------------------------------------------------ «Отнести» (Р92)

        /// <summary>The vessel <paramref name="id"/> as the game has it now: the live one (loaded or not) and its snapshot; both null —
        /// it is no more (where the game has live vessels, one not among them is no more, whatever the save's snapshots still say).</summary>
        internal static (Vessel V, ProtoVessel P) Locate(Guid id)
        {
            if (LiveVessels)
            {
                var v = FlightGlobals.Vessels.FirstOrDefault(x => x != null && x.id == id);
                return (v, v?.protoVessel);
            }
            return (null, HighLogic.CurrentGame?.flightState?.protoVessels?.FirstOrDefault(x => x != null && x.vesselID == id));
        }

        /// <summary>A vessel's mass, t — loaded: the game's; else its snapshot's parts and resources; NaN — not read.</summary>
        internal static double MassOf(Vessel v, ProtoVessel pv)
        {
            if (v != null && v.loaded) return v.GetTotalMass();
            if (pv?.protoPartSnapshots == null) return double.NaN;
            double t = 0;
            foreach (var pp in pv.protoPartSnapshots)
            {
                if (pp == null) continue;
                t += pp.mass;
                foreach (var r in pp.resources ?? new List<ProtoPartResourceSnapshot>())
                {
                    var def = r?.definition ?? PartResourceLibrary.Instance?.GetDefinition(r?.resourceName ?? "");
                    if (def != null) t += r.amount * def.density;
                }
            }
            return t;
        }

        /// <summary>Р92: a vessel is set this much above the ground it had (m) where it is carried — it settles on its legs, not into
        /// the ground (решено разработчиком, 7-2в).</summary>
        const double CarryLiftM = 0.3;

        /// <summary>
        /// Р92 «переносит его по координатам»: the vessel goes <paramref name="shift"/> whole cells east and north on the plan of
        /// <paramref name="site"/> — its latitude and longitude; its height over the ground kept where that is least under its foot (its
        /// point and the corners of its recorded size, or of a disc of 5 m: no part of it goes into the ground on another slope) and
        /// <see cref="CarryLiftM"/> more; its turn on the ground the same. Unloaded: its place — the snapshot's first (it is what a
        /// save keeps), then the live Vessel's; loaded (not the active one): put on rails and moved — it comes off them where it stands
        /// now, as a landed vessel does that the player comes near. The height is by the formula of the ground, up to 2 m off the ground as it
        /// is drawn and off the top of a pad: the game is let to set the vessel itself, by a ray, on what is under it when it comes off the rails
        /// (<see cref="SettleItself"/>). False with <paramref name="why"/> — nothing moved.
        /// </summary>
        internal static bool Carry(Vessel v, ProtoVessel pv, BaseSite site, CelestialBody b, GridCell shift, out double lat, out double lon, out string why)
        {
            why = null;
            lat = lon = double.NaN;
            if (v == null && pv == null)
            {
                why = "no vessel";
                return false;
            }
            double lat0 = v != null ? v.latitude : pv.latitude, lon0 = v != null ? v.longitude : pv.longitude, alt0 = v != null ? v.altitude : pv.altitude;
            var (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, lat0, lon0, b.Radius);
            (lat, lon) = PlanGrid.At(site.Latitude, site.Longitude, e + shift.X * PlanGrid.CellM, n + shift.Y * PlanGrid.CellM, b.Radius);
            var f = ConstructionScenario.SizeOf(v?.id ?? pv.vesselID) ?? new Footprint(-UnloadedM, UnloadedM, -UnloadedM, UnloadedM);
            double rise = double.NegativeInfinity;
            foreach (var (pe, pn) in new[] { (0.0, 0.0), (f.E0, f.N0), (f.E0, f.N1), (f.E1, f.N0), (f.E1, f.N1) })
            {
                var (la0, lo0) = PlanGrid.At(lat0, lon0, pe, pn, b.Radius);
                var (la1, lo1) = PlanGrid.At(lat, lon, pe, pn, b.Radius);
                // at sea the face of the water, not its floor (a target under water is not offered: Wet)
                double g0 = b.TerrainAltitude(la0, lo0, !b.ocean), g1 = b.TerrainAltitude(la1, lo1, !b.ocean);
                if (double.IsNaN(g0) || double.IsNaN(g1) || double.IsInfinity(g0) || double.IsInfinity(g1))
                {
                    why = $"the ground did not read (from {la0}, {lo0}: {g0} to {la1}, {lo1}: {g1})";
                    return false;
                }
                rise = Math.Max(rise, g1 - g0);
            }
            if (double.IsNaN(e) || double.IsNaN(lat) || double.IsNaN(lon) || double.IsNaN(alt0))
            {
                why = $"the place did not read (from {lat0}, {lon0} alt {alt0} to {lat}, {lon})";
                return false;
            }
            double alt = alt0 + rise + CarryLiftM;
            if (v != null && v.loaded)
            {
                if (v == FlightGlobals.ActiveVessel)
                {
                    why = "it is the active vessel";
                    return false;
                }
                if (!v.packed) v.GoOnRails();
                if (!v.packed)
                {
                    why = "it would not go on rails";
                    return false;
                }
                // on rails a landed vessel stands where these say (the game sets it there every frame)
                v.latitude = lat;
                v.longitude = lon;
                v.altitude = alt;
                Place(v, b, lat, lon, alt);
                SettleItself(v, pv);
                return true;
            }
            SettleItself(v, pv);
            if (pv != null)
            {
                pv.latitude = lat;
                pv.longitude = lon;
                pv.altitude = alt;
            }
            if (v != null)
            {
                v.latitude = lat;
                v.longitude = lon;
                v.altitude = alt;
                if (HighLogic.LoadedSceneIsFlight) Place(v, b, lat, lon, alt);
            }
            return true;
        }

        /// <summary>The detail of the ground the vessel stood on is forgotten: coming off the rails the game puts it on what is under it — the ground or a pad
        /// (Vessel.GoOffRails, CheckGroundCollision; so the stock sets its ground experiments).</summary>
        static void SettleItself(Vessel v, ProtoVessel pv)
        {
            if (v != null)
            {
                v.PQSminLevel = v.PQSmaxLevel = 0;
                v.skipGroundPositioning = false;
            }
            if (pv == null) return;
            pv.PQSminLevel = pv.PQSmaxLevel = 0;
            pv.skipGroundPositioning = false;
        }

        /// <summary>A moved vessel's transform put where its latitude, longitude and altitude now say (they are set already: a failure
        /// here is said, the vessel is moved all the same).</summary>
        static void Place(Vessel v, CelestialBody b, double lat, double lon, double alt)
        {
            try
            {
                v.SetPosition(b.GetWorldSurfacePosition(lat, lon, alt));
                if (v.loaded)
                {
                    v.SetWorldVelocity(Vector3d.zero);
                    v.IgnoreGForces(240);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] jobs: «{v.vesselName}» is moved to {lat}, {lon} alt {alt}, but its transform not set there now: {ex}");
            }
        }

        /// <summary>Р92: the cell lies under the sea (a body with an ocean, the ground at its middle below the water's face) — no vessel
        /// is carried there.</summary>
        internal static bool Wet(CelestialBody b, BaseSite site, GridCell c)
        {
            if (b == null || !b.ocean) return false;
            var (me, mn) = PlanGrid.Middle(c);
            var (la, lo) = PlanGrid.At(site.Latitude, site.Longitude, me, mn, b.Radius);
            return b.TerrainAltitude(la, lo, true) < 0;
        }

        // ------------------------------------------------------------------ the squares of a batch

        /// <summary>
        /// Р33, Р43, Р88: the squares of a batch's modules (<paramref name="modules"/> — the title of each piece and whether it stands on
        /// a slab) at body:biome. A module on a slab takes an empty slab of the plan first (the nearest), else the flattest of the free
        /// cells nearest the depot (its concrete counted, Р90); one without — the nearest free cell (not an empty slab). Each out of the
        /// reactors' zones, a reactor where its own holds no building with people (8.5, РД8 — <see cref="PickOn"/>). A node with no
        /// plan: no cells; a module on a slab takes a slab of the node no module stands on, else one is cast under the ground of
        /// <paramref name="vessel"/>. Null with <paramref name="refusal"/> — no room, or the ground did not read.
        /// </summary>
        public static List<PickedSquare> Pick(string body, string biome, IList<SquareWant> modules, Vessel vessel, out string refusal)
        {
            refusal = null;
            var picked = new List<PickedSquare>();
            var b = FlightGlobals.GetBodyByName(body);
            var site = SiteOf(body, biome);
            if (site == null)
            {
                var free = FreeSlabsWithoutCell(body, biome);
                foreach (var want in modules)
                {
                    string title = want.Title;
                    var sq = new PickedSquare { Title = title, NeedsSlab = want.Slab, Key = want.Key, Kind = want.Kind };
                    if (want.Slab)
                    {
                        if (free.Count > 0)
                        {
                            sq.CellId = free[0].Id;
                            free.RemoveAt(0);
                        }
                        else
                        {
                            if (vessel == null || vessel.mainBody != b)
                            {
                                refusal = Localizer.Format("#LOC_Homestead_Slab_NoGroundHere", title);
                                return null;
                            }
                            sq.SlabT = SlabTonnesAt(b, vessel.latitude, vessel.longitude, out sq.Angle);
                            if (double.IsNaN(sq.SlabT))
                            {
                                refusal = Localizer.Format("#LOC_Homestead_Slab_GroundUnread", title);
                                return null;
                            }
                        }
                    }
                    picked.Add(sq);
                }
                return picked;
            }
            return PickOn(site, b, () => TakenOf(body, biome, site, b), modules, out refusal);
        }

        /// <summary>
        /// The squares of modules on the plan of <paramref name="site"/> (<see cref="Pick"/>, and a camp's — <see cref="PlaceJoined"/>), in
        /// their order. With reactors among them (8.5, РД8) — the reactors at the edge of the base first, the rest nearest the depot out
        /// of their zones («реактор у края, жильё серпом»); where the edge leaves no room — the rest first, the reactors the nearest cell
        /// their zones allow. Null with <paramref name="refusal"/>.
        /// </summary>
        static List<PickedSquare> PickOn(BaseSite site, CelestialBody b, Func<Taken> takenNow, IList<SquareWant> modules, out string refusal)
        {
            var taken = takenNow();
            bool reactors = taken.Zones != null && modules.Any(m => m.Kind?.Zone != null);
            if (!reactors) return PickInOrder(site, b, taken, modules, Enumerable.Range(0, modules.Count), false, out refusal);
            var rest = Enumerable.Range(0, modules.Count).Where(i => modules[i].Kind?.Zone == null).ToList();
            var cores = Enumerable.Range(0, modules.Count).Where(i => modules[i].Kind?.Zone != null).ToList();
            return PickInOrder(site, b, taken, modules, cores.Concat(rest), true, out refusal)
                   ?? PickInOrder(site, b, takenNow(), modules, rest.Concat(cores), false, out refusal);
        }

        /// <summary>
        /// ПЛ14: a building with people keeps off the landing places by the advice (100 m) and nothing is set on a mark — first; no such cell — nearer to them;
        /// none either — on the marks (they go when the batch is queued: <see cref="DropMarks"/>). An empty slab is taken as before: it lies there already.
        /// </summary>
        enum Pass
        {
            Advice,
            OffMarks,
            Any,
        }

        /// <paramref name="fields"/> false — without the modules' fields (7.5): they stand all the same, their cells alone on the plan.
        static List<PickedSquare> PickInOrder(BaseSite site, CelestialBody b, Taken taken, IList<SquareWant> modules, IEnumerable<int> order,
                                              bool coresAtEdge, out string refusal, bool fields = true)
        {
            refusal = null;
            var picked = new PickedSquare[modules.Count];
            var ring = PlanGrid.ByDistance(site.Radius);
            var zones = taken.Zones;
            int people = (zones?.People.Count ?? 0) + modules.Count(m => m.Kind?.People == true);
            var places = CampSites.Pads == null ? new List<(double E, double N)>() : PlacesOf(site, b);
            double advice = CampSites.Pads?.AdviceM ?? 0;
            // null — a square found; else why not on this pass
            string Set(int at, Pass pass)
            {
                var want = modules[at];
                string title = want.Title;
                bool slab = want.Slab;
                var sq = new PickedSquare { Title = title, NeedsSlab = slab, HasCell = true, Key = want.Key, Kind = want.Kind };
                bool Allowed(GridCell c) => zones == null || zones.Allows(c, want.Kind, site.Radius);
                bool Open(GridCell c) => taken.Free(c) && (pass == Pass.Any || !taken.Marks.Contains(c));
                bool OffPlaces(GridCell c)
                {
                    if (pass != Pass.Advice || places.Count == 0 || want.Kind?.People != true || BaseZones.IsTerminal(want.Key)) return true;
                    var (ce, cn) = PlanGrid.Middle(c);
                    return places.All(p => PadPlaces.EdgeM(p, ce, cn) >= advice - 1e-6);
                }
                // 7.5: the cells of its field round the cell, of the free ones
                int cells = fields ? FieldCells(site, want.Key) : 0;
                bool noField = false;
                bool Room(GridCell c)
                {
                    sq.Field = AreaRules.Field(c, cells, f => PlanGrid.Inside(f, site.Radius) && Open(f));
                    if (sq.Field.Count == cells) return true;
                    noField = true;
                    return false;
                }
                void Take(GridCell c)
                {
                    taken.Held.Add(c);
                    taken.Held.UnionWith(sq.Field);
                    zones?.Add(c, want.Kind, title);
                    picked[at] = sq;
                }
                // a reactor at the edge: the buildings with people of the batch still to place; -1 — another module
                int left = coresAtEdge && zones != null && want.Kind?.Zone != null
                    ? modules.Where((m, i) => picked[i] == null && m.Kind?.People == true).Count() : -1;
                var empty = slab ? taken.EmptySlabs.Where(kv => Allowed(kv.Key) && (left < 0 || zones.LeavesRoom(ring, Open, kv.Key, want.Kind, left))
                                                                && Room(kv.Key)).ToList() : null;
                if (left >= 0 && (empty == null || empty.Count == 0))
                {
                    var edge = zones.AtEdge(ring, Open, want.Kind, site.Radius, left);
                    // on a slab — the flattest of them (Р90)
                    if (slab)
                        edge = edge.Select(c => (C: c, T: SlabTonnes(b, site, c))).Where(x => !double.IsNaN(x.T)).OrderBy(x => x.T).Select(x => x.C).ToList();
                    int fits = edge.FindIndex(Room);
                    if (fits < 0) return noField ? NoField(site, title, cells) : BaseZones.Refusal(site, title, want.Kind, people);
                    sq.Cell = edge[fits];
                    if (slab) CountSlab(sq, b, site);
                    Take(sq.Cell);
                    return null;
                }
                if (empty != null && empty.Count > 0)
                {
                    // the nearest the depot; a reactor — the farthest
                    var best = empty.OrderBy(kv => ((long)kv.Key.X * kv.Key.X + (long)kv.Key.Y * kv.Key.Y) * (left >= 0 ? -1 : 1)).First();
                    sq.Cell = best.Key;
                    sq.CellId = best.Value.Id;
                    Room(best.Key);
                    taken.EmptySlabs.Remove(best.Key);
                    Take(best.Key);
                    return null;
                }
                bool found = false, barred = false;
                if (!slab)
                    foreach (var c in ring)
                    {
                        if (!Open(c) || !OffPlaces(c)) continue;
                        if (!Allowed(c))
                        {
                            barred = true;
                            continue;
                        }
                        if (!Room(c)) continue;
                        sq.Cell = c;
                        found = true;
                        break;
                    }
                else
                {
                    double bestT = double.PositiveInfinity;
                    int seen = 0;
                    bool unread = false;
                    foreach (var c in ring)
                    {
                        if (!Open(c) || !OffPlaces(c)) continue;
                        if (!Allowed(c))
                        {
                            barred = true;
                            continue;
                        }
                        // every free cell looked at counts: a ground that reads nowhere stops here, not after the whole plan
                        bool last = ++seen >= Candidates;
                        double t = SlabTonnes(b, site, c);
                        if (double.IsNaN(t)) unread = true;
                        else if (t < bestT - 1e-9 && Room(c))
                        {
                            bestT = t;
                            sq.Cell = c;
                            found = true;
                        }
                        if (last) break;
                    }
                    if (!found && unread) return Localizer.Format("#LOC_Homestead_Slab_GroundUnread", title);
                    if (found)
                    {
                        Room(sq.Cell);   // the last cell looked at may be another
                        CountSlab(sq, b, site);
                    }
                }
                if (!found)
                    return noField ? NoField(site, title, cells) : barred ? BaseZones.Refusal(site, title, want.Kind, people) : Localizer.Format("#LOC_Homestead_Slab_NoRoom", title, site.Name);
                Take(sq.Cell);
                return null;
            }
            // no places at the base — one pass, as ever
            var passes = places.Count == 0 ? new[] { Pass.Any } : new[] { Pass.Advice, Pass.OffMarks, Pass.Any };
            foreach (int at in order)
            {
                foreach (var pass in passes)
                {
                    refusal = Set(at, pass);
                    if (refusal == null) break;
                }
                if (refusal != null) return null;
            }
            return picked.ToList();
        }

        /// <summary>ПЛ14: a building with people set by the player nearer to a landing place than the advice — a word, not a refusal; null — none is.</summary>
        internal static string NearPlaces(string body, string biome, IEnumerable<PickedSquare> squares)
        {
            var n = CampSites.Pads;
            var site = SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            if (n == null || site == null || b == null) return null;
            var places = PlacesOf(site, b);
            var near = squares.Where(q => q.HasCell && q.Kind?.People == true && !BaseZones.IsTerminal(q.Key)).Select(q =>
            {
                var (e, no) = PlanGrid.Middle(q.Cell);
                return (q.Title, M: places.Select(p => PadPlaces.EdgeM(p, e, no)).DefaultIfEmpty(double.PositiveInfinity).Min());
            }).Where(x => x.M < n.AdviceM - 1e-6).OrderBy(x => x.M).ToList();
            return near.Count == 0 ? null : Localizer.Format("#LOC_Homestead_Pad_NearPlaces", near[0].Title, PadTexts.M(Math.Floor(near[0].M)), PadTexts.M(n.AdviceM));
        }

        /// <summary>Р88 «доцентровка»: how far round a wanted cell the nearest fitting one is looked for, cells (решено разработчиком,
        /// 7-2б: 300 m).</summary>
        const int NearRings = 30;

        /// <summary>
        /// Р88: the cell nearest to <paramref name="want"/> where a module may stand — inside the base's circle, held by nothing, not in
        /// <paramref name="others"/> (the batch's other squares), out of the reactors' zones (8.5; a reactor — with none of the buildings
        /// with people, the batch's too, in its own); a module on a slab may take an empty slab there (its concrete then
        /// none), one without — not. Its square filled (cell, slab to cast or the slab it takes); null with <paramref name="why"/> —
        /// none within 300 m, or the plan is not there.
        /// </summary>
        public static PickedSquare Nearest(string body, string biome, GridCell want, PickedSquare module, IEnumerable<PickedSquare> others,
                                           out string why)
        {
            why = null;
            bool slab = module.NeedsSlab;
            string title = module.Title;
            var site = SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            if (site == null || b == null)
            {
                why = Localizer.Format("#LOC_Homestead_Plan_NoPlan", $"{body}:{biome}");
                return null;
            }
            var taken = TakenOf(body, biome, site, b);
            var rest = (others ?? Enumerable.Empty<PickedSquare>()).Where(q => q.HasCell).ToList();
            var also = new HashSet<GridCell>(rest.SelectMany(q => new[] { q.Cell }.Concat(q.Field)));
            int cells = FieldCells(site, module.Key);
            bool noField = false;
            foreach (var q in rest) taken.Zones?.Add(q.Cell, q.Kind, q.Title);
            bool unread = false, barred = false;
            foreach (var c in PlanGrid.Around(want, NearRings))
            {
                if (!PlanGrid.Inside(c, site.Radius) || also.Contains(c) || taken.Held.Contains(c) || taken.Vessels.ContainsKey(c)) continue;
                if (taken.Zones != null && !taken.Zones.Allows(c, module.Kind, site.Radius))
                {
                    barred = true;
                    continue;
                }
                var sq = new PickedSquare { HasCell = true, Cell = c, NeedsSlab = slab, Title = title ?? "", Key = module.Key, Kind = module.Kind };
                sq.Field = AreaRules.Field(c, cells, f => PlanGrid.Inside(f, site.Radius) && taken.Free(f) && !also.Contains(f));
                if (sq.Field.Count < cells)
                {
                    noField = true;
                    continue;
                }
                if (taken.EmptySlabs.TryGetValue(c, out var empty))
                {
                    if (!slab) continue;
                    sq.CellId = empty.Id;
                    return sq;
                }
                if (slab)
                {
                    CountSlab(sq, b, site);
                    if (double.IsNaN(sq.SlabT))
                    {
                        unread = true;
                        continue;
                    }
                }
                return sq;
            }
            why = unread ? Localizer.Format("#LOC_Homestead_Slab_GroundUnread", title)
                : noField ? NoField(site, title, cells)
                : barred ? BaseZones.Refusal(site, title, module.Kind, (taken.Zones?.People.Count ?? 0) + (module.Kind?.People == true ? 1 : 0))
                : Localizer.Format("#LOC_Homestead_Slab_NoRoom", title, site.Name);
            return null;
        }

        /// <summary>
        /// The squares the player set on the plan (the window, Р33 «игрок может подвинуть»), checked again before the batch is queued:
        /// each inside the circle, held by nothing now, none twice; a module on a slab on an empty slab takes it, else its slab is
        /// counted anew. Null — they hold; else why not.
        /// </summary>
        public static string Recheck(string body, string biome, IList<PickedSquare> squares)
        {
            var site = SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            if (site == null || b == null) return Localizer.Format("#LOC_Homestead_Plan_NoPlan", $"{body}:{biome}");
            var taken = TakenOf(body, biome, site, b);
            var seen = new HashSet<GridCell>();
            // 8.5: the batch's own squares mind each other's zones too
            if (taken.Zones != null)
                foreach (var sq in squares.Where(q => q.HasCell)) taken.Zones.Add(sq.Cell, sq.Kind, sq.Title);
            foreach (var sq in squares)
            {
                if (!sq.HasCell) return Localizer.Format("#LOC_Homestead_Plan_SquareGone", sq.Title);
                if (!seen.Add(sq.Cell)) return Localizer.Format("#LOC_Homestead_Plan_SquareTwice", sq.Where);
                if (!PlanGrid.Inside(sq.Cell, site.Radius)) return Localizer.Format("#LOC_Homestead_Plan_SquareOut", sq.Where, site.Name);
                if (taken.Vessels.TryGetValue(sq.Cell, out string vessel)) return Localizer.Format("#LOC_Homestead_Plan_SquareVessel", sq.Where, vessel);
                if (taken.Held.Contains(sq.Cell)) return Localizer.Format("#LOC_Homestead_Plan_SquareHeld", sq.Where);
                if (sq.Kind?.People == true && taken.Zones?.ZoneAt(sq.Cell) is ZoneMap.Core zone)
                    return Localizer.Format("#LOC_Homestead_Zone_Square", sq.Where, sq.Title, zone.Title, BaseZones.Metres(zone.RadiusM));
                // a reactor: the people of its zone were said above (a building of the batch), or stand there already
                if (sq.Kind?.Zone != null && taken.Zones != null && !taken.Zones.Allows(sq.Cell, sq.Kind, site.Radius))
                    return BaseZones.Refusal(site, sq.Title, sq.Kind, taken.Zones.People.Count);
                sq.CellId = 0;
                sq.SlabT = 0;
                if (taken.EmptySlabs.TryGetValue(sq.Cell, out var empty))
                {
                    if (!sq.NeedsSlab) return Localizer.Format("#LOC_Homestead_Plan_SquareSlab", sq.Where, sq.Title);
                    sq.CellId = empty.Id;
                }
                else if (sq.NeedsSlab)
                {
                    CountSlab(sq, b, site);
                    if (double.IsNaN(sq.SlabT)) return Localizer.Format("#LOC_Homestead_Slab_GroundUnread", sq.Title);
                }
            }
            // 7.5: their fields — one that still holds stays as it is (the player set the others round it), the rest are counted anew round
            // all the batch's own squares, the small ones first
            bool Open(GridCell f) => PlanGrid.Inside(f, site.Radius) && taken.Free(f) && !seen.Contains(f);
            var anew = new List<(PickedSquare Sq, int Cells)>();
            foreach (var sq in squares)
            {
                int cells = FieldCells(site, sq.Key);
                if (sq.Field.Count == cells && sq.Field.All(Open)) seen.UnionWith(sq.Field);
                else anew.Add((sq, cells));
            }
            foreach (var (sq, cells) in anew.OrderBy(x => x.Cells))
            {
                sq.Field = AreaRules.Field(sq.Cell, cells, Open);
                if (sq.Field.Count < cells) return NoField(site, sq.Title, cells);
                seen.UnionWith(sq.Field);
            }
            return null;
        }

        /// <summary>
        /// Р88 «модули лагеря расставляются сами вокруг депо»: modules that joined at once (a camp «Развернуть», «Подключить») take the
        /// free cells nearest the depot, on their legs (no slab, Р8), and are kept on the plan. Only where the node has a plan; a failure is
        /// said in KSP.log — the modules are in the depot all the same. Out of the reactors' zones (8.5: <see cref="CampRefusal"/> asked
        /// before they joined).
        /// </summary>
        /// <paramref name="vanishing"/> — the vessel the modules came on, about to vanish (Poof): its cells are free for them.
        public static void PlaceJoined(string body, string biome, IEnumerable<JoiningModule> joined, Guid? vanishing = null)
        {
            try
            {
                var site = SiteOf(body, biome);
                var b = FlightGlobals.GetBodyByName(body);
                if (site == null || b == null || !ConstructionScenario.IsLoaded) return;
                var modules = (joined ?? Enumerable.Empty<JoiningModule>()).Where(m => m != null).Select(m => new SquareWant(m, false)).ToList();
                // the records of the modules just joined are not on the plan yet: the zones see only what stood before them
                var squares = PickOn(site, b, () => TakenOf(body, biome, site, b, vanishing), modules, out string why);
                if (squares == null)
                {
                    // in the depot all the same: squares by what is free alone (a queue's batch of a save before 7.2 was not asked)
                    Debug.LogError($"[Homestead] plan: no squares at {body}:{biome} for {string.Join(", ", modules.Select(m => m.Title).ToArray())} " +
                                   $"by the reactors' zones and their fields ({why}) — the nearest free ones, without the fields");
                    var free = TakenOf(body, biome, site, b, vanishing);
                    free.Zones = null;
                    squares = PickInOrder(site, b, free, modules, Enumerable.Range(0, modules.Count), false, out why, false);
                }
                if (squares == null)
                {
                    Debug.LogError($"[Homestead] plan: no room at {body}:{biome} ({why}) — the modules are not on the plan");
                    return;
                }
                var placed = new List<string>();
                foreach (var sq in squares)
                {
                    var cell = new PlanCell
                    {
                        Body = body, Biome = biome, HasCell = true, X = sq.Cell.X, Y = sq.Cell.Y, Field = sq.Field, Module = sq.Title ?? "",
                        ModuleUT = Planetarium.GetUniversalTime(),
                    };
                    if (ConstructionScenario.AddCell(cell)) Valve.DebtValve.Stood(body, biome, sq.Title, cell.Id);
                    placed.Add($"{sq.Title} {sq.Cell}");
                }
                DropMarks(body, biome, squares.SelectMany(q => new[] { q.Cell }.Concat(q.Field)));
                if (placed.Count > 0)
                    Debug.Log($"[Homestead] plan: {body}:{biome} — at once on the plan: {string.Join(", ", placed.ToArray())}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] plan: the modules that joined {body}:{biome} at once are not put on its plan: {e}");
            }
        }

        /// <summary>
        /// 8.5 (РД8 «лагерь: расстановка держит зону»): why the modules may not join at once — the reactors' zones leave no squares for
        /// them on the plan; null — they may (or the node has no plan, no reactor among them and none near). Asked by the tab twice a
        /// second and by «Подключить».
        /// </summary>
        public static string CampRefusal(string body, string biome, IEnumerable<JoiningModule> joining, Guid? vanishing = null)
        {
            var site = SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            if (site == null || b == null || !Radiation.BermSites.On) return null;
            var modules = joining.Where(m => m != null).Select(m => new SquareWant(m, false)).ToList();
            if (modules.All(m => !m.Kind.Minds)) return null;
            // the cheap look first: no reactor near and none among them
            if (modules.All(m => m.Kind.Zone == null) && (BaseZones.MapOf(site, b)?.Cores.Count ?? 0) == 0) return null;
            return PickOn(site, b, () => TakenOf(body, biome, site, b, vanishing), modules, out string why) == null ? why : null;
        }

        /// <summary>The slabs of a node with no plan that no module stands on and no work holds.</summary>
        static List<PlanCell> FreeSlabsWithoutCell(string body, string biome)
        {
            var held = new HashSet<int>(ConstructionScenario.JobsOf(body, biome).SelectMany(j => j.Squares).Where(q => q.CellId > 0).Select(q => q.CellId));
            return ConstructionScenario.CellsOf(body, biome).Where(c => !c.HasCell && c.HasSlab && !c.HasModule && !held.Contains(c.Id)).ToList();
        }

        // ------------------------------------------------------------------ concrete at the base (and a berm's water, 8.5)

        /// <summary>The concrete on the loaded vessels at the node, t (Р60 а: «бак любого корабля в круге базы»).</summary>
        public static double TanksT(string body, string biome) => TanksT(body, biome, Concrete);

        /// <summary>The same of another resource (a berm's: JobsBerm).</summary>
        public static double TanksT(string body, string biome, string resource) =>
            TankParts(body, biome, resource).Sum(x => x.Units * x.R.info.density);

        /// <summary>8.5: water a vessel with a crew keeps when its tanks are poured into a berm, t a kerbal aboard — they drink it
        /// (решено разработчиком: over half a year).</summary>
        const double CrewWaterT = 0.5;

        /// <summary>The tanks of <paramref name="resource"/> on the loaded vessels at the node and how much of each may be taken, units: all
        /// of the concrete; of water and Dirt — the tanks not locked by the player, and of the water of a vessel with a crew — what
        /// is over <see cref="CrewWaterT"/> each.</summary>
        static IEnumerable<(PartResource R, double Units)> TankParts(string body, string biome, string resource)
        {
            var vessels = (FlightGlobals.VesselsLoaded ?? new List<Vessel>())
                .Where(v => v != null && !v.isEVA && Jobs.AtNodeOf(v, body, biome))
                .OrderBy(v => v == FlightGlobals.ActiveVessel ? 0 : 1);
            foreach (var v in vessels)
            {
                double keep = resource == "Water" ? v.GetCrewCount() * CrewWaterT : 0;
                foreach (var p in v.parts)
                {
                    var r = p?.Resources?.Get(resource);
                    if (r == null || !(r.amount > 0) || resource != Concrete && !r.flowState) continue;
                    double units = r.amount;
                    if (keep > 0 && r.info.density > 0)
                    {
                        double kept = Math.Min(units, keep / r.info.density);
                        keep -= kept * r.info.density;
                        units -= kept;
                    }
                    if (units > 0) yield return (r, units);
                }
            }
        }

        public const string Concrete = "Concrete";

        /// <summary>Н8: takes <paramref name="t"/> t of concrete off the tanks at the node (the active vessel's first). Returns what it
        /// took, t.</summary>
        public static double TakeTanks(string body, string biome, double t) => TakeTanks(body, biome, t, Concrete);

        public static double TakeTanks(string body, string biome, double t, string resource)
        {
            double left = Math.Max(0, t);
            Acceptance.AcceptanceRun.Touched(FlightGlobals.ActiveVessel);   // a ship under measurement holds levels that are not its own
            foreach (var (r, can) in TankParts(body, biome, resource).ToList())
            {
                if (left <= SlabRules.Eps) break;
                double perUnit = r.info.density;
                if (!(perUnit > 0)) continue;
                double units = Math.Min(can, left / perUnit);
                r.amount -= units;
                left -= units * perUnit;
            }
            return Math.Max(0, t) - Math.Max(0, left);
        }

        /// <summary>The node's free stream of concrete, t a day (Р60 б), and its steps a day; 0 — none (or the depot not there).</summary>
        public static double StreamTPerDay(IDepot depot, out int steps) => StreamTPerDay(depot, Concrete, out steps);

        public static double StreamTPerDay(IDepot depot, string resource, out int steps)
        {
            steps = 0;
            var s = depot?.GetResources()?.FirstOrDefault(x => x.ResourceName == resource);
            if (s == null || s.Available <= 0) return 0;
            steps = s.Available;
            return steps * StepOf(resource);
        }

        /// <summary>A step of concrete a day, t (Economy/Units.cfg); 0 — unknown.</summary>
        public static double StepT => StepOf(Concrete);

        public static double StepOf(string resource) => Colonies.Units.Table.TryGet(resource, out var info) ? info.StepKg / 1000 : 0;

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>
        /// Test (MCP; the bridge's «wolf_planner», ТЗ З9): the plan of body:biome — its base, the records (slabs, modules), the works'
        /// squares, the vessels' cells, and the <paramref name="cells"/> free cells nearest the depot with their slab's concrete.
        /// </summary>
        public static string McpPlan(string body, string biome, int cells)
        {
            if (!ConstructionScenario.IsLoaded) return "ConstructionScenario not loaded";
            var site = SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            var lines = new List<string> { $"{body}:{biome}: slabs bind {Slabs(body, biome)}, plan {(site == null ? "none" : site.ToString())}" };
            foreach (var c in ConstructionScenario.CellsOf(body, biome))
                lines.Add($"cell {c.Id} at {c.Where}: slab {c.SlabT:0.###} t angle {c.Angle:0.#} set at {c.CuredUT:0} module «{c.Module}» field {c.Field.Count} since {c.ModuleUT:0}");
            foreach (var j in ConstructionScenario.JobsOf(body, biome))
            {
                if (j.IsSlab) lines.Add($"work {j.Id} slab at {j.Where} for {j.ForJob}");
                foreach (var q in j.Squares)
                    lines.Add($"work {j.Id} square {q.Where} field {q.Field.Count} slab={q.NeedsSlab} slabJob={q.SlabJob} cell={q.CellId} «{q.Title}»");
            }
            if (site == null || b == null) return string.Join("\n", lines);
            var zones = BaseZones.MapOf(site, b);
            lines.Add(zones == null ? "zones not in force" : $"zones: {zones.Cores.Count} reactors, {zones.People.Count} buildings with people, " +
                $"{BaseZones.Unplaced(body, biome)} reactors not on the plan; " +
                string.Join("; ", zones.Cores.Select(z => $"«{z.Title}» at {z.East:0},{z.North:0} r {z.RadiusM:0}").ToArray()));
            foreach (var v in VesselsOn(b, site))
                lines.Add($"vessel «{v.Name}» {v.Id:N} crewed={v.Crewed} loaded={v.Loaded} active={v.Active} size {(ConstructionScenario.SizeOf(v.Id)?.ToString() ?? "none")}: " +
                          string.Join(" ", v.Cells.Select(c => c.ToString()).ToArray()));
            var taken = TakenOf(body, biome, site, b);
            lines.Add($"held {taken.Held.Count}, empty slabs {taken.EmptySlabs.Count}, vessels' cells {taken.Vessels.Count}; tanks {TanksT(body, biome):0.###} t");
            int n = 0;
            foreach (var c in PlanGrid.ByDistance(site.Radius))
            {
                if (n >= Math.Max(0, cells)) break;
                if (!taken.Free(c)) continue;
                n++;
                lines.Add($"free {c}: slab {SlabTonnes(b, site, c):0.###} t");
            }
            return string.Join("\n", lines);
        }

        /// <summary>Test (MCP): the slab of a cell of body:biome, t, and the 25 heights under it (m).</summary>
        public static string McpSlab(string body, string biome, int x, int y)
        {
            var site = SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            var n = Numbers;
            if (site == null || b == null || n == null) return $"no plan at {body}:{biome} (or the slab's numbers not read)";
            var c = new GridCell(x, y);
            var (me, mn) = PlanGrid.Middle(c);
            double t = SlabTonnes(b, site, c), angle = AnglesOf(b, site).TryGetValue(c, out double a) ? a : 0;
            var hs = SlabRules.Points(n, angle).Select(p =>
            {
                var (lat, lon) = PlanGrid.At(site.Latitude, site.Longitude, me + p.East, mn + p.North, b.Radius);
                return b.TerrainAltitude(lat, lon, true);
            }).ToList();
            var (la, lo) = PlanGrid.At(site.Latitude, site.Longitude, me, mn, b.Radius);
            return $"cell {c} at {la:0.######}, {lo:0.######}: slab {t:0.###} t, angle {angle:0.#}; heights " +
                   string.Join(" ", hs.Select(h => h.ToString("0.###")).ToArray()) + $"; max-min {hs.Max() - hs.Min():0.###} m";
        }
    }
}
