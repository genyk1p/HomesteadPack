using System;
using System.Collections.Generic;
using KSP.Localization;

namespace RelayFormation
{
    /// <summary>When the window works (the author's spec todo/relay-formation-tz.md, «Где и когда доступно»): the node «Improved
    /// Unmanned» (advUnmanned, the first one where the usual probe cores hold a full SAS: «maneuver», «target»), and in a
    /// career the Mission Control level of maneuver nodes and the Tracking Station level of patched conics. Sandbox — always.</summary>
    internal static class Gate
    {
        public const string TechId = "advUnmanned";
        static string lastError;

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
                else if (tree && ResearchAndDevelopment.GetTechnologyState(TechId) != RDTech.State.Available)
                {
                    string title = ResearchAndDevelopment.GetTechnologyTitle(TechId);
                    list.Add(L("NeedTech", string.IsNullOrEmpty(title) ? TechId : Localizer.Format(title)));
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
