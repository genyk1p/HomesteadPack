using System;
using System.Collections.Generic;
using System.Linq;

// The reactors' zones on the plans of the bases (этап 8.5, И6; rules_radiation.txt РД8, 3.5). No KSP or Unity types, compiled into
// Homestead.Tests too. The game's side — Construction/BaseZones.cs, BasePlan.cs.
namespace Homestead.Construction.Core
{
    /// <summary>A reactor's zone (Economy/Construction.cfg, by its recipe).</summary>
    public sealed class ReactorZone
    {
        /// <summary>No building with people nearer than this to the reactor's core, m.</summary>
        public double RadiusM;
        /// <summary>The cells of its radiators' field, round the core inside the base (AreaRules.Field).</summary>
        public int FieldCells;

        /// <summary>The field's radius round the core, m (a disc of its cells' area).</summary>
        public double FieldM => Math.Sqrt(Math.Max(0, FieldCells) * PlanGrid.CellM * PlanGrid.CellM / Math.PI);
    }

    /// <summary>What a module is to the zones: a building with people, a reactor (its zone), or neither.</summary>
    public sealed class ZoneKind
    {
        public bool People;
        public ReactorZone Zone;

        public bool Minds => People || Zone != null;
    }

    /// <summary>
    /// The zones that touch a base's plan and the buildings with people they mind, in metres east and north of the base's centre — its
    /// own and its neighbours'. A building with people stands with its whole cell out of every zone; a reactor — where its zone holds
    /// none, with its radiators' field inside the circle (РД8).
    /// </summary>
    public sealed class ZoneMap
    {
        /// <summary>Half the diagonal of a cell, m: the whole cell is out of the zone (the model's margin, radiation_r4.py).</summary>
        public static readonly double HalfDiagonalM = PlanGrid.CellM * Math.Sqrt(2) / 2;

        public sealed class Core
        {
            public double East, North, RadiusM;
            public string Title = "";
        }

        public readonly List<Core> Cores = new List<Core>();
        public readonly List<(double East, double North, string Title)> People = new List<(double, double, string)>();

        public ZoneMap Copy()
        {
            var m = new ZoneMap();
            m.Cores.AddRange(Cores);
            m.People.AddRange(People);
            return m;
        }

        /// <summary>A module stands in (or takes) this cell from now on.</summary>
        public void Add(GridCell c, ZoneKind kind, string title)
        {
            var (e, n) = PlanGrid.Middle(c);
            AddAt(e, n, kind, title);
        }

        public void AddAt(double east, double north, ZoneKind kind, string title)
        {
            if (kind == null || double.IsNaN(east) || double.IsNaN(north)) return;
            if (kind.People) People.Add((east, north, title ?? ""));
            if (kind.Zone != null) Cores.Add(new Core { East = east, North = north, RadiusM = kind.Zone.RadiusM, Title = title ?? "" });
        }

        static double Distance(double e0, double n0, double e1, double n1) => Math.Sqrt((e0 - e1) * (e0 - e1) + (n0 - n1) * (n0 - n1));

        /// <summary>The nearest building with people to a point, and how far it is, m; null — there is none. A reactor that is not on the plan
        /// (a real ship, Acceptance) asks for <see cref="NeedsM"/> of it.</summary>
        public (string Title, double M)? Nearest(double east, double north) =>
            People.Select(p => ((string Title, double M)?)(p.Title, Distance(east, north, p.East, p.North))).OrderBy(p => p.Value.M).FirstOrDefault();

        /// <summary>No middle of a cell with people nearer than this to the core, m: the zone and the cell's corner.</summary>
        public static double NeedsM(ReactorZone zone) => zone.RadiusM + HalfDiagonalM;

        /// <summary>The reactor whose zone the cell touches (its whole cell is not out of it); null — none.</summary>
        public Core ZoneAt(GridCell c)
        {
            var (e, n) = PlanGrid.Middle(c);
            return Cores.FirstOrDefault(z => Distance(e, n, z.East, z.North) < z.RadiusM + HalfDiagonalM - 1e-6);
        }

        /// <summary>The module may stand in the cell of a base of <paramref name="radiusM"/>, the zones' word.</summary>
        public bool Allows(GridCell c, ZoneKind kind, double radiusM)
        {
            if (kind == null || !kind.Minds) return true;
            if (kind.People && ZoneAt(c) != null) return false;
            if (kind.Zone == null) return true;
            var (e, n) = PlanGrid.Middle(c);
            if (Math.Sqrt(e * e + n * n) > radiusM - Math.Max(kind.Zone.FieldM, PlanGrid.CellM / 2) + 1e-6) return false;
            return People.All(p => Distance(e, n, p.East, p.North) >= kind.Zone.RadiusM + HalfDiagonalM - 1e-6);
        }

        /// <summary>How deep from the outermost cell a reactor may take «the edge» lies, m; how many cells of it are looked at.</summary>
        const double EdgeBandM = 30;
        const int EdgeCells = 60;

        /// <summary>
        /// РД8 «реактор у края, жильё серпом у противоположного края»: the cells for a reactor at the edge of the base (a band of 30 m from
        /// the outermost one its zone and field allow) from which the buildings with people still to come (<paramref name="need"/>) have
        /// their cells — beside the reactors of the base first (their zones lie one over another), then the outermost; not more than
        /// <see cref="EdgeCells"/>. Empty — none. <paramref name="nearestFirst"/> — the cells of the circle (PlanGrid.ByDistance).
        /// </summary>
        public List<GridCell> AtEdge(IReadOnlyList<GridCell> nearestFirst, Func<GridCell, bool> free, ZoneKind reactor, double radiusM, int need)
        {
            var found = new List<GridCell>();
            if (reactor?.Zone == null) return found;
            var band = new List<(GridCell C, double Out, double ToCore)>();
            double outermost = -1;
            for (int i = nearestFirst.Count - 1; i >= 0; i--)
            {
                var c = nearestFirst[i];
                var (e, n) = PlanGrid.Middle(c);
                double at = Math.Sqrt(e * e + n * n);
                if (outermost >= 0 && at < outermost - EdgeBandM) break;
                if (!free(c) || !Allows(c, reactor, radiusM)) continue;
                if (outermost < 0) outermost = at;
                band.Add((c, at, Cores.Count == 0 ? 0 : Cores.Min(z => Distance(e, n, z.East, z.North))));
            }
            int tried = 0;
            foreach (var (c, _, _) in band.OrderBy(b => b.ToCore).ThenByDescending(b => b.Out))
            {
                if (found.Count >= EdgeCells || ++tried > 4 * EdgeCells) break;
                if (LeavesRoom(nearestFirst, free, c, reactor, need)) found.Add(c);
            }
            return found;
        }

        /// <summary>With the reactor in the cell, <paramref name="need"/> free cells are left out of the zones for the buildings with people to
        /// come.</summary>
        public bool LeavesRoom(IReadOnlyList<GridCell> nearestFirst, Func<GridCell, bool> free, GridCell at, ZoneKind reactor, int need)
        {
            var with = Copy();
            with.Add(at, reactor, "");
            int room = 0;
            foreach (var p in nearestFirst)
            {
                if (room >= need) break;
                if (!p.Equals(at) && free(p) && with.ZoneAt(p) == null) room++;
            }
            return room >= need;
        }
    }

    public static class ZoneRules
    {
        /// <summary>The cells of a circle of <paramref name="radiusM"/> out of the zone of a reactor set at its edge (its field inside):
        /// the model's cells_outside.</summary>
        public static int CellsOutside(double radiusM, ReactorZone z)
        {
            double cx = -(radiusM - z.FieldM);
            int n = 0, k = (int)Math.Floor(radiusM / PlanGrid.CellM) + 1;
            for (int i = -k; i <= k; i++)
                for (int j = -k; j <= k; j++)
                {
                    double x = i * PlanGrid.CellM, y = j * PlanGrid.CellM;
                    if (x * x + y * y > (radiusM - 5) * (radiusM - 5)) continue;
                    if (Math.Sqrt((x - cx) * (x - cx) + y * y) >= z.RadiusM + ZoneMap.HalfDiagonalM) n++;
                }
            return n;
        }

        /// <summary>The least radius of a base where the reactor leaves <paramref name="need"/> cells for buildings with people, m (steps
        /// of 5 m from 200; the model's min_R, [r4 A7]); 0 — none up to 5 km.</summary>
        public static int MinRadius(ReactorZone z, int need)
        {
            for (int r = Math.Max(200, (int)((z.RadiusM + z.FieldM) / 2 - 20) / 5 * 5); r <= 5000; r += 5)
                if (CellsOutside(r, z) >= Math.Max(1, need)) return r;
            return 0;
        }
    }
}
