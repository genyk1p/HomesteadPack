using System;
using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// «Кабельный раздатчик» (ECONOMY_draft.txt 24.3, Р17 в, Н1; stage 7, portion 7-3в): a reel of cable on any vessel on the ground
    /// gives the EC of ITS vessel to the brigades within <see cref="rangeM"/> of it that chose its power (Homestead_ModuleBrigade
    /// «раздатчик»), no more than <see cref="maxKW"/> — always through the scenario's counter (Distributors, Core/DistributorCounter).
    /// It has no button: a brigade picks it when it connects, and again each second (Distributors.Tick). It never powers a node.
    /// Not a module of a colony — «Подключить» refuses a vessel carrying it (CampSites.EquipmentModules names this class).
    /// </summary>
    public class Homestead_ModuleDistributor : PartModule
    {
        /// <summary>Р17 в: the most a part gives, kW (construction_r3_out.csv «2 раздатчик энергии» max_kW).</summary>
        [KSPField] public double maxKW = 100;
        /// <summary>Р17 в: how far from it a brigade it feeds may stand, m (radius_m).</summary>
        [KSPField] public double rangeM = 2000;

        [KSPField(guiActive = true, guiName = "#LOC_Homestead_Distributor_Status")]
        public string status = "";

        const float Every = 0.5f;
        float _next;
        bool _failLogged;

        static readonly HashSet<string> Logged = new HashSet<string>();

        static void LogOnce(string key, Exception e)
        {
            if (Logged.Count < 50 && Logged.Add($"{key} {e.GetType().Name} {e.TargetSite}"))
                Debug.LogError($"[Homestead] distributors: {key} failed (logged once a kind): {e}");
        }

        /// <summary>The name Kerbalism shows for the distributor's rate.</summary>
        static string Broker => Localizer.Format("#LOC_Homestead_Distributor_ModuleName");

        public override string GetModuleDisplayName() => Localizer.Format("#LOC_Homestead_Distributor_ModuleName");

        public override string GetInfo() =>
            // HsText: Localizer.Format with arguments would collapse the items' indents
            Homestead.UI.HsText.Format("#LOC_Homestead_Distributor_Info", maxKW.ToString("0.##"), (rangeM / 1000).ToString("0.##"));

        /// <summary>Kerbalism, a loaded vessel, each of its steps (found by name; the step is TimeWarp.fixedDeltaTime): Distributors.Step.
        /// Kerbalism's loop has no try/catch — nothing may escape.</summary>
        public string ResourceUpdate(Dictionary<string, double> availableResources, List<KeyValuePair<string, double>> resourceChangeRequest)
        {
            try
            {
                if (part != null && HighLogic.LoadedSceneIsFlight)
                    Distributors.Step(part.persistentId, this, availableResources, resourceChangeRequest, TimeWarp.fixedDeltaTime);
            }
            catch (Exception e)
            {
                LogOnce("the loaded step", e);
            }
            return Broker;
        }

        /// <summary>Kerbalism, an unloaded vessel, each background step (by name, static; KSP's types only, no reference to
        /// Kerbalism): Distributors.Step with the prefab's numbers, over <paramref name="elapsed_s"/>.</summary>
        // ReSharper disable once UnusedMember.Global - called by Kerbalism through reflection
        public static string BackgroundUpdate(Vessel v, ProtoPartSnapshot part_snapshot, ProtoPartModuleSnapshot module_snapshot,
            PartModule proto_part_module, Part proto_part, Dictionary<string, double> availableResources,
            List<KeyValuePair<string, double>> resourceChangeRequest, double elapsed_s)
        {
            try
            {
                if (part_snapshot != null && proto_part_module is Homestead_ModuleDistributor numbers)
                    Distributors.Step(part_snapshot.persistentId, numbers, availableResources, resourceChangeRequest, elapsed_s);
            }
            catch (Exception e)
            {
                LogOnce("the background step", e);
            }
            return Broker;
        }

        /// <summary>Without Kerbalism: a loaded distributor takes its vessel's EC the stock way each physics frame.</summary>
        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || part == null || vessel == null || Brigades.KerbalismHere) return;
            try
            {
                Distributors.StockStep(this, TimeWarp.fixedDeltaTime);
            }
            catch (Exception e)
            {
                LogOnce("the stock step", e);
            }
        }

        public void Update()
        {
            if (!HighLogic.LoadedSceneIsFlight || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            try
            {
                status = part == null ? "" : Distributors.Status(part.persistentId, this);
            }
            catch (Exception e)
            {
                status = "?";
                if (!_failLogged)
                {
                    _failLogged = true;
                    Debug.LogError($"[Homestead] distributors: {part?.partInfo?.name}: the window of the part not updated (logged once): {e}");
                }
            }
        }
    }
}
