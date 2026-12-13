using System;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// «Портальный кран» (ECONOMY_draft.txt 24.6, Р49–Р57; stage 7, portion 7.3): what it lifts is set in the VAB (Р53) — its mass and
    /// price follow (1 t + 0,03 t a kN; the model's price of a tonne — Parts/Crane.cfg, tools/gen_construction.py). In flight the
    /// player queues «развернуть» and «свернуть» at the node its vessel stands at (works of the brigades: the crane's tonnes in CP·days,
    /// Р54); whether it is deployed is the record of ConstructionScenario (Cranes), not this module. No power of its own (Р57). Not a
    /// module of a colony — «Подключить» refuses a vessel carrying it (CampSites.EquipmentModules names this class).
    /// </summary>
    public class Homestead_ModuleCrane : PartModule, IPartMassModifier, IPartCostModifier
    {
        /// <summary>Р53: the crane's mass — <see cref="baseT"/> + <see cref="tPerKN"/> × what it lifts, t.</summary>
        [KSPField] public double baseT = 1;
        [KSPField] public double tPerKN = 0.03;
        /// <summary>The price of a tonne of the crane (construction_r3_out.csv «6 кран: деталь»: price ÷ mass_t).</summary>
        [KSPField] public double pricePerT = 15556;
        /// <summary>The VAB's slider of what it lifts, kN.</summary>
        [KSPField] public float minKN = 25, maxKN = 1000, stepKN = 5;
        /// <summary>Р50: the profession of the crane operator.</summary>
        [KSPField] public string operatorTrait = "Mechanic";

        [KSPField(isPersistant = true, guiActiveEditor = true, guiName = "#LOC_Homestead_Crane_Capacity", guiUnits = " kN", guiFormat = "0"),
         UI_FloatRange(minValue = 25f, maxValue = 1000f, stepIncrement = 5f, scene = UI_Scene.Editor)]
        public float capacityKN = 100;

        [KSPField(guiActive = true, guiName = "#LOC_Homestead_Crane_Status")]
        public string status = "";

        const float Every = 0.5f;
        float _next;
        bool _failLogged;

        /// <summary>Р53: what it lifts, kN, within the slider's range.</summary>
        public double KN => CraneRules.Clamp(capacityKN, minKN, maxKN, stepKN);

        /// <summary>Р53: its mass at <see cref="KN"/>, t.</summary>
        public double MassT => CraneRules.MassT(baseT, tPerKN, KN);

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            try
            {
                capacityKN = (float)KN;
                var field = Fields[nameof(capacityKN)];
                if (field?.uiControlEditor is UI_FloatRange range)
                {
                    range.minValue = minKN;
                    range.maxValue = Math.Max(minKN, maxKN);
                    range.stepIncrement = stepKN > 0 ? stepKN : 1;
                    range.onFieldChanged = OnCapacityChanged;
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] cranes: {part?.partInfo?.name}: the capacity's slider not set: {e}");
            }
        }

        /// <summary>The VAB's slider moved: the ship's mass and price change with it.</summary>
        void OnCapacityChanged(BaseField field, object was)
        {
            capacityKN = (float)KN;
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch?.ship != null)
                GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship);
        }

        public float GetModuleMass(float defaultMass, ModifierStagingSituation sit) => (float)(MassT - defaultMass);
        public ModifierChangeWhen GetModuleMassChangeWhen() => ModifierChangeWhen.FIXED;
        public float GetModuleCost(float defaultCost, ModifierStagingSituation sit) => (float)(MassT * pricePerT - defaultCost);
        public ModifierChangeWhen GetModuleCostChangeWhen() => ModifierChangeWhen.FIXED;

        [KSPEvent(guiActive = true, guiName = "#LOC_Homestead_Crane_Deploy")]
        public void DeployCrane() => Act("deploy", () => Cranes.Deploy(this));

        /// <summary>A button: the message of <paramref name="action"/>; a failure — said on the screen and in KSP.log (the game's
        /// button handler would swallow it).</summary>
        void Act(string what, Func<string> action)
        {
            try
            {
                Messenger.DisplayMessage(action());
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] cranes: {part?.partInfo?.name}: «{what}» failed: {e}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            Refresh();
        }

        [KSPEvent(guiActive = true, guiName = "#LOC_Homestead_Crane_Fold", active = false)]
        public void FoldCrane() => Act("fold", () => Cranes.Fold(this));

        public override string GetModuleDisplayName() => Localizer.Format("#LOC_Homestead_Crane_ModuleName");

        public override string GetInfo()
        {
            // HsText: Localizer.Format with arguments would collapse the items' indents
            return Homestead.UI.HsText.Format("#LOC_Homestead_Crane_Info", minKN.ToString("0"), maxKN.ToString("0"), baseT.ToString("0.##"),
                                              tPerKN.ToString("0.###"), Cranes.TraitWord(operatorTrait));
        }

        public void Update()
        {
            if (!HighLogic.LoadedSceneIsFlight || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            Refresh();
        }

        void Refresh()
        {
            try
            {
                var buttons = Cranes.Buttons(part != null ? part.persistentId : 0);
                Events[nameof(DeployCrane)].active = buttons.deploy;
                Events[nameof(FoldCrane)].active = buttons.fold;
                status = Cranes.Status(this);
            }
            catch (Exception e)
            {
                status = "?";
                Events[nameof(DeployCrane)].active = true;
                Events[nameof(FoldCrane)].active = true;
                if (!_failLogged)
                {
                    _failLogged = true;
                    Debug.LogError($"[Homestead] cranes: {part?.partInfo?.name}: the window of the part not updated (logged once): {e}");
                }
            }
        }
    }
}
