using KSP.Localization;

namespace Homestead.Departments
{
    /// <summary>
    /// The switch «Отделы» in the difficulty settings (todo/departments-tz.md, the head; rules_departments.txt ОТ37), the third group
    /// of the page «Homestead: стройка» (after the construction's and the yard's). Off — no module is placed to be built on the spot
    /// (D-4); a build already in a queue away from Kerbin stands as without a department, keeping its work done (its materials still
    /// gather and its reserves end by themselves, as the yard's switched off), a cancel gives 100 % back; at Kerbin's low orbit it
    /// goes on. The departments in the nodes stay (only the debt's valve takes one). On again — the works go on. Only for a career:
    /// the build needs the finance module (its price, ФН16, the journal). On by default, in an old save too (решено разработчиком):
    /// until a department is deployed away from Kerbin, a build needing one cannot be placed there anyway.
    /// </summary>
    public class DepartmentParameters : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Dept_On", toolTip = "#LOC_Homestead_Dept_On_Tip", autoPersistance = true)]
        public bool DepartmentsOn = true;

        public override string Section => "HomesteadBuild";
        public override string DisplaySection => "#LOC_Homestead_Build_Section";
        public override string Title => Localizer.Format("#LOC_Homestead_Dept_Title");
        public override int SectionOrder => 3;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.CAREER;
        public override bool HasPresets => false;

        /// <summary>The switch of the game loaded now; no game, or no node of it — on (its default).</summary>
        public static bool On => HighLogic.CurrentGame?.Parameters?.CustomParams<DepartmentParameters>()?.DepartmentsOn != false;
    }
}
