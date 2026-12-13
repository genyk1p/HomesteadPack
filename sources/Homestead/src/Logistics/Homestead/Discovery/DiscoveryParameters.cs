using KSP.Localization;

namespace Homestead.Discovery
{
    /// <summary>
    /// The switch «Открытие тел» in the difficulty settings (todo/discovery-tz.md ДС-12), the second group of the page of the
    /// auto-stops. Off — every body is known, the telescopes observe nothing; what was found and counted stays in the save and
    /// counts again when it is switched on.
    /// </summary>
    public class DiscoveryParameters : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Discovery_On", toolTip = "#LOC_Homestead_Discovery_On_Tip", autoPersistance = true)]
        public bool DiscoveryOn = true;

        public override string Section => "HomesteadAutopause";
        public override string DisplaySection => "#LOC_Homestead_Auto_Section";
        public override string Title => Localizer.Format("#LOC_Homestead_Discovery_Title");
        public override int SectionOrder => 2;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.CAREER | GameParameters.GameMode.SCIENCE;
        public override bool HasPresets => false;

        /// <summary>The switch of the game loaded now; no game, or no node of it — on (its default).</summary>
        public static bool On => HighLogic.CurrentGame?.Parameters?.CustomParams<DiscoveryParameters>()?.DiscoveryOn != false;
    }
}
