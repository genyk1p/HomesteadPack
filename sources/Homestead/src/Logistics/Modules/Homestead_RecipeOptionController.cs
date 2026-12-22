using KSP.Localization;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// The recipe of a module of a colony. А2 (R3B-1, ECONOMY.md section 5): the recipe — and with it the module's mass and price
    /// (Homestead_RecipeOption.ModuleMass / ModuleCost: the part's config is its first recipe, tools/gen_economy.py) — is chosen
    /// in the editor only: a recipe swapped on the launch pad sold a cheap module at a dear price, and a light one flown out became
    /// a heavy one on the spot. What was paid for the module lives with its copy (the finance module, Homestead_PartRecord
    /// «paid»): a recovery gives back at most that.
    /// </summary>
    [KSPModule("Recipe Changer")]
    public class Homestead_RecipeOptionController : PartModule, IPartMassModifier, IPartCostModifier
    {
        private static string SWAP_SUCCESS_MESSAGE = "#LOC_Homestead_RC_SWAP_SUCCESS_MESSAGE"; // "Reconfiguration from {0} to {1} completed.";
        private static string SELECTED_RECIPE_GUI_NAME = "#LOC_Homestead_RC_SELECTED_RECIPE_GUI_NAME"; // "Recipe";
        private static string NEXT_RECIPE_GUI_NAME = "#LOC_Homestead_RC_NEXT_RECIPE_GUI_NAME"; // "Next Recipe";
        private static string PREVIOUS_RECIPE_GUI_NAME = "#LOC_Homestead_RC_PREVIOUS_RECIPE_GUI_NAME"; // "Previous Recipe";

        private readonly List<Homestead_RecipeOption> _recipeOptions = new List<Homestead_RecipeOption>();
        private Homestead_AbstractPartModule _converter;
        private int _nextRecipeIndex;
        private bool _hasStartFinished = false;

        [KSPField]
        public string PartInfo = string.Empty;

        /// <summary>П3 (todo/pieces-tz.md; ПК18 а): the piece of the chosen recipe, in the editor's menu (the tooltip, built on the
        /// prefab, lists every recipe's: PartInfo/PieceInfo). Not saved; hidden when the list of pieces has not the pair.</summary>
        [KSPField(guiName = "#LOC_Homestead_Piece_Field", guiActive = false, guiActiveEditor = true)]
        public string pieceText = string.Empty;

        [KSPField(isPersistant = true)]
        private int selectedRecipeIndex;

        /// <summary>RecipeKey of the chosen recipe: when the model's list of the part changes (a recipe added or removed), the
        /// index is found again by it. Empty in parts saved before 0.8.0 — the index alone.</summary>
        [KSPField(isPersistant = true)]
        private string selectedRecipeKey = string.Empty;

        /// <summary>The recipe chosen (index into the part's Homestead_RecipeOption modules, in their order); the experience
        /// counter of a module of a colony is per part and recipe (Ships/ShipCopies.Experience.cs, ФН34).</summary>
        internal int SelectedRecipeIndex => selectedRecipeIndex;

        /// <summary>The recipe chosen; null when the part has no Homestead_RecipeOption (logged at start). Before OnStart (the
        /// editor asks the ship's price when it loads a craft, before the parts start) the options are looked up on the part:
        /// their fields are the prefab's already, and the saved index is loaded (OnLoad).</summary>
        internal Homestead_RecipeOption SelectedOption
        {
            get
            {
                var options = _recipeOptions.Count > 0 || part == null
                    ? _recipeOptions
                    : part.FindModulesImplementing<Homestead_RecipeOption>();
                var i = ResolveRecipe(options, selectedRecipeIndex, selectedRecipeKey);
                return i < options.Count ? options[i] : null;
            }
        }

        /// <summary>Е2: the fuel sealed in the module with the chosen recipe (Homestead_RecipeOption.SealedFuel, «Resource,amount»;
        /// empty — none). Saved, so a craft file, an unloaded vessel and an item in an inventory carry it: KerbinNuclearBan reads a
        /// field of this name on any part module (radioactive for its penalties, may still leave Kerbin).</summary>
        [KSPField(isPersistant = true)]
        public string sealedFuel = string.Empty;

        /// <summary>7.5: half of a solar station taken down by a brigade (Construction/Halves): half the mass and price of its recipe; it
        /// joins no depot till two of them on one warehouse become a whole one.</summary>
        [KSPField(isPersistant = true)]
        public bool half;

        double Share => half ? 0.5 : 1;

        /// <summary>The saved fields' names, for a part stored as a snapshot.</summary>
        internal const string SelectedRecipeField = nameof(selectedRecipeIndex);
        internal const string SelectedRecipeKeyField = nameof(selectedRecipeKey);

        /// <summary>The recipe a saved index and key mean among <paramref name="options"/> (as OnStart finds it): by the key when
        /// it is set and the index points elsewhere (the model's list of the part changed); a key not found — the index; out of
        /// range — the first. 0 when there are no options.</summary>
        internal static int ResolveRecipe(IList<Homestead_RecipeOption> options, int index, string key)
        {
            if (options == null || options.Count == 0) return 0;
            if (!string.IsNullOrEmpty(key) && (index < 0 || index >= options.Count || options[index].RecipeKey != key))
            {
                for (int i = 0; i < options.Count; i++)
                    if (options[i].RecipeKey == key) return i;
            }
            return index >= 0 && index < options.Count ? index : 0;
        }

        [KSPField(guiActive = true, guiActiveEditor = true)]
        private string selectedRecipeName = "???";

        [KSPEvent(active = true, guiActive = false, guiActiveEditor = true, guiActiveUnfocused = false)]
        public void SwapRecipe()
        {
            if (!HighLogic.LoadedSceneIsEditor)
            {
                // А2: an action group or another mod may call it in flight
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_RECIPE_EDITOR_ONLY_MESSAGE"));
                return;
            }
            if (half) return;   // half of that very station: no other recipe (its button is off)
            var previousRecipeName = selectedRecipeName;
            selectedRecipeIndex = _nextRecipeIndex;
            MoveNext();

            Messenger.DisplayMessage(string.Format(SWAP_SUCCESS_MESSAGE, previousRecipeName, selectedRecipeName));

            ApplyRecipe();
            // А2: the ship's mass and price in the editor follow the recipe
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
                GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship);
        }

        /// <summary>The next recipe offered: one step forward (back), skipping the selected one and those not open — tech node
        /// not researched (Homestead_RecipeOption.TechRequired) or a field trial not passed (IsOpen); when no other is open the
        /// offer stays the selected recipe.</summary>
        [KSPEvent(active = true, guiActive = false, guiActiveEditor = true, guiActiveUnfocused = false)]
        public void MoveNext()
        {
            if (!_hasStartFinished)
            {
                _hasStartFinished = true;
                _nextRecipeIndex = selectedRecipeIndex;
            }
            Step(+1);
        }

        [KSPEvent(active = true, guiActive = false, guiActiveEditor = true, guiActiveUnfocused = false)]
        public void MovePrevious()
        {
            Step(-1);
        }

        private void Step(int direction)
        {
            var n = _recipeOptions.Count;
            if (n < 2)
            {
                return;
            }
            var i = _nextRecipeIndex;
            for (int tries = 0; tries < n; tries++)
            {
                i = ((i + direction) % n + n) % n;
                if (i != selectedRecipeIndex && _recipeOptions[i].IsOpen)
                {
                    _nextRecipeIndex = i;
                    UpdateMenu();
                    return;
                }
            }
            _nextRecipeIndex = selectedRecipeIndex;
            UpdateMenu();
        }

        private void ApplyRecipe()
        {
            selectedRecipeKey = _recipeOptions[selectedRecipeIndex].RecipeKey ?? string.Empty;
            sealedFuel = _recipeOptions[selectedRecipeIndex].SealedFuel ?? string.Empty;
            if (_converter != null)
            {
                var recipe = _recipeOptions[selectedRecipeIndex];
                _converter.ChangeRecipe(recipe.InputResources, recipe.OutputResources);
            }
            UpdateMenu();
        }

        public override string GetInfo()
        {
            return PartInfo;
        }

        /// <summary>А2: the chosen recipe's mass against the part's (its first recipe; the prefab gives 0). Against defaultMass, not
        /// partInfo: KSP passes the prefab's mass, Kerbalism (its editor centre of mass) the part's current one — this cancels both.</summary>
        public float GetModuleMass(float defaultMass, ModifierStagingSituation sit)
        {
            var o = SelectedOption;
            return o != null && o.ModuleMass > 0 ? (float)(o.ModuleMass * Share - defaultMass) : 0f;
        }

        public ModifierChangeWhen GetModuleMassChangeWhen() => ModifierChangeWhen.FIXED;

        /// <summary>А2: the chosen recipe's price against the part's config price (its first recipe, tools/gen_economy.py): the part
        /// costs the recipe's price; the prefab gives 0. Against partInfo.cost, not defaultCost: KSP passes the config price, but
        /// Kerbal Engineer and KSP-Recall pass 0 and would count the module twice.</summary>
        public float GetModuleCost(float defaultCost, ModifierStagingSituation sit)
        {
            var o = SelectedOption;
            var config = part != null && part.partInfo != null ? part.partInfo.cost : float.NaN;
            return o != null && o.ModuleCost > 0 && !float.IsNaN(config) ? (float)(o.ModuleCost * Share - config) : 0f;
        }

        public ModifierChangeWhen GetModuleCostChangeWhen() => ModifierChangeWhen.FIXED;

        public override void OnStart(StartState state)
        {
            if (Localizer.TryGetStringByTag("#LOC_Homestead_RC_SWAP_SUCCESS_MESSAGE", out string swapSuccessMessage))
            {
                SWAP_SUCCESS_MESSAGE = swapSuccessMessage;
            }

            if (Localizer.TryGetStringByTag("#LOC_Homestead_RC_SELECTED_RECIPE_GUI_NAME", out string selectedRecipeGuiName))
            {
                SELECTED_RECIPE_GUI_NAME = selectedRecipeGuiName;
            }
            Fields["selectedRecipeName"].guiName = SELECTED_RECIPE_GUI_NAME;

            if (Localizer.TryGetStringByTag("#LOC_Homestead_RC_NEXT_RECIPE_GUI_NAME", out string nextRecipeGuiName))
            {
                NEXT_RECIPE_GUI_NAME = nextRecipeGuiName;
            }
            Events["MoveNext"].guiName = NEXT_RECIPE_GUI_NAME;

            if (Localizer.TryGetStringByTag("#LOC_Homestead_RC_PREVIOUS_RECIPE_GUI_NAME", out string previousRecipeGuiName))
            {
                PREVIOUS_RECIPE_GUI_NAME = previousRecipeGuiName;
            }
            Events["MovePrevious"].guiName = PREVIOUS_RECIPE_GUI_NAME;

            var recipeOptions = part.FindModulesImplementing<Homestead_RecipeOption>();
            if (!recipeOptions.Any())
            {
                Debug.LogError(string.Format("[Homestead] {0}: Needs at least one Homestead_RecipeOption. Check part config.", GetType().Name));
            }

            _converter = part.FindModuleImplementing<Homestead_AbstractPartModule>();
            if (_converter == null)
            {
                Debug.LogError(string.Format("[Homestead] {0}: Needs a module derived from Homestead_AbstractPartModule. Check part config.", GetType().Name));
            }

            foreach (var option in recipeOptions)
            {
                _recipeOptions.Add(option);
            }
            if (_recipeOptions.Count == 0)
            {
                return;
            }
            string replacedKey = null;
            if (!string.IsNullOrEmpty(selectedRecipeKey)
                && (selectedRecipeIndex < 0 || selectedRecipeIndex >= _recipeOptions.Count
                    || _recipeOptions[selectedRecipeIndex].RecipeKey != selectedRecipeKey))
            {
                var byKey = _recipeOptions.FindIndex(o => o.RecipeKey == selectedRecipeKey);
                if (byKey >= 0)
                {
                    Debug.Log("[Homestead] " + part.partInfo?.name + ": recipe " + selectedRecipeKey + " moved from " + selectedRecipeIndex +
                              " to " + byKey + " (the model's list changed)");
                    selectedRecipeIndex = byKey;
                }
                else
                {
                    Debug.LogWarning("[Homestead] " + part.partInfo?.name + ": saved recipe " + selectedRecipeKey + " is gone from the part — recipe " +
                                     selectedRecipeIndex + " taken");
                    replacedKey = selectedRecipeKey;
                }
            }
            if (selectedRecipeIndex < 0 || selectedRecipeIndex >= _recipeOptions.Count)
            {
                Debug.LogWarning($"[Homestead] {part.partInfo?.name}: saved recipe {selectedRecipeIndex} of {_recipeOptions.Count} — the first taken");
                selectedRecipeIndex = 0;
            }
            if (replacedKey != null)
            {
                // А2: since the recipe is the module's mass and price too, the player sees it (the swap is in the editor only)
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_RECIPE_GONE_MESSAGE", part.partInfo?.title, replacedKey,
                    _recipeOptions[selectedRecipeIndex].DisplayName));
            }
            // In the editor a new part starts on a recipe that is open (TechRequired, field trials), if any is; a built vessel
            // keeps what it has. A closed recipe cannot join a depot either way: Homestead_ConverterModule.ConnectToDepot refuses it.
            if (HighLogic.LoadedSceneIsEditor && !_recipeOptions[selectedRecipeIndex].IsOpen)
            {
                var open = _recipeOptions.FindIndex(o => o.IsOpen);
                if (open >= 0)
                {
                    // a craft saved with it (sandbox, a subassembly): its price and mass change with the recipe — said on screen
                    if (!string.IsNullOrEmpty(selectedRecipeKey))
                        Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_RECIPE_LOCKED_REPLACED_MESSAGE", part.partInfo?.title,
                            _recipeOptions[selectedRecipeIndex].DisplayName, _recipeOptions[open].DisplayName));
                    selectedRecipeIndex = open;
                }
            }

            ApplyRecipe();
            MoveNext();
        }

        private void UpdateMenu()
        {
            selectedRecipeName = _recipeOptions[selectedRecipeIndex].DisplayName;
            var nextRecipeName = _recipeOptions[_nextRecipeIndex].DisplayName;
            Events["SwapRecipe"].guiName = selectedRecipeName + " => " + nextRecipeName;
            // nothing else open: no swap to offer
            Events["SwapRecipe"].active = _nextRecipeIndex != selectedRecipeIndex && !half;
            if (half) selectedRecipeName = Localizer.Format("#LOC_Homestead_Half_Title", selectedRecipeName);
            var piece = Homestead.PartInfo.PieceInfo.Selected(part, _recipeOptions[selectedRecipeIndex].RecipeKey);
            pieceText = piece ?? string.Empty;
            Fields[nameof(pieceText)].guiActiveEditor = piece != null;

            MonoUtilities.RefreshPartContextWindow(part);
        }
    }
}
