using System;
using System.Collections.Generic;
using KSP.Localization;
using RelayFormation.Core;

namespace RelayFormation
{
    /// <summary>When the window works (the author's spec todo/relay-formation-tz.md, «Где и когда доступно»): the node «Advanced
    /// Unmanned Tech» (the first one where the usual probe cores hold a full SAS: «maneuver», «target»; in a mod's tree without
    /// it — any node of such a probe, <see cref="TechGate"/>), and in a career the Mission Control level of maneuver nodes and the
    /// Tracking Station level of patched conics. Sandbox — always.</summary>
    internal static class Gate
    {
        /// <summary>SASServiceLevel with «maneuver» and «target», the highest of the game.</summary>
        const int FullSas = 3;

        static string lastError;
        static TechGate tech;
        static ProtoTechNode[] techTree;   // the tree <see cref="tech"/> was made from: the game makes a new array when it reloads

        static string L(string key, params object[] args) => Localizer.Format("#RelayFormation_" + key, args);

        /// <summary>What is missing, a line each; empty — it works.</summary>
        public static List<string> Missing()
        {
            var list = new List<string>();
            var game = HighLogic.CurrentGame;
            if (game == null || game.Mode == Game.Modes.SANDBOX) return list;
            try
            {
                bool tree = game.Mode == Game.Modes.CAREER || game.Mode == Game.Modes.SCIENCE_SANDBOX;
                // not checked is not open: the buttons stay grey with the reason
                if (tree && ResearchAndDevelopment.Instance == null) list.Add(L("NotChecked", "R&D"));
                else if (tree && !Researched(TechGate.StockNode) && !Tech().IsOpen(Researched))
                {
                    string id = Tech().Nodes[0];
                    string title = ResearchAndDevelopment.GetTechnologyTitle(id);
                    list.Add(L("NeedTech", string.IsNullOrEmpty(title) ? id : Localizer.Format(title)));
                }
                if (game.Mode == Game.Modes.CAREER && GameVariables.Instance == null) list.Add(L("NotChecked", "GameVariables"));
                else if (game.Mode == Game.Modes.CAREER)
                {
                    var gv = GameVariables.Instance;
                    float mc = ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.MissionControl);
                    if (!gv.UnlockedFlightPlanning(mc))
                        list.Add(L("NeedMissionControl", Level(SpaceCenterFacility.MissionControl, n => gv.UnlockedFlightPlanning(n))));
                    float ts = ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.TrackingStation);
                    if (gv.GetOrbitDisplayMode(ts) != GameVariables.OrbitDisplayMode.PatchedConics)
                        list.Add(L("NeedTracking", Level(SpaceCenterFacility.TrackingStation,
                            n => gv.GetOrbitDisplayMode(n) == GameVariables.OrbitDisplayMode.PatchedConics)));
                }
            }
            catch (Exception e)
            {
                string text = e.ToString();
                if (text != lastError) Log.Warning($"unlock check failed (counted as closed): {text}");
                lastError = text;
                list.Add(L("NotChecked", e.GetType().Name));
            }
            return list;
        }

        static bool Researched(string id) => ResearchAndDevelopment.GetTechnologyState(id) == RDTech.State.Available;

        /// <summary>The nodes that open the window in the tree of this game.</summary>
        static TechGate Tech()
        {
            var tree = AssetBase.RnDTechTree.GetTreeTechs();
            if (tree == null || tree.Length == 0) throw new InvalidOperationException("the game gives an empty tech tree");
            if (tech != null && ReferenceEquals(tree, techTree)) return tech;
            var cost = new Dictionary<string, double>();
            foreach (var n in tree)
                if (n?.techID != null) cost[n.techID] = n.scienceCost;
            var parts = new List<TechPart>();
            foreach (var p in PartLoader.LoadedPartsList)
                if (p != null)
                    parts.Add(new TechPart
                    {
                        Node = p.TechRequired,
                        Buildable = !p.TechHidden && p.category != PartCategories.none,
                        FullSasProbe = IsFullSasProbe(p),
                    });
            tech = TechGate.For(cost, parts);
            techTree = tree;
            if (tech.Nodes.Count == 0)
                Log.Warning($"no parts to build with in the tech node {TechGate.StockNode} and no probe with a full SAS in the tech tree: the window opens without a node");
            else if (!tech.Stock)
                Log.Info($"no parts to build with in the tech node {TechGate.StockNode}: the window opens with any node of a probe with a full SAS — {string.Join(", ", tech.Nodes)}");
            return tech;
        }

        static bool IsFullSasProbe(AvailablePart p)
        {
            if (p.partPrefab == null) return false;
            var command = p.partPrefab.FindModuleImplementing<ModuleCommand>();
            if (command == null || command.minimumCrew > 0) return false;
            foreach (var sas in p.partPrefab.FindModulesImplementing<ModuleSAS>())
                if (sas.SASServiceLevel >= FullSas && !sas.RequireCrew) return true;
            return false;
        }

        /// <summary>The first level (1-based) of a building at which a test passes; the game keeps levels as 0..1.</summary>
        static int Level(SpaceCenterFacility f, Func<float, bool> ok)
        {
            int max = ScenarioUpgradeableFacilities.GetFacilityLevelCount(f);
            if (max < 1) max = 2;   // the buildings are not in this scene: the stock three levels
            for (int i = 0; i <= max; i++)
                if (ok(i / (float)max)) return i + 1;
            return max + 1;
        }
    }
}
