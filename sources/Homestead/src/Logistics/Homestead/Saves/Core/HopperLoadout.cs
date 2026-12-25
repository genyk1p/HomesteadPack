using System.Collections.Generic;

namespace Homestead.Saves.Core
{
    /// <summary>
    /// Which cargo of its list a saved hopper carries (todo/hydrazine-tz.md, Г4 п. 3). The part keeps a number in the list of its options (USITools, «currentLoadout»): an
    /// option taken out of the list gave every hopper after it the next cargo. The name is kept beside now, with the number it is of. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class HopperLoadout
    {
        /// <summary>The place Hydrazine had among the options of the fuel hoppers.</summary>
        public const int OldPlace = 13;

        /// <param name="options">The cargoes of the part now (ConverterName), in their order.</param>
        /// <param name="name">The saved name; empty — a save older than it.</param>
        /// <param name="nameOf">The number the name was written for: another one was chosen since (the menu writes the number alone) — the number is right.</param>
        public static int Find(IList<string> options, string name, int nameOf, int number)
        {
            if (!string.IsNullOrEmpty(name))
            {
                if (nameOf == number)
                {
                    int found = options.IndexOf(name);
                    if (found < 0 && name == ReplacedResource.From) found = options.IndexOf(ReplacedResource.To);
                    if (found >= 0) return found;
                }
            }
            else if (!options.Contains(ReplacedResource.From))
            {
                int now = options.IndexOf(ReplacedResource.To);   // a fuel hopper
                if (now >= 0 && number == OldPlace) return now;
                if (now >= 0 && number > OldPlace) number--;
            }
            return number >= 0 && number < options.Count ? number : 0;
        }
    }
}
