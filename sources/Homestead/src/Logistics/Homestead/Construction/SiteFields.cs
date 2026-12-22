using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using Homestead.Solar;
using Homestead.Valve.Core;

namespace Homestead.Construction
{
    /// <summary>
    /// The cells the stations of the fields away from the bases (Solar/SolarFields) are shown in (todo/look-fields-tz.md): made up by
    /// <see cref="FieldRules"/>, kept for the flight — a station that came or went moves no other; after a load the rows close up. Nothing in
    /// the save. Lives with <see cref="SitePlanes"/>, which shows them as any building without a slab.
    /// </summary>
    internal sealed class SiteFields
    {
        sealed class Places
        {
            public List<(int Id, int Cells)> Wanted = new List<(int, int)>();
            public Dictionary<int, List<GridCell>> Of = new Dictionary<int, List<GridCell>>();
        }

        readonly Dictionary<BaseSite, Places> _fields = new Dictionary<BaseSite, Places>();

        /// <summary>The stations of the field and their cells, the first is the station's own; those that found no room in the circle are not
        /// there.</summary>
        internal List<(ModuleRecord Station, List<GridCell> Cells)> Of(BaseSite field)
        {
            var stations = SolarFields.StationsIn(field).OrderBy(m => m.Id).ToList();
            var cells = new Dictionary<string, int>(StringComparer.Ordinal);
            int CellsOf(string key) => cells.TryGetValue(key, out int n) ? n : cells[key] = SolarFields.CellsOf(field, key);
            var wanted = stations.Select(m => (m.Id, CellsOf(m.Key))).ToList();
            if (!_fields.TryGetValue(field, out var places)) _fields[field] = places = new Places();
            if (!places.Wanted.SequenceEqual(wanted))
            {
                places.Of = FieldRules.Place(wanted, places.Of, South(field), field.Radius);
                places.Wanted = wanted;
            }
            return stations.Where(m => places.Of.ContainsKey(m.Id)).Select(m => (m, places.Of[m.Id])).ToList();
        }

        /// <summary>The stations of the field look to the equator: south of it — to the north, turned.</summary>
        internal static bool South(BaseSite field) => field.Latitude < 0;
    }
}
