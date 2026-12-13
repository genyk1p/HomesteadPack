namespace Homestead.Hiring
{
    /// <summary>
    /// Difficulty settings for the hiring window. Ported from the colony plugin of the original pack
    /// (KolonyACOptions, (c) 2016 Robert Palmer, GPL v3), which Homestead no longer ships.
    /// </summary>
    public class HiringOptions : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_CustomKerbonauts", toolTip = "#LOC_Homestead_Set_CustomKerbonauts_Tip", autoPersistance = true)]
        public bool CustomKerbonauts = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_KolonistHiring", toolTip = "#LOC_Homestead_Set_KolonistHiring_Tip", autoPersistance = true)]
        public bool KolonistHiring = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_KolonistRescue", toolTip = "#LOC_Homestead_Set_KolonistRescue_Tip", autoPersistance = true)]
        public bool KolonistRescue = false;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_VeteranRescue", toolTip = "#LOC_Homestead_Set_VeteranRescue_Tip", autoPersistance = true)]
        public bool VeteranRescue = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_AlternateCoreCost", toolTip = "#LOC_Homestead_Set_AlternateCoreCost_Tip", autoPersistance = true)]
        public bool AlternateCoreCost = true;

        [GameParameters.CustomIntParameterUI("#LOC_Homestead_Set_CoreCost", toolTip = "#LOC_Homestead_Set_CoreCost_Tip", autoPersistance = true, minValue = 0, maxValue = 1000000, stepSize = 1000)]
        public int CoreCost = 50000;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_AlternateKolonistCost", toolTip = "#LOC_Homestead_Set_AlternateKolonistCost_Tip", autoPersistance = true)]
        public bool AlternateKolonistCost = true;

        [GameParameters.CustomIntParameterUI("#LOC_Homestead_Set_KolonistCost", toolTip = "#LOC_Homestead_Set_KolonistCost_Tip", autoPersistance = true, minValue = 0, maxValue = 1000000, stepSize = 1000)]
        public int KolonistCost = 25000;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_CostCap", toolTip = "#LOC_Homestead_Set_CostCap_Tip", autoPersistance = true)]
        public bool CostCap = true;

        [GameParameters.CustomIntParameterUI("#LOC_Homestead_Set_MaxCost", toolTip = "#LOC_Homestead_Set_MaxCost_Tip", autoPersistance = true, minValue = 0, maxValue = 1000000, stepSize = 1000)]
        public int MaxCost = 500000;

        [GameParameters.CustomIntParameterUI("#LOC_Homestead_Set_TrainingFee", toolTip = "#LOC_Homestead_Set_TrainingFee_Tip", autoPersistance = true, minValue = 0, maxValue = 1000000, stepSize = 5000)]
        public int TrainingFee = 60000;

        private static HiringOptions Current => HighLogic.CurrentGame.Parameters.CustomParams<HiringOptions>();

        public static int TrainingFeeValue => Current.TrainingFee;

        public static bool CustomKerbonautsEnabled => Current.CustomKerbonauts;
        public static bool KolonistHiringEnabled => Current.KolonistHiring;
        public static bool KolonistRescueEnabled => Current.KolonistRescue;
        public static bool VeteranRescueEnabled => Current.VeteranRescue;
        public static bool AlternateCoreCostEnabled => Current.AlternateCoreCost;
        public static int GetCoreCost => Current.CoreCost;
        public static bool AlternateKolonistCostEnabled => Current.AlternateKolonistCost;
        public static int GetKolonistCost => Current.KolonistCost;
        public static bool CostCapEnabled => Current.CostCap;
        public static int GetMaxCost => Current.MaxCost;

        public override string Section => "Homestead";
        public override string DisplaySection => "Homestead";
        public override string Title => KSP.Localization.Localizer.Format("#LOC_Homestead_Set_Hiring");
        public override int SectionOrder => 2;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        public override bool HasPresets => false;
    }
}
