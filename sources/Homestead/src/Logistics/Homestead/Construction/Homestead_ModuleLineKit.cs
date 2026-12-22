using System;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// «Комплект ЛЭП» (7.5; construction_proposals_r3.txt Р95, Р83; r1 С38, С40): cable and converters of power lines, unloaded on the
    /// warehouse of a colony and laid by its brigades (JobsLine). What it holds are <see cref="cableKm"/> and <see cref="sets"/>: in the
    /// VAB they follow the two sliders (a line's length × the lines, a set of converters a line); on a warehouse they change as lines take
    /// of them and a line rolled up gives back (<see cref="LineKits"/>). Its mass and price follow what it holds. Not a module of a colony:
    /// no depot, no recipe.
    /// </summary>
    public class Homestead_ModuleLineKit : PartModule, IPartMassModifier, IPartCostModifier
    {
        /// <summary>The VAB's sliders: how long a line is, km; how many lines.</summary>
        [KSPField(isPersistant = true, guiActiveEditor = true, guiName = "#LOC_Homestead_Line_KitLength", guiUnits = " km", guiFormat = "0.0"),
         UI_FloatRange(minValue = 0.5f, maxValue = 20f, stepIncrement = 0.5f, scene = UI_Scene.Editor)]
        public float lengthKm = 5;
        [KSPField(isPersistant = true, guiActiveEditor = true, guiName = "#LOC_Homestead_Line_KitLines", guiFormat = "0"),
         UI_FloatRange(minValue = 1f, maxValue = 10f, stepIncrement = 1f, scene = UI_Scene.Editor)]
        public float lines = 1;

        /// <summary>What the kit holds: cable, km; sets of converters (a set — both ends of one line).</summary>
        [KSPField(isPersistant = true)] public double cableKm = 5;
        [KSPField(isPersistant = true)] public int sets = 1;

        /// <summary>The sliders' ranges (Parts/PowerLineKit.cfg).</summary>
        [KSPField] public float minKm = 0.5f, maxKm = 20, stepKm = 0.5f;
        [KSPField] public int maxLines = 10;

        [KSPField(guiActive = true, guiActiveEditor = true, guiName = "#LOC_Homestead_Line_KitHolds")]
        public string holdsText = "";

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            try
            {
                if (Fields[nameof(lengthKm)]?.uiControlEditor is UI_FloatRange length)
                {
                    length.minValue = minKm;
                    length.maxValue = Math.Max(minKm, maxKm);
                    length.stepIncrement = stepKm > 0 ? stepKm : 0.5f;
                    length.onFieldChanged = OnSlider;
                    length.onSymmetryFieldChanged = OnSlider;   // a twin placed with symmetry: its slider is set by the game, its cable is not
                }
                if (Fields[nameof(lines)]?.uiControlEditor is UI_FloatRange count)
                {
                    count.maxValue = Math.Max(1, maxLines);
                    count.onFieldChanged = OnSlider;
                    count.onSymmetryFieldChanged = OnSlider;
                }
                Show();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] lines: {part?.partInfo?.name}: the sliders of the kit not set: {e}");
            }
        }

        /// <summary>A slider of the VAB moved: the kit is a new one, for these lines.</summary>
        void OnSlider(BaseField field, object was)
        {
            sets = Math.Max(1, (int)Math.Round(lines));
            cableKm = lengthKm * sets;
            Show();
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch?.ship != null)
                GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship);
        }

        void Show() => holdsText = LineKits.Holds(cableKm, sets);

        public float GetModuleMass(float defaultMass, ModifierStagingSituation sit) =>
            LineKits.Rules is LineRules r ? (float)(r.MassT(cableKm, sets) - defaultMass) : 0;
        public ModifierChangeWhen GetModuleMassChangeWhen() => ModifierChangeWhen.FIXED;
        public float GetModuleCost(float defaultCost, ModifierStagingSituation sit) =>
            LineKits.Rules is LineRules r ? (float)(r.Price(cableKm, sets) - defaultCost) : 0;
        public ModifierChangeWhen GetModuleCostChangeWhen() => ModifierChangeWhen.FIXED;

        public override string GetModuleDisplayName() => Localizer.Format("#LOC_Homestead_Line_KitModule");

        public override string GetInfo() => LineKits.Rules is LineRules r
            ? UI.HsText.Format("#LOC_Homestead_Line_KitInfo", LineKits.N(r.CapacityKW, 0), LineKits.N(r.ConverterT, 2), LineKits.N(r.CableT, 2))
            : "";
    }
}
