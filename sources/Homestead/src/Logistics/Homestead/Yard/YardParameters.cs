using KSP.Localization;

namespace Homestead.Yard
{
    /// <summary>
    /// The switch «Верфь колонии» in the difficulty settings (todo/shipyard-roster-tz.md, Y-13; portion 7-6в-3), the second group of
    /// the page «Homestead: стройка» (the construction's is the first; at most three a page). Off — no order is placed, the yard's
    /// works of the node queues take no CP; the orders, their materials and the reserves of the streams stay as they are (nothing
    /// is cancelled or given back; the reserves still gather and end by themselves, РС9) and a cancel still works (РС8: no dead
    /// end). On again — the works go on. Only for a career: the yard needs the finance module (its price, ФН16, the journal).
    /// On by default, in an old save too (решено разработчиком): until a module of the yard is deployed it changes nothing.
    /// </summary>
    public class YardParameters : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Yard_On", toolTip = "#LOC_Homestead_Yard_On_Tip", autoPersistance = true)]
        public bool YardOn = true;

        public override string Section => "HomesteadBuild";
        public override string DisplaySection => "#LOC_Homestead_Build_Section";
        public override string Title => Localizer.Format("#LOC_Homestead_Yard_Title");
        public override int SectionOrder => 2;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.CAREER;
        public override bool HasPresets => false;

        /// <summary>The switch of the game loaded now; no game, or no node of it — on (its default).</summary>
        public static bool On => HighLogic.CurrentGame?.Parameters?.CustomParams<YardParameters>()?.YardOn != false;
    }
}
