using System.Globalization;
using System.Linq;
using Homestead.Bases.Core;
using UnityEngine;
using Homestead;

namespace Homestead.Bases
{
    /// <summary>
    /// Difficulty settings of bases with coordinates (roadmap item 1). Off: depots work as upstream, one depot per biome.
    /// </summary>
    public class BasesOptions : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_Bases", toolTip = "#LOC_Homestead_Set_Bases_Tip", autoPersistance = true)]
        public bool BasesWithCoordinates = true;

        [GameParameters.CustomIntParameterUI("#LOC_Homestead_Set_BaseRadius", toolTip = "#LOC_Homestead_Set_BaseRadius_Tip", autoPersistance = true, minValue = 200, maxValue = 5000, stepSize = 100)]
        public int BaseRadius = 1000;

        [GameParameters.CustomIntParameterUI("#LOC_Homestead_Set_SiteSlope", toolTip = "#LOC_Homestead_Set_SiteSlope_Tip", autoPersistance = true, minValue = 1, maxValue = 20, stepSize = 1)]
        public int SiteSlope = 5;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_RequireScan", toolTip = "#LOC_Homestead_Set_RequireScan_Tip", autoPersistance = true)]
        public bool RequireScan = true;

        [GameParameters.CustomIntParameterUI("#LOC_Homestead_Set_ScanCoverage", toolTip = "#LOC_Homestead_Set_ScanCoverage_Tip", autoPersistance = true, minValue = 50, maxValue = 100, stepSize = 5)]
        public int ScanCoverage = 95;

        /// <summary>И0 (stage 8): «Радиация на базах», off by default: Aevumin (8.3, Homestead.Aevumin), the berms of the buildings with
        /// people and the reactors' zones (8.5, Radiation/BermSites, Construction/BaseZones). Here, not in a group of its own: a page of
        /// the settings holds three groups.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_Radiation", toolTip = "#LOC_Homestead_Set_Radiation_Tip", autoPersistance = true)]
        public bool Radiation = false;

        /// <summary>РД44 (8.7): «Толстая защита жилья», on by default: the choice of a wall at the cabins that got it by
        /// Patches/HabitatWall.cfg. Off — no choice there; the walls that stand keep their mass and their effect. The drones' module
        /// and the crane operator's cab have the choice always.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_ThickWalls", toolTip = "#LOC_Homestead_Set_ThickWalls_Tip", autoPersistance = true)]
        public bool ThickWalls = true;

        /// <summary>А8: «Ступени потребностей посёлка», on by default (Colonies/Settlements). Off — a colony grows by beds and life support
        /// alone, as before 0.9.14.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_SettlementNeeds", toolTip = "#LOC_Homestead_Set_SettlementNeeds_Tip", autoPersistance = true)]
        public bool SettlementNeeds = true;

        /// <summary>«Разведка жил», on by default: the tab «Разведка» of the colonies window (ColonyUI/ProspectTab,
        /// todo/homestead-scan-deposits.md) — the veins of every biome of a body as ranges by the SCANsat scan, exact after a survey.
        /// Off — no tab; nothing else changes.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_Prospecting", toolTip = "#LOC_Homestead_Set_Prospecting_Tip", autoPersistance = true)]
        public bool Prospecting = true;

        /// <summary>«Приёмка кораблей», on by default (todo/accept-tz.md, ПМ19): the tab «Приёмка» of the colonies window in flight
        /// (Homestead.Acceptance) — a real ship with a reactor or a plant joins a node by a day's measurement. Off — no tab; a
        /// measurement going is taken back.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_Acceptance", toolTip = "#LOC_Homestead_Set_Acceptance_Tip", autoPersistance = true)]
        public bool ShipAcceptance = true;

        /// <summary>«Здания баз на местности», on by default (todo/base-look-tz.md): the modules on slabs are seen in flight as buildings
        /// (Construction/SitePlanes, SiteBuildings). Off — bare slabs. Only the look.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_Buildings", toolTip = "#LOC_Homestead_Set_Buildings_Tip", autoPersistance = true)]
        public bool BaseBuildings = true;

        /// <summary>«Груз маршрутов в пути», on by default (todo/freight-tz.md Ф2, ГМ33): what is given to a route comes to the other depot after the ship's way, and
        /// after its launch window; parcels wait for the window too. Off — at once, parcels after their way alone; what is on the way comes at once.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_CargoOnWay", toolTip = "#LOC_Homestead_Set_CargoOnWay_Tip", autoPersistance = true)]
        public bool CargoOnWay = true;

        /// <summary>«Дороги», on by default (todo/roads-tz.md, ТС44): the tab «Дороги» of the colonies window, building ways, giving cargo and parcels to them. Off — nothing new: what is
        /// built stands, what goes goes and may be taken off, a way being built waits with a reason.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_Roads", toolTip = "#LOC_Homestead_Set_Roads_Tip", autoPersistance = true)]
        public bool Roads = true;

        /// <summary>«Обучение на базах», on by default (todo/training-tz.md, ТУ19): the academies and the courses of the bases. Off — no new academy and no new course; those going go to their
        /// end. A guest may settle whatever it says.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_BaseTraining", toolTip = "#LOC_Homestead_Set_BaseTraining_Tip", autoPersistance = true)]
        public bool BaseTraining = true;

        private static BasesOptions Current => HighLogic.CurrentGame?.Parameters?.CustomParams<BasesOptions>();

        public static bool RequireScanOn => Current?.RequireScan ?? false;
        public static double ScanThreshold => (Current?.ScanCoverage ?? 95) / 100d;

        public static bool IsOn => Current?.BasesWithCoordinates ?? false;
        public static bool RadiationOn => Current?.Radiation ?? false;
        public static bool SettlementNeedsOn => Current?.SettlementNeeds ?? false;
        public static bool ThickWallsOn => Current?.ThickWalls ?? true;
        public static bool ProspectingOn => Current?.Prospecting ?? false;
        public static bool AcceptanceOn => Current?.ShipAcceptance ?? false;
        public static bool BuildingsOn => Current?.BaseBuildings ?? false;
        public static bool CargoOnWayOn => Current?.CargoOnWay ?? false;
        public static bool RoadsOn => Current?.Roads ?? false;
        public static bool BaseTrainingOn => Current?.BaseTraining ?? false;
        public static double Radius => Current?.BaseRadius ?? 1000;
        public static double MinRadius => 200;
        public static double MaxSlope => Current?.SiteSlope ?? 5;

        public override string Section => "HomesteadColonies";   // «Homestead: колонии» (Homestead_GameParameters)
        public override string DisplaySection => "#LOC_Homestead_Set_Colonies";
        public override string Title => KSP.Localization.Localizer.Format("#LOC_Homestead_Set_BasesTitle");
        public override int SectionOrder => 1;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        public override bool HasPresets => false;
    }

    /// <summary>Keeps the bases and the fields of solar stations in the save (SCENARIO BasesScenario { BASE { ... } FIELD { ...; owner } }).</summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames,
        GameScenes.SPACECENTER, GameScenes.FLIGHT, GameScenes.TRACKSTATION, GameScenes.EDITOR)]
    public class BasesScenario : ScenarioModule
    {
        /// <summary>Bases of the current game. Static so the depot code can reach it without the scenario instance.</summary>
        public static readonly BaseCatalog Catalog = new BaseCatalog();

        public override void OnLoad(ConfigNode node)
        {
            Catalog.Clear();
            Homestead.Solar.SolarSites.OnSaveLoaded();   // the jobs of the old bases' objects are dropped
            foreach (var n in node.GetNodes("BASE").Concat(node.GetNodes("FIELD")))
            {
                var site = new BaseSite
                {
                    Body = n.GetValue("body"),
                    Biome = n.GetValue("biome"),
                    Name = n.GetValue("name"),
                    Owner = n.name == "FIELD" ? n.GetValue("owner") : null,
                };
                double.TryParse(n.GetValue("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out site.Latitude);
                double.TryParse(n.GetValue("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out site.Longitude);
                double.TryParse(n.GetValue("radius"), NumberStyles.Float, CultureInfo.InvariantCulture, out site.Radius);
                if (string.IsNullOrEmpty(site.Body) || string.IsNullOrEmpty(site.Name))
                    continue;
                // И3: the radiation level kept since the founding (absent before 0.8.71; unreadable — counted again at the catch-up)
                var bad = new System.Collections.Generic.List<string>();
                site.Radiation = Homestead.Radiation.Core.SiteRadiation.Load(k => n.GetValue(k), bad);
                if (bad.Count > 0)
                    Debug.LogError($"[Homestead] bases: radiation level of {site.Body}:{site.Name} not read ({string.Join(", ", bad.ToArray())}) — counted again");
                // Д3: the light of the place kept since the founding (absent before 0.8.74; unreadable — counted again)
                var solBad = new System.Collections.Generic.List<string>();
                site.Solar = Homestead.Solar.Core.SiteSolar.Load(k => n.GetValue(k), solBad);
                if (solBad.Count > 0)
                    Debug.LogError($"[Homestead] bases: the light of {site.Body}:{site.Name} not read ({string.Join(", ", solBad.ToArray())}) — counted again");
                try
                {
                    if (n.name == "FIELD") Catalog.AddField(site);
                    else Catalog.Add(site);
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("[Homestead] bases: skipped a base on load: " + e.Message);
                }
            }
        }

        public override void OnSave(ConfigNode node)
        {
            foreach (var site in Catalog.Bases.Concat(Catalog.Fields))
            {
                var n = node.AddNode(site.IsField ? "FIELD" : "BASE");
                if (site.IsField) n.AddValue("owner", site.Owner);
                n.AddValue("body", site.Body);
                n.AddValue("biome", site.Biome);
                n.AddValue("name", site.Name);
                n.AddValue("lat", site.Latitude.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("lon", site.Longitude.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("radius", site.Radius.ToString("R", CultureInfo.InvariantCulture));
                site.Radiation?.Save((k, v) => n.AddValue(k, v));
                site.Solar?.Save((k, v) => n.AddValue(k, v));
            }
        }

        bool _caughtUp;

        /// <summary>The first frame after the load (every scenario and Kerbalism have loaded): bases and anchored nodes without a
        /// radiation level get it (И3, once — <see cref="Homestead.Radiation.RadiationSites.CatchUp"/>), surveyed biomes — the map
        /// veins that came to the mod later (<see cref="Homestead.Prospect.LateVeins.CatchUp"/>), and places without a light for
        /// solar stations (Д3 — <see cref="Homestead.Solar.SolarSites.CatchUp"/>, not in the editor). Every frame out of the editor:
        /// the horizon of a queued place a few ms on (<see cref="Homestead.Solar.SolarSites.Pump"/>).</summary>
        void Update()
        {
            bool editor = HighLogic.LoadedSceneIsEditor;
            if (!_caughtUp)
            {
                _caughtUp = true;
                var registry = FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
                try
                {
                    Homestead.Radiation.RadiationSites.CatchUp(registry);
                }
                catch (System.Exception e)
                {
                    Debug.LogError("[Homestead] radiation: the places of the save not counted (next scene tries again): " + e);
                }
                try
                {
                    Homestead.Prospect.LateVeins.CatchUp(registry);
                }
                catch (System.Exception e)
                {
                    Debug.LogError("[Homestead] late veins: the biomes of the save not asked (next scene tries again): " + e);
                }
                if (!editor)
                    try
                    {
                        Homestead.Solar.SolarSites.CatchUp(registry);
                    }
                    catch (System.Exception e)
                    {
                        Debug.LogError("[Homestead] solar: the places of the save not queued (next scene tries again): " + e);
                    }
            }
            if (!editor)
            {
                Homestead.Solar.SolarSites.Pump();
                Homestead.Colonies.Settlements.Tick();
            }
        }
    }

    /// <summary>
    /// The one place the depot code asks about bases. It identifies a depot by body + "biome" string; with bases on, that
    /// string is the base name ("Highlands #2") when the vessel is inside a base, and the plain biome otherwise
    /// (no depot has that name, so only founding a depot works there).
    /// </summary>
    public static class BaseLocator
    {
        /// <summary>Called from Homestead_AbstractPartModule.GetVesselBiome for landed / splashed vessels.</summary>
        public static string Resolve(Vessel vessel, string biome)
        {
            if (vessel?.mainBody == null)
                return biome;
            return Resolve(vessel.mainBody, biome, vessel.latitude, vessel.longitude);
        }

        /// <summary>The same at a point of the ground.</summary>
        public static string Resolve(CelestialBody body, string biome, double latitude, double longitude)
        {
            if (!BasesOptions.IsOn || body == null || string.IsNullOrEmpty(biome))
                return biome;
            return BasesScenario.Catalog.FindAt(body.name, latitude, longitude, body.Radius)?.Name ?? biome;
        }

        /// <summary>
        /// Founding a depot or a survey: outside every base, plans a new base at the vessel (added by
        /// <see cref="Commit"/> once the depot is really created). Returns the name to use as the depot's biome, or
        /// null with a message for the player. <paramref name="planned"/> is null when no new base is needed.
        /// </summary>
        public static string PlanFounding(Vessel vessel, string biome, out BaseSite planned, out string message) =>
            PlanFounding(vessel, biome, out planned, out message, out _);

        /// <summary>The same; <paramref name="tooClose"/> — refused because another base is too near (the survey's end writes its
        /// file then, todo/survey-timed-tz.md п. 8.7 в).</summary>
        public static string PlanFounding(Vessel vessel, string biome, out BaseSite planned, out string message, out bool tooClose)
        {
            planned = null;
            message = null;
            tooClose = false;
            if (vessel?.mainBody == null || !IsOnSurface(vessel))
                return biome;
            return PlanFounding(vessel.mainBody, biome, vessel.latitude, vessel.longitude, out planned, out message, out tooClose);
        }

        /// <summary>The same at a point of the ground, with no vessel (ФН46: the construction department founds on Kerbin);
        /// <paramref name="biome"/> — the point's biome, or the base's name there (<see cref="Resolve(CelestialBody, string, double, double)"/>).</summary>
        public static string PlanFounding(CelestialBody body, string biome, double latitude, double longitude, out BaseSite planned,
                                          out string message, out bool tooClose)
        {
            planned = null;
            message = null;
            tooClose = false;
            if (!BasesOptions.IsOn || body == null || BasesScenario.Catalog.IsBaseName(body.name, biome))
                return biome;

            message = ScanGate.Check(body, biome, latitude, longitude);
            if (message != null)
                return null;

            var radius = Terrain.BaseRadius(body, latitude, longitude);
            planned = BasesScenario.Catalog.Plan(body.name, biome, latitude, longitude,
                radius, body.Radius, out var overlapping);
            if (planned == null)
            {
                var distance = BaseGeometry.SurfaceDistance(latitude, longitude,
                    overlapping.Latitude, overlapping.Longitude, body.Radius);
                message = Loc.T(overlapping.IsField ? "#LOC_Homestead_Bases_TooCloseField" : "#LOC_Homestead_Bases_TooClose", Homestead.Solar.SolarFields.TitleOf(body.name, overlapping.Name),
                    distance.ToString("N0"), (overlapping.Radius + radius).ToString("N0"));
                tooClose = true;
                return null;
            }
            // 8.5 (РД8): its point not in the zone of a neighbour's reactor (as too near: a survey still writes its file)
            message = Homestead.Construction.BaseZones.FoundingRefusal(body, latitude, longitude, radius);
            if (message != null)
            {
                planned = null;
                tooClose = true;
                return null;
            }
            return planned.Name;
        }

        /// <summary><paramref name="founder"/> — null when no vessel founds it (the construction department, ФН46): the radiation is
        /// counted at the ground.</summary>
        public static void Commit(BaseSite planned, Vessel founder)
        {
            if (planned == null)
                return;
            // И3: the level of the place, once, at the founding vessel's altitude (counted with the switch «Радиация на базах» off too)
            try
            {
                Homestead.Radiation.RadiationSites.OnFounded(planned, founder);
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[Homestead] radiation: the level of the new base {planned.Name} not counted (the next scene counts it): {e}");
            }
            // Д3: the light of the place for solar stations, once — the horizon of the relief over the next frames
            try
            {
                Homestead.Solar.SolarSites.OnFounded(planned, founder);
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[Homestead] solar: the light of the new base {planned.Name} not queued (the next scene does it): {e}");
            }
            BasesScenario.Catalog.Add(planned);
            Debug.Log("[Homestead] bases: founded " + planned);
            ScreenMessages.PostScreenMessage(Loc.T("#LOC_Homestead_Bases_Founded", planned.Name, planned.Radius.ToString("N0")), 8f);
        }

        /// <summary>Landed or splashed away from the space center (KSC statics keep their own depot biome).</summary>
        public static bool IsOnSurface(Vessel vessel)
        {
            switch (vessel.situation)
            {
                case Vessel.Situations.LANDED:
                case Vessel.Situations.SPLASHED:
                case Vessel.Situations.PRELAUNCH:
                    return string.IsNullOrEmpty(vessel.landedAt);
                default:
                    return false;
            }
        }
    }
}
