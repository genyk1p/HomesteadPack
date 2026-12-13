using System.Text;
using KSP.Localization;
using USITools;

namespace Homestead
{
    [KSPModule("Hopper Option")]
    public class Homestead_HopperSwapOption : USI_ConverterSwapOption
    {
        [KSPField]
        public string InputResources = string.Empty;

        public override void ApplyConverterChanges(USI_Converter converter)
        {
            if (converter is Homestead_HopperModule)
            {
                var hopper = converter as Homestead_HopperModule;
                hopper.InputResources = InputResources;
                hopper.ParseHomesteadRecipe();
            }

            base.ApplyConverterChanges(converter);
        }

        public override string GetInfo()
        {
            StringBuilder output = new StringBuilder();
            output
                .AppendLine(ConverterName)
                .AppendLine();

            // the captions and units of the recipes (Homestead_AbstractPartModule), items one step in (TextLayout.Indented below);
            // numbers as in the windows: a decimal comma in ru (skill homestead-ui)
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            if (!string.IsNullOrEmpty(InputResources))
            {
                var resources = Homestead_AbstractPartModule.ParseRecipeIngredientList(InputResources);

                output.AppendLine("<color=#99FF00>" + Localizer.Format("#LOC_Homestead_NEEDS") + ":</color>");
                foreach (var resource in resources)
                {
                    output
                        .Append("  ")
                        .Append(resource.Key)
                        .Append(": ")
                        .AppendLine(HomesteadUnits.Format(resource.Value));
                }
            }
            if (outputList.Count > 0)
            {
                output.AppendLine("<color=#99FF00>" + Localizer.Format("#LOC_Homestead_PROVIDES") + ":</color>");
                foreach (var resource in outputList)
                {
                    output
                        .Append("  ")
                        .Append(resource.ResourceName)
                        .Append(": ");

                    if (resource.ResourceName == "ElectricCharge")
                        output.AppendLine(Localizer.Format("#LOC_Homestead_PartRates_PerSecond",
                            Homestead.UI.Core.NumberFormat.Number(resource.Ratio, 2, ru)));
                    else
                        output.AppendLine(Localizer.Format("#LOC_Homestead_PartRates_PerDay",
                            Homestead.UI.Core.NumberFormat.Number(resource.Ratio * KSPUtil.dateTimeFormatter.Day, 2, ru)));
                }
            }

            return Homestead.UI.Core.TextLayout.Indented(output.ToString());
        }
    }
}
