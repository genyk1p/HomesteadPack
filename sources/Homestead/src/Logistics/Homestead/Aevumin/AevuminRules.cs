using System.Collections.Generic;
using System.Linq;
using Homestead.Aevumin.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Aevumin
{
    /// <summary>
    /// Aevumin, the medicine of those who live off Kerbin (rules_radiation.txt section 4, РД15–РД27; stage 8.3, И12–И17): one dose
    /// is one gram. It exists in depots, supplies and routes only — no part holds it (РД17). A life support module takes ten
    /// doses a day for good; a kerbal who holds no booking of such a module costs the price of a dose a day on payday
    /// (<see cref="Payers"/>); the terms of service are ten times longer (Finance/CrewBook).
    /// All of it only while the setting «Радиация на базах» is on (<see cref="On"/>) and the node of its sale is researched
    /// (<see cref="Active"/>). Nothing works backwards (РД28): a module that joined a depot keeps the recipe it came with, a
    /// switch off leaves those that eat Aevumin eating it and its supply selling it.
    /// </summary>
    public static class AevuminRules
    {
        /// <summary>The resource (Economy/Resources.cfg).</summary>
        public const string Resource = "Aevumin";
        /// <summary>РД16, X11 A: the node that opens its sale («Добыча ресурсов»).</summary>
        public const string Tech = "advScienceTech";

        /// <summary>The setting «Радиация на базах» of this game.</summary>
        public static bool On => Bases.BasesOptions.RadiationOn;

        /// <summary>The node of its sale is researched (a game without research — open).</summary>
        public static bool Studied => Homestead_RecipeOption.TechOpen(Tech, "Aevumin");

        /// <summary>Aevumin works in this game now: the setting, the node and the resource itself.</summary>
        public static bool Active => On && Studied && DosePrice > 0;

        static bool warnedNoResource;

        /// <summary>Funds of a dose: the resource's own price (РД20: not a constant of the code); 0 — no such resource.</summary>
        public static double DosePrice
        {
            get
            {
                var def = PartResourceLibrary.Instance?.GetDefinition(Resource);
                if (def != null) return def.unitCost;
                if (PartResourceLibrary.Instance != null && !warnedNoResource)
                {
                    warnedNoResource = true;
                    Debug.LogError($"[Homestead] aevumin: the game has no resource {Resource} (GameData/Homestead/Economy/Resources.cfg) — Aevumin is off");
                }
                return 0;
            }
        }

        static string NodeTitle => Localizer.Format(ResearchAndDevelopment.GetTechnologyTitle(Tech) ?? Tech);

        /// <summary>Why nothing that needs Aevumin can be had now, for the player; null — it can.</summary>
        public static string ClosedReason =>
            !On ? Localizer.Format("#LOC_Homestead_Aevumin_Off")
            : !Studied ? Localizer.Format("#LOC_Homestead_Aevumin_NotStudied", NodeTitle)
            : DosePrice <= 0 ? Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain")
            : null;

        /// <summary>
        /// И13 (РД18, РД28), the one «recipe of life support» of every door a module joins a depot by
        /// (Homestead_ConverterModule.RecipeOnBody): with the setting on — a copy of <paramref name="recipe"/> that also takes
        /// <paramref name="doses"/> of Aevumin a day, or null before its node is researched (<paramref name="refusal"/>); with it
        /// off — the recipe as it is.
        /// </summary>
        public static IRecipe LifeSupport(IRecipe recipe, int doses, out string refusal)
        {
            refusal = null;
            if (doses <= 0 || recipe == null || !On) return recipe;
            refusal = ClosedReason;
            if (refusal != null) return null;
            return new Recipe(new Dictionary<string, int>(recipe.InputIngredients) { [Resource] = doses },
                              new Dictionary<string, int>(recipe.OutputIngredients));
        }

        /// <summary>The kerbals whose dose a node's life support gives now (РД20): guests of nodes and passengers on their flights
        /// (Passengers.Guests, Trips — each holds a booking). Residents are not in the roster and cost no wage here.</summary>
        public static IEnumerable<string> Booked() =>
            Passengers.Guests.All.Select(g => g.Name).Concat(Passengers.Trips.All.SelectMany(t => t.Kerbals));

        /// <summary>The kerbals the surcharge counts: those the wages count (FinanceScenario.WagesNow).</summary>
        public static IEnumerable<ProtoCrewMember> Payers()
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            return roster == null ? Enumerable.Empty<ProtoCrewMember>()
                : roster.Crew.Where(k => k.rosterStatus != ProtoCrewMember.RosterStatus.Dead && k.rosterStatus != ProtoCrewMember.RosterStatus.Missing);
        }
    }
}
