using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Solar.Core;
using KSP.Localization;
using Debug = UnityEngine.Debug;

namespace Homestead.Solar
{
    /// <summary>
    /// Д1–Д5 in the game: the light of a place for solar stations, counted once and kept (Д3: «один расчёт при развёртывании —
    /// хранить в базе»). A base gets it when it is founded (the horizon of the relief is many terrain samples: counted over frames,
    /// <see cref="Pump"/>), an orbital node when it gets its anchor (at once: the shadow of the turn), a surface depot without a base
    /// (the space center, bases with coordinates off) at the first solar station connected there, at that vessel. Old bases and
    /// nodes are counted at the first scene (<see cref="CatchUp"/>). The stations' recipes take the power of the place
    /// (Homestead_ConverterModule.RecipeOnBody — connecting and the VAB planner).
    /// </summary>
    public static class SolarSites
    {
        /// <summary>The horizon's rays (Д3: «шаг по азимуту ≤ 1°») and the step of the relief along them, m («100–200 м»).</summary>
        public const int Rays = 360;
        public const double StepM = 150;
        /// <summary>The terrain's time a frame for the horizon, ms.</summary>
        public const double FrameBudgetMs = 6;
        /// <summary>Д4 «тысячи циклов в год» (R6A-5б) — from this many dark cycles a home year lithium-ion is kept to the low orbits'
        /// depth (developer's threshold: the model's low Kerbin orbit has ~5 700, the geostationary 365).</summary>
        public const double LowOrbitCyclesPerYear = 1000;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------ the model's numbers (Economy/Solar.cfg)

        static SolarSettings _settings;
        static string _settingsError;
        static bool _settingsRead;

        /// <summary>The model's numbers of the stations (Economy/Solar.cfg); null — not there or broken (<paramref name="why"/>,
        /// logged once): the stations then refuse to join (<see cref="IsStation"/> knows them by their keys all the same).</summary>
        public static SolarSettings Settings(out string why)
        {
            if (!_settingsRead)
            {
                _settingsRead = true;
                try
                {
                    _settings = ReadSettings(out _settingsError);
                }
                catch (Exception e)
                {
                    _settings = null;
                    _settingsError = e.Message;
                    Debug.LogError("[Homestead] solar: reading Economy/Solar.cfg failed: " + e);
                }
                if (_settings == null)
                    Debug.LogError("[Homestead] solar: Economy/Solar.cfg not read — solar stations do not join depots: " + _settingsError);
            }
            why = _settingsError;
            return _settings;
        }

        /// <summary>The stations' keys when Solar.cfg does not give them (tools/recipe_names.csv: «Солнечная», «Солнечная с
        /// обслуживанием»): a station must be known as one even without its numbers, to refuse rather than join at the nominal
        /// Power of its recipe.</summary>
        const string DefaultFixedRecipe = "POWER_SOLAR", DefaultTrackingRecipe = "POWER_SOLAR_TRACKING";

        /// <summary>The recipes of the two stations (RecipeKey): fixed panels, tracking.</summary>
        static string _fixedRecipe = DefaultFixedRecipe, _trackingRecipe = DefaultTrackingRecipe;

        static SolarSettings ReadSettings(out string why)
        {
            why = null;
            var nodes = GameDatabase.Instance?.GetConfigNodes("HOMESTEAD_SOLAR");
            if (nodes == null || nodes.Length != 1)
            {
                why = $"{nodes?.Length ?? 0} HOMESTEAD_SOLAR nodes (one expected)";
                return null;
            }
            var n = nodes[0];
            var bad = new List<string>();
            double Num(ConfigNode c, string key)
            {
                string v = c.GetValue(key);
                if (v != null && double.TryParse(v, NumberStyles.Float, Inv, out double d))
                    return d;
                bad.Add(key + " " + (v ?? "(none)"));
                return double.NaN;
            }
            var s = new SolarSettings
            {
                FixedKgPerKwPeak = Num(n, "fixedKgPerKwPeak"),
                FixedMassT = Num(n, "fixedMassT"),
                TrackingKgPerKwPeak = Num(n, "trackingKgPerKwPeak"),
                TrackingMassT = Num(n, "trackingMassT"),
                KCap = Num(n, "kCap"),
                MastM = Num(n, "mastM"),
                DodLowOrbit = Num(n, "dodLowOrbit"),
                LowOrbitCyclesPerYear = LowOrbitCyclesPerYear,
            };
            // Д5: the unit of k; a Solar.cfg of an older version has none — its dayTransmissionRef is the same number (0.8, the
            // model's one value, rules_solaratm СА4); its air (homeScaleHeightKm, AIR) is the game's own now — not read
            if (n.HasValue("kUnit"))
                s.KUnit = Num(n, "kUnit");
            else if (n.HasValue("dayTransmissionRef"))
            {
                s.KUnit = Num(n, "dayTransmissionRef");
                Debug.LogWarning("[Homestead] solar: Economy/Solar.cfg of an older version — no kUnit, its dayTransmissionRef taken as the unit of k");
            }
            else
                s.KUnit = Num(n, "kUnit");
            if (n.HasValue("homeScaleHeightKm") || n.HasNode("AIR"))
                Debug.LogWarning("[Homestead] solar: Economy/Solar.cfg of an older version — homeScaleHeightKm and AIR not read (the air is the game's formula)");
            string fixedKey = n.GetValue("fixedRecipe"), trackingKey = n.GetValue("trackingRecipe");
            if (string.IsNullOrEmpty(fixedKey) || string.IsNullOrEmpty(trackingKey))
                bad.Add("fixedRecipe / trackingRecipe");
            else
            {
                _fixedRecipe = fixedKey;
                _trackingRecipe = trackingKey;
            }
            foreach (var st in n.GetNodes("STORE"))
                s.Stores.Add(new SolarStore
                {
                    Name = st.GetValue("name"),
                    KwhPerKg = Num(st, "kwhPerKg"),
                    Efficiency = Num(st, "efficiency"),
                    StackKgPerKw = Num(st, "stackKgPerKw"),
                    DepthLimited = st.GetValue("depthLimited") == "True",
                });
            string check = s.Check();
            if (check != null)
                bad.Add(check);
            if (bad.Count > 0)
            {
                why = string.Join(", ", bad.ToArray());
                return null;
            }
            return s;
        }

        /// <summary>The recipe is a solar station's: <paramref name="tracking"/> — the tracking one. Known by its key with the
        /// numbers broken too (its recipe then refuses: <see cref="StationRecipe"/>).</summary>
        public static bool IsStation(string recipeKey, out bool tracking)
        {
            tracking = false;
            if (string.IsNullOrEmpty(recipeKey))
                return false;
            Settings(out _);   // the keys of Solar.cfg, if it gives them
            if (recipeKey == _trackingRecipe)
                tracking = true;
            return recipeKey == _fixedRecipe || recipeKey == _trackingRecipe;
        }

        // ------------------------------------------------------------ the light of a depot

        /// <summary>The light kept for the depot <paramref name="body"/>:<paramref name="biome"/> — its base's or its own; null —
        /// none yet.</summary>
        public static SiteSolar LightOf(string body, string biome, IDepotRegistry registry)
        {
            var site = BasesScenario.Catalog.Get(body, biome);
            if (site != null)
                return site.Solar;
            return registry != null && registry.TryGetDepot(body, biome, out var depot) && depot is Depot d ? d.Solar : null;
        }

        /// <summary>The Power of a solar station's recipe (Power 1 = 1 kW).</summary>
        public const string PowerResource = "Power";

        /// <summary>
        /// The recipe of a solar station at the depot <paramref name="body"/>:<paramref name="biome"/> (Homestead_ConverterModule
        /// .RecipeOnBody): a copy with Power = the station's kW at the light kept for the place, rounded down (<paramref name="factor"/>
        /// — to the recipe's own Power). Null with why: no settings, no light kept yet (a job running — its share), not enough light.
        /// </summary>
        public static IRecipe StationRecipe(IRecipe recipe, bool tracking, string name, string body, string biome, IDepotRegistry registry,
                                            out string refusal, out double factor)
        {
            refusal = null;
            factor = 1;
            var s = Settings(out _);
            if (s == null)
            {
                refusal = Loc.T("#LOC_Homestead_SOLAR_SETTINGS_MESSAGE", name);
                return null;
            }
            var light = biome == null ? null : LightOf(body, biome, registry);
            if (light == null)
            {
                double? pending = biome == null ? null : Pending(body, biome);
                refusal = pending != null
                    ? Loc.T("#LOC_Homestead_SOLAR_PENDING_MESSAGE", name, UI.Core.NumberFormat.Number(pending.Value * 100, 0, Comma))
                    : Loc.T("#LOC_Homestead_SOLAR_UNKNOWN_MESSAGE", name);
                return null;
            }
            int units = SolarStation.Units(SolarStation.Power(tracking, light, s, out _));
            if (units < 1)
            {
                // dark all the cycle — or lit, but too little (far from the star, a store for a long night): the light's numbers
                refusal = light.Dark >= 1 ? Loc.T("#LOC_Homestead_SOLAR_DARK_MESSAGE", name)
                    : Loc.T("#LOC_Homestead_SOLAR_WEAK_MESSAGE", name, Describe(light));
                return null;
            }
            var outputs = new Dictionary<string, int>(recipe.OutputIngredients);
            if (outputs.TryGetValue(PowerResource, out int nominal) && nominal > 0)
                factor = units / (double)nominal;
            outputs[PowerResource] = units;
            return new Recipe(new Dictionary<string, int>(recipe.InputIngredients), outputs);
        }

        /// <summary>
        /// ConnectToDepot, a solar station aboard and no light kept for the depot: start it — the base's job (its catch-up did not
        /// run yet), a surface depot without a base at this vessel; an orbital node counts now by its band — an old save's node
        /// without an anchor is anchored at this vessel's orbit first (as its first connection would anchor it, Б16), so the light
        /// kept is always its band's. Null — the light is there now; else the message for the player (counting, N % done; failed).
        /// </summary>
        public static string Request(Vessel vessel, string body, string biome, IDepotRegistry registry, string name)
        {
            double? pending = Pending(body, biome);
            if (pending != null)
                return Loc.T("#LOC_Homestead_SOLAR_PENDING_MESSAGE", name, UI.Core.NumberFormat.Number(pending.Value * 100, 0, Comma));
            var s = Settings(out _);
            if (s == null)
                return Loc.T("#LOC_Homestead_SOLAR_SETTINGS_MESSAGE", name);
            var site = BasesScenario.Catalog.Get(body, biome);
            if (site != null)
            {
                OnFounded(site, vessel);
                return Loc.T("#LOC_Homestead_SOLAR_STARTED_MESSAGE", name);
            }
            if (registry == null || !registry.TryGetDepot(body, biome, out var depot) || !(depot is Depot d))
                return Loc.T("#LOC_Homestead_SOLAR_UNKNOWN_MESSAGE", name);
            if (biome == "Orbit")
            {
                if (d.AnchorRadius <= 0)
                    Homestead_AbstractPartModule.AnchorOnConnect(vessel);   // anchors it and counts its light (OnAnchored)
                else
                    OnAnchored(d, vessel.mainBody);
                return d.Solar != null ? null : Loc.T("#LOC_Homestead_SOLAR_FAILED_MESSAGE", d.Body + ":" + d.Biome);
            }
            StartAtVessel(d, vessel);
            return Loc.T("#LOC_Homestead_SOLAR_STARTED_MESSAGE", name);
        }

        /// <summary>A job of this place runs: its share done, else null.</summary>
        public static double? Pending(string body, string biome)
        {
            foreach (var j in _jobs)
                if (j.Body.name == body && j.Biome == biome)
                    return j.Progress;
            return null;
        }

        // ------------------------------------------------------------ the jobs (the horizon over frames)

        sealed class Job
        {
            public CelestialBody Body;
            public string Biome, Name;
            public BaseSite Site;      // a base, or...
            public Depot Depot;        // ...a surface depot without one
            public double Lat, Lon, Ground;
            public bool Announce;      // founded / connected now: say the result on the screen
            public Horizon Horizon;
            public double Ms;
            public double Progress => Horizon?.Progress ?? 0;
        }

        static readonly List<Job> _jobs = new List<Job>();
        static int _generation;

        /// <summary>A save loaded (the bases and depots are new objects): the jobs of the old ones are dropped — the catch-up and the
        /// next connection start them again.</summary>
        public static void OnSaveLoaded()
        {
            _jobs.Clear();
            _generation++;
        }

        /// <summary>A base just founded (BaseLocator.Commit): its light is counted from now (the horizon over some frames).</summary>
        public static void OnFounded(BaseSite site, Vessel founder)
        {
            var body = founder?.mainBody ?? FlightGlobals.GetBodyByName(site?.Body);
            if (site == null || body == null)
                return;
            Enqueue(new Job { Body = body, Biome = site.Name, Name = SolarFields.TitleOf(site.Body, site.Name), Site = site, Lat = site.Latitude, Lon = site.Longitude,
                              Ground = Ground(body, site.Latitude, site.Longitude), Announce = true });
        }

        /// <summary>A surface depot without a base (the space center, bases with coordinates off) at the first solar station: its
        /// light is counted at that vessel (Д3: «точка наблюдения — грунт под базой»).</summary>
        public static void StartAtVessel(Depot depot, Vessel vessel)
        {
            if (vessel != null)
                StartAt(depot, vessel.mainBody, vessel.latitude, vessel.longitude);
        }

        /// <summary>The same at a point: no vessel there (ФН46: the construction department on Kerbin).</summary>
        public static void StartAt(Depot depot, CelestialBody body, double lat, double lon)
        {
            if (depot == null || body == null || Pending(depot.Body, depot.Biome) != null)
                return;
            Enqueue(new Job { Body = body, Biome = depot.Biome, Name = depot.Body + ":" + depot.Biome, Depot = depot,
                              Lat = lat, Lon = lon, Ground = Ground(body, lat, lon), Announce = true });
        }

        /// <summary>A field given up (7.5): its light is not counted any more — the next field of the node may get its name.</summary>
        internal static void Drop(BaseSite site) => _jobs.RemoveAll(j => ReferenceEquals(j.Site, site));

        static double Ground(CelestialBody body, double lat, double lon)
        {
            double h = body.TerrainAltitude(lat, lon, true);
            return body.ocean && h < 0 ? 0 : h;
        }

        static void Enqueue(Job job)
        {
            if (_jobs.Any(j => j.Body == job.Body && j.Biome == job.Biome))
                return;
            _jobs.Add(job);
            Debug.Log($"[Homestead] solar: the light of {job.Name} ({job.Body.name} {job.Lat:F4}, {job.Lon:F4}, ground {job.Ground:F0} m) — counting");
        }

        /// <summary>Every frame (BasesScenario.Update, not in the editor): the first job's horizon a few ms on; done — its sky and the
        /// light kept.</summary>
        public static void Pump()
        {
            if (_jobs.Count == 0)
                return;
            var job = _jobs[0];
            var sw = Stopwatch.StartNew();
            try
            {
                var s = Settings(out string why);
                if (s == null)
                    throw new InvalidOperationException("Economy/Solar.cfg: " + why);
                if (job.Horizon == null)
                    job.Horizon = new Horizon(job.Body, job.Lat, job.Lon, job.Ground, s.MastM);
                if (!job.Horizon.Step(sw, FrameBudgetMs))
                {
                    job.Ms += sw.Elapsed.TotalMilliseconds;
                    return;
                }
                _jobs.RemoveAt(0);
                var light = ForSurface(job.Body, job.Lat, job.Lon, job.Ground, job.Horizon.Result, s, out SkyResult sky);
                job.Ms += sw.Elapsed.TotalMilliseconds;
                if (job.Site != null)
                    job.Site.Solar = light;
                else if (job.Depot != null)
                    job.Depot.Solar = light;
                Debug.Log($"[Homestead] solar: the light of {job.Name} — {light}; fixed {Fixed(light, s):F1} kW, tracking " +
                          $"{Tracking(light, s):F1} kW; horizon {job.Horizon.Samples} terrain samples (highest {Deg(job.Horizon.Result.Max()):F2}°), " +
                          $"sky {sky.Steps} points; {job.Ms:F0} ms in all");
                if (job.Announce)
                    ScreenMessages.PostScreenMessage(Done(job.Name, light, s), 10f);
            }
            catch (Exception e)
            {
                _jobs.Remove(job);
                Debug.LogError($"[Homestead] solar: the light of {job.Name} not counted (the next scene or connection tries again): {e}");
                if (job.Announce)
                    ScreenMessages.PostScreenMessage(Loc.T("#LOC_Homestead_SOLAR_FAILED_MESSAGE", job.Name), 8f);
            }
        }

        static double Deg(double rad) => rad * 180 / Math.PI;

        /// <summary>A latitude short of the pole: at ±90° the rays of the horizon and the meridian of the hour angle have no direction.</summary>
        static double PoleSafe(double lat) => Math.Max(-89.9999, Math.Min(89.9999, lat));

        static double Fixed(SiteSolar l, SolarSettings s) => SolarStation.Power(false, l, s, out _);
        static double Tracking(SiteSolar l, SolarSettings s) => SolarStation.Power(true, l, s, out _);

        /// <summary>What one station of either kind gives at the light, whole kW; false — no light or no numbers.</summary>
        internal static bool Both(SiteSolar l, out int fixedKw, out int trackingKw)
        {
            fixedKw = trackingKw = 0;
            var s = Settings(out _);
            if (l == null || s == null) return false;
            fixedKw = SolarStation.Units(Fixed(l, s));
            trackingKw = SolarStation.Units(Tracking(l, s));
            return true;
        }

        static bool Comma => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static string Done(string name, SiteSolar l, SolarSettings s) => Loc.T("#LOC_Homestead_SOLAR_DONE_MESSAGE", name,
            UI.Core.NumberFormat.Number(SolarStation.Units(Fixed(l, s)), 0, Comma), UI.Core.NumberFormat.Number(SolarStation.Units(Tracking(l, s)), 0, Comma),
            UI.Core.NumberFormat.Number(l.Dark * 100, 1, Comma), UI.Core.NumberFormat.Number(l.StoreHours, 1, Comma));

        /// <summary>The VAB planner (Д1): a solar station among <paramref name="parts"/> — the line of the light of the depot's place
        /// (none kept yet — null: the station's refusal says why).</summary>
        public static string PlannerLine(IEnumerable<Part> parts, IDepot depot, IDepotRegistry registry)
        {
            if (parts == null || depot == null)
                return null;
            bool station = parts.Any(p => p != null && p.FindModulesImplementing<Homestead_RecipeOptionController>()
                .Any(c => c.SelectedOption != null && IsStation(c.SelectedOption.RecipeKey, out _)));
            return station ? Describe(LightOf(depot.Body, depot.Biome, registry)) : null;
        }

        /// <summary>A line about the light of a place for the VAB planner and the log.</summary>
        public static string Describe(SiteSolar l)
        {
            var s = Settings(out _);
            if (l == null || s == null)
                return null;
            return Loc.T("#LOC_Homestead_SOLAR_PLACE_LINE", UI.Core.NumberFormat.Number(l.Dark * 100, 1, Comma),
                         UI.Core.NumberFormat.Number(l.StoreHours, 1, Comma), UI.Core.NumberFormat.Number(Math.Min(l.K, s.KCap), 2, Comma));
        }

        // ------------------------------------------------------------ the sky of a place

        /// <summary>The star a body lights by, and the body (itself or its planet) that goes around it.</summary>
        /// The star is the nearest one (a planet of a binary — SNW PolarisAb — goes around the pair's barycenter, a body that is not
        /// a star, beside its star); the planet is the body's ancestor whose parent is that star or the star's own parent (the
        /// barycenter). A body that is a star — itself, planet too.
        static CelestialBody Star(CelestialBody body, out CelestialBody planet)
        {
            planet = body;
            if (body.isStar)
                return body;
            CelestialBody star = null;
            double best = double.MaxValue;
            foreach (var b in FlightGlobals.Bodies)
            {
                if (b == null || !b.isStar)
                    continue;
                double d = (b.position - body.position).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    star = b;
                }
            }
            if (star == null)
                throw new InvalidOperationException("no star in the game");
            for (int guard = 0; guard < 16; guard++)
            {
                var parent = planet.referenceBody;
                if (parent == null || parent == planet || parent == star || parent == star.referenceBody)
                    break;
                planet = parent;
            }
            return star;
        }

        /// <summary>The orbit of a planet around its star as the sky's year (its period signed: a retrograde orbit turns the Sun's way
        /// back).</summary>
        static SkyYear Year(CelestialBody planet, double ut)
        {
            var o = planet.orbit;
            double m = (o.meanAnomalyAtEpoch + o.meanMotion * (ut - o.epoch)) % (2 * Math.PI);
            return new SkyYear
            {
                Inclination = o.inclination * Math.PI / 180,
                Eccentricity = o.eccentricity,
                ArgPeriapsis = o.argumentOfPeriapsis * Math.PI / 180,
                Period = o.period,
                SemiMajorAxis = o.semiMajorAxis,
                MeanAnomalyNow = m,
            };
        }

        /// <summary>An orbit's period signed by its sense: a retrograde orbit (inclination over 90°) goes against the turn of the
        /// bodies (the Sun's way back over a planet's sky, a moon's synodic month).</summary>
        static double SignedPeriod(Orbit o) => o.inclination > 90 ? -o.period : o.period;

        /// <summary>The star's flux at <paramref name="planet"/> to the home's: (a_home ÷ a)². A star other than the home's —
        /// its luminosity is not known here: taken as the home star's (logged once).</summary>
        static double Flux(CelestialBody planet, CelestialBody star)
        {
            var home = FlightGlobals.GetHomeBody();
            var homeStar = Star(home, out var homePlanet);
            if (star != homeStar && _otherStarWarned.Add(star.name))
                Debug.LogWarning($"[Homestead] solar: {star.name} is not the home star — its light is taken as {homeStar.name}'s at the " +
                                 "same distance (logged once)");
            double a = planet.orbit.semiMajorAxis, ah = homePlanet.orbit.semiMajorAxis;
            double flux = ah * ah / (a * a);
            if (flux < 1e-6 && _otherStarWarned.Add("far:" + planet.name))
                Debug.LogWarning($"[Homestead] solar: {planet.name} goes around {star.name} at {a:E2} m — a millionth of the home's light or "
                                 + "less: its stations get no power (logged once)");
            return flux;
        }

        static readonly HashSet<string> _otherStarWarned = new HashSet<string>();

        /// <summary>The hour angle (rad, west of the meridian positive) of the direction <paramref name="dir"/> at the point lat/lon
        /// of the body now.</summary>
        static double HourAngle(CelestialBody body, double lat, double lon, Vector3d dir)
        {
            var axis = body.GetSurfaceNVector(90, 0).normalized;
            var up = body.GetSurfaceNVector(lat, lon);
            var meridian = (up - Vector3d.Dot(up, axis) * axis).normalized;
            var east = (body.GetSurfaceNVector(lat, lon + 0.01) - body.GetSurfaceNVector(lat, lon - 0.01));
            east = (east - Vector3d.Dot(east, axis) * axis).normalized;
            return Math.Atan2(-Vector3d.Dot(dir, east), Vector3d.Dot(dir, meridian));
        }

        /// <summary>Д2–Д5: the light of a surface point with its horizon (rad by azimuth, from the north through the east).</summary>
        internal static SiteSolar ForSurface(CelestialBody body, double lat, double lon, double ground, double[] horizon, SolarSettings s,
                                             out SkyResult sky)
        {
            lat = PoleSafe(lat);
            double ut = Planetarium.GetUniversalTime();
            var star = Star(body, out var planet);
            if (body == star)
                throw new InvalidOperationException(body.name + " is a star");
            var spec = new SkySpec
            {
                Latitude = lat * Math.PI / 180,
                Horizon = horizon,
                Dip = Math.Sqrt(2 * s.MastM / body.Radius),
                Year = Year(planet, ut),
                StarRadius = star.Radius,
            };
            double turn = !body.rotates ? double.PositiveInfinity : body.rotationPeriod;
            spec.SolarDay = SolarSky.Synodic(turn, SignedPeriod(planet.orbit));
            spec.HourAngleNow = HourAngle(body, lat, lon, (star.position - body.position).normalized);
            // the parent planet's shadow over a moon (Д2: «плюс тень родительской планеты»)
            var parent = body.referenceBody;
            if (body != planet && parent != null)
            {
                spec.EclipseDuration = SolarSky.EclipseDuration(parent.Radius, planet.orbit.semiMajorAxis, body.orbit.semiMajorAxis,
                                                                parent.gravParameter, star.Radius);
                spec.EclipsePeriod = Math.Abs(SolarSky.Synodic(SignedPeriod(body.orbit), SignedPeriod(planet.orbit)));
                spec.EclipseLocked = body.tidallyLocked;
                if (spec.EclipseLocked)
                    spec.ParentHourAngle = HourAngle(body, lat, lon, (parent.position - body.position).normalized);
            }
            // Д5 (ВЭ6): the air by the game's own formula, as Kerbalism's panels (Sim.AtmosphereFactor -> GetSolarAtmosphericEffects):
            // the density at the ground under the place (no mast: it is for the horizon only), the height by its modulus and the
            // pressure there the threshold, as Kerbalism (Kerbalism.decompiled.cs:53907, :53909)
            if (body.atmosphere)
            {
                double h = Math.Abs(ground);
                double p = body.GetPressure(h);
                if (p > 0)
                {
                    SetAir(spec, body, h, p);
                    CheckAir(body, spec);
                }
            }
            sky = SolarSky.Surface(spec);
            var light = SolarPlace.From(sky, false, Flux(planet, star), Math.Abs(spec.SolarDay), HomeYear(), s, ut);
            if (!light.Valid)
                throw new InvalidOperationException("the light out of range: " + light);
            return light;
        }

        /// <summary>The air of a place at <paramref name="h"/> m over the sea (pressure <paramref name="p"/> kPa) into the sky: the
        /// body's radiusAtmoFactor, its density there ÷ the home's at sea level (Planetarium.fetch.Home.atmDensityASL), the game's
        /// S. Inputs the game does not give (no Planetarium — an editor's MCP call —, the home without air, S out of (0; 1)) — an
        /// exception with the numbers: the job is dropped, tried again at the next scene or connection.</summary>
        static void SetAir(SkySpec spec, CelestialBody body, double h, double p)
        {
            var home = Planetarium.fetch != null ? Planetarium.fetch.Home : null;
            double homeDensity = home != null ? home.atmDensityASL : double.NaN;
            double insolation = PhysicsGlobals.SolarInsolationAtHome;
            double density = body.GetDensity(p, body.GetTemperature(h));
            double raf = body.radiusAtmoFactor;
            if (home == null || !(homeDensity > 0) || double.IsInfinity(homeDensity) || !(insolation > 0 && insolation < 1)
                || !(density > 0) || double.IsInfinity(density) || !(raf > 0) || double.IsInfinity(raf))
                throw new InvalidOperationException(string.Format(Inv,
                    "{0}: the air at {1:F0} m not usable — home {2} density {3} kg/m³, insolation {4}, density here {5} kg/m³ " +
                    "({6} kPa), radiusAtmoFactor {7}", body.name, h, home != null ? home.name : "(no Planetarium)", homeDensity,
                    insolation, density, p, raf));
            spec.RadiusAtmoFactor = raf;
            spec.DensityRatio = density / homeDensity;
            spec.Insolation = insolation;
        }

        static readonly HashSet<string> _airChecked = new HashSet<string>();

        /// <summary>Once a body a session: the own formula against the game's GetSolarAtmosphericEffects at the place's density, the
        /// Sun at 90°, 15°, 0° and under the horizon (sunDot 1; 0.2588; 0; −0.05) — a line in KSP.log; a gap over 1e-9 — an error with
        /// the numbers (the light is counted all the same: the formula is the copy, the game's numbers there to compare).</summary>
        static void CheckAir(CelestialBody body, SkySpec spec)
        {
            if (!_airChecked.Add(body.name))
                return;
            try
            {
                double density = spec.DensityRatio * Planetarium.fetch.Home.atmDensityASL, max = 0;
                var points = new StringBuilder();
                foreach (double sunDot in new[] { 1, 0.2588, 0, -0.05 })
                {
                    body.GetSolarAtmosphericEffects(sunDot, density, out _, out double game);
                    double own = SolarSky.GameTransmission(sunDot, spec.RadiusAtmoFactor, spec.DensityRatio, spec.Insolation);
                    max = Math.Max(max, Math.Abs(own - game));
                    points.Append(string.Format(Inv, " {0}: {1:R} / {2:R};", sunDot, own, game));
                }
                if (max > 1e-9)
                    Debug.LogError($"[Homestead] solar: air of {body.name} — own != game (max diff {max.ToString("E2", Inv)}; sunDot: own / game{points})");
                else
                    Debug.Log($"[Homestead] solar: air of {body.name} — own = game (4 points, max diff {max.ToString("E2", Inv)}; " +
                              $"radiusAtmoFactor {spec.RadiusAtmoFactor.ToString("F3", Inv)}, density ratio {spec.DensityRatio.ToString("F5", Inv)}, " +
                              $"insolation {spec.Insolation.ToString(Inv)})");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] solar: air of {body.name} — the check against the game failed (the light counted by the own formula): {e}");
            }
        }

        /// <summary>The scale height of a body's air near the ground, m: the pressure falls e times over it (MCP only —
        /// McpTerrainSpeed; the light takes the game's radiusAtmoFactor).</summary>
        static double ScaleHeight(CelestialBody body)
        {
            double p0 = body.GetPressure(0), p1 = body.GetPressure(1000);
            if (!(p0 > 0) || !(p1 > 0) || !(p0 > p1))
                throw new InvalidOperationException($"{body.name}: the pressure at 0 and 1 km ({p0}, {p1} kPa) gives no scale height");
            return 1000 / Math.Log(p0 / p1);
        }

        static double HomeYear() => FlightGlobals.GetHomeBody()?.orbit?.period ?? 0;

        /// <summary>The light of an orbital node by its band (Б16): the shadow of the turn at its low edge, its anchor and its high
        /// edge — the weakest of the three.</summary>
        internal static SiteSolar ForNode(CelestialBody body, double anchorRadius, SolarSettings s)
        {
            double ut = Planetarium.GetUniversalTime();
            var star = Star(body, out var planet);
            if (body == star)
                throw new InvalidOperationException(body.name + " is a star (no depots there, R5B-4)");
            double eclipse = 0, eclipsePeriod = 0;
            var parent = body.referenceBody;
            if (body != planet && parent != null)
            {
                eclipse = SolarSky.EclipseDuration(parent.Radius, planet.orbit.semiMajorAxis, body.orbit.semiMajorAxis, parent.gravParameter,
                                                   star.Radius);
                eclipsePeriod = Math.Abs(SolarSky.Synodic(SignedPeriod(body.orbit), SignedPeriod(planet.orbit)));
            }
            SiteSolar worst = null;
            double worstKw = double.MaxValue;
            foreach (double r in new[] { Colonies.Core.OrbitBand.Low(anchorRadius), anchorRadius, Colonies.Core.OrbitBand.High(anchorRadius) })
            {
                var sky = SolarSky.Orbit(body.Radius, r, body.gravParameter, eclipse, eclipsePeriod);
                var light = SolarPlace.From(sky, true, Flux(planet, star), SolarSky.Turn(r, body.gravParameter), HomeYear(), s, ut);
                double kw = Fixed(light, s);
                if (worst == null || kw < worstKw)
                {
                    worst = light;
                    worstKw = kw;
                }
            }
            if (!worst.Valid)
                throw new InvalidOperationException("the light out of range: " + worst);
            return worst;
        }

        /// <summary>An orbital node just anchored (founded, or an old node's first suitable connection): its light by the band. True —
        /// counted and kept.</summary>
        public static bool OnAnchored(IDepot depot, CelestialBody body)
        {
            if (!(depot is Depot d) || body == null || d.AnchorRadius <= 0)
                return false;
            try
            {
                var s = Settings(out string why);
                if (s == null)
                    return false;
                d.Solar = ForNode(body, d.AnchorRadius, s);
                Debug.Log($"[Homestead] solar: node {d.Body}:{d.Biome}, anchor {d.AnchorRadius:F0} m — {d.Solar}; fixed {Fixed(d.Solar, s):F1} kW, " +
                          $"tracking {Tracking(d.Solar, s):F1} kW");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] solar: the light of the node {d.Body}:{d.Biome} not counted (the next scene tries again): {e}");
                return false;
            }
        }

        /// <summary>
        /// Once a scene (the first frame after the scenarios loaded, not in the editor): bases without a light are queued, anchored
        /// nodes without one counted now. A place that has its light is not counted again — but for a light of an older version
        /// under air (Д5, ТЗ 6.7 а: counted by τ0, no sol_air): dropped — a base queued again, a surface depot without a base counted
        /// at the vessel of its next station; the kW its stations got by it kept in the depot (<see cref="DropOld"/>). A base whose
        /// depot did not read (or no registry) keeps its old light until it reads: those kW would be lost with it. An older light
        /// with no air in it (an airless body, an orbit) has the same numbers now: only marked (<see cref="SiteSolar.Judge"/>). The
        /// depots' sums are never touched (rules_solaratm СА8: a station that joined keeps its power).
        /// </summary>
        public static void CatchUp(IRegistryCollection registry)
        {
            var s = Settings(out _);
            if (FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0 || s == null)
                return;
            int queued = 0, nodes = 0, failed = 0, dropped = 0, marked = 0, waiting = 0;
            // 7.5: a field whose light was not counted to its end before the game was left (its light has always been of this version)
            foreach (var field in BasesScenario.Catalog.Fields.Where(f => f.Solar == null))
            {
                OnFounded(field, null);
                queued++;
            }
            foreach (var site in BasesScenario.Catalog.Bases)
            {
                var body = FlightGlobals.GetBodyByName(site.Body);
                if (site.Solar != null)
                {
                    if (body == null)
                        continue;
                    switch (SiteSolar.Judge(site.Solar, OlderAir(body)))
                    {
                        case OldLight.Keep:
                            continue;
                        case OldLight.Mark:
                            site.Solar.Air = SiteSolar.GameAir;
                            marked++;
                            continue;
                    }
                    // the base's depot keeps the kW of the old light's stations: not readable now (its node unread, no registry)
                    // — the old light stays until it is, else those kW would be lost with it
                    if (registry == null || registry is ScenarioPersister sp && sp.HasUnreadDepot(site.Body, site.Name))
                    {
                        waiting++;
                        continue;
                    }
                    DropOld(site.Body, site.Name, site.Solar, registry, s, "base " + site.Name);
                    site.Solar = null;
                    dropped++;
                }
                if (body == null || body.pqsController == null)
                    continue;
                Enqueue(new Job { Body = body, Biome = site.Name, Name = site.Name, Site = site, Lat = site.Latitude, Lon = site.Longitude,
                                  Ground = Ground(body, site.Latitude, site.Longitude) });
                queued++;
            }
            if (registry != null)
                foreach (var depot in registry.GetDepots().OfType<Depot>())
                {
                    var body = FlightGlobals.GetBodyByName(depot.Body);
                    if (body == null)
                        continue;
                    switch (SiteSolar.Judge(depot.Solar, OlderAir(body)))
                    {
                        case OldLight.Mark:
                            depot.Solar.Air = SiteSolar.GameAir;
                            marked++;
                            break;
                        case OldLight.Drop:
                            // a surface depot without a base: no coordinates kept — counted at its next station's vessel
                            DropOld(depot.Body, depot.Biome, depot.Solar, registry, s, "depot " + depot.Body + ":" + depot.Biome);
                            depot.Solar = null;
                            dropped++;
                            break;
                    }
                    if (depot.AnchorRadius <= 0 || depot.Solar != null)
                        continue;
                    if (OnAnchored(depot, body)) nodes++; else failed++;
                }
            if (queued > 0 || nodes > 0 || failed > 0 || dropped > 0 || marked > 0 || waiting > 0)
                Debug.Log($"[Homestead] solar: the save's places — {queued} base(s) queued, {nodes} node(s) counted, {failed} not (tried " +
                          $"again at the next scene); lights of the older air: {dropped} dropped (counted again), {marked} without air marked, " +
                          $"{waiting} kept until their depot reads");
        }

        /// <summary>A body whose air the older version counted by τ0 (it took the air where the pressure at sea level is above 0).</summary>
        static bool OlderAir(CelestialBody body) => body.atmosphere && body.GetPressure(0) > 0;

        /// <summary>
        /// An older light of a place under air is dropped (ТЗ 6.7 а, в): the kW of both stations by it (Units by that light and the
        /// numbers of Solar.cfg now — the stations' masses and kg a kW did not change) kept in the place's depot (sol_prev_*, the
        /// first drop only — the stations without a record that joined since 0.8.74 all joined by that one light; before 0.8.74 a
        /// station got its recipe's nominal Power, the places had no light yet); a line in KSP.log with the old numbers.
        /// </summary>
        static void DropOld(string body, string biome, SiteSolar old, IDepotRegistry registry, SolarSettings s, string what)
        {
            int fixedKw = SolarStation.Units(Fixed(old, s)), trackingKw = SolarStation.Units(Tracking(old, s));
            Depot depot = registry != null && registry.TryGetDepot(body, biome, out var d) ? d as Depot : null;
            string kept;
            if (depot == null)
                kept = "no depot there (no station joined)";
            else if (depot.HasSolarPrev)
                kept = "the depot keeps the first old light's " + (depot.SolarPrev?.ToString() ?? "(unread, kept as it was)");
            else
            {
                depot.SolarPrev = new SolarPrev { Fixed = fixedKw, Tracking = trackingKw, Ut = Planetarium.GetUniversalTime() };
                kept = "kept in the depot for the stations without a record (sol_prev_*)";
            }
            Debug.Log($"[Homestead] solar: the light of {what} was counted by the older air ({old}; fixed {fixedKw} kW, tracking {trackingKw} kW) " +
                      $"— dropped, counted again by the game's formula; the stations joined there keep their power; their kW {kept}");
        }

        /// <summary>
        /// Д5 (ТЗ 6.7 б): the solar stations that just joined <paramref name="depot"/> (the depot took their recipes), each with the
        /// Power it gave — recorded in the depot (SOLAR_STATION). A failure is logged: the stations are in the depot all the same.
        /// </summary>
        public static void Record(Depot depot, IEnumerable<(string recipe, int power)> stations)
        {
            if (depot == null || stations == null)
                return;
            double ut = Planetarium.GetUniversalTime();
            foreach (var (recipe, power) in stations)
            {
                depot.AddSolarStation(recipe, power, ut);
                Debug.Log($"[Homestead] solar: station {recipe} joined {depot.Body}:{depot.Biome} with {power} kW — recorded");
            }
        }

        /// <summary>The Power of a solar station's recipe at a place, for its record; not a station — false.</summary>
        public static bool StationPower(string recipeKey, IRecipe recipe, out int power)
        {
            power = 0;
            return IsStation(recipeKey, out _) && recipe?.OutputIngredients != null
                && recipe.OutputIngredients.TryGetValue(PowerResource, out power);
        }

        // ------------------------------------------------------------ the horizon of the relief

        static readonly Dictionary<string, double> _highest = new Dictionary<string, double>();

        /// <summary>The body's highest ground, m (Д3: H_max — «высота самой высокой горы тела»): its relief every 1° of latitude and
        /// longitude, the highest + 10 % (a peak between the points), no higher than the terrain's own bound (PQS radiusMax, itself
        /// far above the real mountains: Kerbin 18 km, Kerbin's map scale 50 km) — unless that bound is below the measured peaks (a
        /// terrain mod that does not report its height): then the grid's. Once a body a session (~65 000 samples, ~0.2 s).</summary>
        public static double HighestGround(CelestialBody body)
        {
            if (_highest.TryGetValue(body.name, out double top))
                return top;
            var pqs = body.pqsController;
            double bound = pqs != null ? pqs.radiusMax - pqs.radius : 0;
            double grid = 0;
            for (int lat = -89; lat <= 89; lat++)
                for (int lon = -180; lon < 180; lon++)
                    grid = Math.Max(grid, body.TerrainAltitude(lat, lon, true));
            top = bound >= grid ? Math.Min(bound, grid * 1.1) : grid * 1.1;
            if (bound > 0 && bound < grid)
                Debug.LogWarning($"[Homestead] solar: {body.name}: the terrain's bound {bound:F0} m is below its measured ground {grid:F0} m — the grid's taken");
            _highest[body.name] = top;
            Debug.Log($"[Homestead] solar: the highest ground of {body.name} {top:F0} m (the 1° grid's {grid:F0} m + 10 %; the terrain's bound {bound:F0} m)");
            return top;
        }

        /// <summary>
        /// Д3: rays every 1° of azimuth from the point of view (the ground under the place + the mast, R6B-10), the relief every
        /// <see cref="StepM"/> m out to √(2·R·H_max) + √(2·R·mast) (H_max — the body's highest ground over the point); the horizon of a
        /// ray is the highest elevation along it. A ray stops early where even the highest ground could not rise above what it has
        /// (beyond a height the elevation of a point only falls with the distance).
        /// </summary>
        public sealed class Horizon
        {
            readonly CelestialBody _body;
            readonly double _sinLat, _cosLat, _lon, _r, _ro, _top, _range;
            readonly int _samples;
            readonly bool _ocean;
            int _ray, _sample;
            public readonly double[] Result = new double[Rays];
            public long Samples;

            public Horizon(CelestialBody body, double latDeg, double lonDeg, double ground, double mast)
            {
                _body = body;
                double lat = PoleSafe(latDeg) * Math.PI / 180;
                _sinLat = Math.Sin(lat);
                _cosLat = Math.Cos(lat);
                _lon = lonDeg * Math.PI / 180;
                _r = body.Radius;
                _ro = _r + ground + mast;
                double top = HighestGround(body);
                _top = _r + Math.Max(top, ground);
                double over = Math.Max(0, top - ground);
                _range = Math.Sqrt(2 * _r * over) + Math.Sqrt(2 * _r * Math.Max(mast, 1));
                _samples = Math.Max(1, (int)Math.Ceiling(_range / StepM));
                _ocean = body.ocean;
                for (int i = 0; i < Rays; i++)
                    Result[i] = -Math.PI / 2;
            }

            public double Progress => Math.Min(1, (_ray * (double)_samples + _sample) / ((double)Rays * _samples));

            /// <summary>On for <paramref name="budgetMs"/> of <paramref name="sw"/>; true — every ray done.</summary>
            public bool Step(Stopwatch sw, double budgetMs)
            {
                while (_ray < Rays)
                {
                    double az = 2 * Math.PI * _ray / Rays, sinAz = Math.Sin(az), cosAz = Math.Cos(az);
                    for (; _sample < _samples; _sample++)
                    {
                        if ((_sample & 15) == 0 && sw.Elapsed.TotalMilliseconds > budgetMs)
                            return false;
                        double th = (_sample + 1) * StepM / _r, cth = Math.Cos(th), sth = Math.Sin(th);
                        double best = Result[_ray];
                        // the highest ground of the body this far: if even it is lower, the rest of the ray is too
                        if (Math.Atan2(_top * cth - _ro, _top * sth) <= best)
                        {
                            _sample = _samples;
                            break;
                        }
                        double sinLat2 = _sinLat * cth + _cosLat * sth * cosAz;
                        double lat2 = Math.Asin(Math.Max(-1, Math.Min(1, sinLat2)));
                        double lon2 = _lon + Math.Atan2(sinAz * sth * _cosLat, cth - _sinLat * sinLat2);
                        double h = _body.TerrainAltitude(lat2 * 180 / Math.PI, lon2 * 180 / Math.PI, true);
                        if (_ocean && h < 0)
                            h = 0;
                        double rt = _r + h;
                        double el = Math.Atan2(rt * cth - _ro, rt * sth);
                        if (el > best)
                            Result[_ray] = el;
                        Samples++;
                    }
                    _ray++;
                    _sample = 0;
                }
                return true;
            }
        }

        // ------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Solar.SolarSites)

        /// <summary>MCP: the light of a surface point counted now in one go (the horizon too: may take seconds) — and its time.</summary>
        public static string McpSurface(string bodyName, double lat, double lon)
        {
            var body = FlightGlobals.GetBodyByName(bodyName) ?? throw new ArgumentException("no body " + bodyName);
            var s = Settings(out string why) ?? throw new InvalidOperationException(why);
            double ground = Ground(body, lat, lon);
            var sw = Stopwatch.StartNew();
            var h = new Horizon(body, lat, lon, ground, s.MastM);
            h.Step(sw, double.MaxValue);
            double hzMs = sw.Elapsed.TotalMilliseconds;
            var light = ForSurface(body, lat, lon, ground, h.Result, s, out SkyResult sky);
            double all = sw.Elapsed.TotalMilliseconds;
            var flat = ForSurface(body, lat, lon, ground, null, s, out _);
            return string.Format(Inv, "{0} {1:F4}, {2:F4}, ground {3:F0} m: {4}; fixed {5:F2} kW, tracking {6:F2} kW (flat horizon: dark {7:F4}, " +
                "store {8:F2} h, fixed {9:F2}, tracking {10:F2}); horizon {11} samples in {12:F0} ms ({13:F1} µs each), highest {14:F2}°, " +
                "lowest {15:F2}°; sky {16} points in {17:F0} ms",
                body.name, lat, lon, ground, light, Fixed(light, s), Tracking(light, s), flat.Dark, flat.StoreHours, Fixed(flat, s),
                Tracking(flat, s), h.Samples, hzMs, hzMs * 1000 / Math.Max(1, h.Samples), Deg(h.Result.Max()), Deg(h.Result.Min()),
                sky.Steps, all - hzMs);
        }

        /// <summary>MCP (Д5, 6.9): the light of a point on a flat horizon with the ground — and so the air — at
        /// <paramref name="groundM"/> m over the sea (a body without an ocean has no sea-level point: Duna), and the air's numbers.</summary>
        public static string McpSurfaceAt(string bodyName, double lat, double lon, double groundM)
        {
            var body = FlightGlobals.GetBodyByName(bodyName) ?? throw new ArgumentException("no body " + bodyName);
            var s = Settings(out string why) ?? throw new InvalidOperationException(why);
            var light = ForSurface(body, lat, lon, groundM, null, s, out SkyResult sky);
            string air = "no air";
            if (body.atmosphere && body.GetPressure(Math.Abs(groundM)) > 0)
            {
                var spec = new SkySpec();
                SetAir(spec, body, Math.Abs(groundM), body.GetPressure(Math.Abs(groundM)));
                air = string.Format(Inv, "air: radiusAtmoFactor {0:F3}, density ratio {1:F5}, insolation {2}; transmission over the light {3:F5}",
                                    spec.RadiusAtmoFactor, spec.DensityRatio, spec.Insolation, sky.Transmission);
            }
            return string.Format(Inv, "{0} {1:F4}, {2:F4}, ground {3:F0} m, flat horizon: {4}; fixed {5:F2} kW, tracking {6:F2} kW; {7}",
                                 body.name, lat, lon, groundM, light, Fixed(light, s), Tracking(light, s), air);
        }

        /// <summary>MCP: the light of an orbital node of this anchor radius.</summary>
        public static string McpNode(string bodyName, double anchorRadius)
        {
            var body = FlightGlobals.GetBodyByName(bodyName) ?? throw new ArgumentException("no body " + bodyName);
            var s = Settings(out string why) ?? throw new InvalidOperationException(why);
            var light = ForNode(body, anchorRadius, s);
            return string.Format(Inv, "{0} node, anchor {1:F0} m: {2}; fixed {3:F2} kW, tracking {4:F2} kW", body.name, anchorRadius, light,
                                 Fixed(light, s), Tracking(light, s));
        }

        /// <summary>MCP (Д5): the depot's solar stations' records and the kW kept from an older light.</summary>
        public static string McpStations(string bodyName, string biome)
        {
            var reg = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
            if (reg == null || !reg.TryGetDepot(bodyName, biome, out var depot) || !(depot is Depot d))
                return "no depot " + bodyName + ":" + biome;
            var sb = new StringBuilder();
            sb.AppendLine(string.Format(Inv, "{0}:{1}: {2} station record(s); old light's kW: {3}; Power {4}", d.Body, d.Biome,
                                        d.SolarStations.Count, d.SolarPrev?.ToString() ?? "none", PowerSums(d)));
            foreach (var st in d.SolarStations)
                sb.AppendLine("  " + st);
            return sb.ToString();
        }

        static string PowerSums(Depot d)
        {
            var stream = d.GetResources().FirstOrDefault(r => r.ResourceName == PowerResource);
            return stream == null ? "no stream" : string.Format(Inv, "in {0}, out {1}", stream.Incoming, stream.Outgoing);
        }

        /// <summary>MCP: the kept light of every base and depot, and the jobs.</summary>
        public static string McpList()
        {
            var s = Settings(out string why);
            if (s == null)
                return "no settings: " + why;
            var sb = new StringBuilder();
            foreach (var site in BasesScenario.Catalog.Bases.Concat(BasesScenario.Catalog.Fields))
                sb.AppendLine(site.Body + ":" + site.Name + " — " + (site.Solar == null ? "none" :
                    site.Solar + string.Format(Inv, "; fixed {0:F1}, tracking {1:F1} kW", Fixed(site.Solar, s), Tracking(site.Solar, s))));
            var reg = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
            if (reg != null)
                foreach (var d in reg.GetDepots().OfType<Depot>().Where(x => x.Solar != null))
                    sb.AppendLine(d.Body + ":" + d.Biome + " (depot) — " + d.Solar +
                                  string.Format(Inv, "; fixed {0:F1}, tracking {1:F1} kW", Fixed(d.Solar, s), Tracking(d.Solar, s)));
            foreach (var j in _jobs)
                sb.AppendLine(string.Format(Inv, "job {0}: {1:P0}, {2:F0} ms so far", j.Name, j.Progress, j.Ms));
            return sb.ToString();
        }

        /// <summary>MCP: the time of <paramref name="n"/> terrain samples around a point, µs each.</summary>
        public static string McpTerrainSpeed(string bodyName, double lat, double lon, int n)
        {
            var body = FlightGlobals.GetBodyByName(bodyName) ?? throw new ArgumentException("no body " + bodyName);
            var sw = Stopwatch.StartNew();
            double sum = 0;
            for (int i = 0; i < n; i++)
                sum += body.TerrainAltitude(lat + (i % 100) * 0.001, lon + (i / 100) * 0.001, true);
            double ms = sw.Elapsed.TotalMilliseconds;
            var pqs = body.pqsController;
            return string.Format(Inv, "{0}: {1} samples in {2:F1} ms ({3:F2} µs each), mean {4:F0} m; pqs radiusMax-radius {5:F0} m, " +
                                 "mapMaxHeight {6:F0} m, ocean {7}, atmosphere {8} (p0 {9:F3} kPa, scale height {10:F0} m)",
                                 body.name, n, ms, ms * 1000 / n, sum / n, pqs != null ? pqs.radiusMax - pqs.radius : double.NaN,
                                 pqs?.mapMaxHeight ?? double.NaN, body.ocean, body.atmosphere, body.atmosphere ? body.GetPressure(0) : 0,
                                 body.atmosphere ? SafeScale(body) : 0);
        }

        static double SafeScale(CelestialBody body)
        {
            try { return ScaleHeight(body); } catch { return double.NaN; }
        }
    }
}
