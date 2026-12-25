using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using KSP.Localization;

namespace Homestead.Construction
{
    /// <summary>A place for a pad or a mark, looked at by rays.</summary>
    internal sealed class PadSpot
    {
        public double Lat, Lon;
        /// <summary>On the plan of the base, m; NaN — the node has none.</summary>
        public double East = double.NaN, North = double.NaN;
        public PadShape Shape;
        /// <summary>From the edge of the square to the nearest people, the yard of the depot is people too (ПЛ14), m; NaN — not known.</summary>
        public double PeopleM = double.NaN;
        /// <summary>The nearest of them is the yard, not a building.</summary>
        public bool Yard;
        /// <summary>A vessel with nobody aboard stands there: the brigades carry it off (an order of concrete); null — none.</summary>
        public string Carryable;
        /// <summary>The mark there, or null.</summary>
        public PadMark Mark;

        public (double E, double N) At => (East, North);
        public GridCell Cell => PlanGrid.CellAt(East, North);
        public double DropM => Shape.DropM;
    }

    /// <summary>
    /// Where a landing place may lie (todo/pad-tz.md З4, З5, З7; rules_pad.txt ПЛ6, ПЛ11, ПЛ14, ПЛ26): the ground felt by rays (<see cref="PadGround"/>) at the
    /// middles of the plan's cells, the drop of a square by its nine points first, a chosen place — by the full net of a pad. All at once, in one
    /// frame: a thousand rays take a millisecond (measured 2026-12-23), the cells of a whole circle of a kilometre — some 35; the full nets, a
    /// millisecond each, are counted where many may fail (<see cref="MostNets"/>).
    /// </summary>
    internal sealed class PadFinder
    {
        /// <summary>In a circle of more cells than this only every other one is looked at.</summary>
        const int MostCells = 40000;
        /// <summary>So many of the most level places are tried by the full net when none is level enough for a kit: on a slope no ramp of soil meets the ground.</summary>
        const int MostNets = 200;

        readonly CelestialBody _b;
        readonly BaseSite _site;
        readonly PadNumbers _n;
        readonly BasePlan.Taken _taken;
        readonly double _about;
        readonly List<(double E, double N)> _people, _reactors;
        readonly List<BasePlan.PlanVessel> _vessels;
        readonly Dictionary<GridCell, double> _ground = new Dictionary<GridCell, double>();
        /// <summary>Under the sea or not, by the formula of the ground — a slow one; of a body with a sea.</summary>
        readonly Dictionary<GridCell, bool> _wet = new Dictionary<GridCell, bool>();

        /// <summary>The least drop of a square among those looked at, m; NaN — none was read.</summary>
        public double LeastM { get; private set; } = double.NaN;
        /// <summary>Some of the ground looked at is not drawn in full.</summary>
        public bool Unread { get; private set; }

        PadFinder(CelestialBody b, BaseSite site, PadNumbers n, BasePlan.Taken taken, List<(double, double)> people, List<(double, double)> reactors, Guid? except)
        {
            (_b, _site, _n, _taken, _people, _reactors, _vessels) = (b, site, n, taken, people, reactors, BasePlan.VesselsOn(b, site, except));
            _about = b.TerrainAltitude(site.Latitude, site.Longitude, true);
        }

        /// <summary>The places of the base of body:biome (a place of view with no depot has a plan too); null — no plan or no numbers.
        /// <paramref name="except"/> — a vessel that does not count: the one the kit is on.</summary>
        internal static PadFinder Of(string body, string biome, Guid? except = null)
        {
            var site = BasePlan.SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            var n = CampSites.Pads;
            if (site == null || b == null || n == null) return null;
            BaseZones.Places(site, out var people, out var reactors);
            return new PadFinder(b, site, n, BasePlan.TakenOf(body, biome, site, b, except), people, reactors, except);
        }

        /// <summary>The circle of a base not founded yet: nothing in it but the yard of its depot.</summary>
        internal static PadFinder OfPlanned(CelestialBody b, BaseSite planned, Guid? except)
        {
            var n = CampSites.Pads;
            if (b == null || planned == null || n == null) return null;
            var taken = new BasePlan.Taken();
            for (int y = -PlanGrid.DepotZoneCells; y <= PlanGrid.DepotZoneCells; y++)
                for (int x = -PlanGrid.DepotZoneCells; x <= PlanGrid.DepotZoneCells; x++) taken.Held.Add(new GridCell(x, y));
            return new PadFinder(b, planned, n, taken, new List<(double, double)>(), new List<(double, double)>(), except);
        }

        /// <summary>The heights are by the game's formula, not by rays: the base is far, its ground is not drawn (<see cref="Spare"/>).</summary>
        bool _formula;

        double Ground(GridCell c)
        {
            if (_ground.TryGetValue(c, out double h)) return h;
            var (e, n) = PlanGrid.Middle(c);
            var (lat, lon) = PlanGrid.At(_site.Latitude, _site.Longitude, e, n, _b.Radius);
            h = _formula ? _b.TerrainAltitude(lat, lon, true) : PadGround.At(_b, lat, lon, _about);
            if (double.IsNaN(h)) Unread = true;
            return _ground[c] = h;
        }

        /// <summary>The drop of the ground under the square round the cell by nine points; NaN — not read.</summary>
        double Drop(GridCell c)
        {
            double hi = double.NegativeInfinity, lo = double.PositiveInfinity;
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    double h = Ground(new GridCell(c.X + x, c.Y + y));
                    if (double.IsNaN(h)) return double.NaN;
                    hi = Math.Max(hi, h);
                    lo = Math.Min(lo, h);
                }
            if (double.IsNaN(LeastM) || hi - lo < LeastM) LeastM = hi - lo;
            return hi - lo;
        }

        bool Open(GridCell c, bool marks) =>
            PlanGrid.Inside(c, _site.Radius) && _taken.Free(c) && (marks || !_taken.Marks.Contains(c)) && !Wet(c);

        bool Wet(GridCell c)
        {
            if (!_b.ocean) return false;
            if (!_wet.TryGetValue(c, out bool wet)) _wet[c] = wet = BasePlan.Wet(_b, _site, c);
            return wet;
        }

        /// <summary>A place by the full net of a pad: its shape, and why it will not do; the cells under the ramps free (with
        /// <paramref name="marks"/> — a mark there does not matter), nobody in it; <paramref name="order"/> — a brigade's pad: a vessel with nobody
        /// aboard is carried off first.</summary>
        internal PadSpot Look(double lat, double lon, PadKind kind, double mostDropM, bool marks, out string why, bool order = false)
        {
            var spot = new PadSpot { Lat = lat, Lon = lon, Shape = PadGround.Shape(_b, lat, lon, kind, _n) };
            (spot.East, spot.North) = PlanGrid.Local(_site.Latitude, _site.Longitude, lat, lon, _b.Radius);
            spot.PeopleM = PadPlaces.PeopleM(spot.At, _people);
            spot.Yard = spot.PeopleM >= PadPlaces.EdgeM(spot.At, 0, 0) - 1e-6;
            var fault = spot.Shape.FaultOf(mostDropM);
            why = PadTexts.Fault(fault, spot.Shape, mostDropM);
            if (why != null) return spot;
            var cells = PadGround.CellsOf(spot.Shape, _b, _site.Name, lat, lon);
            if (cells.Count == 0) cells = spot.Shape.Cells(spot.East, spot.North);
            if (cells.Any(c => !PlanGrid.Inside(c, _site.Radius))) why = Localizer.Format("#LOC_Homestead_Pad_WhyOut", _site.Name);
            else if (cells.Any(c => _taken.Held.Contains(c) || _taken.EmptySlabs.ContainsKey(c) || !marks && _taken.Marks.Contains(c))) why = Localizer.Format("#LOC_Homestead_Pad_WhyHeld");
            else if (BasePlan.LooseOn(_b, lat, lon, spot.Shape.ReachM) is string loose) why = Localizer.Format("#LOC_Homestead_Pad_WhyLoose", loose);
            else
                foreach (var v in _vessels.Where(v => v.Cells.Any(cells.Contains)))
                    if (order && !v.Crewed && !v.Active && !v.Splashed) spot.Carryable = v.Name;
                    else return Bad(spot, Localizer.Format("#LOC_Homestead_Pad_WhyVessel", v.Name), out why);
            return spot;
        }

        static PadSpot Bad(PadSpot spot, string reason, out string why)
        {
            why = reason;
            return spot;
        }

        /// <summary>Every cell a pad's square may be tried round, the nearest to the depot first.</summary>
        IEnumerable<GridCell> Ring()
        {
            var ring = PlanGrid.ByDistance(_site.Radius);
            return ring.Count <= MostCells ? ring : ring.Where(c => (c.X & 1) == 0 && (c.Y & 1) == 0);
        }

        bool SquareOpen(GridCell c)
        {
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                    if (!Open(new GridCell(c.X + x, c.Y + y), false)) return false;
            return true;
        }

        /// <summary>
        /// ПЛ6, ПЛ14: the place offered — the nearest (InOrder: to <paramref name="near"/>, else to the places there are) with the drop of a kit's that
        /// keeps the advice, then one without it, then the most level of all to <paramref name="mostDropM"/>. A place that fails the full net is
        /// passed by. Null — none.
        /// </summary>
        internal PadSpot Find((double E, double N)? near, IReadOnlyList<(double E, double N)> places, PadKind kind, double mostDropM)
        {
            var order = PadPlaces.InOrder(Ring(), near, places, _reactors);
            PadSpot Try(GridCell c, double drop)
            {
                var (e, n) = PlanGrid.Middle(c);
                var (lat, lon) = PlanGrid.At(_site.Latitude, _site.Longitude, e, n, _b.Radius);
                var spot = Look(lat, lon, kind, drop, false, out string why);
                return why == null ? spot : null;
            }
            foreach (bool advice in new[] { true, false })
                foreach (var c in order)
                {
                    var at = PlanGrid.Middle(c);
                    if (PadPlaces.ByAdvice(at, _people, _n.AdviceM) != advice || !PadPlaces.Apart(at, places, _n.GapM) || !SquareOpen(c)) continue;
                    if (Drop(c) <= _n.KitDropM && Try(c, _n.KitDropM) is PadSpot spot) return spot;
                }
            foreach (var x in order.Where(c => PadPlaces.Apart(PlanGrid.Middle(c), places, _n.GapM) && SquareOpen(c)).Select(c => (Cell: c, M: Drop(c)))
                         .Where(x => x.M <= mostDropM).OrderBy(x => x.M).Take(MostNets))
                if (Try(x.Cell, mostDropM) is PadSpot spot) return spot;
            return null;
        }

        /// <summary>For a mark, which lies on any ground (ПЛ14): the most level square of the circle, by the advice when there is one, though no pad may lie there.
        /// Null — no free square is seen.</summary>
        internal PadSpot MostLevel(IReadOnlyList<(double E, double N)> places)
        {
            foreach (bool advice in new[] { true, false })
            {
                var best = Ring().Where(c => PadPlaces.ByAdvice(PlanGrid.Middle(c), _people, _n.AdviceM) == advice && PadPlaces.Apart(PlanGrid.Middle(c), places, _n.GapM) && SquareOpen(c))
                    .Select(c => (Cell: c, M: Drop(c))).Where(x => !double.IsNaN(x.M)).OrderBy(x => x.M).Select(x => (GridCell?)x.Cell).FirstOrDefault();
                if (!(best is GridCell c0)) continue;
                var (e, n) = PlanGrid.Middle(c0);
                var (lat, lon) = PlanGrid.At(_site.Latitude, _site.Longitude, e, n, _b.Radius);
                return Look(lat, lon, PadKind.Kit, double.MaxValue, false, out _);
            }
            return null;
        }

        /// <summary>So many of the nearest places are compared for a spare one.</summary>
        const int SpareOf = 120;

        /// <summary>
        /// ПЛ17: a free place to aim at when all the others are taken — the most level of the nearest free squares on dry ground; of a base with a depot
        /// (<paramref name="depot"/>) off the people by the advice, when there are such. <paramref name="formula"/> — by the formula: the ground is not
        /// drawn there. Only a target: nothing is laid by it.
        /// </summary>
        internal PadSpot Spare(bool depot, out bool formula)
        {
            formula = _formula = double.IsNaN(PadGround.At(_b, _site.Latitude, _site.Longitude, _about));
            _ground.Clear();
            var order = PadPlaces.InOrder(Ring(), null, new (double, double)[0], _reactors);
            foreach (bool advice in depot ? new[] { true, false } : new[] { false })
            {
                var best = order.Where(c => (!advice || PadPlaces.ByAdvice(PlanGrid.Middle(c), _people, _n.AdviceM)) && SquareOpen(c)).Take(SpareOf)
                    .Select(c => (Cell: c, M: Drop(c))).Where(x => !double.IsNaN(x.M)).OrderBy(x => x.M).Select(x => (GridCell?)x.Cell).FirstOrDefault();
                if (!(best is GridCell c0)) continue;
                var (e, n) = PlanGrid.Middle(c0);
                var (lat, lon) = PlanGrid.At(_site.Latitude, _site.Longitude, e, n, _b.Radius);
                return new PadSpot { Lat = lat, Lon = lon, East = e, North = n };
            }
            return null;
        }

        /// <summary>
        /// The place offered for a pad of concrete: its soil is levelled anyway, so not the first one level enough for a kit, however far (<see cref="Find"/>) —
        /// the most level of the nearest that keep the advice. Null — none of them will do.
        /// </summary>
        internal PadSpot FindForConcrete()
        {
            var places = Places();
            foreach (var x in PadPlaces.InOrder(Ring(), null, places, _reactors)
                         .Where(c => PadPlaces.ByAdvice(PlanGrid.Middle(c), _people, _n.AdviceM) && PadPlaces.Apart(PlanGrid.Middle(c), places, _n.GapM) && SquareOpen(c)).Take(SpareOf)
                         .Select(c => (Cell: c, M: Drop(c))).Where(x => x.M <= _n.ConcreteDropM).OrderBy(x => x.M))
            {
                var (e, n) = PlanGrid.Middle(x.Cell);
                var (lat, lon) = PlanGrid.At(_site.Latitude, _site.Longitude, e, n, _b.Radius);
                var spot = Look(lat, lon, PadKind.Concrete, _n.ConcreteDropM, false, out string why);
                if (why == null) return spot;
            }
            return Find(null, places, PadKind.Concrete, _n.ConcreteDropM);
        }

        /// <summary>Why no mark may be set there: out of the circle, on something of the base, on another mark; null — it may, on any ground.</summary>
        internal string MarkRefusal(double lat, double lon)
        {
            var (e, n) = Local(lat, lon);
            var cells = double.IsNaN(e) ? new List<GridCell>() : PadPlaces.SquareCells(e, n);
            if (cells.Count == 0 || cells.Any(c => !PlanGrid.Inside(c, _site.Radius))) return Localizer.Format("#LOC_Homestead_Pad_MarkOut", _site.Name);
            if (cells.Any(c => _taken.Held.Contains(c) || _taken.EmptySlabs.ContainsKey(c))) return Localizer.Format("#LOC_Homestead_Pad_WhyHeld");
            return PadPlaces.Apart((e, n), PassengersScenario.MarksOf(_b.name, _site.Name).Select(m => Local(m.Latitude, m.Longitude)), 2 * AroundRules.PadHalfM)
                ? null : Localizer.Format("#LOC_Homestead_Pad_MarkThere");
        }

        /// <summary>ПЛ26: there is a place for any pad in the circle — the nearest to <paramref name="near"/> that will do; null — none
        /// (<see cref="LeastM"/>, <see cref="Unread"/>).</summary>
        internal PadSpot Any((double E, double N) near)
        {
            foreach (var c in PadPlaces.InOrder(Ring(), near, new (double, double)[0], new (double, double)[0]))
            {
                if (!SquareOpen(c) || !(Drop(c) <= _n.ConcreteDropM)) continue;
                var (e, n) = PlanGrid.Middle(c);
                var (lat, lon) = PlanGrid.At(_site.Latitude, _site.Longitude, e, n, _b.Radius);
                var spot = Look(lat, lon, PadKind.Kit, _n.ConcreteDropM, false, out string why);
                if (why == null) return spot;
            }
            return null;
        }

        /// <summary>The base's marks with nobody on them and nothing in the way of a pad there, the drop of the ground to <paramref name="mostDropM"/>.</summary>
        internal List<PadSpot> Marks(PadKind kind, double mostDropM)
        {
            var list = new List<PadSpot>();
            foreach (var m in PassengersScenario.MarksOf(_b.name, _site.Name))
            {
                var spot = Look(m.Latitude, m.Longitude, kind, mostDropM, true, out string why);
                if (why != null) continue;
                spot.Mark = m;
                list.Add(spot);
            }
            return list;
        }

        /// <summary>The middles of the landing places of the base, on its plan.</summary>
        internal List<(double E, double N)> Places() => BasePlan.PlacesOf(_site, _b);

        /// <summary>A place of the body on the plan.</summary>
        internal (double E, double N) Local(double lat, double lon) => PlanGrid.Local(_site.Latitude, _site.Longitude, lat, lon, _b.Radius);
    }

    /// <summary>The words about the landing places.</summary>
    internal static class PadTexts
    {
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        internal static string M(double m, int digits = 0) => UI.Core.NumberFormat.Number(m, digits, Ru) + (Ru ? " м" : " m");
        internal static string Num(double x, int digits = 1) => UI.Core.NumberFormat.Number(x, digits, Ru);

        /// <summary>Why no pad may lie there by its ground; null — it may.</summary>
        internal static string Fault(PadFault fault, PadShape shape, double mostDropM)
        {
            switch (fault)
            {
                case PadFault.None: return null;
                case PadFault.Steep: return Localizer.Format("#LOC_Homestead_Pad_WhySteep", Num(shape.DropM), Num(mostDropM));
                case PadFault.Water: return Localizer.Format("#LOC_Homestead_Pad_WhyWater");
                case PadFault.Cliff: return Localizer.Format("#LOC_Homestead_Pad_WhyCliff");
                default: return Localizer.Format("#LOC_Homestead_Pad_WhyUnread");
            }
        }

        /// <summary>Why the circle has no place for a pad: the least drop there is, and that a part of it is not seen.</summary>
        internal static string NoPlace(PadFinder f, PadNumbers n) =>
            double.IsNaN(f.LeastM) ? Localizer.Format(f.Unread ? "#LOC_Homestead_Pad_NoneSeen" : "#LOC_Homestead_Pad_NoneFree")
                : Localizer.Format(f.LeastM > n.ConcreteDropM ? "#LOC_Homestead_Pad_NoneLevel" : "#LOC_Homestead_Pad_NoneFree", Num(f.LeastM), Num(n.ConcreteDropM))
                  + (f.Unread ? " " + Localizer.Format("#LOC_Homestead_Pad_PartUnseen") : "");

        /// <summary>«до людей 104 м» / «до двора 40 м».</summary>
        internal static string People(PadSpot s) => Localizer.Format(s.Yard ? "#LOC_Homestead_Pad_ToYard" : "#LOC_Homestead_Pad_ToPeople", M(Math.Floor(s.PeopleM + 1e-6)));

        /// <summary>«в 120 м к северо-востоку» — from one place of the plan to another.</summary>
        internal static string Way((double E, double N) from, (double E, double N) to)
        {
            double e = to.E - from.E, n = to.N - from.N, m = Math.Sqrt(e * e + n * n);
            int at = (int)Math.Round(Math.Atan2(e, n) * 4 / Math.PI + 8, MidpointRounding.AwayFromZero) % 8;
            return Localizer.Format("#LOC_Homestead_Pad_Way", M(Math.Round(m)), Localizer.Format("#LOC_Homestead_Pad_Way" + at));
        }
    }
}
