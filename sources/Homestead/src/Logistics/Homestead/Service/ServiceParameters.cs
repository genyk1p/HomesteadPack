using KSP.Localization;

namespace Homestead.Service
{
    /// <summary>
    /// The switch «ТО кораблей» in the difficulty settings (todo/eng-tz.md Э9е, Э9г, Э9д), the third group of the page of the auto-stops.
    /// Off — no button of a ship's maintenance on EVA, at a node, in a workshop on board, none of its materials in the editor; a work begun
    /// (a JOB «service» of a node, the WORK of a workshop) stands in the save and goes on when it is on again. The maintenance on Kerbin
    /// (the finance module) and the repairs stay, and so do the tanks of the materials and the stack of kits (they are data).
    /// </summary>
    public class ServiceParameters : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Service_On", toolTip = "#LOC_Homestead_Service_On_Tip", autoPersistance = true)]
        public bool ServiceOn = true;

        public override string Section => "HomesteadAutopause";
        public override string DisplaySection => "#LOC_Homestead_Auto_Section";
        public override string Title => Localizer.Format("#LOC_Homestead_Service_Title");
        public override int SectionOrder => 3;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        public override bool HasPresets => false;

        /// <summary>The switch of the game loaded now; no game, or no node of it — on (its default).</summary>
        public static bool On => HighLogic.CurrentGame?.Parameters?.CustomParams<ServiceParameters>()?.ServiceOn != false;
    }
}
