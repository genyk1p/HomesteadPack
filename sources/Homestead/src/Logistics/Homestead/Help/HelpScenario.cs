using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.Bases;
using Homestead.Colonies;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.Help.Core;
using Homestead.Milestones;
using Homestead.Roads;
using Homestead.Routes;
using UnityEngine;

namespace Homestead.Help
{
    /// <summary>
    /// The done steps of the guide «С чего начать» (todo/homestead-help-tz.md, СП-4): a step once done stays done in the save, whatever comes after. No reward, no message.
    /// Looked at once a scene and while the guide is open; what is asked is in the mod's registers already, but for the maps biome by biome (<see cref="Look"/>). A career begun before gets all it
    /// has done at the first look.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToNewCareerGames | ScenarioCreationOptions.AddToExistingCareerGames, GameScenes.SPACECENTER, GameScenes.FLIGHT, GameScenes.EDITOR,
        GameScenes.TRACKSTATION)]
    public class HelpScenario : ScenarioModule
    {
        public static HelpScenario Instance { get; private set; }

        /// <summary>Real seconds after the scene starts before the look: the other scenarios are read by then.</summary>
        const float LookAfter = 3f;

        readonly HashSet<string> done = new HashSet<string>(StringComparer.Ordinal);
        float lookAt = float.NaN;
        /// <summary>Steps whose look failed: said once a game session.</summary>
        static readonly HashSet<string> Failed = new HashSet<string>();

        public bool IsDone(string step) => done.Contains(step);

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Start() => lookAt = Time.realtimeSinceStartup + LookAfter;

        void Update()
        {
            if (float.IsNaN(lookAt) || Time.realtimeSinceStartup < lookAt) return;
            lookAt = float.NaN;
            Look(true);
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            done.Clear();
            done.UnionWith(node.GetValues("done"));   // a step of another version stays in the save too
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            foreach (string id in done.OrderBy(i => i, StringComparer.Ordinal)) node.AddValue("done", id);
        }

        /// <summary>Look at the steps not done yet; true — some are done now. <paramref name="grids"/> — the maps biome by biome too (<see cref="Mapped"/>): tens of milliseconds
        /// a body, so once a scene and at the opening of the guide, not at every look of the open window.</summary>
        public bool Look(bool grids)
        {
            bool any = false;
            foreach (string id in HelpSteps.All.Where(i => !done.Contains(i)))
            {
                if (!Try(id, grids)) continue;
                done.Add(id);
                any = true;
                Debug.Log($"[Homestead] help: step «{id}» of the guide is done");
            }
            return any;
        }

        static bool Try(string id, bool grids)
        {
            try
            {
                return Now(id, grids);
            }
            catch (Exception e)
            {
                if (Failed.Add(id)) Debug.LogError($"[Homestead] help: whether step «{id}» is done is not known — not marked (said once): {e}");
                return false;
            }
        }

        /// <summary>The step's condition as it is now. What it asks may be switched off or not here (the finances, SCANsat): then it is not done.</summary>
        static bool Now(string id, bool grids)
        {
            switch (id)
            {
                case HelpSteps.Settings:
                    // not decided yet whether the career has spent anything: the line of the start funds is not among the settings
                    if (StartScenario.Instance == null || !StartScenario.Instance.Decide()) return false;
                    var lines = StartSettings.CheckAll(out bool whole).Select(c => c.line).ToList();
                    return whole && lines.Count > 0 && StartChecks.Wrong(lines).Count == 0;
                case HelpSteps.Payday:
                    var first = ProgressTracking.Instance?.firstLaunch;
                    return first != null && (first.IsReached || first.IsComplete) && FinanceScenario.Instance?.Reports.Count > 0;
                case HelpSteps.Map:
                    return Mapped(grids);
                case HelpSteps.Depot:
                    return Nodes().Any();
                case HelpSteps.Power:
                    return Nodes().Any(d => d.GetResources().Any(r => r.ResourceName == Solar.SolarSites.PowerResource && r.Incoming > 0));
                case HelpSteps.People:
                    return Nodes().Any(d => d.Residents != null && d.Residents.Count > 0);
                case HelpSteps.Production:
                    return Nodes().Any(d => HelpSteps.Makes(d.GetResources().Select(r => new KeyValuePair<string, int>(r.ResourceName, r.Incoming)), Brought(d), NotMade));
                case HelpSteps.Route:
                    var reg = Fleets.Registry;
                    return reg != null && reg.GetRoutes().OfType<Route>().Concat(reg.OneWayRoutes)
                        .Any(r => r.Fleet != null && r.Fleet.Ships.Count > 0 && !Homestead.Routes.Core.FleetMath.IsSeats(r.Fleet));
                default:
                    return false;
            }
        }

        /// <summary>The depots but those on Kerbin's surface.</summary>
        static IEnumerable<IDepot> Nodes() =>
            (Fleets.Registry?.GetDepots() ?? new List<IDepot>()).Where(d => d.IsEstablished && !Places.IsHomeSurfaceDepot(d.Body, d.Biome));

        /// <summary>
        /// A map a base can be founded by, away from Kerbin: the milestone «map» of a body; a biome covered as much as a base asks — only of a body whose grid of biomes is there already
        /// (the tab «Разведка» or a founding made it: it takes a couple of seconds); a base on the ground, where a founding asks for the scan (as the settings are now).
        /// </summary>
        static bool Mapped(bool grids)
        {
            string map = Homestead.Milestones.Core.MilestoneMath.Name(Homestead.Milestones.Core.MilestoneKind.Map);
            var away = ScanSatBridge.Bodies().Where(b => !Places.IsHome(b)).ToList();
            if (MilestonesScenario.Instance != null && away.Any(b => MilestonesScenario.Instance.All.Any(t => t.Body == b.name && t.Name == map))) return true;
            if (!ScanGate.Present) return false;
            if (BasesOptions.IsOn && BasesOptions.RequireScanOn && Nodes().Any(d => !d.Biome.StartsWith("Orbit", StringComparison.Ordinal))) return true;
            if (!grids) return false;
            double need = BasesOptions.ScanThreshold;
            foreach (var body in away.Where(b => ScanGate.Cached(b) != null && ScanSatBridge.Coverage(Homestead.Milestones.Core.MilestoneMath.AltimetryHiRes, b) > 0
                                                 && ScanSatBridge.Coverage(Homestead.Milestones.Core.MilestoneMath.Biome, b) > 0))
            {
                var heights = ScanGate.Shares(body, Homestead.Milestones.Core.MilestoneMath.AltimetryHiRes);
                var biomes = ScanGate.Shares(body, Homestead.Milestones.Core.MilestoneMath.Biome);
                if (heights != null && biomes != null && heights.Any(h => h.Value >= need && biomes.TryGetValue(h.Key, out double b) && b >= need)) return true;
            }
            return false;
        }

        /// <summary>What routes and roads bring to the node a day (with what is still on its way: then a little too much is taken off, never too little).</summary>
        static Dictionary<string, int> Brought(IDepot depot)
        {
            var sum = new Dictionary<string, int>(StringComparer.Ordinal);
            var ways = (Fleets.Registry?.GetRoutes() ?? new List<IRoute>()).Where(r => r.DestinationBody == depot.Body && r.DestinationBiome == depot.Biome).Select(r => r.GetResources())
                .Concat(RoadsScenario.Hauls.Where(h => h.Body == depot.Body && h.To == depot.Biome).Select(h => h.GetResources()));
            foreach (var r in ways.SelectMany(w => w)) sum[r.Key] = (sum.TryGetValue(r.Key, out int had) ? had : 0) + r.Value;
            return sum;
        }

        static HashSet<string> notMade;

        /// <summary>Services and what is left over from them, by the recipes of the loaded parts (HelpSteps.Leftovers).</summary>
        static HashSet<string> NotMade =>
            notMade ?? (notMade = HelpSteps.Leftovers((Fleets.Registry?.TransferResourceBlacklist ?? new List<string>()).Concat(Waste.WasteSites.Intakes),
                PartLoader.LoadedPartsList.Where(p => p?.partPrefab != null).SelectMany(p => JoiningModule.VariantsOf(p.partPrefab)).Where(m => m.Recipe != null)
                    .Select(m => (ICollection<string>)m.Recipe.OutputIngredients.Keys)));

        /// <summary>Test (MCP): every step — kept in the save, true now.</summary>
        public static string McpState()
        {
            if (Instance == null) return "no scenario (not a career, or another scene)";
            var sb = new StringBuilder();
            foreach (string id in HelpSteps.All) sb.Append(id).Append(Instance.done.Contains(id) ? ": done" : ": -").Append(Try(id, true) ? ", true now\n" : ", false now\n");
            foreach (var d in Nodes())
            {
                var brought = Brought(d);
                sb.Append(d.Body).Append(':').Append(d.Biome).Append(" makes: ").Append(string.Join(", ", d.GetResources()
                    .Where(r => HelpSteps.Makes(new[] { new KeyValuePair<string, int>(r.ResourceName, r.Incoming) }, brought, NotMade)).Select(r => r.ResourceName).ToArray())).Append('\n');
            }
            return sb.Append("not products: ").Append(string.Join(", ", NotMade.OrderBy(n => n, StringComparer.Ordinal).ToArray())).ToString();
        }

        /// <summary>Test (MCP): forget the done steps and look anew.</summary>
        public static string McpLookAnew()
        {
            if (Instance == null) return "no scenario (not a career, or another scene)";
            Instance.done.Clear();
            Instance.Look(true);
            return McpState();
        }
    }
}
