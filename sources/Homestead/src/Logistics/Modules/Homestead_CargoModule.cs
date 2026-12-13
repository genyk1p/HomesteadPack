using Homestead.Cargo.Core;
using KSP.Localization;
using System;
using System.Text;
using UnityEngine;

namespace Homestead
{
    public class Homestead_CargoModule : PartModule, ICargo
    {
        protected const string Homestead_UI_GROUP_NAME = "homestead";
        protected const string Homestead_UI_GROUP_DISPLAY_NAME = "#LOC_Homestead_PAW_Cargo";

        protected string _partInfoDetails = "#LOC_Homestead_CargoCrate_PartInfo_Details";
        protected string _partInfoSummary = "#LOC_Homestead_CargoCrate_PartInfo_Summary";
        protected string _moduleName = "#LOC_Homestead_CargoModuleName";

        #region KSP fields
        [KSPField]
        public string ModuleName;

        [KSPField]
        public string PartInfo;

        /// <summary>Kg a route carries in this container at its full length (7д: a box's mass; Economy/Containers.cfg,
        /// tools/gen_economy.py). What it carries now — <see cref="EffectivePayload"/>.</summary>
        [KSPField]
        public int Payload = 0;

        /// <summary>Share of the full length (round containers, todo/containers-tz.md ТК14; 1 for a box): B9PartSwitch sets
        /// it from the DATA of the length variant. Saved, so a vessel not loaded keeps the length it was built with: the
        /// fleet's list (Б1, not written yet) is to count its payload as the prefab's Payload times this
        /// (CargoLength.Payload); a loaded part counts it in <see cref="EffectivePayload"/>.</summary>
        [KSPField(isPersistant = true)]
        public double LengthFraction = 1d;

        /// <summary>The part's menu: what it carries now, in tonnes with grouped digits (ТЗ C9).</summary>
        [KSPField(
            guiName = "#LOC_Homestead_PAW_CargoCrate_Payload_Field_Label",
            groupName = Homestead_UI_GROUP_NAME,
            groupDisplayName = Homestead_UI_GROUP_DISPLAY_NAME,
            guiActive = true,
            guiActiveEditor = true)]
        public string PayloadText = string.Empty;

        [KSPField(isPersistant = true)]
        public string RouteId = string.Empty;

        [KSPField(isPersistant = true)]
        public uint VesselId;
        #endregion

        private bool _badFractionLogged;

        /// <summary>Kg a route carries in this container now: <see cref="Payload"/> at its length. A share outside (0, 1]
        /// counts as the full length, logged once: only a box can keep a broken share (B9PartSwitch writes a round
        /// container's share again whenever the part starts), and a box is full length.</summary>
        public int EffectivePayload
        {
            get
            {
                if (CargoLength.IsValidFraction(LengthFraction))
                    return CargoLength.Payload(Payload, LengthFraction);
                if (!_badFractionLogged)
                {
                    _badFractionLogged = true;
                    // the prefab (OnLoad at the part's compile) has no partInfo yet
                    string name = part?.partInfo?.name ?? part?.name;
                    Debug.LogError($"[Homestead] {name}: cargo container with length share {LengthFraction} — counted as the full length");
                }
                return Payload;
            }
        }

        private void RefreshPayloadText()
        {
            PayloadText = Homestead.Colonies.Units.Tonnes(EffectivePayload);
        }

        public void ClearRoute()
        {
            RouteId = string.Empty;
            VesselId = 0;
        }

        public override string GetInfo()
        {
            var builder = new StringBuilder();
            builder
                .AppendLine(PartInfo ?? _partInfoSummary)
                .AppendLine()
                .AppendFormat(_partInfoDetails, Homestead.Colonies.Units.Tonnes(Payload));

            return builder.ToString();
        }

        protected void GetLocalizedTextValues()
        {
            Localizer.TryGetStringByTag(
                "#LOC_Homestead_CargoCrate_PartInfo_Details",
                out _partInfoDetails);

            if (Localizer.TryGetStringByTag(
                "#LOC_Homestead_PAW_CargoCrate_Payload_Field_Label",
                out string payloadFieldLabel))
            {
                Fields[nameof(PayloadText)].guiName = payloadFieldLabel;
            }
        }

        public override string GetModuleDisplayName()
        {
            // Homestead: called at part load, before OnStart localizes _moduleName — the VAB tooltip got the raw key.
            return Localizer.Format(ModuleName ?? _moduleName);
        }

        public IPayload GetPayload()
        {
            return new CargoPayload(EffectivePayload);
        }

        public override void OnAwake()
        {
            base.OnAwake();

            GetLocalizedTextValues();
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);

            // Also B9PartSwitch's length variant: it loads its DATA into this module (PartModule.Load) when the part starts,
            // on every switch (the original node first) and on a symmetry copy
            RefreshPayloadText();
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);

            RefreshPayloadText();

            if (Payload < 1)
            {
                // Economy/Containers.cfg did not reach this part: a route counts it as nothing
                Debug.LogError($"[Homestead] {part?.partInfo?.name}: cargo container without Payload (kg) — Economy/Containers.cfg missing?");
            }

            var missingRouteId = string.IsNullOrEmpty(RouteId);
            var missingVesselId = VesselId == 0;

            if (missingRouteId ^ missingVesselId)
            {
                ClearRoute();
                Debug.LogWarning("[Homestead] Cargo crate reset unexpectedly (found an orphaned route or vessel id).");
            }
        }

        public void StartRoute(string routeId)
        {
            if (string.IsNullOrEmpty(routeId))
            {
                throw new Exception("Route id cannot be null or empty.");
            }
            if (RouteId == routeId)
            {
                throw new Exception("Cargo crate is already on this route.");
            }

            RouteId = routeId;
            VesselId = vessel.persistentId;
        }

        public bool VerifyRoute(string routeId)
        {
            return vessel.persistentId == VesselId && RouteId == routeId;
        }
    }
}
