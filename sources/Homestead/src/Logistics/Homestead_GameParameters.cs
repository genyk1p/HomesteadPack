namespace Homestead
{
    public class Homestead_GameParameters : GameParameters.CustomParameterNode
    {
        // The rewards of depots, surveys and routes are the economy model's since stage 1, А6 (Colonies/DepotRewards.cs,
        // Finance/Model.cfg): their difficulty settings are gone («без множителей кода», R3B-2).
        [GameParameters.CustomIntParameterUI(
            "#LOC_Homestead_RESOURCE_ABUNDANCE_MULTIPLIER_OPTION_TITLE",
            autoPersistance = true, minValue = 1, maxValue = 10, stepSize = 1,
            toolTip = "#LOC_Homestead_RESOURCE_ABUNDANCE_MULTIPLIER_OPTION_TOOLTIP")]   // 1-5 the same: ResourceManager takes max(5, this) off the home world
        public int ResourceAbundanceMultiplier = 1;

        public static int ResourceAbundanceMultiplierValue
        {
            get
            {
                var options = HighLogic.CurrentGame.Parameters.CustomParams<Homestead_GameParameters>();

                return options.ResourceAbundanceMultiplier;
            }
        }

        // Section «Homestead: колонии» (the second Homestead page of the difficulty settings; «Homestead» has finances,
        // hiring and trials). At most three groups a section: the stock window (DifficultyOptionsMenu.CreateDifficultWindow)
        // cuts a section of more into pages «Homestead (1)», «Homestead (2)», but gives every page the same «section chosen»
        // condition, so a click lights all of them and shows all their rows at once, past the window's bottom.
        public override string Section => "HomesteadColonies";

        public override string DisplaySection => "#LOC_Homestead_Set_Colonies";

        public override string Title => KSP.Localization.Localizer.Format("#LOC_Homestead_Set_Resources");

        public override int SectionOrder => 2;

        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;

        public override bool HasPresets => false;
    }
}
