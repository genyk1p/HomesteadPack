using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Homestead.Construction;
using Homestead.Radiation.Core;
using Homestead.Valve.Core;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// What the brigade's window counts with, in the game (этап 8.6, И8, И23; the logic — Core/BrigadeTrip): the place — a node of the
    /// player with its kept level; the way to it — Hohmann's days, the space between, the belts of its planet; the ship — Kerbalism's
    /// Shielding, the walls, an active shield, the crew; Kerbalism's rules of radiation and stress with the player's settings; the work
    /// of the node's queue, the berms before the first rest and the free places of guests. In flight, and in the VAB (there the queue
    /// is the last save's).
    /// </summary>
    internal static class BrigadeTrips
    {
        public static double DaySeconds => Routes.Fleets.DaySeconds;
        static bool IsOrbit(string biome) => biome != null && biome.StartsWith("Orbit", StringComparison.Ordinal);

        // ------------------------------------------------------------ the place

        /// <summary>The player's nodes with a counted level, «body», «biome».</summary>
        public static List<KeyValuePair<string, string>> Places()
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null) return new List<KeyValuePair<string, string>>();
            return reg.GetDepots().Where(d => BermSites.LevelOf(d.Body, d.Biome)?.Ok == true)
                .Select(d => new KeyValuePair<string, string>(d.Body, d.Biome)).OrderBy(p => p.Key + ":" + p.Value, StringComparer.Ordinal).ToList();
        }

        // ------------------------------------------------------------ the way

        public sealed class Way
        {
            /// <summary>One way by Hohmann's ellipse, home days; 0 — no way to count (the home planet's own orbit, another star).</summary>
            public double HohmannDays;
            public bool OtherStar;
            /// <summary>The belts of the place's planet, rad a pass; its turned plane (a node over a planet with belts): rad and m/s.</summary>
            public double Belts, InclinedBelts, InclinedCost;
            public double HomeBelts;
            public SiteRadiation LowOrbit;
            public RadBody Star;
            public double R1, R2;
            /// <summary>The name of the place's planet, as the player reads it.</summary>
            public string PlanetName = "";
            /// <summary>The level of the space between: by the ellipse, by a faster ship's straight way (counted when first asked).</summary>
            internal TransitLevel? Slow, Fast;
        }

        /// <summary>The model's 0,4 rad a pass through Kerbin's belts with the full Shielding (rules 3.7, РД11): 4 without.</summary>
        const double HomeBeltsRad = 4;

        static readonly Dictionary<string, Way> _ways = new Dictionary<string, Way>(StringComparer.Ordinal);

        /// <summary>The body going round the star in the chain of <paramref name="b"/>.</summary>
        static CelestialBody PlanetOf(CelestialBody b)
        {
            for (int i = 0; i < 16 && b.referenceBody != null && b.referenceBody != b && !KerbalismRadiation.IsSun(b.referenceBody); i++) b = b.referenceBody;
            return b;
        }

        /// <summary>The ways are counted anew: another save, another setting of storms, the node's anchor moved (the window opened).</summary>
        public static void Forget() => _ways.Clear();

        /// <summary>The way from the home planet to a node; kept till <see cref="Forget"/>. Null — Kerbalism's radiation is not there.</summary>
        public static Way WayTo(string bodyName, string biome)
        {
            string key = bodyName + ":" + biome;
            if (_ways.TryGetValue(key, out var known)) return known;
            if (!KerbalismRadiation.Available(out _)) return null;
            var body = FlightGlobals.GetBodyByName(bodyName);
            var home = FlightGlobals.GetHomeBody();
            if (body == null || home == null) return null;
            var cache = new Dictionary<CelestialBody, RadBody>();
            var rb = KerbalismRadiation.Body(body, cache);
            var rh = KerbalismRadiation.Body(home, cache);
            CelestialBody planet = PlanetOf(body), homePlanet = PlanetOf(home);
            var w = new Way { Star = rh.Star, R1 = homePlanet.orbit.semiMajorAxis };
            w.R2 = w.R1;
            w.PlanetName = KSP.Localization.Localizer.Format("<<1>>", planet.displayName);
            bool orbit = IsOrbit(biome);
            double nodeRadius = orbit ? (Valve.DebtValve.DepotOf(bodyName, biome)?.AnchorRadius ?? 0) : 0;
            double low = body.Radius + Math.Max(body.atmosphere ? body.atmosphereDepth + 10000 : 0, Math.Max(10000, Math.Min(30000, body.Radius * 0.05)));
            if (body != home && !KerbalismRadiation.IsSun(body)) w.HomeBelts = HasBelts(rh) ? HomeBeltsRad : 0;
            if (planet == homePlanet)
            {
                if (body != home && body.orbit != null)
                    w.HohmannDays = Transit.HohmannSeconds(home.Radius + 100000, body.orbit.semiMajorAxis, home.gravParameter) / DaySeconds;
            }
            else if (planet.referenceBody == homePlanet.referenceBody && planet.orbit != null)
            {
                w.R2 = planet.orbit.semiMajorAxis;
                w.HohmannDays = Transit.HohmannSeconds(w.R1, w.R2, planet.referenceBody.gravParameter) / DaySeconds;
            }
            else
                w.OtherStar = true;
            // the belts of the place's planet: down to its moon's orbit, to the node's own, or to the low orbit before the ground
            if (planet != homePlanet && !KerbalismRadiation.IsSun(planet))
            {
                var rp = KerbalismRadiation.Body(planet, cache);
                double q = body != planet ? MoonOrbit(body, planet) : orbit && nodeRadius > 0 ? nodeRadius : low;
                if (HasBelts(rp) && q > 0)
                {
                    w.Belts = BeltApproach.Dose(rp, planet.gravParameter, q, 0, out _);
                    if (body == planet && orbit)
                    {
                        w.InclinedBelts = BeltApproach.Dose(rp, planet.gravParameter, q, BeltApproach.InclinedDeg, out _);
                        w.InclinedCost = BeltApproach.InclinedCost(planet.gravParameter, q, BeltApproach.InclinedDeg);
                    }
                }
            }
            if (!orbit) w.LowOrbit = RadiationSites.ForLowOrbit(body, low);
            return _ways[key] = w;
        }

        /// <summary>The mean level of the space on the way; <paramref name="fast"/> — a ship faster than the ellipse.</summary>
        public static TransitLevel Space(Way w, bool fast)
        {
            var known = fast ? w.Fast : w.Slow;
            if (known != null) return known.Value;
            var settings = KerbalismRadiation.Settings();
            // between the stars: out of every heliopause, no storms
            var level = w.OtherStar ? new TransitLevel { Background = settings.ExternPerHour } : Transit.Level(w.Star, w.R1, w.R2, fast, settings);
            if (fast) w.Fast = level;
            else w.Slow = level;
            return level;
        }

        static bool HasBelts(RadBody b) => b?.Model != null && (b.Model.HasInner || b.Model.HasOuter) && b.Inner + b.Outer > 0;

        /// <summary>The orbit round <paramref name="planet"/> of the moon that <paramref name="body"/> is (or goes round), m.</summary>
        static double MoonOrbit(CelestialBody body, CelestialBody planet)
        {
            for (int i = 0; i < 16 && body.referenceBody != null && body.referenceBody != body && body.referenceBody != planet; i++) body = body.referenceBody;
            return body.orbit?.semiMajorAxis ?? 0;
        }

        // ------------------------------------------------------------ the ship

        public sealed class Ship
        {
            /// <summary>The module the window is for: its part's name, its brigade numbers.</summary>
            public Homestead_ModuleBrigade Module;
            public int Seats;
            /// <summary>The kerbals on its seats and their fewest stars; in the VAB and while nobody sits there (<see cref="Empty"/>) — as many as
            /// the profession points need without stars.</summary>
            public int Crew, Stars;
            public bool Empty;
            /// <summary>The whole ship's: the share Shielding takes, the walls, the wall of the module itself.</summary>
            public double Shielding;
            public WallShare Walls = WallShare.None;
            public double OwnSigma;
            public WallMaterial Material;
            /// <summary>Cabins of the ship but this module: their volume, m³; those without a wall, m² of surface.</summary>
            public double OtherVolume, BareSurface;
            /// <summary>The module's own cabin, m³.</summary>
            public double Volume;
            /// <summary>An active shield on and what it takes, rad/h; its power, kW.</summary>
            public double ActiveShield, ShieldKW;
            /// <summary>Both kinds of brigades aboard (X20 A).</summary>
            public bool OrdinaryAboard, DronesAboard, CabAboard;
            /// <summary>The worst dose, rad, and stress so far of the module's kerbals, of the whole ship's while it is empty (in flight).</summary>
            public double Dose, Stress;
            /// <summary>The ship is at this body (in flight; null — in the VAB); standing on it.</summary>
            public string Body;
            public bool Landed;
        }

        public static Ship Read(Homestead_ModuleBrigade m)
        {
            var part = m.part;
            bool editor = HighLogic.LoadedSceneIsEditor;
            var parts = editor ? EditorLogic.fetch?.ship?.parts ?? new List<Part>() : part.vessel?.parts ?? new List<Part> { part };
            if (!parts.Contains(part)) parts = new List<Part> { part };   // held by the mouse: alone
            var s = new Ship { Module = m, Seats = part.partInfo?.partPrefab?.CrewCapacity ?? part.CrewCapacity };
            var math = Walls.Math;
            double shield = 0, capacity = 0;
            var cabins = new List<WallCabin>();
            foreach (var p in parts)
            {
                if (p == null) continue;
                var b = p.FindModuleImplementing<Homestead_ModuleBrigade>();
                if (b != null)
                {
                    if (b.drones) s.DronesAboard = true;
                    else s.OrdinaryAboard = true;
                }
                if (p.FindModuleImplementing<Homestead_ModuleCraneCab>() != null) s.CabAboard = true;
                foreach (var e in p.Modules)
                    if (e != null && e.moduleName == "Emitter" && e.isEnabled && Number(e, "radiation", out double r) && r < 0
                        && e.Fields["running"]?.GetValue(e) is bool on && on)
                    {
                        s.ActiveShield += -r * 3600;
                        if (Number(e, "ec_rate", out double ec)) s.ShieldKW += ec;
                    }
                var hab = Walls.Habitat(p);
                if (hab == null) continue;
                string state = hab.Fields["state"]?.GetValue(hab)?.ToString();
                if (!string.IsNullOrEmpty(state) && state != "enabled") continue;
                var res = p.Resources?.Get(Walls.Shielding);
                var wall = p.FindModuleImplementing<HomesteadWall>();
                double sigma = wall?.sigma ?? 0;
                cabins.Add(new WallCabin { Weight = res?.maxAmount ?? 0, Sigma = sigma });
                if (res != null)
                {
                    shield += res.amount;
                    capacity += res.maxAmount;
                }
                Walls.Size(p, out double volume, out double surface);
                if (p == part)
                {
                    s.Volume = volume;
                    s.OwnSigma = sigma;
                    if (math != null && wall != null) s.Material = math.Material(wall.material);
                }
                else
                {
                    s.OtherVolume += volume;
                    if (!(sigma > 0)) s.BareSurface += surface;
                }
            }
            s.Shielding = KerbalismRules.ShieldingEfficiency(capacity > 0 ? shield / capacity : 0);
            if (math != null) s.Walls = editor ? WallShare.Of(cabins, 1, 1, math) : WallShips.Of(part.vessel)?.Share ?? WallShare.None;
            s.Crew = Math.Min(s.Seats, m.Needs(out _)?.Sum(n => n.Points) ?? s.Seats);
            if (editor) return s;
            var crew = part.protoModuleCrew ?? new List<ProtoCrewMember>();
            s.Empty = crew.Count == 0;
            if (!s.Empty)
            {
                s.Crew = crew.Count;
                s.Stars = crew.Min(k => k.experienceLevel);
            }
            // on the way the brigade lives in the ship's cabins
            foreach (var k in s.Empty ? part.vessel?.GetVesselCrew() ?? crew : crew)
            {
                s.Dose = Math.Max(s.Dose, KerbalismRules.Problem(k.name, "radiation"));
                s.Stress = Math.Max(s.Stress, KerbalismRules.Problem(k.name, "stress"));
            }
            s.Body = part.vessel?.mainBody?.bodyName;
            s.Landed = part.vessel?.LandedOrSplashed == true;
            return s;
        }

        static bool Number(PartModule m, string field, out double v)
        {
            v = 0;
            object x = m.Fields[field]?.GetValue(m);
            if (x == null) return false;
            try
            {
                v = Convert.ToDouble(x, CultureInfo.InvariantCulture);
                return !double.IsNaN(v);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------ the node: its queue, its berms, its guests' places

        public sealed class NodeWork
        {
            /// <summary>CP·days the queue still takes with the berms not queued yet; those of the berms the guests' rest waits for, and of
            /// a terminal where there is none.</summary>
            public double CpDays, RestBerms, RestTerminal;
            /// <summary>Buildings with people still to be set: their people will take the guests' places.</summary>
            public int PeopleToCome;
            /// <summary>Buildings without their berm: while there is one, nobody rests at the node (BermSites.HoldsRest).</summary>
            public int Bare;
            public int FreeBeds, FreeSupport;
            /// <summary>A terminal, the only way into the node's roster; null — not known (the passengers' scenario is not there).</summary>
            public bool? HasTerminal;
        }

        const string TerminalPart = "Homestead.PassengerTerminal";

        public static NodeWork WorkAt(string body, string biome)
        {
            var w = new NodeWork();
            var works = Works(body, biome);
            var depot = Valve.DebtValve.DepotOf(body, biome);
            var bare = new HashSet<int>(depot != null && BermSites.On ? depot.Modules.Where(m => m.Berm == Berm.Unshielded).Select(m => m.Id) : new int[0]);
            w.Bare = bare.Count;
            foreach (var j in works)
            {
                // a berm of water needs no CP (its work is its tonnes)
                if (j.Berm && j.Material == BermRules.Key(BermMaterial.Water)) continue;
                w.CpDays += Math.Max(0, j.Work - j.Done);
                if (j.Berm && bare.Contains(j.ModuleId)) w.RestBerms += Math.Max(0, j.Work - j.Done);
                w.PeopleToCome += j.People;
            }
            if (depot == null) return w;
            if (BermSites.On && !IsOrbit(biome))
            {
                var queued = new HashSet<int>(works.Where(j => j.Berm).Select(j => j.ModuleId));
                double one = BermSites.Tons(body, biome, BermMaterial.Regolith, out _) * (CampSites.Rules?.BermCpPerT ?? 0);
                foreach (var m in depot.Modules.Where(m => (m.Berm == Berm.Unshielded || m.Berm == Berm.Waiting) && !queued.Contains(m.Id)))
                {
                    w.CpDays += one;
                    if (m.Berm == Berm.Unshielded) w.RestBerms += one;
                }
            }
            int Free(string resource) => depot.GetResources().FirstOrDefault(r => r.ResourceName == resource)?.Available ?? 0;
            w.FreeBeds = Math.Max(0, Free("Habitation"));
            w.FreeSupport = Math.Max(0, Free("LifeSupport"));
            w.HasTerminal = Passengers.PassengersScenario.Instance == null ? (bool?)null : Passengers.PassengersScenario.HasTerminal(body, biome);
            // unpacking takes a CP·day a tonne
            if (w.HasTerminal == false) w.RestTerminal = PartLoader.getPartInfoByName(TerminalPart)?.partPrefab?.mass ?? 0;
            return w;
        }

        /// <summary>The works of the node's queue; in the VAB, where the construction's scenario is not, — the last save's.</summary>
        static List<(double Work, double Done, bool Berm, string Material, int ModuleId, int People)> Works(string body, string biome)
        {
            if (ConstructionScenario.IsLoaded)
                // a ship's maintenance in the workshops takes no CP
                return ConstructionScenario.JobsOf(body, biome).Where(j => j.Upkeep?.IsShop != true).Select(j =>
                    (j.Work, j.Done, j.IsBerm, j.IsBerm ? BermRules.Key(j.Material) : "", j.ModuleId, j.Squares.Count(q => q.People))).ToList();
            var list = new List<(double, double, bool, string, int, int)>();
            var data = HighLogic.CurrentGame?.scenarios?.FirstOrDefault(s => s?.moduleName == nameof(ConstructionScenario))?.GetData();
            if (data == null) return list;
            foreach (var n in data.GetNodes(JobRecord.NodeName))
            {
                if (n.GetValue("body") != body || n.GetValue("biome") != biome) continue;
                if (n.GetNode(Service.ServiceOrder.NodeName)?.GetValue("place") == Service.ServiceOrder.Shop) continue;
                double work = 0, done = 0;
                int module = 0;
                if (!n.TryGetValue("work", ref work)) continue;
                n.TryGetValue("done", ref done);
                n.TryGetValue("module", ref module);
                int people = n.GetNodes("SQUARE").Count(q => bool.TryParse(q.GetValue("people"), out bool p) && p);
                list.Add((work, done, n.GetValue("kind") == JobRecord.Berm, n.GetValue("material") ?? "", module, people));
            }
            return list;
        }
    }

    /// <summary>Kerbalism's rules «radiation» and «stress» of the profile and the player's settings they use, by reflection; what is not
    /// readable — the values of the build's own profile (said in KSP.log once).</summary>
    internal static class KerbalismRules
    {
        static bool _failed;

        static void Failed(string what, Exception e)
        {
            if (_failed) return;
            _failed = true;
            Debug.LogError($"[Homestead] brigade's window: Kerbalism's {what} not readable — the values of its default profile are taken (logged once): {e.Message}");
        }

        /// <summary>Kerbalism's types, each looked for once: the search goes through every type of the game (tens of ms).</summary>
        static readonly Dictionary<string, Type> _types = new Dictionary<string, Type>(StringComparer.Ordinal);

        static Type Type(string name)
        {
            if (!_types.TryGetValue(name, out var t)) _types[name] = t = AccessTools.TypeByName("KERBALISM." + name);
            return t ?? throw new TypeLoadException("KERBALISM." + name);
        }

        static object Rule(string name)
        {
            var rules = AccessTools.Field(Type("Profile"), "rules")?.GetValue(null) as System.Collections.IEnumerable
                        ?? throw new MissingFieldException("KERBALISM.Profile.rules");
            foreach (var r in rules)
                if ((string)AccessTools.Field(r.GetType(), "name").GetValue(r) == name) return r;
            throw new MissingFieldException("no rule " + name);
        }

        static double Number(object o, string field)
        {
            var f = AccessTools.Field(o.GetType(), field) ?? throw new MissingFieldException(o.GetType().Name + "." + field);
            return Convert.ToDouble(f.GetValue(o), CultureInfo.InvariantCulture);
        }

        static object Settings(string type) =>
            AccessTools.Property(Type(type), "Instance")?.GetValue(null, null) ?? throw new MissingFieldException(type);

        /// <summary>The worst kerbal's multiplier of the dose and the dangerous dose, rad.</summary>
        public static void Radiation(out double worst, out double danger)
        {
            worst = 1.1;
            danger = 37.5;
            try
            {
                var r = Rule("radiation");
                double v = Number(r, "variance"), d = Number(r, "danger_threshold"), per = Number(r, "degeneration");
                worst = 1 + v;
                // the rule's problem grows by its degeneration a rad
                if (d > 0 && per > 0) danger = d / per;
            }
            catch (Exception e)
            {
                Failed("rule of radiation", e);
            }
        }

        public static CrewStress Stress()
        {
            var s = new CrewStress();
            try
            {
                var r = Rule("stress");
                s.PerSecond = Number(r, "degeneration");
                s.Variance = Number(r, "variance");
                s.Danger = Number(r, "danger_threshold");
                var c = Settings("PreferencesComfort");
                s.LivingSpace = Number(c, "livingSpace");
                s.FirmGround = Number(c, "firmGround");
                s.NotAlone = Number(c, "notAlone");
                s.CallHome = Number(c, "callHome");
                s.Exercise = Number(c, "exercise");
                s.PerStar = Number(c, "stressExperienceBonus");
            }
            catch (Exception e)
            {
                Failed("rule of stress or its comforts", e);
            }
            return s;
        }

        /// <summary>Radiation.ShieldingEfficiency: what Shielding filled to <paramref name="level"/> (0…1) takes.</summary>
        public static double ShieldingEfficiency(double level)
        {
            double full = 0.9;
            try
            {
                full = Number(Settings("PreferencesRadiation"), "shieldingEfficiency");
            }
            catch (Exception e)
            {
                Failed("setting of Shielding", e);
            }
            return 1 - Math.Pow(1 - full, Math.Max(0, Math.Min(1, level)));
        }

        /// <summary>A kerbal's problem by a rule (rad for «radiation», Kerbalism's own for «stress»); 0 — he has none of it, or it is not readable.</summary>
        public static double Problem(string kerbal, string rule)
        {
            var all = Passengers.KerbalismHealth.Rules(kerbal, false, out _);
            if (all != null)
                foreach (var r in all)
                    if (r.Rule == rule) return r.Problem;
            return 0;
        }
    }
}
