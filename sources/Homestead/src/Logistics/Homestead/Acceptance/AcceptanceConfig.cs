using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Acceptance.Core;
using UnityEngine;

namespace Homestead.Acceptance
{
    /// <summary>
    /// The configs of the acceptance of ships, read once: HOMESTEAD_ACCEPTANCE (Economy/Acceptance.cfg — the model's numbers, written
    /// by tools/gen_economy.py) and HOMESTEAD_ACCEPTANCE_RULES (Acceptance.cfg, by hand — the names of other mods' things: the life
    /// support processes of Kerbalism's profile, the buses of KSPIE). One missing — the acceptance is not offered.
    /// </summary>
    internal static class AcceptanceConfig
    {
        static bool read;
        static string missing;
        static AcceptNumbers numbers;
        static Brokers brokers;
        static HashSet<string> buses, crewOnly, rawUnknown;
        static List<PowerAnalog> power;
        static Dictionary<string, List<AnalogRecipe>> processes;
        static List<RawVein> raws;
        static Dictionary<string, ScoopBase> scoopBases;
        static Dictionary<string, string> aliases;

        internal static string Missing { get { Read(); return missing; } }
        internal static AcceptNumbers Numbers { get { Read(); return numbers; } }
        internal static Brokers Crew { get { Read(); return brokers; } }
        /// <summary>ПМ8 а: KSPIE's buses of power and heat — resources by name, not tanks.</summary>
        internal static bool IsBus(string resource) { Read(); return buses.Contains(resource); }
        /// <summary>ПМ8 б: the crew's own — never put at a low level (5 % of the food is hunger), only watched.</summary>
        internal static bool IsCrewOnly(string resource) { Read(); return crewOnly.Contains(resource); }

        /// <summary>A plant that works on what the model does not know and no row of <see cref="Raws"/> charges: none now (В-acc-6 is answered), the key
        /// «rawUnknown» stays for the next one.</summary>
        internal static bool IsRawUnknown(string process) { Read(); return rawUnknown.Contains(process); }

        /// <summary>В-acc-6: what the vein of Minerals pays for the raw materials the model has no vein of.</summary>
        internal static List<RawVein> Raws { get { Read(); return raws; } }

        /// <summary>СГ13: the resource of a node a resource of the game is, under another name (the liquids of a gas scoop: LqdCO2 — CarbonDioxide), counted by
        /// mass; null — it has no other name.</summary>
        internal static string AliasOf(string resource)
        {
            Read();
            return resource != null && aliases.TryGetValue(resource, out string other) ? other : null;
        }

        /// <summary>The measure of a gas scoop at a body (СГ11); null — none: no air, or its air is not known right (Nara, СГ10).</summary>
        internal static AnalogRecipe ScoopAt(string body) =>
            Processes.TryGetValue(JoinRules.Scoop, out var recipes) ? recipes.FirstOrDefault(r => r.WorksOn(body)) : null;

        /// <summary>СГ16: how high the orbital base of a body may stand to take a ship with a gas scoop; null — nothing to say of this body.</summary>
        internal static ScoopBase ScoopBaseOf(string body)
        {
            Read();
            return body != null && scoopBases.TryGetValue(body, out var b) ? b : null;
        }

        /// <summary>ПМ13: the reactors' kinds, and the recipes a process of a ship may be.</summary>
        internal static List<PowerAnalog> Power { get { Read(); return power; } }
        internal static Dictionary<string, List<AnalogRecipe>> Processes { get { Read(); return processes; } }

        static void Read()
        {
            if (read) return;
            read = true;
            numbers = new AcceptNumbers();
            brokers = new Brokers(null);
            buses = new HashSet<string>(StringComparer.Ordinal);
            crewOnly = new HashSet<string>(StringComparer.Ordinal);
            rawUnknown = new HashSet<string>(StringComparer.Ordinal);
            power = new List<PowerAnalog>();
            raws = new List<RawVein>();
            processes = new Dictionary<string, List<AnalogRecipe>>(StringComparer.Ordinal);
            scoopBases = new Dictionary<string, ScoopBase>(StringComparer.Ordinal);
            aliases = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                var n = Node("HOMESTEAD_ACCEPTANCE");
                numbers = new AcceptNumbers
                {
                    Days = Number(n, "days"), LevelProbe = Number(n, "levelProbe"), LevelDay = Number(n, "levelDay"),
                    ProbeHours = Number(n, "probeHours"), WarmupMinutes = Number(n, "warmupMinutes"), WarpMax = Number(n, "warpMax"),
                    GeoPeriodTol = Number(n, "geoPeriodTol"), GeoEccMax = Number(n, "geoEccMax"), GeoIncMaxDeg = Number(n, "geoIncMaxDeg"),
                };
                raws = n.GetNodes("RAW").Select(r => new RawVein { Name = r.GetValue("name"), Product = r.GetValue("product"), MineralsT = Number(r, "mineralsT") }).ToList();
                foreach (var b in n.GetNodes("SCOOP_BASE"))
                    scoopBases.Add(b.GetValue("body"), new ScoopBase { MinAltKm = Number(b, "minAltKm"), MaxAltKm = Number(b, "maxAltKm") });
                foreach (var a in n.GetNodes("ALIAS")) aliases.Add(a.GetValue("name"), a.GetValue("as"));
                ReadAnalogs(n);
                var rules = Node("HOMESTEAD_ACCEPTANCE_RULES");
                var crew = rules.GetValuesList("lifeSupportProcess");
                if (crew.Count == 0) throw new FormatException("no lifeSupportProcess in HOMESTEAD_ACCEPTANCE_RULES");
                brokers = new Brokers(crew);
                buses = new HashSet<string>(rules.GetValuesList("bus"), StringComparer.Ordinal);
                crewOnly = new HashSet<string>(rules.GetValuesList("crewOnly"), StringComparer.Ordinal);
                rawUnknown = new HashSet<string>(rules.GetValuesList("rawUnknown").Select(ProcessName), StringComparer.Ordinal);
                Debug.Log($"[Homestead] acceptance: config read — {power.Count} kinds of reactors, {AcceptanceConfig.processes.Count} processes, " +
                          $"{crew.Count} life support processes, {buses.Count} buses, up to ×{numbers.WarpMax}");
            }
            catch (Exception e)
            {
                missing = e.Message;
                Debug.LogError($"[Homestead] acceptance: its config is not read — ships are not accepted into nodes: {e.Message}");
            }
        }

        static void ReadAnalogs(ConfigNode n)
        {
            var recipes = new Dictionary<string, AnalogRecipe>(StringComparer.Ordinal);
            foreach (var r in n.GetNodes("RECIPE"))
            {
                var a = new AnalogRecipe { Key = r.GetValue("key"), MassT = Number(r, "massT"), Cost = Number(r, "cost") };
                a.In = Steps(r, "in", out a.TakesKW);
                a.Out = Steps(r, "out", out a.GivesKW);
                a.Bodies = (r.GetValue("bodies") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(b => b.Trim()).ToList();
                a.NotOnHomeSurface = r.GetValue("notOnKerbinSurface") == "True";
                a.MassInT = Number(r, "massInT");
                foreach (var f in (r.GetValue("factors") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    a.Factors[f.Split(':')[0].Trim()] = double.Parse(f.Split(':')[1], NumberStyles.Float, CultureInfo.InvariantCulture);
                recipes.Add(a.Key, a);
            }
            AnalogRecipe Of(string key) => recipes.TryGetValue(key ?? "", out var a) ? a : throw new FormatException("no RECIPE " + key);
            foreach (var p in n.GetNodes("POWER"))
                power.Add(new PowerAnalog
                {
                    Recipe = Of(p.GetValue("recipe")), Modes = new HashSet<string>(p.GetValuesList("mode"), StringComparer.Ordinal),
                    Parts = new HashSet<string>(p.GetValuesList("part"), StringComparer.Ordinal),
                });
            foreach (var p in n.GetNodes("PROCESS"))
            {
                processes.Add(ProcessName(p.GetValue("process")), p.GetValuesList("recipe").Select(Of).ToList());
            }
            if (power.Count == 0 || processes.Count == 0) throw new FormatException("no POWER or no PROCESS in HOMESTEAD_ACCEPTANCE");
        }

        /// <summary>A stock converter is told by its name in the player's language (Trials.cfg writes it the same way).</summary>
        static string ProcessName(string name) =>
            name.StartsWith("stock:#") ? "stock:" + KSP.Localization.Localizer.Format(name.Substring("stock:".Length)) : name;

        /// <summary>«Resource,steps,…» of a recipe; its Power apart, kW.</summary>
        static Dictionary<string, int> Steps(ConfigNode n, string key, out int kW)
        {
            kW = 0;
            var f = (n.GetValue(key) ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < f.Length; i += 2)
            {
                int q = int.Parse(f[i + 1], CultureInfo.InvariantCulture);
                if (f[i].Trim() == AnalogRecipe.Power) kW = q;
                else d[f[i].Trim()] = q;
            }
            return d;
        }

        static ConfigNode Node(string name)
        {
            var nodes = GameDatabase.Instance.GetConfigNodes(name);
            if (nodes == null || nodes.Length != 1) throw new FormatException($"{nodes?.Length ?? 0} nodes {name}, one is needed");
            return nodes[0];
        }

        static double Number(ConfigNode n, string key) =>
            double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                ? v : throw new FormatException($"{n.name}: {key} = {n.GetValue(key) ?? "nothing"}");

        static bool profileChecked;
        /// <summary>The life support processes of the config Kerbalism does not have; null — all are there (or not looked yet).</summary>
        internal static string ProfileGone { get; private set; }

        /// <summary>Cr2-7: a life support process of the config that Kerbalism's profile does not have — said once (its water would
        /// pass for the station's).</summary>
        internal static void CheckProfile()
        {
            if (profileChecked || Missing != null || KerbalismSide.Missing != null) return;
            profileChecked = true;
            var gone = brokers.Missing(new HashSet<string>(KerbalismSide.Processes(), StringComparer.Ordinal));
            ProfileGone = gone.Count > 0 ? string.Join(", ", gone.ToArray()) : null;
            if (gone.Count > 0)
                Debug.LogError($"[Homestead] acceptance: Kerbalism's profile has no process {string.Join(", ", gone.ToArray())} " +
                               "(GameData/Homestead/Acceptance.cfg) — what the life support moves may be counted as the station's");
        }
    }
}
