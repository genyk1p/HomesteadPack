using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using Homestead.Radiation;
using Homestead.Radiation.Core;
using KSP.Localization;

namespace Homestead.Construction
{
    /// <summary>
    /// The reactors' zones on the plan of a base (этап 8.5, И6; rules_radiation.txt РД8; logic — Core/ZoneRules): no building with people
    /// in a reactor's zone, the base's own or a neighbour's. Not kept anywhere: told by the modules' records that stand on the plans
    /// (Valve.Core.ModuleRecord, its square), by their titles where a module was set before the records (0.8.136), and the squares of the
    /// queues. A reactor that joined before the plan has no square — its zone is not known (<see cref="Unplaced"/>). In force with the berms only (BermSites.On): switched on later it binds new squares, nothing
    /// that stands (РД28).
    /// </summary>
    internal static class BaseZones
    {
        /// <summary>A neighbour's reactor reaches this far past the circles, m (the tokamak's zone, 1 070 m, and a cell).</summary>
        const double ReachM = 1100;

        static Dictionary<string, ReactorZone> Table => CampSites.Rules?.Zones;

        /// <summary>The zone of the reactor of this recipe; null — no reactor.</summary>
        public static ReactorZone Of(string recipeKey) =>
            !string.IsNullOrEmpty(recipeKey) && Table != null && Table.TryGetValue(recipeKey, out var z) ? z : null;

        public static ZoneKind KindOf(string recipeKey, IDictionary<string, int> takes, IDictionary<string, int> gives) =>
            new ZoneKind { People = BermRules.HasPeople(takes, gives), Zone = Of(recipeKey) };

        /// <summary>What a module told by its part is to the zones.</summary>
        public static ZoneKind KindOf(JoiningModule m) => KindOf(m?.Key, m?.Recipe?.InputIngredients, m?.Recipe?.OutputIngredients);

        static Dictionary<string, ZoneKind> _byTitle;

        /// <summary>What a module of the plan with no record is, by its title there; a title no recipe of the game has (a removed mod,
        /// another language then) — nothing to the zones.</summary>
        static ZoneKind KindOf(string title)
        {
            if (_byTitle == null)
            {
                var all = new Dictionary<string, ZoneKind>(StringComparer.Ordinal);
                foreach (var m in PartLoader.LoadedPartsList.Where(p => p?.partPrefab != null).SelectMany(p => JoiningModule.VariantsOf(p.partPrefab)))
                    if (!all.ContainsKey(m.LongTitle)) all[m.LongTitle] = KindOf(m);
                _byTitle = all;
            }
            return _byTitle.TryGetValue(title ?? "", out var kind) ? kind : new ZoneKind();
        }

        /// <summary>What a square of the queue holds; queued before 0.9.2 — by its title.</summary>
        static ZoneKind KindOf(JobRecord.Square q) => string.IsNullOrEmpty(q.Key) ? KindOf(q.Title) : new ZoneKind { People = q.People, Zone = Of(q.Key) };

        /// <summary>The zones and the buildings with people round the base <paramref name="site"/> — its own and its neighbours', on its
        /// plane. Null — the zones are not in force.</summary>
        public static ZoneMap MapOf(BaseSite site, CelestialBody b)
        {
            if (site == null || b == null || !BermSites.On) return null;
            var map = new ZoneMap();
            foreach (var other in BasesScenario.Catalog.Bases.Where(o => o.Body == site.Body))
            {
                bool own = other.Name == site.Name;
                if (!own && BaseGeometry.SurfaceDistance(site.Latitude, site.Longitude, other.Latitude, other.Longitude, b.Radius)
                    > site.Radius + other.Radius + ReachM) continue;
                void Add(GridCell c, ZoneKind kind, string title)
                {
                    if (!kind.Minds) return;
                    var (e, n) = PlanGrid.Middle(c);
                    if (!own)
                    {
                        var (lat, lon) = PlanGrid.At(other.Latitude, other.Longitude, e, n, b.Radius);
                        (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, lat, lon, b.Radius);
                        title = other.Name + ": " + title;
                    }
                    map.AddAt(e, n, kind, title);
                }
                var records = (Valve.DebtValve.DepotOf(other.Body, other.Name)?.Modules ?? new List<Valve.Core.ModuleRecord>()).Where(r => r.CellId > 0)
                    .GroupBy(r => r.CellId).ToDictionary(g => g.Key, g => g.First());
                foreach (var c in ConstructionScenario.CellsOf(other.Body, other.Name).Where(c => c.HasCell && c.HasModule))
                    Add(c.Cell, records.TryGetValue(c.Id, out var r) ? KindOf(r.Key, r.In, r.Out) : KindOf(c.Module), c.Module);
                foreach (var q in ConstructionScenario.JobsOf(other.Body, other.Name).SelectMany(j => j.Squares).Where(q => q.HasCell))
                    Add(q.Cell, KindOf(q), q.Title);
            }
            return map;
        }

        /// <summary>
        /// The middles of the base's buildings with people and of its reactors, on its plan, m — the modules that stand and those of the queues; whether
        /// the zones are in force or not (the landing places keep off the people always: todo/pad-tz.md, ПЛ14). The terminal is not among the
        /// people: it lodges nobody and stands by the pad (П10).
        /// </summary>
        internal static void Places(BaseSite site, out List<(double E, double N)> people, out List<(double E, double N)> reactors)
        {
            people = new List<(double, double)>();
            reactors = new List<(double, double)>();
            var records = SiteBuildings.RecordsOf(site.Body, site.Name);
            foreach (var c in ConstructionScenario.CellsOf(site.Body, site.Name).Where(c => c.HasCell && c.HasModule))
                Add(c.Cell, records.TryGetValue(c.Id, out var r) ? KindOf(r.Key, r.In, r.Out) : KindOf(c.Module), records.TryGetValue(c.Id, out r) ? r.Key : null, people, reactors);
            foreach (var q in ConstructionScenario.JobsOf(site.Body, site.Name).SelectMany(j => j.Squares).Where(q => q.HasCell)) Add(q.Cell, KindOf(q), q.Key, people, reactors);
        }

        static void Add(GridCell c, ZoneKind kind, string key, List<(double, double)> people, List<(double, double)> reactors)
        {
            var (e, n) = PlanGrid.Middle(c);
            if (kind.Zone != null) reactors.Add((e, n));
            else if (kind.People && !IsTerminal(key)) people.Add((e, n));
        }

        internal static bool IsTerminal(string recipeKey) => recipeKey != null && recipeKey.StartsWith("TERMINAL_", StringComparison.Ordinal);

        /// <summary>The reactors of the node with no square on its plan — their zones are not known.</summary>
        public static int Unplaced(string body, string biome) =>
            Valve.DebtValve.DepotOf(body, biome)?.Modules.Count(m => m.CellId == 0 && Of(m.Key) != null) ?? 0;

        /// <summary>РД8 «точка базы не в чужой зоне»: the reactor's zone a new base's point would lie in, for the refusal; null — none.</summary>
        public static string FoundingRefusal(CelestialBody b, double lat, double lon, double radiusM)
        {
            var at = new BaseSite { Body = b.name, Name = "", Latitude = lat, Longitude = lon, Radius = radiusM };
            var zone = MapOf(at, b)?.ZoneAt(new GridCell(0, 0));
            return zone == null ? null
                : Localizer.Format("#LOC_Homestead_Zone_Founding", zone.Title, Metres(zone.RadiusM), Metres(Math.Sqrt(zone.East * zone.East + zone.North * zone.North)));
        }

        /// <summary>В-acc-2 (ПМВ2 = Б): why a real ship with a running reactor of the recipe <paramref name="recipeKey"/> may not join the node from where it
        /// stands: a building with people — of its base or a neighbour's — is nearer than the reactor's zone asks. Null — it may: no
        /// reactor, in orbit, the zones not in force. Asked once, the ship's place is kept nowhere; buildings with no square (joined
        /// before the plan) are not known. </summary>
        public static string ShipRefusal(Vessel v, string recipeKey)
        {
            var zone = Of(recipeKey);
            if (zone == null || !v.LandedOrSplashed) return null;
            var at = new BaseSite { Body = v.mainBody.name, Name = "", Latitude = v.latitude, Longitude = v.longitude, Radius = 0 };
            var near = MapOf(at, v.mainBody)?.Nearest(0, 0);
            double need = ZoneMap.NeedsM(zone);
            return near == null || near.Value.M >= need - 1e-6 ? null
                : Localizer.Format("#LOC_Homestead_Zone_Ship", near.Value.Title, Metres(Math.Floor(near.Value.M)), Metres(Math.Ceiling(need)));
        }

        /// <summary>Why <paramref name="title"/> found no square the zones allow: a reactor — the radius of the base it asks for the
        /// buildings with people there are and come; a building — the reactor's zone.</summary>
        public static string Refusal(BaseSite site, string title, ZoneKind kind, int peopleCells)
        {
            if (kind.Zone == null) return Localizer.Format("#LOC_Homestead_Zone_NoRoomPeople", title, site.Name);
            int r = ZoneRules.MinRadius(kind.Zone, peopleCells);
            return r > 0 && r > site.Radius
                ? Localizer.Format("#LOC_Homestead_Zone_NoRoomRadius", title, Metres(kind.Zone.RadiusM), site.Name, Metres(site.Radius), Metres(r))
                : Localizer.Format("#LOC_Homestead_Zone_NoRoom", title, Metres(kind.Zone.RadiusM), site.Name);
        }

        internal static string Metres(double m)
        {
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            return UI.Core.NumberFormat.Whole(Math.Round(m), ru) + (ru ? " м" : " m");
        }
    }
}
