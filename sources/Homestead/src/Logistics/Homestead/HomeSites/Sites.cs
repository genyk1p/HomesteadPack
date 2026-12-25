using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Departments;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.HomeSites.Core;
using Homestead.UI.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.HomeSites
{
    /// <summary>
    /// The construction department on Kerbin's surface (Ф-19; rules_finance.txt ФН42, ФН43, ФН44, ФН46): it founds a depot at a point and
    /// puts up modules of a colony at a depot — its kerbals, no ship, no flight. The window (<see cref="SitesWindow"/>) and MCP call it.
    /// A job is paid when it is queued — the VAB's price of the part with its experience, the slab's concrete — and stands in the
    /// department's queue with the buildings (Finance/Core/BuildingQueue: SiteJob). Its work done, <see cref="Tick"/> founds the depot
    /// (the steps of Homestead_DepotModule.EstablishDepot and of the biome's survey, with no vessel and no reward) or joins the module to
    /// its depot as a brigade's work does (CampDeploy.Check, CampDeploy.Join); its piece is counted for experience then. A module the
    /// depot's sums do not close for waits and is tried every second, alone and with the others that wait there. A cancel before it
    /// stands gives the whole price back, the work is lost (as ОТ30).
    /// </summary>
    public static class Sites
    {
        /// <summary>The Space Center's own depot: the name a vessel on its pads gives it (Homestead_AbstractPartModule.KSC_BIOMES).</summary>
        public const string CenterBiome = "KSC";
        const float Every = 1f;
        /// <summary>The ground at a depot's point is measured over so many metres each way.</summary>
        const double SlopeOver = 100;

        static float _next;
        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_KSite_" + key, args);
        static string Failed => Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static IRegistryCollection Registry => Routes.Fleets.Registry;
        static FinanceScenario Fin => FinanceScenario.Instance;

        public static CelestialBody Home => FlightGlobals.GetHomeBody();

        static void SayOnce(string key, string text)
        {
            if (_said.Add(key)) Debug.LogError(text);
        }

        /// <summary>A save is (re)loaded (FinanceScenario.LoadQueues): its jobs' ids are its own — their failures are said again.</summary>
        internal static void Loaded()
        {
            _said.Clear();
            _lightAsked.Clear();
        }

        internal static string Money(double v) => NumberFormat.Whole(v, Ru) ?? "0";
        internal static string T(double v) => v < 0.005 ? "0" : NumberFormat.Number(v, v < 10 ? 2 : 1, Ru) ?? "0";
        internal static string Coordinates(double lat, double lon) =>
            L("Coordinates", NumberFormat.Number(Math.Abs(lat), 3, Ru), L(lat < 0 ? "South" : "North"),
              NumberFormat.Number(Math.Abs(lon), 3, Ru), L(lon < 0 ? "West" : "East"));

        /// <summary>The jobs of the department on Kerbin, in the queue's order.</summary>
        public static IEnumerable<SiteJob> All => Fin?.Buildings.Jobs.OfType<SiteJob>() ?? Enumerable.Empty<SiteJob>();

        internal static SiteJob Job(string id) => All.FirstOrDefault(j => j.FacilityId == id);

        /// <summary>The depots on Kerbin's surface that stand, the Space Center's first.</summary>
        internal static List<IDepot> Depots() =>
            Registry?.GetDepots().Where(d => d.IsEstablished && Colonies.Places.IsHomeSurfaceDepot(d.Body, d.Biome))
                .OrderBy(d => d.Biome == CenterBiome ? 0 : 1).ThenBy(d => d.Biome, StringComparer.Ordinal).ToList() ?? new List<IDepot>();

        /// <summary>What the job puts up and where, for the player: a depot with its biome and point, a module with its depot.</summary>
        public static string Title(SiteJob j) =>
            j.IsDepot ? (j.Center ? L("TitleDepotCenter") : L("TitleDepot", BiomeTitle(j.Biome), Coordinates(j.Lat, j.Lon)))
                : L("TitleModule", j.Name, j.Body + ":" + j.Biome);

        internal static string BiomeTitle(string biome)
        {
            var home = Home;
            string t = home == null ? null : ScienceUtil.GetBiomedisplayName(home, biome);
            t = string.IsNullOrEmpty(t) ? biome ?? "" : t.LocalizeRemoveGender();
            return t.Length == 0 ? t : char.ToUpper(t[0]) + t.Substring(1);   // the game's Russian biomes are in lower case
        }

        static List<string> _dryBiomes;

        /// <summary>Kerbin's biomes with dry ground, by the player's name: looked at once a game (a cell of each is enough, a sea's all).</summary>
        internal static List<string> DryBiomes()
        {
            if (_dryBiomes != null) return _dryBiomes;
            var home = Home;
            var height = Bases.Terrain.Height(home);
            return _dryBiomes = ScanGate.Biomes(home).Where(b => !home.ocean || ScanGate.Cells(home, b).Any(c => height(c.Key, c.Value) >= 1))
                .OrderBy(BiomeTitle, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>What the job does now, for the player: built and waits (why), its slab sets, its slab is to be cast; "" — in its turn.</summary>
        public static string State(SiteJob j)
        {
            double now = FinanceScenario.Now();
            if (j.Done) return j.Why == null ? L("StateReady") : L("StateWaits", j.Why);
            if (j.Why != null) return j.Why;
            if (j.Setting(now)) return L("StateSetting", Jobs.Days((j.SetUT - now) / Routes.Fleets.DaySeconds));
            return j.SlabToCast ? L("StateSlab", T(j.SlabT)) : "";
        }

        /// <summary>Days until the department, at its output of now, has done its queue and <paramref name="more"/> t after it.</summary>
        internal static double Days(double more)
        {
            var fin = Fin;
            if (fin == null) return double.PositiveInfinity;
            double left = fin.Buildings.Jobs.Where(j => !j.Done).Sum(j => j.Left);
            return (fin.ConstructionReadyUT(left + more) - FinanceScenario.Now()) / Routes.Fleets.DaySeconds;
        }

        internal static string NotReady()
        {
            if (!Finances.Enabled || Finances.Model == null) return L("FinanceOff");
            if (Fin != null && Registry != null && ConstructionScenario.IsLoaded && Home != null) return null;
            if (_said.Add("notready"))
                Debug.LogWarning($"[Homestead] Kerbin sites: not ready — finance {Fin != null}, depots {Registry != null}, " +
                                 $"construction {ConstructionScenario.IsLoaded}, home body {Home != null}");
            return Localizer.Format("#LOC_Homestead_Dept_NotReady");
        }

        // ------------------------------------------------------------------ a depot

        static AvailablePart _depotPart;
        static bool _depotLooked;

        /// <summary>The part of a depot (Homestead_Depot): its price, mass and tech node are the depot's.</summary>
        internal static AvailablePart DepotPart
        {
            get
            {
                if (_depotLooked) return _depotPart;
                _depotLooked = true;
                // the surveying parts' module descends from the depot's: the depot's own only
                _depotPart = PartLoader.LoadedPartsList
                    .Where(p => p?.partPrefab != null && !p.TechHidden
                                && p.partPrefab.FindModulesImplementing<Homestead_DepotModule>().Any(m => m.GetType() == typeof(Homestead_DepotModule)))
                    .OrderBy(p => p.cost).FirstOrDefault();
                if (_depotPart == null) Debug.LogError("[Homestead] Kerbin sites: no part of a depot (Homestead_DepotModule) in the game — none can be founded");
                return _depotPart;
            }
        }

        static bool Researched(AvailablePart p) =>
            HighLogic.CurrentGame == null || HighLogic.CurrentGame.Mode == Game.Modes.SANDBOX || ResearchAndDevelopment.Instance == null
            || ResearchAndDevelopment.PartModelPurchased(p) || ResearchAndDevelopment.IsExperimentalPart(p);

        /// <summary>A depot as its queueing would go: see <see cref="CheckDepot"/>.</summary>
        internal sealed class DepotPlan
        {
            public string Biome, Refusal;
            public double Lat, Lon, MassT, Price = double.NaN, Pieces, Multiplier = 1;
            public bool Center;
        }

        /// <summary>The price and mass of a depot now, without a place; <see cref="DepotPlan.Refusal"/> — the part's or the module's.</summary>
        internal static DepotPlan CheckDepotPart()
        {
            var p = new DepotPlan { Refusal = NotReady() };
            if (p.Refusal != null) return p;
            var part = DepotPart;
            if (part == null)
            {
                p.Refusal = Failed;
                return p;
            }
            p.MassT = part.partPrefab.mass;
            p.Price = Ships.ShipCopies.VabPrice(part, 0, out p.Pieces, out p.Multiplier);
            p.Refusal = UnitsRefusal(UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>());
            if (p.Refusal != null) return p;
            if (!Researched(part)) p.Refusal = L("DepotLocked", ResearchAndDevelopment.GetTechnologyTitle(part.TechRequired));
            else if (!(p.Price >= 0) || !(p.MassT > 0))
            {
                SayOnce("depot price", $"[Homestead] Kerbin sites: the depot {part.name} priced {p.Price}, mass {p.MassT} — not founded");
                p.Refusal = Failed;
            }
            return p;
        }

        /// <summary>Its veins come with a depot and stay the biome's: none is founded while the units table is broken (as a survey).</summary>
        static string UnitsRefusal(Homestead_ScenarioModule scenario)
        {
            if (scenario == null) return Failed;
            string why = Surveys.BiomeSurvey.UnitsRefusal(scenario.Configuration, out string missing);
            if (why != null) SayOnce("units", "[Homestead] Kerbin sites: no depot is founded — no VEIN or no step in Economy/Units.cfg for " + missing);
            return why;
        }

        /// <summary>
        /// Whether the department may found a depot at the point (<paramref name="center"/> — the Space Center's own), nothing changed: its
        /// part researched, dry and flat enough ground, no base or depot there or too near (in the queue too), the money (ФН16).
        /// </summary>
        internal static DepotPlan CheckDepot(double lat, double lon, bool center)
        {
            var p = CheckDepotPart();
            p.Center = center;
            if (p.Refusal != null) return p;
            var home = Home;
            if (center && !CenterPoint(out lat, out lon))
            {
                p.Refusal = Failed;
                return p;
            }
            if (!(Math.Abs(lat) <= 90) || !(Math.Abs(lon) <= 180))
            {
                p.Refusal = L("BadPoint");
                return p;
            }
            p.Lat = lat;
            p.Lon = lon;
            p.Biome = ScienceUtil.GetExperimentBiome(home, lat, lon);
            p.Refusal = (center ? null : GroundRefusal(home, lat, lon)) ?? PlaceRefusal(p, home, out _, out _);
            if (p.Refusal != null) return p;
            foreach (var j in All.Where(j => j.IsDepot))
            {
                if (center != j.Center) continue;   // the Space Center's depot is no base: it holds no ground of its own
                if (center || !BasesOptions.IsOn)
                {
                    if (center || j.Biome == p.Biome) p.Refusal = L("DepotQueued");
                }
                else
                {
                    double d = BaseGeometry.SurfaceDistance(lat, lon, j.Lat, j.Lon, home.Radius);
                    if (d < Bases.Terrain.BaseRadius(home, lat, lon) + Bases.Terrain.BaseRadius(home, j.Lat, j.Lon))
                        p.Refusal = L("DepotQueuedNear", Coordinates(j.Lat, j.Lon), NumberFormat.Whole(Math.Round(d), Ru));
                }
                if (p.Refusal != null) return p;
            }
            p.Refusal = Fin.YardRefusal(p.Price);
            return p;
        }

        /// <summary>The Space Center's point.</summary>
        static bool CenterPoint(out double lat, out double lon)
        {
            lat = lon = 0;
            var c = SpaceCenter.Instance;
            if (c == null)
            {
                SayOnce("center", "[Homestead] Kerbin sites: no SpaceCenter in this scene — its point is not known");
                return false;
            }
            lat = c.Latitude;
            lon = c.Longitude;
            return true;
        }

        /// <summary>The department builds on dry ground no steeper than a base's site (ФН46: the place check of the bases).</summary>
        static string GroundRefusal(CelestialBody home, double lat, double lon)
        {
            var height = Bases.Terrain.Height(home);
            double ground = height(lat, lon), slope = FlatSites.Slope(height, lat, lon, home.Radius, SlopeOver);
            if (double.IsNaN(ground) || double.IsNaN(slope))
            {
                SayOnce("ground", $"[Homestead] Kerbin sites: the ground at {lat}, {lon} not read (height {ground}, slope {slope}) — no depot there");
                return Failed;
            }
            if (home.ocean && ground < 1) return L("Water");
            return slope > BasesOptions.MaxSlope
                ? L("Steep", NumberFormat.Number(slope, 1, Ru), NumberFormat.Number(BasesOptions.MaxSlope, 0, Ru)) : null;
        }

        /// <summary>The depot's name at the point and the base to be founded there (null — there is one, or none is needed); else why not.</summary>
        static string PlaceRefusal(DepotPlan p, CelestialBody home, out string name, out BaseSite planned)
        {
            planned = null;
            if (p.Center) name = CenterBiome;
            else
            {
                name = BaseLocator.PlanFounding(home, BaseLocator.Resolve(home, p.Biome, p.Lat, p.Lon), p.Lat, p.Lon, out planned, out string message, out _);
                if (name == null) return message;
            }
            return Registry.TryGetDepot(home.name, name, out var depot) && depot != null && depot.IsEstablished
                ? L("DepotThere", home.name + ":" + name) : null;
        }

        /// <summary>Queues a depot at the point; null — queued (<paramref name="job"/>) and paid, else why not (nothing changed).</summary>
        public static string QueueDepot(double lat, double lon, bool center, out SiteJob job)
        {
            job = null;
            var p = CheckDepot(lat, lon, center);
            if (p.Refusal != null) return p.Refusal;
            var j = new SiteJob
            {
                IsDepot = true, Center = center, Body = Home.name, Biome = p.Biome, Lat = p.Lat, Lon = p.Lon, Part = DepotPart.name,
                Name = DepotPart.title, MassT = p.MassT, Paid = p.Price,
            };
            string why = Fin.QueueSite(j);
            if (why != null) return why;
            job = j;
            Queued(j, p.Pieces, p.Multiplier);
            return null;
        }

        static void Queued(SiteJob j, double pieces, double multiplier)
        {
            Debug.Log($"[Homestead] Kerbin sites: {j.FacilityId} queued — {(j.IsDepot ? "a depot" : "«" + j.Name + "» " + j.Part + " " + j.RecipeKey)} at " +
                      $"{j.Body}:{j.Biome}{(j.IsDepot ? (j.Center ? " (the Space Center)" : $" {j.Lat:F5}, {j.Lon:F5}") : "")}: paid {j.Paid:F2} " +
                      $"(×{multiplier:0.####} at {pieces:0.###} pieces), {j.Total:0.###} t of work{(j.SlabT > 0 ? $", slab {j.SlabT:0.###} t" : "")}");
            Diagnostics.CareerEvents.Fire("site_queued", () => Diagnostics.CareerEvents.F("id", j.FacilityId, "kind", j.IsDepot ? "depot" : "module",
                "part", j.Part, "recipe", j.RecipeKey, "body", j.Body, "biome", j.Biome, "paid", j.Paid, "work_t", j.Total, "slab_t", j.SlabT));
        }

        /// <summary>
        /// The depot founded (ФН46): the steps of Homestead_DepotModule.EstablishDepot with no vessel — the base of its point, the depot, its
        /// recipe — and of a biome's survey: Kerbin is known, so its veins come with it. No reward (ФН44), nothing is marked as rewarded.
        /// Null — founded, <paramref name="name"/> is the depot's; else why not (nothing changed). <paramref name="founded"/> — the depot stands,
        /// also when what comes after it throws.
        /// </summary>
        static string Found(SiteJob j, out string name, out bool founded)
        {
            founded = false;
            var home = Home;
            var p = new DepotPlan { Biome = j.Biome, Lat = j.Lat, Lon = j.Lon, Center = j.Center };
            string why = PlaceRefusal(p, home, out name, out var planned);
            if (why != null) return why;
            var scenario = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>();
            var module = PartLoader.getPartInfoByName(j.Part)?.partPrefab?.FindModuleImplementing<Homestead_DepotModule>();
            var inputs = module == null ? null : Homestead_AbstractPartModule.ParseRecipeIngredientList(module.InputResources);
            var outputs = module == null ? null : Homestead_AbstractPartModule.ParseRecipeIngredientList(module.OutputResources);
            if (scenario == null || inputs == null || outputs == null)
            {
                SayOnce("found " + j.FacilityId, $"[Homestead] Kerbin sites: {j.FacilityId}: the registry's scenario {scenario != null}, the recipe of {j.Part} " +
                                                 $"{inputs != null && outputs != null} — not founded");
                return Failed;
            }
            why = UnitsRefusal(scenario);
            if (why != null) return why;
            var reg = scenario.Registry;
            // measured before anything changes: a failure here leaves the job waiting, not a depot without its veins
            var abundance = Homestead_DepotModule.CalculateAbundance(home, home.TerrainAltitude(j.Lat, j.Lon, true), j.Lat, j.Lon, scenario.Configuration);
            try
            {
                // А6: a save older than the reward marks gets them from its depots, before a new one stands among them
                Colonies.DepotRewards.EnsureSeeded(reg);
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] depot rewards: marks of the save not taken (an old biome may pay again): " + e);
            }
            if (!reg.TryGetDepot(home.name, name, out IDepot depot) || depot == null)
            {
                BaseLocator.Commit(planned, null);
                depot = reg.CreateDepot(home.name, name);
            }
            IDepot pooled = null;
            bool surveyed = depot.IsSurveyed;
            if (!surveyed) pooled = Surveys.BiomeSurvey.Veins(reg, depot, Colonies.Core.DepotRewardRules.BiomeKey(home.name, j.Biome), abundance);
            depot.Establish();
            founded = true;
            depot.NegotiateProvider(outputs);
            depot.NegotiateConsumer(inputs);
            // a base's light is counted by its Commit
            if (depot is Depot d && d.Solar == null && BasesScenario.Catalog.Get(home.name, name) == null)
                Solar.SolarSites.StartAt(d, home, j.Lat, j.Lon);
            Debug.Log($"[Homestead] Kerbin sites: {j.FacilityId}: depot {home.name}:{name} founded at {j.Lat:F5}, {j.Lon:F5} ({j.Biome}); veins " +
                      (surveyed ? "as surveyed before" : pooled != null ? "shared with " + pooled.Biome
                          : "[" + string.Join(", ", abundance.Select(kv => $"{kv.Key} {kv.Value}").ToArray()) + "]"));
            return null;
        }

        /// <summary>The veins a depot of the biome would have, by a point of it — of the biome's pool, when a depot there was surveyed
        /// (what is left of them); for the window, before the founding.</summary>
        internal static string VeinsText(string biome, double lat, double lon)
        {
            var home = Home;
            var scenario = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>();
            if (home == null || scenario == null) return null;
            string key = Colonies.Core.DepotRewardRules.BiomeKey(home.name, biome);
            var pooled = scenario.Registry.GetDepots().FirstOrDefault(d => d.VeinKey == key);
            var veins = pooled != null
                ? pooled.GetResources().Where(r => r.ResourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX))
                    .ToDictionary(r => r.ResourceName, r => r.Available)
                : Homestead_DepotModule.CalculateAbundance(home, home.TerrainAltitude(lat, lon, true), lat, lon, scenario.Configuration);
            // the line says «veins»: their resources' names without the suffix
            string suffix = Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
            string text = Amounts(veins.Where(kv => kv.Value > 0).Select(kv => new KeyValuePair<string, int>(
                Colonies.Units.VeinTitle(kv.Key) ?? kv.Key.Substring(0, kv.Key.Length - suffix.Length), kv.Value)));
            return text.Length == 0 ? L("VeinsNone") : L(pooled != null ? "VeinsLeft" : "Veins", text);
        }

        // ------------------------------------------------------------------ a module

        /// <summary>The modules of a colony the game has, a pair part + recipe each, by title (the ones closed now too).</summary>
        internal static List<(string part, string key)> Pairs()
        {
            if (_pairs != null) return _pairs;
            var list = new List<(string part, string key, string title)>();
            foreach (var p in PartLoader.LoadedPartsList)
            {
                if (p?.partPrefab == null || p.TechHidden) continue;
                foreach (var m in JoiningModule.VariantsOf(p.partPrefab))
                    if (m.IsColonyModule)
                        list.Add((p.name, m.Key, m.LongTitle));
            }
            return _pairs = list.OrderBy(x => x.title, StringComparer.CurrentCulture).Select(x => (x.part, x.key)).ToList();
        }

        static List<(string part, string key)> _pairs;
        static readonly Dictionary<string, ConfigNode> _snapshots = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);

        /// <summary>The packed module of a pair for the checks (nothing paid in it): made once a game — the window asks again and again.</summary>
        static ConfigNode Snapshot(string part, string key)
        {
            string id = part + "|" + key;
            if (!_snapshots.TryGetValue(id, out var n)) _snapshots[id] = n = ModuleBuilds.PlaceNode(part, key, 0);
            return n;
        }

        /// <summary>A module at a depot as its queueing would go: see <see cref="CheckModule"/>.</summary>
        internal sealed class ModulePlan
        {
            public ModuleBuilds.Pair Pair;
            /// <summary>Why it may not be queued now; null — it may.</summary>
            public string Refusal;
            /// <summary>Not open in this game (its tech node, a field trial): the window leaves it out.</summary>
            public bool Closed;
            /// <summary>Never at a depot on Kerbin's surface (a ban, another body's recipe): the window leaves it out too.</summary>
            public bool Banned;
            /// <summary>It may be queued, but it will not stand: what the depot lacks for it once what is queued there stands (SiteSums.Standing).</summary>
            public string Lacks;
            /// <summary>The recipe as it would work there; null — refused before.</summary>
            public IRecipe Recipe;
            public double MassT, SlabT, SlabWork, SetDays, ConcreteF, Price = double.NaN, Pieces, Multiplier = 1;
            /// <summary>The ways of its waste to pick from; null — nothing to ask.</summary>
            public List<Waste.Core.WastePlan> AskRoutes;
            public double Work => MassT + SlabWork;
        }

        /// <summary>
        /// Whether the department may put the module up at the depot <paramref name="body"/>:<paramref name="biome"/>, nothing changed: what a
        /// brigade's work asks (CampDeploy.Check) — its tech node and trial, the bans of Kerbin's surface, one per biome, its light, a
        /// terminal's pad —, then the price and the money (ФН16). The depot's sums do not refuse: the module is kept until they close.
        /// </summary>
        internal static ModulePlan CheckModule(string body, string biome, string part, string key)
        {
            var p = new ModulePlan { Refusal = NotReady() };
            if (p.Refusal != null) return p;
            if (!Colonies.Places.IsHomeSurfaceDepot(body, biome) || !Registry.HasEstablishedDepot(body, biome))
            {
                p.Refusal = Localizer.Format("#LOC_Homestead_Store_DeployNoDepot", body + ":" + biome);
                return p;
            }
            p.Pair = ModuleBuilds.Resolve(part, key, out p.Refusal);
            if (p.Pair == null) return p;
            p.Refusal = p.Pair.Closed;
            p.Closed = p.Refusal != null;
            if (p.Closed) return p;
            var option = p.Pair.Option;
            var node = Snapshot(part, key);
            p.Banned = option != null && (option.NotOnKerbinSurface || option.SpotRefusal(body, biome) != null)
                       || JoiningModule.FromSnapshot(node)?.Recipe is IRecipe r
                          && (Yard.Shipyard.DeployRefusal(r, body, biome, Registry) ?? Roads.RoadSites.YardRefusal(r, body, biome) ?? Training.AcademyRules.DeployRefusal(r, body)) != null;
            var alone = Check(body, biome, new[] { node }, "");
            p.MassT = alone.MassT;
            p.Recipe = alone.Recipes.FirstOrDefault();
            p.Refusal = alone.Missing == null ? alone.Refusal : null;
            if (p.Refusal == null && alone.LightFor != null) p.Refusal = Localizer.Format("#LOC_Homestead_Job_WaitsLight", alone.LightFor);
            if (p.Refusal != null) return p;
            p.AskRoutes = alone.AskRoutes;
            if (option != null && option.OnePerBiome && All.Any(j => !j.IsDepot && j.RecipeKey == key && PlaceKey(j.Body, j.Biome) == alone.PlaceKey))
            {
                p.Refusal = L("OnePerBiomeQueued", p.Pair.Title);
                return p;
            }
            if (p.Recipe != null)
            {
                var recipes = Queued(body, biome);
                recipes.Add(new SiteRecipe(p.Recipe.InputIngredients, p.Recipe.OutputIngredients));
                if (!SiteSums.Standing(Free(alone.Depot), recipes, out var after).Contains(recipes.Count - 1))
                    p.Lacks = Amounts(SiteSums.Missing(after, new[] { recipes[recipes.Count - 1] }));
            }

            var rules = ConstructionParameters.On ? CampSites.Rules : null;
            if (rules?.Slab != null && rules.NeedsSlab(key))
            {
                // ФН43: the slab stays — its concrete at the VAB's price, its work and its days to set
                p.SlabT = Slab(body, biome, rules.Slab);
                p.SlabWork = SlabRules.Work(rules.Slab, p.SlabT);
                p.SetDays = rules.Slab.CureDays;
                var def = PartResourceLibrary.Instance?.GetDefinition(BasePlan.Concrete);
                p.ConcreteF = def != null && def.density > 0 ? p.SlabT / def.density * def.unitCost : 0;
            }
            p.Price = Ships.ShipCopies.VabPrice(p.Pair.Info, p.Pair.Index, out p.Pieces, out p.Multiplier) + p.ConcreteF;
            if (!(p.Price >= 0) || !(p.MassT > 0))
            {
                SayOnce("price|" + part + "|" + key, $"[Homestead] Kerbin sites: «{p.Pair.Title}» priced {p.Price}, mass {p.MassT} — refused");
                p.Refusal = Failed;
                return p;
            }
            p.Refusal = Fin.YardRefusal(p.Price);
            return p;
        }

        static readonly HashSet<string> _lightAsked = new HashSet<string>(StringComparer.Ordinal);
        static int _queuedFrame = -1;
        static string _queuedNode;
        static readonly List<SiteRecipe> _queued = new List<SiteRecipe>();

        /// <summary>What the modules queued at the depot take and give, in the queue's order — read once a frame: the window asks for every
        /// module of its list. One whose recipe does not work there now is left out: it does not stand.</summary>
        static List<SiteRecipe> Queued(string body, string biome)
        {
            string node = body + ":" + biome;
            if (_queuedFrame != Time.frameCount || _queuedNode != node)
            {
                _queued.Clear();
                foreach (var j in All.Where(j => !j.IsDepot && j.Body == body && j.Biome == biome && !Gone(j)))
                    if (Check(body, biome, new[] { Snapshot(j.Part, j.RecipeKey) }, j.Waste).Recipes.FirstOrDefault() is IRecipe r)
                        _queued.Add(new SiteRecipe(r.InputIngredients, r.OutputIngredients));
                _queuedFrame = Time.frameCount;
                _queuedNode = node;
            }
            return _queued.ToList();
        }

        /// <summary>The job's part or recipe is no longer in the game (a mod changed since it was queued): it never stands — the job says so and
        /// what to do, KSP.log once.</summary>
        static bool Gone(SiteJob j)
        {
            string why = null;
            if (j.IsDepot ? PartLoader.getPartInfoByName(j.Part)?.partPrefab != null : ModuleBuilds.Resolve(j.Part, j.RecipeKey, out why) != null) return false;
            j.Why = L("PartGone");
            SayOnce("gone " + j.FacilityId, $"[Homestead] Kerbin sites: {j.FacilityId} «{j.Name}»: {j.Part} {j.RecipeKey} is not in the game ({why ?? "no such part"}) — it " +
                                      "does not stand up; a cancel gives its price back");
            return true;
        }

        /// <summary>What the depot has free, steps a day by resource.</summary>
        static Dictionary<string, int> Free(IDepot depot) =>
            depot.GetResources().GroupBy(r => r.ResourceName).ToDictionary(g => g.Key, g => g.Sum(r => r.Available), StringComparer.Ordinal);

        /// <summary>A depot without a light kept for its solar stations: it is counted now, over the next frames — at its base's point, or at the
        /// Space Center (a vessel founded it and no station came yet). Another depot without a point waits for a vessel, as before.</summary>
        internal static void StartLight(string body, string biome)
        {
            // once a load: a count that failed (it says so itself) is not begun again and again by an open window
            if (!_lightAsked.Add(body + ":" + biome)) return;
            if (Solar.SolarSites.LightOf(body, biome, Registry) != null || Solar.SolarSites.Pending(body, biome) != null) return;
            var site = BasesScenario.Catalog.Get(body, biome);
            if (site != null) Solar.SolarSites.OnFounded(site, null);
            else if (biome == CenterBiome && Registry.GetDepot(body, biome) is Depot d && CenterPoint(out double lat, out double lon))
                Solar.SolarSites.StartAt(d, Home, lat, lon);
        }

        /// <summary>«Power 12, Ore 3» — the steps a day of the resources, as the depots' windows show them.</summary>
        internal static string Amounts(IEnumerable<KeyValuePair<string, int>> steps) =>
            string.Join(", ", steps.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => (Colonies.Units.VeinTitle(kv.Key) ?? kv.Key) + " " + HomesteadUnits.Format(kv.Value)).ToArray());

        /// <summary>A slab's concrete at the depot, t: over the ground of its point — flat, where the depot has no point (the Space Center).</summary>
        static double Slab(string body, string biome, SlabNumbers n)
        {
            var site = BasesScenario.Catalog.Get(body, biome);
            double t = site == null ? double.NaN : BasePlan.SlabTonnesAt(FlightGlobals.GetBodyByName(body), site.Latitude, site.Longitude);
            return double.IsNaN(t) ? SlabRules.Tonnes(n, new double[] { 0 }) : t;
        }

        /// <summary>The batch of packed modules as a brigade's work checks it, with no vessel to tell the place.</summary>
        static DeployPlan Check(string body, string biome, IEnumerable<ConfigNode> modules, string waste)
        {
            var sources = new List<DeploySource>();
            foreach (var n in modules)
                sources.Add(DeploySource.OfHeld(new Place { Id = -1 - sources.Count, Body = body, Biome = biome, Part = n }));   // an id each: the check drops a repeat
            return CampDeploy.Check(body, biome, sources, string.IsNullOrEmpty(waste) ? null : waste, true, PlaceKey(body, biome), StockSite(body, biome));
        }

        /// <summary>The Space Center's depot: its pads and runway serve a terminal (Passengers.Terminals.Refusal).</summary>
        static bool StockSite(string body, string biome) => biome == CenterBiome && BasesScenario.Catalog.Get(body, biome) == null;

        /// <summary>The point of the Space Center's depot; false — another depot (it has its base), or the point is not known.</summary>
        internal static bool StockPoint(string body, string biome, out double lat, out double lon)
        {
            lat = lon = 0;
            return StockSite(body, biome) && Colonies.Places.IsHome(FlightGlobals.GetBodyByName(body)) && CenterPoint(out lat, out lon);
        }

        /// <summary>«body|real biome» of the depot: the Space Center's by its ground, as a vessel on its pads gives it.</summary>
        static string PlaceKey(string body, string biome) =>
            StockSite(body, biome) && CenterPoint(out double lat, out double lon)
                ? Colonies.Core.DepotRewardRules.BiomeKey(body, ScienceUtil.GetExperimentBiome(Home, lat, lon))
                : Colonies.DepotRewards.PlaceKey(body, biome, null);

        /// <summary>Queues the module at the depot; null — queued (<paramref name="job"/>) and paid, else why not (nothing changed).</summary>
        /// <paramref name="waste"/> — the way of its waste picked of <see cref="ModulePlan.AskRoutes"/> (WasteSites.Signature), or null.
        public static string QueueModule(string body, string biome, string part, string key, string waste, out SiteJob job)
        {
            job = null;
            var p = CheckModule(body, biome, part, key);
            if (p.Refusal != null) return p.Refusal;
            var j = new SiteJob
            {
                Body = body, Biome = biome, Part = part, RecipeKey = key, Name = p.Pair.Title, MassT = p.MassT, Paid = p.Price, SlabT = p.SlabT,
                SlabWork = p.SlabWork, SetSeconds = p.SetDays * Routes.Fleets.DaySeconds, Waste = waste ?? "",
            };
            string why = Fin.QueueSite(j);
            if (why != null) return why;
            job = j;
            Queued(j, p.Pieces, p.Multiplier);
            return null;
        }

        // ------------------------------------------------------------------ the end

        /// <summary>The jobs whose work is done are looked at in this frame.</summary>
        public static void Poke() => _next = 0;

        /// <summary>
        /// Once a second (FinanceScenario.Update, every scene but the editor): the jobs whose work is done stand up, or say why they wait.
        /// The modules of a depot each alone while any joins, then those of the rest that join together (they feed each other: SiteSums).
        /// </summary>
        internal static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            var fin = Fin;
            if (fin == null || !fin.Buildings.Jobs.Exists(j => j.Done && j is SiteJob) || NotReady() != null) return;
            var done = All.Where(j => j.Done).ToList();
            var whole = done.Where(j => !Gone(j)).ToList();
            foreach (var j in whole.Where(j => j.IsDepot))
                Guard(new List<SiteJob> { j }, () => StandDepot(j));
            foreach (var node in whole.Where(j => !j.IsDepot).GroupBy(j => j.Body + ":" + j.Biome).ToList())
            {
                var left = node.ToList();
                var recipes = new Dictionary<SiteJob, SiteRecipe>();
                for (bool any = true; any && left.Count > 0;)
                {
                    any = false;
                    foreach (var j in left.ToList())
                    {
                        var one = new List<SiteJob> { j };
                        Guard(one, () =>
                        {
                            var r = StandModules(one, true).Recipes.FirstOrDefault();
                            recipes[j] = r == null ? null : new SiteRecipe(r.InputIngredients, r.OutputIngredients);
                        });
                        if (fin.Buildings.Jobs.Contains(j)) continue;
                        left.Remove(j);
                        any = true;
                    }
                }
                var bySums = left.Where(j => j.BySums && recipes.TryGetValue(j, out var r) && r != null).ToList();
                if (bySums.Count > 1 && Registry.TryGetDepot(bySums[0].Body, bySums[0].Biome, out var depot) && depot != null)
                {
                    var batch = SiteSums.Together(Free(depot), bySums.Select(j => recipes[j]).ToList(), Enumerable.Range(0, bySums.Count)).Select(i => bySums[i]).ToList();
                    if (batch.Count > 1) Guard(batch, () => StandModules(batch, false));
                }
            }
            foreach (var j in done.Where(j => j.Why != null && !j.Told && fin.Buildings.Jobs.Contains(j)))
            {
                j.Told = true;
                Autopause.Autopauses.Event(Autopause.Core.AutopauseKind.BuildingBuilt, L("Waits", Title(j), j.Why));
            }
        }

        /// <summary>One try of <paramref name="jobs"/>: a failure is said once a job, the jobs wait.</summary>
        static void Guard(List<SiteJob> jobs, Action act)
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                foreach (var j in jobs) j.Why = Failed;
                SayOnce("stand " + string.Join(" ", jobs.Select(j => j.FacilityId).ToArray()),
                    $"[Homestead] Kerbin sites: {string.Join(", ", jobs.Select(j => $"{j.FacilityId} «{j.Name}»").ToArray())} did not stand up " +
                    $"(tried again every second, logged once): {e}");
            }
        }

        static void StandDepot(SiteJob j)
        {
            string name;
            bool founded = false;
            try
            {
                j.Why = Found(j, out name, out founded);
            }
            finally
            {
                // the depot stands: the job goes, whatever failed after — another try would find the depot there and wait for ever
                if (founded) Fin.DropSite(j);
            }
            if (j.Why != null) return;
            Count(j);
            string node = j.Body + ":" + name;
            Stood(j, node, L("DepotStood", node));
        }

        /// <summary>The batch joins its depot (CampDeploy.Join, as a brigade's work), its jobs leave the queue; not joined — they stay and
        /// wait, with <paramref name="say"/> the reason is written into them. The batch as it was checked.</summary>
        static DeployPlan StandModules(List<SiteJob> jobs, bool say)
        {
            string body = jobs[0].Body, biome = jobs[0].Biome;
            var plan = Check(body, biome, jobs.Select(j => ModuleBuilds.PlaceNode(j.Part, j.RecipeKey, j.Paid)),
                jobs.Select(j => j.Waste).FirstOrDefault(w => !string.IsNullOrEmpty(w)));
            string refusal = Jobs.Blocked(plan);
            List<string> messages = null;
            bool joined = false;
            if (refusal == null)
            {
                try
                {
                    messages = CampDeploy.Join(plan, out joined);
                    if (!joined) refusal = messages.FirstOrDefault() ?? Failed;
                }
                finally
                {
                    // in the depot from here, whatever fails after: the jobs go, or they would join again in a second
                    if (joined)
                        foreach (var j in jobs) Fin.DropSite(j);
                }
            }
            if (!joined)
            {
                if (say)
                    foreach (var j in jobs)
                    {
                        j.Why = refusal;
                        j.BySums = plan.Missing != null;
                    }
                return plan;
            }
            BasePlan.PlaceJoined(body, biome, plan.Items.Select(i => i.Module));
            string node = body + ":" + biome;
            foreach (var j in jobs)
            {
                Count(j);
                Stood(j, node, L("ModuleStood", j.Name, node));
            }
            foreach (var m in messages.Skip(1)) Messenger.DisplayMessage(m);   // the first says «unpacked»
            return plan;
        }

        /// <summary>ФН42, ФН33: the piece that stands is counted for experience, with the rockets' (Ф24 А).</summary>
        static void Count(SiteJob j)
        {
            try
            {
                var tally = new Ships.ShipCopies.PieceTally();
                ConfigNode node;
                if (j.IsDepot)
                {
                    node = new ConfigNode("PART");
                    new ProtoPartSnapshot(PartLoader.getPartInfoByName(j.Part).partPrefab, null).Save(node);
                }
                else node = ModuleBuilds.PlaceNode(j.Part, j.RecipeKey, j.Paid);
                Ships.ShipCopies.MarkFlown(node, tally);
                if (tally.Pieces.Count > 0) Fin.AddPieces(tally.Pieces);
                FinanceLog.Info($"experience: «{j.Name}» put up on Kerbin: +{tally.Total:0.###} pieces of {string.Join(", ", tally.Pieces.Keys.ToArray())}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] Kerbin sites: the experience of «{j.Name}» ({j.Part} {j.RecipeKey}) not counted: {e}");
            }
        }

        static void Stood(SiteJob j, string node, string text)
        {
            Debug.Log($"[Homestead] Kerbin sites: {j.FacilityId} «{j.Name}» stands at {node}");
            Fin.NoteDone(text);
            Diagnostics.CareerEvents.Fire("site_done", () => Diagnostics.CareerEvents.F("id", j.FacilityId, "kind", j.IsDepot ? "depot" : "module",
                "part", j.Part, "recipe", j.RecipeKey, "node", node, "paid", j.Paid, "work_t", j.Total));
            Autopause.Autopauses.Event(Autopause.Core.AutopauseKind.BuildingBuilt, text);
        }

        // ------------------------------------------------------------------ cancel

        /// <summary>The question before a cancel: what comes back and what is lost.</summary>
        internal static string CancelText(SiteJob j) => L("CancelText", Title(j), Money(j.Paid), T(BuildingQueue.WorkDone(j)), T(j.Total));

        /// <summary>The job is cancelled before it stands: the whole price back, its work lost. The message.</summary>
        public static string Cancel(string id)
        {
            var j = Job(id);
            if (j == null) return L("Gone");
            double done = BuildingQueue.WorkDone(j);
            if (!Fin.CancelSite(j)) return Localizer.Format("#LOC_Homestead_Yard_NoFunds");
            Debug.Log($"[Homestead] Kerbin sites: {j.FacilityId} «{j.Name}» cancelled after {done:0.###} of {j.Total:0.###} t — {j.Paid:F2} given back");
            Diagnostics.CareerEvents.Fire("site_cancel", () => Diagnostics.CareerEvents.F("id", j.FacilityId, "part", j.Part, "recipe", j.RecipeKey,
                "body", j.Body, "biome", j.Biome, "paid", j.Paid, "work_t", j.Total, "done_t", done));
            return L("Cancelled", Title(j), Money(j.Paid));
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.HomeSites.Sites)

        static string Funds() => (Funding.Instance?.Funds ?? double.NaN).ToString("F2", CultureInfo.InvariantCulture);

        /// <summary>Test (MCP, god mode, mcp_* saves): queues a depot at the point, or the Space Center's.</summary>
        public static string McpDepot(double lat, double lon, bool center)
        {
            string before = Funds(), why = QueueDepot(lat, lon, center, out var j);
            return why != null ? "refused: " + why : $"{j.FacilityId}, funds {before} -> {Funds()}\n" + McpList();
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): queues a module at a depot.</summary>
        public static string McpModule(string body, string biome, string part, string key)
        {
            string before = Funds(), why = QueueModule(body, biome, part, key, null, out var j);
            return why != null ? "refused: " + why : $"{j.FacilityId}, funds {before} -> {Funds()}\n" + McpList();
        }

        /// <summary>Test (MCP): the jobs — place, paid, work, slab, state.</summary>
        public static string McpList() => All.Count() + " jobs" + string.Concat(All.Select(j =>
            $"\n{j.FacilityId} «{Title(j)}» {j.Part} {j.RecipeKey} paid {j.Paid:F2} left {j.Left:0.####}/{j.Total:0.####} slab {j.SlabT:0.###} t work {j.SlabWork:0.###} " +
            $"setAt {j.SetUT:0} done {j.Done} told {j.Told} «{State(j)}»").ToArray());

        /// <summary>Test (MCP, god mode): gives the department <paramref name="tonnes"/> of work now, through its queue, as its clock does.</summary>
        public static string McpWork(double tonnes)
        {
            var fin = Fin;
            if (fin == null) return "no finance";
            fin.Produced[(int)Dept.Construction] += tonnes;
            return "given with the next frame";
        }

        /// <summary>Test (MCP): the check of every pair at a depot — price, mass, slab, what refuses or lacks; the time it took.</summary>
        public static string McpCheck(string body, string biome)
        {
            var at = Time.realtimeSinceStartup;
            var lines = new List<string>();
            foreach (var (part, key) in Pairs())
            {
                var p = CheckModule(body, biome, part, key);
                lines.Add($"{part} {key} «{p.Pair?.Title}» {p.MassT:0.###} t price {p.Price:F0} ×{p.Multiplier:0.###} slab {p.SlabT:0.##} t {p.ConcreteF:0.##} f" +
                          (p.Closed ? " closed" : "") + (p.Banned ? " banned" : "") + (p.Refusal != null ? " refused: " + p.Refusal.Replace("\n", " | ") : "") +
                          (p.Lacks != null ? " lacks: " + p.Lacks : ""));
            }
            return $"{lines.Count} pairs, {(Time.realtimeSinceStartup - at) * 1000:F0} ms\n" + string.Join("\n", lines.ToArray());
        }

        /// <summary>Test (MCP): cancels a job; the funds before and after.</summary>
        public static string McpCancel(string id)
        {
            string before = Funds();
            return Cancel(id) + $"\nfunds {before} -> {Funds()}";
        }
    }
}
