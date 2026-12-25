using Homestead.Help;

namespace Homestead
{
    /// <summary>
    /// The button «Справка» of a part's menu, in the editor and in flight: the help page of the part (todo/homestead-help-tz.md, СП-3). Put on the parts by Patches/Help.cfg, one a part;
    /// it keeps nothing in the save and does nothing by itself.
    /// </summary>
    public class Homestead_Help : PartModule
    {
        /// <summary>The page, «part/page» (homestead/colony).</summary>
        [KSPField] public string page = "";

        /// <summary>Shown always: on a ship without a signal or a crew too (guiActiveUncommand), and to a kerbal outside beside the part.</summary>
        [KSPEvent(guiActive = true, guiActiveEditor = true, guiActiveUncommand = true, guiActiveUnfocused = true, unfocusedRange = 10, guiName = "#LOC_Homestead_Help_Button")]
        public void OpenHelp() => HelpWindow.Show(page);
    }
}
