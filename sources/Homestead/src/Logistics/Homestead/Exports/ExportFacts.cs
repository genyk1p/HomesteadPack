using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Discovery;
using Homestead.Exports.Core;
using Homestead.Finance;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Exports
{
    /// <summary>What one more module that gives a good would bring by the contracts, funds a month (ЗК22, the main number).</summary>
    public sealed class ModuleGain
    {
        /// <summary>The recipe's key, the body it stands on (its orbit for <see cref="Orbit"/>).</summary>
        public string Key, Body;
        public bool Orbit;
        /// <summary>None stands yet anywhere and nothing is mined: the number is of the very first one.</summary>
        public bool First;
        /// <summary>Steps of the good a day it gives there.</summary>
        public int Steps;
        public double PerMonth;
    }

    /// <summary>Everything the window «Контракты Кербина» says of one good at one base.</summary>
    public sealed class GoodFacts
    {
        public Good Good;
        /// <summary>Steps a day signed by all the bases, and what they are paid a month.</summary>
        public int Signed;
        public double Pay;
        /// <summary>At the base shown: free, how much of it may be signed (ЗК9), the way's price of a kilogram.</summary>
        public int Free, Limit;
        public double WayPerKg;
        /// <summary>Free at the other bases, most first.</summary>
        public List<KeyValuePair<IDepot, int>> Elsewhere = new List<KeyValuePair<IDepot, int>>();
        /// <summary>On any way between the bases (mined, not free anywhere yet); of it — to the base shown, and when the first of that comes.</summary>
        public int OnWay, Coming;
        public double ArrivesUT = double.PositiveInfinity;
        /// <summary>At most three, the best first.</summary>
        public List<ModuleGain> Gains = new List<ModuleGain>();
        /// <summary>The nodes still to be researched before a module of the good opens: the last one's title and the science in all; 0 — open.</summary>
        public string Node;
        public double Science;

        /// <summary>Steps a day mined for the contracts already, wherever they are now.</summary>
        public int Mined => (int)Math.Min(int.MaxValue, (long)Signed + Free + OnWay + Elsewhere.Sum(e => (long)e.Value));
    }

    /// <summary>The facts of the contracts for the windows: read from the bases, the routes and the parts of the game, nothing kept but the list of the modules.</summary>
    public static class ExportFacts
    {
        const int GainsShown = 3;

        /// <summary>A module of a colony that gives a good: its part and its recipe.</summary>
        internal sealed class Variant
        {
            public AvailablePart Part;
            public JoiningModule Module;
        }

        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>A side fact for the player: its failure is said once in KSP.log and takes nothing else with it — a contract is signed and a module is built without it.</summary>
        static T Safely<T>(string what, Func<T> of, T otherwise)
        {
            try
            {
                return of();
            }
            catch (Exception e)
            {
                if (_said.Add(what + e)) Debug.LogError($"[Homestead] contracts: {what} failed, shown without it: {e}");
                return otherwise;
            }
        }

        static readonly Dictionary<string, List<Variant>> _givers = new Dictionary<string, List<Variant>>(StringComparer.Ordinal);

        /// <summary>The modules of the game that give the resource (found once: the parts do not change).</summary>
        internal static List<Variant> Givers(string resource)
        {
            if (!_givers.TryGetValue(resource, out var list))
                _givers[resource] = list = Variants(r => r.OutputIngredients.ContainsKey(resource));
            return list;
        }

        static List<Variant> Variants(Func<IRecipe, bool> which) =>
            PartLoader.LoadedPartsList.Where(p => p?.partPrefab != null && !p.TechHidden)
                .SelectMany(p => JoiningModule.VariantsOf(p.partPrefab).Where(v => v.IsColonyModule && v.Recipe != null && which(v.Recipe)).Select(v => new Variant { Part = p, Module = v })).ToList();

        static Variant _eater;
        static bool _eaterFound;

        /// <summary>The power station that burns the least of the good (ЗК13: helium-3 is wanted at home too); null — none burns it.</summary>
        internal static Variant StationOf(string resource)
        {
            if (_eaterFound) return _eater?.Module.Recipe.InputIngredients.ContainsKey(resource) == true ? _eater : null;
            var goods = new HashSet<string>(KerbinContracts.Goods.Select(g => g.Resource));
            _eater = Variants(r => r.OutputIngredients.ContainsKey(Solar.SolarSites.PowerResource) && r.InputIngredients.Keys.Any(goods.Contains))
                .OrderBy(v => v.Module.Recipe.InputIngredients.Where(kv => goods.Contains(kv.Key)).Min(kv => kv.Value)).FirstOrDefault();
            _eaterFound = true;
            return StationOf(resource);
        }

        /// <summary>Steps of the good a day the module gives on the body, by its recipe alone (no trial or node asked); 0 — it does not work there.</summary>
        static int OutputOn(JoiningModule m, string body, string resource)
        {
            var option = m.Option;
            var outs = m.Recipe.OutputIngredients;
            if (option != null)
            {
                if (!option.WorksOn(body)) return 0;
                if (option.HasOutputFactors)
                {
                    if (!option.TryOutputFactor(body, out double factor)) return 0;
                    outs = Colonies.Core.OutputFactors.Scale(outs, factor);
                }
            }
            return outs.TryGetValue(resource, out int n) ? n : 0;
        }

        /// <summary>The nearest moon of the home world — where the first module of a good would stand; the home world itself when it has none.</summary>
        static CelestialBody NearMoon()
        {
            var home = FlightGlobals.GetHomeBody();
            return home?.orbitingBodies?.Where(b => b != null && b.hasSolidSurface).OrderBy(b => b.orbit.semiMajorAxis).FirstOrDefault() ?? home;
        }

        /// <summary>All of <see cref="GoodFacts"/>: what is signed and lies where, the next modules, the way to them in the tech tree.</summary>
        internal static GoodFacts Of(ScenarioPersister reg, Good g, IDepot at)
        {
            var f = Stock(reg, g, at);
            Safely("the next modules of " + g.Resource, () => { FindGains(reg, f); return true; }, false);
            Safely("the way to the modules of " + g.Resource, () => { FindNode(f); return true; }, false);
            return f;
        }

        /// <summary>What is signed, free and on its way.</summary>
        static GoodFacts Stock(ScenarioPersister reg, Good g, IDepot at)
        {
            var f = new GoodFacts { Good = g, Signed = reg.ContractSteps(g.Resource), Pay = reg.ContractPay(g.Resource) };
            if (at != null)
            {
                f.Free = KerbinContracts.Free(at, g.Resource);
                f.WayPerKg = reg.CheapestKgInto(at.Body, at.Biome, g.Resource);
                f.Limit = ExportMath.Limit(g, f.Signed, f.Free, f.WayPerKg, KerbinContracts.MonthDays);
            }
            foreach (var d in reg.GetDepots())
            {
                if (at != null && d.Body == at.Body && d.Biome == at.Biome) continue;
                int free = KerbinContracts.Free(d, g.Resource);
                if (free > 0) f.Elsewhere.Add(new KeyValuePair<IDepot, int>(d, free));
            }
            f.Elsewhere.Sort((a, b) => b.Value.CompareTo(a.Value));
            // the good may come to Kerbin by way of an orbit: what is on any way is mined and not free anywhere yet
            foreach (var w in reg.GetRoutes().OfType<Routes.ICargoWay>().Concat(Roads.RoadsScenario.Hauls))
                foreach (var o in w.OnWay.All.Where(o => o.Resource == g.Resource))
                {
                    f.OnWay += o.Steps;
                    if (at == null || w.DestinationBody != at.Body || w.DestinationBiome != at.Biome) continue;
                    f.Coming += o.Steps;
                    f.ArrivesUT = Math.Min(f.ArrivesUT, o.ArrivesUT);
                }
            return f;
        }

        /// <summary>
        /// ЗК22 (Br2-2): one more module on top of everything mined for the contracts already. The stream does not remember where it came from (the cargo goes by an orbit), so the
        /// modules are read from the bases' records: a number a kind of module and body where such ones stand; none stands — the first of each good's best module at the nearest moon,
        /// or in the home world's orbit for one that works only there.
        /// </summary>
        static void FindGains(ScenarioPersister reg, GoodFacts f)
        {
            string resource = f.Good.Resource;
            var found = new Dictionary<string, ModuleGain>(StringComparer.Ordinal);
            foreach (var d in reg.GetDepots().OfType<Depot>())
                foreach (var m in d.Modules.Where(m => m.Out.TryGetValue(resource, out int n) && n > 0))
                {
                    string id = m.Key + "|" + d.Body;
                    int n = m.Out[resource];
                    if (!found.TryGetValue(id, out var had)) found[id] = new ModuleGain { Key = m.Key, Body = d.Body, Orbit = d.Biome.StartsWith("Orbit", StringComparison.Ordinal), Steps = n };
                    else if (n > had.Steps) had.Steps = n;
                }
            if (found.Count == 0)
            {
                var moon = NearMoon();
                ModuleGain best = null;
                foreach (var v in Givers(resource))
                {
                    bool orbit = v.Module.Option?.OrbitOnly == true;
                    string body = orbit ? FlightGlobals.GetHomeBodyName() : moon?.name;
                    int n = body == null ? 0 : OutputOn(v.Module, body, resource);
                    if (n > (best?.Steps ?? 0)) best = new ModuleGain { Key = v.Module.Key, Body = body, Orbit = orbit, First = f.Mined == 0, Steps = n };
                }
                if (best != null) found[best.Key] = best;
            }
            foreach (var x in found.Values) x.PerMonth = ExportMath.Gain(f.Good, f.Mined, x.Steps, KerbinContracts.MonthDays);
            f.Gains = found.Values.OrderByDescending(x => x.PerMonth).Take(GainsShown).ToList();
        }

        // ------------------------------------------------------------------ the tech tree

        /// <summary>The cheapest way to a module of the good: the nodes not researched yet on it, by their science.</summary>
        static void FindNode(GoodFacts f)
        {
            var givers = Givers(f.Good.Resource);
            if (givers.Count == 0 || ResearchAndDevelopment.Instance == null || AssetBase.RnDTechTree == null) return;
            var nodes = new Dictionary<string, ProtoRDNode>(StringComparer.Ordinal);
            foreach (var n in AssetBase.RnDTechTree.GetTreeNodes())
                if (n?.tech?.techID != null) nodes[n.tech.techID] = n;
            var known = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            double Cost(IEnumerable<string> set) => set.Sum(id => (double)nodes[id].tech.scienceCost);
            HashSet<string> Need(string id)
            {
                if (string.IsNullOrEmpty(id) || !nodes.TryGetValue(id, out var node) || ResearchAndDevelopment.GetTechnologyState(id) == RDTech.State.Available) return new HashSet<string>();
                if (known.TryGetValue(id, out var had)) return had;
                known[id] = new HashSet<string> { id };   // a ring in a broken tree ends here
                var ways = (node.parents ?? new List<ProtoRDNode>()).Where(p => p?.tech != null).Select(p => Need(p.tech.techID)).ToList();
                var set = new HashSet<string> { id };
                if (node.AnyParentToUnlock)
                {
                    if (ways.Count > 0) set.UnionWith(ways.OrderBy(Cost).First());
                }
                else
                    foreach (var w in ways) set.UnionWith(w);
                return known[id] = set;
            }
            double least = double.PositiveInfinity;
            foreach (var v in givers)
            {
                var last = new[] { v.Module.Option?.TechRequired, v.Part.TechRequired }.Where(t => Need(t).Count > 0).OrderByDescending(t => Cost(Need(t))).FirstOrDefault();
                var all = new HashSet<string>(Need(v.Part.TechRequired));
                all.UnionWith(Need(v.Module.Option?.TechRequired));
                double cost = Cost(all);
                if (cost >= least) continue;
                least = cost;
                f.Science = cost;
                f.Node = last == null ? null : ResearchAndDevelopment.GetTechnologyTitle(last);
                if (f.Node != null) f.Node = string.IsNullOrEmpty(f.Node) ? last : Localizer.Format(f.Node);
            }
        }

        // ------------------------------------------------------------------ for the other windows

        const string Metal = "Metals";

        /// <summary>Metals the biggest module of the good gives the base beside it, a day («9 т»): the main use of a drill in a crater (ЗК14).</summary>
        public static string MetalOf(string resource)
        {
            int steps = Givers(resource).Select(v => v.Module.Recipe.OutputIngredients.TryGetValue(Metal, out int n) ? n : 0).DefaultIfEmpty(0).Max();
            return Rounded(steps * (Supply.Supplies.StepKg(Metal) ?? 0));
        }

        /// <summary>Kilograms to a tenth of a tonne, as the player reads them: «9 т», «0,9 т».</summary>
        static string Rounded(double kg) => Colonies.Units.Tonnes(Math.Round(kg / 100, MidpointRounding.AwayFromZero) * 100);

        /// <summary>ЗК15: what a tonne of the vein gives by the recipe of a good, for the prospecting tab; null — no good is mined from it.</summary>
        public static string VeinNote(string mapResource) => Safely("what the vein of " + mapResource + " is for", () => FindVeinNote(mapResource), null);

        static string FindVeinNote(string mapResource)
        {
            string vein = mapResource + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
            foreach (var g in KerbinContracts.Goods)
            {
                var recipe = Givers(g.Resource).Select(v => v.Module.Recipe).Where(r => r.InputIngredients.ContainsKey(vein) && r.OutputIngredients.ContainsKey(Metal)).OrderByDescending(r => r.InputIngredients[vein]).FirstOrDefault();
                if (recipe == null || !Colonies.Units.Table.TryVeinStepKg(mapResource, out double stepKg) || !(stepKg > 0)) continue;
                double tonnes = recipe.InputIngredients[vein] * stepKg / 1000;
                double metal = recipe.OutputIngredients[Metal] * (Supply.Supplies.StepKg(Metal) ?? 0) / tonnes, good = recipe.OutputIngredients[g.Resource] * g.StepKg / tonnes;
                return KerbinContracts.L("Vein", Supply.Supplies.Title(mapResource), Rounded(metal), KerbinContracts.Mass(good), KerbinContracts.Title(g.Resource));
            }
            return null;
        }

        /// <summary>The bodies the player knows where the good is mined, by name: a recipe's own bodies, or those with the vein's biomes on the map.</summary>
        public static string BodiesOf(string resource)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var v in Givers(resource))
            {
                if (!string.IsNullOrEmpty(v.Module.Option?.Bodies))
                    names.UnionWith(v.Module.Option.Bodies.Split(',').Select(b => b.Trim()));
                foreach (string vein in v.Module.Recipe.InputIngredients.Keys.Where(Depot.IsVein))
                {
                    string map = vein.Substring(0, vein.Length - Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX.Length);
                    names.UnionWith((ResourceCache.Instance?.BiomeResources ?? new List<ResourceData>()).Where(r => r.ResourceName == map).Select(r => r.PlanetName));
                }
            }
            return string.Join(", ", FlightGlobals.Bodies.Where(b => names.Contains(b.name) && !Discoveries.Hidden(b)).Select(b => b.displayName.LocalizeRemoveGender()).ToArray());
        }

        /// <summary>
        /// What the modules of a ship or a module to be built on the spot would bring by the contracts (ЗК22): a line a good among their <paramref name="outputs"/> — all of them at
        /// once, on top of what is mined already. Empty — no good among them, the contracts are off, or it failed (said in KSP.log).
        /// </summary>
        public static List<string> PlanLines(Func<IEnumerable<KeyValuePair<string, int>>> outputs) => Safely("what the modules would bring", () => FindPlanLines(outputs()), new List<string>());

        static List<string> FindPlanLines(IEnumerable<KeyValuePair<string, int>> outputs)
        {
            var lines = new List<string>();
            var reg = Routes.Fleets.Registry;
            if (reg == null || outputs == null || !FinanceScenario.ContractsOn) return lines;
            foreach (var o in outputs)
            {
                var g = o.Value > 0 ? KerbinContracts.GoodOf(o.Key) : null;
                if (g == null) continue;
                double gain = ExportMath.Gain(g, Stock(reg, g, null).Mined, o.Value, KerbinContracts.MonthDays);
                lines.Add(KerbinContracts.L("Plan", KerbinContracts.Title(o.Key), Finance.FinanceScenario.Money(gain)));
            }
            return lines;
        }
    }
}
