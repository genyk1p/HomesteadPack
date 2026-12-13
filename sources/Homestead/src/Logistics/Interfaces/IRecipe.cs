using System.Collections.Generic;

namespace Homestead
{
    public interface IRecipe
    {
        Dictionary<string, int> InputIngredients { get; }
        Dictionary<string, int> OutputIngredients { get; }
    }
}
