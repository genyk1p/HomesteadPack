using KSP.Localization;
using System.Linq;

namespace Homestead
{
    /// <summary>Localizer.Format with any arguments (each turned into its text; null — empty).</summary>
    internal static class Loc
    {
        public static string T(string tag, params object[] args)
        {
            if (args == null || args.Length < 1)
            {
                return Localizer.Format(tag);
            }
            return Localizer.Format(tag, args.Select(a => a?.ToString() ?? string.Empty).ToArray());
        }
    }
}
