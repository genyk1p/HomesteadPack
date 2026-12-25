using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using KSP.Localization;
using UnityEngine;

namespace BatteryAging
{
    /// <summary>
    /// Ages the storage of one resource on a part (a battery, or the built-in battery of a probe core or capsule).
    /// The capacity (maxAmount) shrinks with age, shadow cycles and cell failures; an engineer on EVA replaces it.
    /// The chemistry comes from the part's tech node (its era) unless the config names one.
    /// <para>
    /// A B9PartSwitch subtype may change <see cref="chemistry"/> and <see cref="resourceName"/> (its MODULE { DATA } node). KSP starts a
    /// part so: OnStart of every module, which still sees the values of the config; then B9's Start loads the subtype's data, sends
    /// <see cref="ModuleDataChanged"/> and writes the subtype's maxAmount (the amount is left); then — in flight two frames later, in the
    /// editor before B9's Start — OnStartFinished. So a part that takes its capacity from the part (<see cref="capacityFromPart"/>)
    /// begins to age in OnStartFinished, and in the editor is put right one frame after the start.
    /// </para>
    /// </summary>
    public class ModuleBatteryAging : PartModule
    {
        private const string Group = "BatteryAging";

        /// <summary>"auto" (by tech node) or the name of a BATTERY_CHEMISTRY.</summary>
        [KSPField] public string chemistry = "auto";
        [KSPField] public string resourceName = "ElectricCharge";
        [KSPField] public string repairTrait = "Engineer";
        /// <summary>
        /// The capacity of a new battery is the part's own now — what B9PartSwitch wrote for the subtype, or the config's with the
        /// TweakScale size — taken at every start in flight, not the one saved with the ship: a new number of the config, another
        /// chemistry or another resource reach the ships in flight. False: the maxAmount of the first start in flight, kept in the save.
        /// </summary>
        [KSPField] public bool capacityFromPart;

        [KSPField(isPersistant = true)] public string chemistryName = "";
        /// <summary>The resource that aged (<see cref="resourceName"/> is the config's or the subtype's, not saved). Empty in the saves
        /// before 0.2.0: then the config's resource.</summary>
        [KSPField(isPersistant = true)] public string agedResource = "";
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
        /// <summary>In flight, started: the resource and the base capacity are the part's own.</summary>
        private bool _ready;
        /// <summary>Editor: the battery came full — fill it when its capacity is known (B9PartSwitch writes the capacity of the subtype and leaves
        /// the charge: a new part would stand with the charge of the config's own subtype).</summary>
        private bool _refill;
        private static bool _serviceFailed, _cutFailed;

        public Chemistry Chem => _chem;

        /// <summary>
        /// How much of the battery is worn out, 0 to 1: its age and cycles (damage 1 = end of life) and, of what is left, the failed
        /// cells. What a maintenance has to replace; not the lost capacity (at damage 1 that is only eolLoss).
        /// </summary>
        public double Worn
        {
            get
            {
                if (_chem == null)
                    return 0;
                double cells = Math.Max(0, 1 - failures * _chem.CellLoss);
                return 1 - (1 - Math.Min(1, Math.Max(0, damage))) * cells;
            }
        }

        /// <summary>
        /// Another mod's word that the editor now edits a flown ship whose parts keep their batteries (Homestead: an edit of
        /// a ship of its store). Null or false — a part loaded into the editor gets a new battery (<see cref="ResetInEditor"/>).
        /// </summary>
        public static Func<bool> KeepWearInEditor;

        /// <summary>
        /// Another mod's word that the battery of this part is replaced in its own way (Homestead: a line of the ship's maintenance):
        /// true hides «Replace battery» on that part. Null or false — the button works.
        /// </summary>
        public static Func<Part, bool> ServiceElsewhere;

        public override void OnStart(StartState state)
        {
            ReadChemistry();
            if (_chem == null)
            {
                foreach (string f in new[] { nameof(chemistryTitle), nameof(capacityStatus), nameof(depthStatus), nameof(shelfLife), nameof(cycleLife) })
                    Fields[f].guiActive = Fields[f].guiActiveEditor = false;
                isEnabled = enabled = false;
                return;
            }
            if (HighLogic.LoadedSceneIsEditor)
            {
                bool keep = ResetInEditor();
                if (!capacityFromPart)
                    agedResource = resourceName;
                else if (part.gameObject.activeInHierarchy)
                    StartCoroutine(AfterStartInEditor(keep));
            }
            if (HighLogic.LoadedSceneIsFlight && capacityFromPart)
                CutToSubtype();
            if (!HighLogic.LoadedSceneIsFlight || capacityFromPart)
                return;
            PartResource res = part.Resources[resourceName];
            if (res == null)
            {
                isEnabled = enabled = false;
                return;
            }
            agedResource = resourceName;
            if (baseCapacity <= 0)
                baseCapacity = res.maxAmount;
            Begin();
        }

        /// <summary>In flight, B9PartSwitch done: the resource and the capacity of the subtype are on the part.</summary>
        public override void OnStartFinished(StartState state)
        {
            if (!capacityFromPart || !HighLogic.LoadedSceneIsFlight)
                return;
            ReadChemistry();
            if (_chem == null)
                return;
            PartResource res = part.Resources[resourceName];
            // B9 keeps isEnabled as it was when it loads the data: a module switched off in the save would stay off
            isEnabled = enabled = res != null;
            if (res == null)
                return;
            if (agedResource != resourceName)
            {
                agedResource = resourceName;
                drainRate = -1;   // measured in the units of the other resource; the wear is the same battery's
            }
            baseCapacity = CapacityOfPart(res);
            Begin();
            CutCharge();
        }

        private void Begin()
        {
            double now = Planetarium.GetUniversalTime();
            if (lastUT < 0)
                lastUT = now;
            _ready = true;
            UpdateAging(now);
        }

        private void ReadChemistry()
        {
            _chem = Chemistry.For(part, chemistry);
            if (_chem == null)
                return;
            chemistryName = _chem.Name;
            chemistryTitle = _chem.LocalizedTitle;
            shelfLife = Localizer.Format("#BatteryAging_Years", _chem.CalendarLifeYears.ToString("0.#"));
            cycleLife = _chem.CycleLife100.ToString("N0");
        }

        /// <summary>B9PartSwitch sends it after it loads a subtype's data into this module or takes them back (the name is B9's). In
        /// flight it comes before OnStartFinished, which does the rest.</summary>
        [KSPEvent]
        public void ModuleDataChanged(BaseEventDetails details)
        {
            ReadChemistry();
            if (HighLogic.LoadedSceneIsEditor)
                NoteResourceInEditor();
        }

        /// <summary>Another resource than the craft's: the capacity and the drain saved with it are not this one's (an edit of a ship of
        /// Homestead's store saves this node; it carries the old battery's numbers over only when the resource is the same).</summary>
        private void NoteResourceInEditor()
        {
            if (agedResource == resourceName)
                return;
            agedResource = resourceName;
            drainRate = -1;
            if (capacityFromPart)
                baseCapacity = -1;
        }

        /// <summary>
        /// Editor, a frame after the start, when B9PartSwitch has written the subtype's capacity (it leaves the amount): a craft
        /// saved with another capacity gets the part's one and no more charge than that. No event comes for a subtype without data.
        /// </summary>
        private IEnumerator AfterStartInEditor(bool keep)
        {
            yield return null;
            if (part == null)
                yield break;
            NoteResourceInEditor();
            bool changed = false;
            PartResource res = part.Resources[resourceName];
            if (res != null)
            {
                double max = CapacityOfPart(res);
                if (!keep && Math.Abs(res.maxAmount - max) > 1e-9 * max)
                {
                    res.maxAmount = max;
                    changed = true;
                }
                if (_refill && res.amount < res.maxAmount)
                {
                    res.amount = res.maxAmount;
                    changed = true;
                }
            }
            _refill = false;
            changed |= CutCharge();
            if (changed && EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
                GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship);   // the charge is in the price
        }

        /// <summary>No resource of the part above its capacity: the capacity of a craft or a save made with other numbers has just
        /// been written anew, its charge has not. Returns whether anything was cut.</summary>
        private bool CutCharge()
        {
            bool cut = false;
            foreach (PartResource r in part.Resources)
                if (r.amount > r.maxAmount)
                {
                    r.amount = r.maxAmount;
                    cut = true;
                }
            return cut;
        }

        /// <summary>
        /// The charge above the capacity B9PartSwitch is about to write, cut before it does: a ship flown with other numbers (a store of
        /// 8 000 kWh is 128 now) would stand for a physics step with more charge than all its capacity, and Kerbalism then scales the
        /// charge of every part of the ship down alike — a full small battery beside the large one came out nearly empty. A later
        /// cut (<see cref="CutCharge"/>) could not give it back.
        /// </summary>
        private void CutToSubtype()
        {
            try
            {
                foreach (PartModule m in part.Modules)
                {
                    if (m.moduleName != "ModuleB9PartSwitch")
                        continue;
                    Type t = m.GetType();
                    object subtype = t.GetProperty("CurrentSubtype").GetValue(m, null);
                    double volume = Convert.ToDouble(t.GetMethod("GetTotalVolume").Invoke(m, new[] { subtype }));
                    object tank = t.GetProperty("CurrentTankType").GetValue(m, null);
                    foreach (object r in (IEnumerable)tank.GetType().GetField("resources").GetValue(tank))
                    {
                        var info = (PartResourceDefinition)r.GetType().GetField("resourceDefinition").GetValue(r);
                        double max = volume * Convert.ToDouble(r.GetType().GetField("unitsPerVolume").GetValue(r));
                        PartResource res = part.Resources[info.name];
                        if (res != null && res.amount > max)
                            res.amount = max;
                    }
                }
            }
            catch (Exception e)
            {
                if (!_cutFailed)
                    Log.Warning($"{part.partInfo?.name}: the capacity of the B9PartSwitch subtype not read ({e.GetType().Name}: {e.Message}) — the charge above it " +
                                "is cut two frames later");
                _cutFailed = true;
            }
        }

        /// <summary>The capacity of this part with a new battery: B9PartSwitch's for its subtype (written at its Start, the size in it), or
        /// the config's times the cube of the TweakScale size.</summary>
        private double CapacityOfPart(PartResource res)
        {
            double scale = 1;
            foreach (PartModule m in part.Modules)
            {
                if (m.moduleName == "ModuleB9PartSwitch")
                {
                    MethodInfo managed = m.GetType().GetMethod("IsManagedResource", new[] { typeof(string) });
                    if (managed != null && managed.Invoke(m, new object[] { res.resourceName }) is bool own && own)
                        return res.maxAmount;
                }
                else if (m.moduleName == "TweakScale")
                {
                    double now = Number(m, "currentScale"), usual = Number(m, "defaultScale");
                    if (now > 0 && usual > 0)
                        scale = now / usual;
                }
            }
            Part prefab = part.partInfo?.partPrefab;
            PartResource config = prefab != null ? prefab.Resources[res.resourceName] : null;
            return config != null ? config.maxAmount * scale * scale * scale : res.maxAmount;
        }

        private static double Number(PartModule m, string field)
        {
            object v = m.Fields[field]?.GetValue(m);
            return v is float f ? f : v is double d ? d : -1;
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
            if (!_ready || vessel == null || !vessel.loaded)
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
            Events[nameof(ReplaceOnEva)].guiActiveUnfocused = !IsServicedElsewhere();
        }

        private bool IsServicedElsewhere()
        {
            try
            {
                return ServiceElsewhere?.Invoke(part) == true;
            }
            catch (Exception e)
            {
                if (!_serviceFailed)
                    Log.Warning($"ServiceElsewhere failed ({e.Message}) — «Replace battery» stays");
                _serviceFailed = true;
                return false;
            }
        }

        private void ApplyCapacity()
        {
            PartResource res = part.Resources[resourceName];
            if (res == null || baseCapacity <= 0)
                return;
            double factor = Aging.CapacityFactor(_chem, damage, failures);
            double max = baseCapacity * factor;
            if (Math.Abs(res.maxAmount - max) > 1e-9)
                res.maxAmount = max;
            if (res.amount > res.maxAmount)
                res.amount = res.maxAmount;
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
        /// (<see cref="KeepWearInEditor"/>): then returns true. A part with <see cref="capacityFromPart"/> gets its capacity a frame
        /// later (<see cref="AfterStartInEditor"/>).
        /// </summary>
        private bool ResetInEditor()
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
            bool fresh = damage <= 0 && failures == 0 && lastUT < 0 && baseCapacity <= 0;
            PartResource res = part.Resources[capacityFromPart && agedResource.Length > 0 ? agedResource : resourceName];
            bool full = res != null && res.amount >= res.maxAmount - 1e-9;
            _refill = capacityFromPart && full && (fresh || !keep);
            if (keep || fresh)
                return keep;
            if (!capacityFromPart && res != null && baseCapacity > 0 && res.maxAmount < baseCapacity)
            {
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
            return false;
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
