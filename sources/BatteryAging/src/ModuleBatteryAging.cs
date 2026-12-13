using System;
using System.Linq;
using KSP.Localization;
using UnityEngine;

namespace BatteryAging
{
    /// <summary>
    /// Ages the storage of one resource on a part (a battery, or the built-in battery of a probe core or capsule).
    /// The capacity (maxAmount) shrinks with age, shadow cycles and cell failures; an engineer on EVA replaces it.
    /// The chemistry comes from the part's tech node (its era) unless the config names one.
    /// </summary>
    public class ModuleBatteryAging : PartModule
    {
        private const string Group = "BatteryAging";

        /// <summary>"auto" (by tech node) or the name of a BATTERY_CHEMISTRY.</summary>
        [KSPField] public string chemistry = "auto";
        [KSPField] public string resourceName = "ElectricCharge";
        [KSPField] public string repairTrait = "Engineer";

        [KSPField(isPersistant = true)] public string chemistryName = "";
        [KSPField(isPersistant = true)] public double baseCapacity = -1;
        [KSPField(isPersistant = true)] public double damage;
        [KSPField(isPersistant = true)] public int failures;
        [KSPField(isPersistant = true)] public double lastUT = -1;
        /// <summary>Battery drain in shadow, EC/s (-1 until measured).</summary>
        [KSPField(isPersistant = true)] public double drainRate = -1;
        [KSPField(isPersistant = true)] public bool solarPowered;
        /// <summary>Something besides the sun makes electricity (RTG, reactor, fuel cell): no cycles assumed until measured.</summary>
        [KSPField(isPersistant = true)] public bool otherPower;

        // Short separate lines: one long status line does not fit in the part window.
        [KSPField(guiActive = true, guiActiveEditor = true, guiName = "#BatteryAging_Battery", groupName = Group, groupDisplayName = "#BatteryAging_Group")]
        public string chemistryTitle = "";
        [KSPField(guiActive = true, guiActiveEditor = false, guiName = "#BatteryAging_Capacity", groupName = Group, groupDisplayName = "#BatteryAging_Group")]
        public string capacityStatus = "";
        [KSPField(guiActive = false, guiActiveEditor = false, guiName = "#BatteryAging_ShadowDepth", groupName = Group, groupDisplayName = "#BatteryAging_Group")]
        public string depthStatus = "";
        [KSPField(guiActive = false, guiActiveEditor = true, guiName = "#BatteryAging_Shelf", groupName = Group, groupDisplayName = "#BatteryAging_Group")]
        public string shelfLife = "";
        [KSPField(guiActive = false, guiActiveEditor = true, guiName = "#BatteryAging_Cycles", groupName = Group, groupDisplayName = "#BatteryAging_Group")]
        public string cycleLife = "";

        private Chemistry _chem;
        private float _nextUpdate;
        private double _depth;

        public Chemistry Chem => _chem;

        /// <summary>
        /// Another mod's word that the editor now edits a flown ship whose parts keep their batteries (Homestead: an edit of
        /// a ship of its store). Null or false — a part loaded into the editor gets a new battery (<see cref="ResetInEditor"/>).
        /// </summary>
        public static Func<bool> KeepWearInEditor;

        public override void OnStart(StartState state)
        {
            _chem = Chemistry.For(part, chemistry);
            if (_chem == null)
            {
                foreach (string f in new[] { nameof(chemistryTitle), nameof(capacityStatus), nameof(depthStatus), nameof(shelfLife), nameof(cycleLife) })
                    Fields[f].guiActive = Fields[f].guiActiveEditor = false;
                isEnabled = enabled = false;
                return;
            }
            chemistryName = _chem.Name;
            chemistryTitle = _chem.LocalizedTitle;
            shelfLife = Localizer.Format("#BatteryAging_Years", _chem.CalendarLifeYears.ToString("0.#"));
            cycleLife = _chem.CycleLife100.ToString("N0");
            if (HighLogic.LoadedSceneIsEditor)
                ResetInEditor();
            if (!HighLogic.LoadedSceneIsFlight)
                return;
            PartResource res = part.Resources[resourceName];
            if (res == null)
            {
                isEnabled = enabled = false;
                return;
            }
            if (baseCapacity <= 0)
                baseCapacity = res.maxAmount;
            double now = Planetarium.GetUniversalTime();
            if (lastUT < 0)
                lastUT = now;
            UpdateAging(now);
        }

        public override string GetInfo()
        {
            Chemistry c = Chemistry.For(part, chemistry);
            return c == null ? "" : Localizer.Format("#BatteryAging_Info", c.LocalizedTitle, Life(c));
        }

        private static string Life(Chemistry c) =>
            Localizer.Format("#BatteryAging_Life", c.CalendarLifeYears.ToString("0.#"), c.CycleLife100.ToString("N0"),
                (c.CycleLife100 * Math.Pow(0.25, -c.DodExponent)).ToString("N0"), (c.EolLoss * 100).ToString("0"));

        private void FixedUpdate()
        {
            if (_chem == null || !HighLogic.LoadedSceneIsFlight || vessel == null || !vessel.loaded)
                return;
            // Measure the drain in shadow only while the physics step is short against the shadow.
            if (Aging.ShadowCycle(vessel, out _, out double shadow) && TimeWarp.fixedDeltaTime * 20 < shadow)
                drainRate = Aging.MeasureDrain(vessel, resourceName, drainRate);
            if (Time.time >= _nextUpdate)
            {
                _nextUpdate = Time.time + 1f;
                UpdateAging(Planetarium.GetUniversalTime());
            }
        }

        private void UpdateAging(double now)
        {
            solarPowered = vessel.parts.Any(p => p.Modules.Contains("ModuleDeployableSolarPanel") || p.Modules.Contains("SolarPanelFixer"));
            double storage = vessel.parts.Sum(p => p.Resources[resourceName]?.maxAmount ?? 0);
            otherPower = vessel.parts.Any(Aging.HasOtherPower);
            double rate = Aging.CycleDamageRate(vessel, _chem, storage, drainRate, solarPowered, otherPower, out _depth);
            int failed = Aging.Advance(_chem, now - lastUT, rate, ref damage);
            lastUT = now;
            if (failed > 0)
            {
                failures += failed;
                ScreenMessages.PostScreenMessage(Localizer.Format("#BatteryAging_CellFailed", vessel.GetDisplayName(), part.partInfo.title),
                    8f, ScreenMessageStyle.UPPER_CENTER);
                Log.Info($"{vessel.vesselName}: {part.partInfo.title} lost {failed} cell(s), {failures} in total");
            }
            ApplyCapacity();
        }

        private void ApplyCapacity()
        {
            PartResource res = part.Resources[resourceName];
            if (res == null || baseCapacity <= 0)
                return;
            double factor = Aging.CapacityFactor(_chem, damage, failures);
            double max = baseCapacity * factor;
            if (Math.Abs(res.maxAmount - max) > 1e-9)
            {
                res.maxAmount = max;
                if (res.amount > max)
                    res.amount = max;
            }
            capacityStatus = Localizer.Format("#BatteryAging_CapacityValue", (factor * 100).ToString("0.#"), failures);
            depthStatus = Localizer.Format("#BatteryAging_DepthValue", (_depth * 100).ToString("0"));
            Fields[nameof(depthStatus)].guiActive = _depth > 0;
        }

        /// <summary>
        /// A part in the editor is a new part: a craft saved from a flown vessel (or from the editor after one was loaded
        /// there) carries the wear and the shrunk capacity of that vessel's battery, and every ship built from the file would
        /// start with it (the player's report 2026-11-15: a new capsule with 23.9 % capacity and 2 failed cells). Here the
        /// capacity is the base one again (a full battery stays full), the history is cleared, and the base capacity is taken
        /// anew at the first start in flight (so a rescale in the editor counts). Not while another mod keeps the wear
        /// (<see cref="KeepWearInEditor"/>).
        /// </summary>
        private void ResetInEditor()
        {
            bool keep = false;
            try
            {
                keep = KeepWearInEditor?.Invoke() == true;
            }
            catch (Exception e)
            {
                Log.Info($"KeepWearInEditor failed ({e.Message}) — the battery of {part.partInfo?.title} is reset");
            }
            if (keep || (damage <= 0 && failures == 0 && lastUT < 0 && baseCapacity <= 0))
                return;
            PartResource res = part.Resources[resourceName];
            if (res != null && baseCapacity > 0 && res.maxAmount < baseCapacity)
            {
                bool full = res.amount >= res.maxAmount - 1e-9;
                res.maxAmount = baseCapacity;
                if (full)
                    res.amount = baseCapacity;
            }
            baseCapacity = -1;
            damage = 0;
            failures = 0;
            lastUT = -1;
            drainRate = -1;
            solarPowered = otherPower = false;
        }

        public void ReplaceBattery()
        {
            damage = 0;
            failures = 0;
            lastUT = Planetarium.GetUniversalTime();
            ApplyCapacity();
        }

        [KSPEvent(guiActive = false, guiActiveUnfocused = true, externalToEVAOnly = true, unfocusedRange = 4f, guiName = "#BatteryAging_Replace")]
        public void ReplaceOnEva()
        {
            ProtoCrewMember kerbal = FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.isEVA
                ? FlightGlobals.ActiveVessel.GetVesselCrew().FirstOrDefault()
                : null;
            // trait is the config name ("Engineer"); experienceTrait.TypeName / Title are localized ("Инженер")
            if (kerbal == null || kerbal.trait != repairTrait)
            {
                ScreenMessages.PostScreenMessage(Localizer.Format("#BatteryAging_NeedEngineer"), 5f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            ReplaceBattery();
            ScreenMessages.PostScreenMessage(Localizer.Format("#BatteryAging_Replaced", kerbal.name, part.partInfo.title), 5f, ScreenMessageStyle.UPPER_CENTER);
        }
    }
}
