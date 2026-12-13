using System;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// «Грузовая рама модулей» (todo/departments-tz.md, D-9; ECONOMY_draft.txt 24, Р36 в): the limit of the step chosen in the
    /// VAB and its tare — B9PartSwitch sets both per step (DATA; Parts/ModuleFrame_*.cfg, tools/gen_construction.py), they are
    /// saved so a craft, a vessel and a stored frame carry them (<see cref="FrameCargo"/> reads them). The window of the part
    /// shows the load against the limit; an overloaded frame does not queue or roll out (FrameCargo.Test). Not a module of a
    /// colony: no depot, no recipe (Р97).
    /// </summary>
    public class Homestead_ModuleFrame : PartModule
    {
        /// <summary>The step's limit, t.</summary>
        [KSPField(isPersistant = true)]
        public float limitT;

        /// <summary>The step's tare, t (FRAME_TARE of the limit): a frame inside a frame weighs it with its load.</summary>
        [KSPField(isPersistant = true)]
        public float tareT;

        [KSPField(guiActive = true, guiActiveEditor = true, guiName = "#LOC_Homestead_Frame_Load")]
        public string loadText = "";

        const float Every = 0.5f;
        float next;
        bool failed;

        public override string GetInfo()
        {
            // the slots and the stock limits are the stock inventory's own lines of the same tooltip
            return Localizer.Format("#LOC_Homestead_Frame_Info", FrameCargo.Tonnes(limitT), FrameCargo.Tonnes(tareT));
        }

        public override string GetModuleDisplayName() => Localizer.Format("#LOC_Homestead_Frame_ModuleName");

        public void Update()
        {
            if (failed || Time.unscaledTime < next) return;
            if (!(HighLogic.LoadedSceneIsEditor || HighLogic.LoadedSceneIsFlight)) return;
            next = Time.unscaledTime + Every;
            try
            {
                var item = FrameCargo.FromPart(part);
                double load = FrameRules.LoadT(item);
                string text = Localizer.Format("#LOC_Homestead_Frame_LoadValue", FrameCargo.Tonnes(load), FrameCargo.Tonnes(limitT));
                loadText = FrameRules.Fits(item) ? text : Localizer.Format("#LOC_Homestead_Frame_LoadOver", text);
            }
            catch (Exception e)
            {
                failed = true;
                loadText = Localizer.Format("#LOC_Homestead_Frame_LoadFailed");
                Debug.LogError($"[Homestead] frames: {part?.partInfo?.name}: the load could not be counted — the window stops showing it: {e}");
            }
        }
    }
}
