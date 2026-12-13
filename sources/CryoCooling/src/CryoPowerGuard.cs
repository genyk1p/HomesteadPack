using System;
using System.Collections.Generic;
using KSP.Localization;

namespace CryoCooling
{
    /// <summary>
    /// Cooling guard of one cryo tank — CryoTanks' ModuleCryoTank or KSPIE's cryostat (TankAccess) — added by the patch
    /// to every part that has one (cryostats: by the KSPIE fork's Patches/CryostatBoiloff.cfg, on :FINAL).
    /// Kerbalism calls it without a build reference: ResourceUpdate on loaded vessels (Kerbalism's
    /// ResourceUpdateDelegate finds the public method by name), the static BackgroundUpdate on unloaded ones
    /// (Kerbalism's BackgroundDelegate, by signature). The decision is per vessel — see VesselGuard and GuardLogic.
    /// offByShortage marks a tank switched off for lack of EC — by the guard itself, or by Kerbalism (Harmony on
    /// CryoTankResourceSim, Patches.PatchKerbalismCut). Only those come back on; any other "off" is the player's and stays.
    /// Without Kerbalism nothing calls the guard and it does nothing (native CryoTanks never switches cooling off).
    /// </summary>
    public class CryoPowerGuard : PartModule
    {
        public const string ModuleName = nameof(CryoPowerGuard);

        [KSPField(isPersistant = true)]
        public bool offByShortage;

        [KSPField(guiActive = false, guiName = "#CryoCooling_Status")]
        public string status = "";

        // Cooling step 5: on a CryoTanks tank of a vessel Kerbalism runs, the tank's own lines (BoiloffStatus,
        // CoolingStatus) are hidden (Patches.TankUpdatePostfix: Kerbalism rewrites them every step in its own words) and
        // these say the same as the KSPIE cryostat's window: what cooling costs, what the tank boils without it or now.
        [KSPField(guiActive = false, guiName = "#CryoCooling_Spend")]
        public string spend = "";

        [KSPField(guiActive = false, guiName = "#CryoCooling_Boiloff")]
        public string boiloff = "";

        /// <summary>The "Spend" and "Boiloff" lines are shown: the tank's own lines may be hidden (Patches.TankUpdatePostfix).</summary>
        internal bool ShowsTankLines { get; private set; }

        private TankAccess.Tank _tank;
        private bool _tankLooked;
        private float _nextStatus;

        /// <summary>
        /// The part's tank, or null: no tank of a known kind (CryoTanks or the KSPIE fork missing or renamed), or a
        /// cryostat part whose cryostats are all non-cryogenic (rate 0) — the guard then has nothing to switch.
        /// </summary>
        internal TankAccess.Tank Tank
        {
            get
            {
                if (!_tankLooked)
                {
                    _tankLooked = true;
                    _tank = TankAccess.Ready ? TankAccess.Find(part) : null;
                }
                return _tank;
            }
        }

        [KSPEvent(guiActive = false, guiName = "#CryoCooling_DontRestore")]
        public void DontRestore()
        {
            offByShortage = false;
            UpdateStatus();
        }

        public override string GetModuleDisplayName() => Localizer.Format("#CryoCooling_Broker");

        public override string GetInfo()
        {
            Settings.Load(); // part compilation runs before the main menu: read Settings.cfg now, not the defaults
            return Localizer.Format("#CryoCooling_Info", Pct(Settings.OffFraction), Pct(Settings.OnFraction));
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            UpdateStatus();
        }

        public override void OnUpdate()
        {
            // the part window only: once a second is plenty
            if (UnityEngine.Time.unscaledTime < _nextStatus)
                return;
            _nextStatus = UnityEngine.Time.unscaledTime + 1f;
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            UpdateTankLines();

            bool show = offByShortage && HighLogic.LoadedSceneIsFlight;
            Fields[nameof(status)].guiActive = show;
            Events[nameof(DontRestore)].guiActive = show;
            if (!show || vessel == null)
                return;
            double capacity = VesselGuard.For(vessel).Capacity;
            status = Localizer.Format("#CryoCooling_StatusOff", (capacity * Settings.OnFraction).ToString("F0"), Pct(Settings.OnFraction));
        }

        private static string Pct(double fraction) => (fraction * 100).ToString("F0");

        /// <summary>The "Spend" and "Boiloff" lines: CryoTanks tanks only, in flight, where Kerbalism runs the tank.</summary>
        private void UpdateTankLines()
        {
            TankAccess.Tank tank = HighLogic.LoadedSceneIsFlight && Patches.KerbalismRunsTank(part) ? Tank : null;
            double unitsPerHour = 0, percentPerHour = 0;
            if (tank != null && tank.IsCryoTank)
                TankAccess.Boiloff(part, out unitsPerHour, out percentPerHour);
            bool show = unitsPerHour > 0;
            ShowsTankLines = show;
            Fields[nameof(spend)].guiActive = show;
            Fields[nameof(boiloff)].guiActive = show;
            if (!show)
                return;

            bool on = tank.IsOn;
            string cost = tank.Rate.ToString("0.###");
            spend = on ? Localizer.Format("#CryoCooling_SpendOn", cost) : Localizer.Format("#CryoCooling_SpendOff", cost);
            boiloff = on
                ? Localizer.Format("#CryoCooling_WouldBoil", percentPerHour.ToString("0.####"), unitsPerHour.ToString("0.##"))
                : Localizer.Format("#CryoCooling_Boiling", unitsPerHour.ToString("0.##"), percentPerHour.ToString("0.####"));
        }

        /// <summary>Kerbalism, loaded vessel, every step (before this part's CryoTankKerbalismUpdater).</summary>
        public string ResourceUpdate(Dictionary<string, double> availableResources, List<KeyValuePair<string, double>> resourceChangeRequest)
        {
            try
            {
                if (TankAccess.Ready && vessel != null)
                    VesselGuard.For(vessel).StepLoaded(vessel, availableResources);
            }
            catch (Exception e)
            {
                Log.ErrorOnce("guard loaded " + e.GetType().Name, $"cooling guard failed (loaded vessel); this step's switching may be incomplete: {e}");
            }
            return Broker;
        }

        /// <summary>Kerbalism, unloaded vessel, every background step (before the CryoTankKerbalismUpdater).</summary>
        public static string BackgroundUpdate(Vessel v, ProtoPartSnapshot part_snapshot, ProtoPartModuleSnapshot module_snapshot,
            PartModule proto_part_module, Part proto_part, Dictionary<string, double> availableResources,
            List<KeyValuePair<string, double>> resourceChangeRequest, double elapsed_s)
        {
            try
            {
                if (TankAccess.Ready && v != null)
                    VesselGuard.For(v).StepBackground(v, availableResources, elapsed_s);
            }
            catch (Exception e)
            {
                Log.ErrorOnce("guard background " + e.GetType().Name, $"cooling guard failed (unloaded vessel); this step's switching may be incomplete: {e}");
            }
            return Broker;
        }

        /// <summary>Kerbalism's broker name for this module (no resources are requested; it only labels the call).</summary>
        private static string _broker;
        private static string Broker => _broker ?? (_broker = Localizer.Format("#CryoCooling_Broker"));
    }
}
