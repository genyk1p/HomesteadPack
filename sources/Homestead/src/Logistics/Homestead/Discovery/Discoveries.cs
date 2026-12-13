using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Discovery.Core;
using UnityEngine;

namespace Homestead.Discovery
{
    /// <summary>
    /// The discovery of celestial bodies in the game (todo/discovery-tz.md): the model's numbers (GameData/Homestead/Discovery), the
    /// bodies as the rules see them, what is hidden. Off while Research Bodies is in the game (its own scenario hides and opens
    /// bodies), with the switch «Открытие тел» off, and without the numbers (an error in KSP.log): then every body is known.
    /// </summary>
    public static class Discoveries
    {
        internal const string Log = "[Homestead] discovery: ";

        static DiscoverySettings _settings;
        static bool _read;
        static bool? _researchBodies;

        /// <summary>Research Bodies is in the game: it hides and opens the bodies, Homestead's discovery sleeps.</summary>
        internal static bool ResearchBodiesHere =>
            (_researchBodies ?? (_researchBodies = AssemblyLoader.loadedAssemblies.Any(a => a?.name == "ResearchBodies"))).Value;

        /// <summary>The numbers of Discovery/Discovery.cfg, read once; null — not read (KSP.log says why).</summary>
        internal static DiscoverySettings Settings
        {
            get
            {
                if (_read) return _settings;
                _read = true;
                try
                {
                    _settings = Read(out string why);
                    if (_settings == null)
                        Debug.LogError(Log + "Discovery/Discovery.cfg not read — every body is known, nothing to discover: " + why);
                }
                catch (Exception e)
                {
                    Debug.LogError(Log + "Discovery/Discovery.cfg not read — every body is known, nothing to discover: " + e);
                }
                return _settings;
            }
        }

        static DiscoverySettings Read(out string why)
        {
            var nodes = GameDatabase.Instance?.GetConfigNodes("HOMESTEAD_DISCOVERY");
            if (nodes == null || nodes.Length != 1)
            {
                why = $"{nodes?.Length ?? 0} HOMESTEAD_DISCOVERY nodes (one expected)";
                return null;
            }
            var n = nodes[0];
            double Num(ConfigNode c, string key) => Number(c.GetValue(key));
            var s = new DiscoverySettings
            {
                ScienceCap = Num(n, "scienceCap"), NearDays = Num(n, "nearDays"), KSigma = Num(n, "kSigma"), ImagingDays = Num(n, "imagingDays"), NavMag = Num(n, "navMag"),
                NavResArcsec = Num(n, "navResArcsec"), GlareK = Num(n, "glareK"), DefaultAlbedo = Num(n, "defaultAlbedo"),
                StarMagHome = Num(n, "starMagHome"), MonthDays = Num(n, "monthDays"),
            };
            foreach (var k in n.GetValues("known")) s.Known.Add(k.Trim());
            foreach (var i in n.GetNodes("INSTRUMENT"))
                s.Instruments.Add(new ScopeInstrument
                {
                    Part = i.GetValue("part"), ApertureM = Num(i, "apertureM"), WavelengthUm = Num(i, "wavelengthUm"), SigmaMas = Num(i, "sigmaMas"),
                    Contrast = Num(i, "contrast"), InnerLd = Num(i, "innerLd"), LimitMag = Num(i, "limitMag"), EcPerS = Num(i, "ec"),
                    SciencePerMonth = Num(i, "sciencePerMonth"),
                });
            why = s.Check();
            return why == null ? s : null;
        }

        static double Number(string v) =>
            v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : double.NaN;

        /// <summary>The discovery works in this game now: its scenario loaded, its numbers read, the switch on, no Research Bodies.</summary>
        public static bool Active =>
            DiscoveryScenario.Instance != null && !ResearchBodiesHere && Settings != null && DiscoveryParameters.On && HighLogic.CurrentGame != null
            && (HighLogic.CurrentGame.Mode == Game.Modes.CAREER || HighLogic.CurrentGame.Mode == Game.Modes.SCIENCE_SANDBOX);

        /// <summary>Bodies Kerbalism has no data for (found as the game goes): never hidden — nothing could open them.</summary>
        internal static readonly HashSet<string> NoData = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The body is not known yet (no name, icon or orbit on the map).</summary>
        public static bool Hidden(string body) =>
            body != null && Active && !Settings.Known.Contains(body) && !NoData.Contains(body) && !DiscoveryScenario.Instance.Store.Open.ContainsKey(body);

        public static bool Hidden(CelestialBody body) => body != null && Hidden(body.name);

        internal static double DaySeconds => Routes.Fleets.DaySeconds;

        internal static ScopeInstrument InstrumentOf(string part) => Settings?.Instruments.FirstOrDefault(i => i.Part == part);

        // ------------------------------------------------------------------ the sky

        static Sky _sky;
        static int _skyBodies;
        static readonly Dictionary<string, double> _navRange = new Dictionary<string, double>(StringComparer.Ordinal);
        static readonly Dictionary<string, double> _detect = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>The game's bodies as the rules see them, built once: their sizes and orbits from the game, the albedo and a
        /// star's light from Kopernicus's configs (a body with none — the model's albedo, the home star's light).</summary>
        internal static Sky TheSky
        {
            get
            {
                var bodies = FlightGlobals.Bodies;
                if (_sky != null && _skyBodies == (bodies?.Count ?? 0)) return _sky;
                var sky = new Sky();
                var configs = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
                foreach (var k in GameDatabase.Instance?.GetConfigNodes("Kopernicus") ?? new ConfigNode[0])
                    foreach (var b in k.GetNodes("Body"))
                        if (b.GetValue("name") is string name)
                            configs[name] = b;
                foreach (var b in bodies ?? new List<CelestialBody>())
                {
                    if (b == null) continue;
                    configs.TryGetValue(b.name, out var config);
                    double albedo = Number(config?.GetNode("Properties")?.GetValue("albedo"));
                    sky.Add(new SkyBody
                    {
                        Name = b.name, Parent = b.referenceBody != null && b.referenceBody != b ? b.referenceBody.name : null, Star = b.isStar,
                        Radius = b.Radius, Gm = b.gravParameter, Sma = b.orbit?.semiMajorAxis ?? 0, Ecc = b.orbit?.eccentricity ?? 0,
                        PeriodS = b.orbit?.period ?? 0, Albedo = albedo > 0 ? albedo : Settings?.DefaultAlbedo ?? 0.3, Light = 1,
                    });
                }
                var home = FlightGlobals.GetHomeBody();
                var homeStar = home == null ? null : sky.StarOf(home.name);
                sky.HomeSma = sky.PlanetOf(home?.name)?.Sma ?? 0;
                double homeLight = Luminosity(configs, homeStar?.Name);
                foreach (var b in sky.Bodies.Where(b => b.Star))
                {
                    double light = Luminosity(configs, b.Name);
                    if (light > 0 && homeLight > 0) b.Light = light / homeLight;
                }
                _sky = sky;
                _skyBodies = bodies?.Count ?? 0;
                _navRange.Clear();
                _detect.Clear();
                return sky;
            }
        }

        static double Luminosity(Dictionary<string, ConfigNode> configs, string star) =>
            star != null && configs.TryGetValue(star, out var c) ? Number(c.GetNode("ScaledVersion")?.GetNode("Light")?.GetValue("luminosity")) : double.NaN;

        /// <summary>The hidden bodies.</summary>
        internal static IEnumerable<SkyBody> HiddenBodies() => Active ? TheSky.Bodies.Where(b => Hidden(b.Name)) : Enumerable.Empty<SkyBody>();

        /// <summary>The star a telescope watches: the first whose planet is hidden (not the home's own); null — none left.</summary>
        internal static SkyBody TargetStar()
        {
            var sky = TheSky;
            var home = sky.StarOf(FlightGlobals.GetHomeBodyName());
            foreach (var b in HiddenBodies())
                if (sky.IsPlanet(b) && sky[b.Parent] != home)
                    return sky[b.Parent];
            return null;
        }

        /// <summary>The way to a star from home, m: the orbit of it (or of what it goes round) about the home's star.</summary>
        static double DistanceTo(SkyBody star)
        {
            var sky = TheSky;
            var home = sky.StarOf(FlightGlobals.GetHomeBodyName());
            var b = star;
            for (int guard = 0; b != null && guard < 20; guard++)
            {
                if (b.Parent == home?.Name) return b.Sma;
                b = sky[b.Parent];
            }
            return 0;
        }

        /// <summary>The hidden planets of the star, each with the days the instrument watches the star to find it.</summary>
        internal static List<KeyValuePair<string, double>> FindDays(SkyBody star, ScopeInstrument i)
        {
            var list = new List<KeyValuePair<string, double>>();
            foreach (var b in HiddenBodies().Where(b => b.Parent == star.Name))
            {
                string key = i.Part + "|" + b.Name;
                if (!_detect.TryGetValue(key, out double days))
                    _detect[key] = days = DiscoveryRules.DetectDays(Settings, TheSky, i, b, DistanceTo(star), DaySeconds);
                list.Add(new KeyValuePair<string, double>(b.Name, days));
            }
            return list;
        }

        /// <summary>The instrument may find a hidden planet of the star, however long it watches.</summary>
        internal static bool MayFind(SkyBody star, ScopeInstrument i) => FindDays(star, i).Any(f => !double.IsInfinity(f.Value));

        /// <summary>How near the navigation camera must come to see the body, m (DiscoveryRules.NavRange).</summary>
        internal static double NavRange(string body)
        {
            var sky = TheSky;
            if (!_navRange.TryGetValue(body, out double m)) _navRange[body] = m = DiscoveryRules.NavRange(Settings, sky, body);
            return m;
        }

        /// <summary>The body's name for the player.</summary>
        internal static string Title(string body)
        {
            var b = FlightGlobals.GetBodyByName(body);
            return b == null ? body : b.displayName.LocalizeRemoveGender();
        }
    }
}
