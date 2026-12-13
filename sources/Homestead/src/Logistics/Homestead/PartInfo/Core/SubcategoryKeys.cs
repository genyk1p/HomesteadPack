using System.Text.RegularExpressions;

namespace Homestead.PartInfo.Core
{
    /// <summary>The localization key of a part subcategory name (13а; PartInfo/SubcategoryNames): the same rule as key() of
    /// KSPMods/Homestead/tools/gen_fe_names.py, which writes the keys. Pure: compiled into Homestead.Tests too.</summary>
    public static class SubcategoryKeys
    {
        public static string Key(string name) => "#LOC_FENames_" + Regex.Replace(name ?? "", "[^A-Za-z0-9]+", "_").Trim('_');

        /// <summary>FE's «All parts in &lt;tab&gt;»: one key, the tab's name as &lt;&lt;1&gt;&gt; (a name of no ASCII letters would
        /// give no key of its own, e.g. the tab «Наши моды» of before 0.8.40).</summary>
        public const string AllPartsInKey = "#LOC_FENames_AllPartsIn";
    }
}
