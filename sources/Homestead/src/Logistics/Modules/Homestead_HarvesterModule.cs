using System.Linq;

namespace Homestead
{
    [KSPModule("Harvester")]
    public class Homestead_HarvesterModule : Homestead_ConverterModule
    {
        private int CalculateAbundance(string resourceName)
        {
            return 1;
        }

        public override string GetInfo()
        {
            if (part.FindModulesImplementing<Homestead_RecipeOption>().Any())
            {
                return string.Empty;
            }
            else
            {
                return base.GetInfo();
            }
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);

            if (HomesteadRecipe.OutputIngredients.Count > 0)
            {
                var resources = new string[HomesteadRecipe.OutputIngredients.Count];
                HomesteadRecipe.OutputIngredients.Keys.CopyTo(resources, 0);
                foreach (var resource in resources)
                {
                    var abundance = CalculateAbundance(resource);

                    HomesteadRecipe.OutputIngredients[resource] *= abundance;
                }
            }
        }
    }
}
