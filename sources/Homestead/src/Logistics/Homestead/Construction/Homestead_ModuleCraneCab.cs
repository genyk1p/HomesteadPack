using KSP.Localization;

namespace Homestead.Construction
{
    /// <summary>
    /// «Кабина крановщика» (этап 8.6, И21; rules_radiation.txt РД34, РД36): one seat behind a closed wall (Radiation/HomesteadWall of the
    /// same part) — the crane's operator sits in it on the crane's vessel, where the ground is too hot for an ordinary cabin. The crane
    /// asks only for a mechanic aboard (Cranes.OperatorOf), so this module does no work: it makes the cab's hatch, marks the part as the
    /// construction's own — «Подключить» refuses a vessel carrying it (CampSites.EquipmentModules) — and tells the player what it is for.
    /// </summary>
    public class Homestead_ModuleCraneCab : PartModule
    {
        /// <summary>The hatch: its height along the part's axis from the part's origin and the hull's radius, m (PartHatch).</summary>
        [KSPField] public float airlockHeight;
        [KSPField] public float airlockRadius = 0.75f;

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            PartHatch.Add(part, airlockHeight, airlockRadius);
        }

        public override string GetModuleDisplayName() => Localizer.Format("#LOC_Homestead_Crane_CabName");

        public override string GetInfo() => Homestead.UI.HsText.Format("#LOC_Homestead_Crane_CabInfo");
    }
}
