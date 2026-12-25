using System.Linq;
using Homestead.Bases;
using Homestead.Training.Core;
using KSP.Localization;

namespace Homestead.Training
{
    /// <summary>Where an academy may stand (rules_training.txt ТУ3, ТУ19): the module is told by what it gives — places of pupils.</summary>
    internal static class AcademyRules
    {
        internal static bool Is(IRecipe recipe) => recipe?.OutputIngredients != null && recipe.OutputIngredients.ContainsKey(CourseTable.Places);

        internal static bool IsPart(AvailablePart info) => info?.partPrefab != null && JoiningModule.VariantsOf(info.partPrefab).Any(v => Is(v.Recipe));

        /// <summary>Why an academy does not deploy there: on Kerbin, on the ground or in orbit — materials cost next to nothing there, the space center teaches; or the training at bases is
        /// switched off. Null — it does, or it is no academy. Asked by every door a module joins a depot by, and before a module is paid for.</summary>
        internal static string DeployRefusal(IRecipe recipe, string body)
        {
            if (!Is(recipe)) return null;
            if (body == FlightGlobals.GetHomeBodyName()) return Localizer.Format("#LOC_Homestead_Course_AcademyHome");
            return BasesOptions.BaseTrainingOn ? null : Localizer.Format("#LOC_Homestead_Course_AcademyOff");
        }
    }
}
