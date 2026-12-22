using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Departments;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The halves of solar stations (7.5; the player's decision 2026-11-03; construction_proposals_r3.txt Р80–Р82): what is left of a
    /// station taken down — the module's part with the mark <see cref="Homestead_RecipeOptionController.half"/>: half the mass and price
    /// of its recipe. A half joins no depot (CampDeploy, Homestead_ConverterModule); it is a place of a warehouse like any other: loaded,
    /// sent, destroyed. Two halves of one recipe on one warehouse become a whole station by themselves; of two stations taken down one is
    /// left — there is no pump.
    /// </summary>
    internal static class Halves
    {
        const float Every = 1f;
        static float _next;
        static string _failed;

        static string H(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Half_" + key, args);

        /// <summary>The part of the recipe <paramref name="key"/> (the game's name); null — none, said once by the caller's failure.</summary>
        internal static string PartOf(string key) =>
            PartLoader.LoadedPartsList.FirstOrDefault(p => p?.partPrefab != null && !p.TechHidden
                && p.partPrefab.Modules.GetModule<Homestead_RecipeOptionController>() != null
                && p.partPrefab.FindModulesImplementing<Homestead_RecipeOption>().Any(o => o.RecipeKey == key))?.name;

        static ConfigNode Controller(ConfigNode part) =>
            part?.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == nameof(Homestead_RecipeOptionController));

        /// <summary>Whether a stored part is a half.</summary>
        internal static bool IsHalf(ConfigNode part) =>
            bool.TryParse(Controller(part)?.GetValue(nameof(Homestead_RecipeOptionController.half)) ?? "", out bool half) && half;

        /// <summary>A half of the station of this recipe, packed; null — it could not be made (KSP.log says why, the station stands).</summary>
        internal static ConfigNode Make(string key)
        {
            try
            {
                string part = PartOf(key);
                if (part == null) throw new InvalidOperationException("no part has the recipe");
                var node = ModuleBuilds.PlaceNode(part, key, 0);
                Set(node, true, 0.5);
                return node;
            }
            catch (Exception e)
            {
                if (_failed != key + e.Message)
                {
                    _failed = key + e.Message;
                    Debug.LogError($"[Homestead] halves: no half of {key} made — the station stays: {e}");
                }
                return null;
            }
        }

        /// <summary>Marks the packed station a half or a whole one: its mass and price — <paramref name="share"/> of its recipe's —, what was
        /// paid for it (what it costs without experience: it has flown, a recovery gives the flown's part of today's price).</summary>
        static void Set(ConfigNode node, bool half, double share)
        {
            var controller = Controller(node) ?? throw new InvalidOperationException("no recipe changer in the snapshot");
            var info = PartLoader.getPartInfoByName(node.GetValue("name"));
            var m = JoiningModule.FromSnapshot(node);
            if (info?.partPrefab == null || m?.Option == null) throw new InvalidOperationException($"{node.GetValue("name")}: no part or recipe");
            double mass = (m.Option.ModuleMass > 0 ? m.Option.ModuleMass : info.partPrefab.mass) * share;
            double cost = (m.Option.ModuleCost > 0 ? m.Option.ModuleCost : info.cost) * share;
            string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            controller.SetValue(nameof(Homestead_RecipeOptionController.half), half, true);
            node.SetValue("mass", R(mass), true);
            node.SetValue("modMass", R(mass - info.partPrefab.mass), true);
            node.SetValue("modCost", R(cost - info.cost), true);
            var rec = node.GetNodes("MODULE").FirstOrDefault(x => x.GetValue("name") == Ships.ShipCopies.ModuleName);
            if (rec == null) return;
            rec.SetValue("paid", R(cost), true);
            rec.SetValue("flown", true, true);
        }

        /// <summary>The scenario's clock, once a second: two halves of one recipe on one warehouse become a whole station (Р81).</summary>
        internal static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            var halves = ConstructionScenario.AllPlaces.Where(p => p.Quantity == 1 && IsHalf(p.Part)).ToList();
            if (halves.Count < 2) return;
            foreach (var same in halves.GroupBy(p => p.Body + ":" + p.Biome + "|" + p.PartName + "|" + JoiningModule.FromSnapshot(p.Part)?.Key))
            {
                var pair = same.OrderBy(p => p.Id).Take(2).ToList();   // one pair a second: the next ones come after
                if (pair.Count == 2) Merge(pair[0], pair[1]);
            }
        }

        static void Merge(Place a, Place b)
        {
            var whole = a.Part.CreateCopy();
            Set(whole, false, 1);
            if (!ConstructionScenario.Remove(b.Id)) return;
            // the other half is gone: the whole one must be there whatever fails after
            a.Part = whole;
            a.UT = Planetarium.GetUniversalTime();
            PlacePieces.Count(a);
            string title = JoiningModule.FromSnapshot(whole)?.LongTitle ?? a.PartName;
            Debug.Log($"[Homestead] halves: places {a.Id} and {b.Id} at {a.Body}:{a.Biome} became a whole «{title}» (place {a.Id})");
            Messenger.DisplayMessage(H("Merged", title, a.Body + ":" + a.Biome));
        }
    }
}
