using System;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// The yard's module in the game (todo/shipyard-roster-tz.md, Y-0, Y-4; stage 7, portion 7-6б): known by its output — the
    /// abstract stream ShipyardMass, 1 = 1 t of a ship's dry mass a module gives the node's limit (РС36; balance.toml [yard]
    /// limit_t_per_module, written by tools/gen_economy.py). Nothing consumes it: the limit of a node is its Incoming. It is
    /// never carried by a route (ScenarioPersister.TransferResourceBlacklist, Route.AddResource): the limit is only where a module
    /// stands (РВ1 Б). <see cref="DeployRefusal"/> is asked by RecipeOnBody — every door a module joins a depot by.
    /// </summary>
    public static class Shipyard
    {
        /// <summary>The abstract stream of the yard's limit (Y-0).</summary>
        public const string LimitResource = "ShipyardMass";

        /// <summary>The recipe is the yard's: it gives the limit.</summary>
        public static bool IsYard(IRecipe recipe) =>
            recipe?.OutputIngredients != null && recipe.OutputIngredients.ContainsKey(LimitResource);

        /// <summary>The node's limit now, t (the Incoming of ShipyardMass; 0 — no module).</summary>
        public static int LimitT(IDepot depot) =>
            depot?.GetResources()?.Find(r => r.ResourceName == LimitResource)?.Incoming ?? 0;

        /// <summary>
        /// Y-4: why the yard's module does not deploy at <paramref name="body"/>:<paramref name="biome"/> (null — it does, or the
        /// recipe is not the yard's): only at an orbital node with an anchor — of any body (D-7), of Kerbin only while the switch
        /// «Industrial departments» is off (ОТ37).
        /// </summary>
        internal static string DeployRefusal(IRecipe recipe, string body, string biome, IDepotRegistry registry)
        {
            if (!IsYard(recipe))
                return null;
            bool anchored = false, home = false;
            try
            {
                IDepot depot = null;
                if (registry != null && !string.IsNullOrEmpty(body) && !string.IsNullOrEmpty(biome))
                    registry.TryGetDepot(body, biome, out depot);
                anchored = depot != null && depot.AnchorRadius > 0;
                home = body != null && FlightGlobals.GetHomeBody()?.name == body;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard: the place {body}:{biome} not read — the module does not deploy: {e}");
                return Localizer.Format("#LOC_Homestead_Yard_DeployUnknown");
            }
            switch (DeployRules.Check(true, biome, anchored, home, Departments.DepartmentParameters.On))
            {
                case YardDeployRefusal.Unknown:
                    Debug.LogError($"[Homestead] yard: no biome for {body} — the module does not deploy");
                    return Localizer.Format("#LOC_Homestead_Yard_DeployUnknown");
                case YardDeployRefusal.Surface: return Localizer.Format("#LOC_Homestead_Yard_DeploySurface");
                case YardDeployRefusal.NoAnchor: return Localizer.Format("#LOC_Homestead_Yard_DeployNoAnchor");
                case YardDeployRefusal.Departments: return Localizer.Format("#LOC_Homestead_Yard_DeployDepartments", body);
                default: return null;
            }
        }
    }
}
