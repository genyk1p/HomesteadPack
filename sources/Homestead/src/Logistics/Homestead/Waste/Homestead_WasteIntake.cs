using System.Collections.Generic;
using System.Linq;
using KSP.Localization;

namespace Homestead
{
    /// <summary>
    /// Е4 (ECONOMY_draft.txt 20.2: «приём задаёт игрок (как у хоппера), упаковка пропорциональна»): the intake of a repository,
    /// set before it joins a depot — a share of its full intake, its packaging in the same share (Homestead_ConverterModule.RecipeOnBody
    /// scales the selected recipe by it: Waste.WasteSites.Scaled). The menu also says what it takes a day at this share and its
    /// packaging. The recipe's own numbers stay as the model gives them (full intake).
    /// </summary>
    public class Homestead_WasteIntake : PartModule
    {
        public const float MinPercent = 10f, MaxPercent = 100f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_Homestead_WASTE_INTAKE", guiUnits = "%",
                  guiFormat = "F0"),
         UI_FloatRange(minValue = MinPercent, maxValue = MaxPercent, stepIncrement = 10f, scene = UI_Scene.All)]
        public float intakePercent = MaxPercent;

        [KSPField(guiActive = true, guiActiveEditor = true, guiName = "#LOC_Homestead_WASTE_TAKES")]
        public string takes = "";

        [KSPField(guiActive = true, guiActiveEditor = true, guiName = "#LOC_Homestead_WASTE_PACKAGING")]
        public string packaging = "";

        /// <summary>The share of the full intake, 0.1 … 1.</summary>
        public double Share => ShareOf(intakePercent);

        /// <summary>The share of an intake of <paramref name="percent"/> % (a saved part's field too), 0.1 … 1.</summary>
        public static double ShareOf(double percent) => System.Math.Max(MinPercent, System.Math.Min(MaxPercent, percent)) / 100.0;

        float _shownPercent = -1;
        string _shownRecipe;
        double _nextCheck;

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            Refresh();
        }

        public void Update()
        {
            // the menu's lines: when the share or the recipe changed (checked twice a second, not every frame)
            if (!(HighLogic.LoadedSceneIsEditor || HighLogic.LoadedSceneIsFlight) || UnityEngine.Time.realtimeSinceStartup < _nextCheck)
                return;
            _nextCheck = UnityEngine.Time.realtimeSinceStartup + 0.5;
            var key = part?.FindModuleImplementing<Homestead_RecipeOptionController>()?.SelectedOption?.RecipeKey;
            if (intakePercent != _shownPercent || key != _shownRecipe)
                Refresh();
        }

        void Refresh()
        {
            var option = part?.FindModuleImplementing<Homestead_RecipeOptionController>()?.SelectedOption;
            _shownPercent = intakePercent;
            _shownRecipe = option?.RecipeKey;
            takes = packaging = "";
            if (option == null || string.IsNullOrEmpty(option.IntakeScaled))
                return;
            var scaled = option.IntakeScaledList;
            var inputs = Homestead_AbstractPartModule.ParseRecipeIngredientList(option.InputResources);
            var outputs = Homestead_AbstractPartModule.ParseRecipeIngredientList(option.OutputResources);
            if (inputs == null || outputs == null)
                return;
            var recipe = Waste.WasteSites.Scaled(new Recipe(inputs, outputs), scaled, Share);
            var rules = Waste.WasteSites.Rules(out _);
            var lines = new List<string>();
            foreach (var o in recipe.OutputIngredients)
            {
                var intake = rules?.Intakes.FirstOrDefault(i => i.Name == o.Key);
                if (intake == null)
                    continue;
                // what one waste alone would fill it with: «DepletedFuel 241 г или Actinides 60 г»
                lines.AddRange(intake.Units.OrderBy(u => u.Value).Select(u => u.Key + " " + Waste.WasteSites.Mass(u.Key, o.Value / u.Value)));
            }
            takes = string.Join(" " + Localizer.Format("#LOC_Homestead_WASTE_OR") + " ", lines.ToArray());
            packaging = string.Join(", ", recipe.InputIngredients.Where(i => scaled.Contains(i.Key))
                .Select(i => i.Key + " " + Waste.WasteSites.Mass(i.Key, i.Value)).ToArray());
        }
    }
}
