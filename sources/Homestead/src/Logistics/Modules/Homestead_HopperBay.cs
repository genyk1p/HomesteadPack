using Homestead.Saves.Core;
using KSP.Localization;
using System.Linq;
using UnityEngine;
using USITools;

namespace Homestead.Modules
{
    public class Homestead_HopperBay : USI_SwappableBay
    {
        private static string MISCONFIGURED_HOPPER_MESSAGE = "#LOC_Homestead_HOPPER_MISCONFIGURED_MESSAGE";
        private static string CANNOT_CHANGE_LOADOUT_MESSAGE = "#LOC_Homestead_HOPPER_CANNOT_CHANGE_LOADOUT_MESSAGE";

        /// <summary>The cargo of the chosen option (its ConverterName) and the number it was written for: the number alone (currentLoadout of USITools) moves when an
        /// option leaves the list (HopperLoadout; todo/hydrazine-tz.md, Г4 п. 3).</summary>
        [KSPField(isPersistant = true)]
        public string loadoutName = "";
        [KSPField(isPersistant = true)]
        public int loadoutNameOf = -1;
        private bool _restored;   // started: until then the number may be of the list the save was made with

        private Homestead_HopperModule _hopper;

        public override void OnAwake()
        {
            base.OnAwake();

            if (Localizer.TryGetStringByTag("#LOC_Homestead_HOPPER_MISCONFIGURED_MESSAGE", out string misconfiguredMessage))
            {
                MISCONFIGURED_HOPPER_MESSAGE = misconfiguredMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_HOPPER_CANNOT_CHANGE_LOADOUT_MESSAGE", out string changeLoadoutMessage))
            {
                CANNOT_CHANGE_LOADOUT_MESSAGE = changeLoadoutMessage;
            }
        }

        public override void OnStart(StartState state)
        {
            RestoreLoadout();
            base.OnStart(state);

            var hoppers = part.FindModulesImplementing<Homestead_HopperModule>();
            if (hoppers != null && hoppers.Count > 0)
            {
                _hopper = hoppers.FirstOrDefault(h => h.ModuleIndex == moduleIndex);
            }
            else
            {
                Debug.LogError($"[Homestead] Homestead_HopperBay with moduleIndex {moduleIndex} could not find a Homestead_HopperModule with a matching ModuleIndex.");
            }
        }

        /// <summary>Before the base takes the number: the option of the saved name. A connected hopper carries what its depot gives it (the hopper's record there, which
        /// the scenario has read by now), whatever the part remembers.</summary>
        private void RestoreLoadout()
        {
            var options = part.FindModulesImplementing<Homestead_HopperSwapOption>();   // the order of USI_SwapController's list
            if (options.Count == 0) return;
            int saved = currentLoadout;
            currentLoadout = HopperLoadout.Find(options.Select(o => o.ConverterName).ToList(), loadoutName, loadoutNameOf, saved);

            var hopper = part.FindModulesImplementing<Homestead_HopperModule>().FirstOrDefault(h => h.ModuleIndex == moduleIndex);
            var given = hopper != null && hopper.IsConnectedToDepot ? hopper.ReservedAtDepot() : null;
            if (given != null && !Takes(options[currentLoadout], given))
            {
                int right = options.FindIndex(o => Takes(o, given));
                if (right >= 0) currentLoadout = right;
            }
            if (currentLoadout != saved || !string.IsNullOrEmpty(loadoutName) && loadoutNameOf == saved && loadoutName != options[currentLoadout].ConverterName)
                Debug.Log($"[Homestead] hopper {part.partInfo?.name}: cargo {saved} «{loadoutName}» of the save is {currentLoadout} «{options[currentLoadout].ConverterName}» now");
            RememberLoadout(options);
            _restored = true;
        }

        private static bool Takes(Homestead_HopperSwapOption option, IRecipe given) =>
            Homestead_AbstractPartModule.ParseRecipeIngredientList(option.InputResources)?.Keys.OrderBy(k => k).SequenceEqual(given.InputIngredients.Keys.OrderBy(k => k)) == true;

        private void RememberLoadout(System.Collections.Generic.List<Homestead_HopperSwapOption> options)
        {
            if (currentLoadout < 0 || currentLoadout >= options.Count) return;
            loadoutName = options[currentLoadout].ConverterName;
            loadoutNameOf = currentLoadout;
        }

        public override void OnSave(ConfigNode node)
        {
            if (_restored) RememberLoadout(part.FindModulesImplementing<Homestead_HopperSwapOption>());
            base.OnSave(node);
            node.SetValue(nameof(loadoutName), loadoutName ?? "", true);   // the game writes the fields before OnSave
            node.SetValue(nameof(loadoutNameOf), loadoutNameOf, true);
        }

        public new void LoadSetup()
        {
            if (_hopper == null)
            {
                ScreenMessages.PostScreenMessage(MISCONFIGURED_HOPPER_MESSAGE);
            }
            else
            {
                if (_hopper.IsConnectedToDepot)
                {
                    ScreenMessages.PostScreenMessage(CANNOT_CHANGE_LOADOUT_MESSAGE);
                }
                else
                {
                    base.LoadSetup();
                }
            }
        }
    }
}
