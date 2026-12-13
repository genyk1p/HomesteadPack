using KSP.Localization;
using UnityEngine;

namespace KerbinNuclearBan
{
    /// <summary>
    /// Per loaded vessel: a vessel on the home body's surface with forbidden cargo cannot fire its engines or RCS.
    /// It stays locked ("grounded") while it is in the home atmosphere, so a bounce does not let it take off.
    /// A vessel that comes down onto the surface from above the home atmosphere with such cargo costs reputation once.
    /// The check is on the vessel itself, not on a launch button, so every way onto the pad is covered
    /// (stock launch, Kerbal Construction Time rollout, a vessel another mod builds or spawns).
    /// </summary>
    public class BanVesselModule : VesselModule
    {
        /// <summary>Has been on the home surface with forbidden cargo and has not left the atmosphere since.</summary>
        [KSPField(isPersistant = true)]
        public bool grounded;

        /// <summary>
        /// Has stood on the home surface (with or without cargo) and has not left the home atmosphere since. Only a vessel
        /// without it pays the landing penalty: a kerbal who took an item while on a ladder and let go, a plane from the
        /// runway, a piece that came off a vessel standing on Kerbin have not brought anything down. Not in 0.1.0 saves
        /// (false), which only means the 0.1.0 rule for a vessel flying in the home atmosphere at that moment.
        /// </summary>
        [KSPField(isPersistant = true)]
        public bool fromSurface;

        private const float ScanInterval = 0.5f;

        private Cargo _cargo = new Cargo();
        private float _nextScan;
        private bool _scanFailed;
        private Vessel.Situations _lastSituation;
        private bool _situationKnown;
        private bool _launchDialogShown;
        private float _nextLockMessage;

        public bool Locked { get; private set; }

        public override bool ShouldBeActive() => HighLogic.LoadedSceneIsFlight;

        public override void OnLoadVessel()
        {
            _situationKnown = false;
            _nextScan = 0f;
        }

        /// <summary>
        /// A vessel that split off another one (EVA, decoupling, a kerbal leaving an external seat, undocking, a part
        /// dropped by a kerbal in EVA construction) takes over where the other one stands: a piece of a vessel on the pad
        /// is no lighter on the ban than the rest of it. fromSurface only from the parent's own flag, not from "the parent
        /// stands now": a part with cargo broken off by a hard landing from orbit would otherwise skip the landing penalty
        /// (the parent is landed before its first tick on the surface, and the cargo is no longer on it).
        /// </summary>
        public void InheritFrom(Vessel parent)
        {
            BanVesselModule ban = parent.FindVesselModuleImplementing<BanVesselModule>();
            if (ban != null && ban.fromSurface)
                fromSurface = true;
            if (parent.LandedOrSplashed || ban != null && ban.grounded)
                grounded = true;
        }

        private void Scan()
        {
            _nextScan = Time.time + ScanInterval;
            try
            {
                _cargo = Cargo.Of(vessel.parts);
                _scanFailed = false;
            }
            catch (System.Exception e)
            {
                // Keep the last result: an unreadable item must not unlock the vessel. Logged once until a scan works.
                if (!_scanFailed)
                    Log.Error($"cargo scan failed on {vessel.vesselName}, keeping the last result: {e}");
                _scanFailed = true;
            }
        }

        private void FixedUpdate()
        {
            if (vessel == null || !vessel.loaded || !HighLogic.LoadedSceneIsFlight || vessel.packed && !vessel.LandedOrSplashed)
                return;
            CelestialBody home = FlightGlobals.GetHomeBody();
            if (home == null)
                return;

            if (Time.time >= _nextScan)
                Scan();

            Vessel.Situations situation = vessel.situation;
            if (!_situationKnown)
            {
                _lastSituation = situation;
                _situationKnown = true;
                // A part dropped in EVA construction is a new vessel made from a saved node (KerbalEVA construction:
                // DropAttachablePart -> Game.AddVessel); no split event names it. It came from the kerbal holding it.
                Vessel active = FlightGlobals.ActiveVessel;
                if (vessel.vesselType == VesselType.DroppedPart && !fromSurface && active != null && active != vessel && active.isEVA)
                    InheritFrom(active);
            }

            bool onHome = vessel.mainBody == home;
            bool onSurface = onHome && IsSurface(situation);
            bool inAtmosphere = onHome && home.atmosphere && vessel.altitude < home.atmosphereDepth;

            if (!onHome || !inAtmosphere && !onSurface)
            {
                fromSurface = false;
                grounded = false;
                Locked = false;
                _lastSituation = situation;
                return;
            }

            bool cameDown = onSurface && !fromSurface && IsFlight(_lastSituation);
            if (cameDown)
                Scan();   // what is aboard now: a tank that blew up on touchdown paid the crash penalty already
            if (onSurface)
                fromSurface = true;

            if (!_cargo.Any)
            {
                grounded = false;
                Locked = false;
                _lastSituation = situation;
                return;
            }

            if (onSurface)
            {
                // Before the penalty: should it throw after taking reputation, the next tick must not take it again.
                grounded = true;
                _lastSituation = situation;
                if (cameDown)
                    Penalties.Landing(vessel, _cargo);
            }

            Locked = _cargo.BlocksLaunch && (onSurface || grounded);
            if (Locked)
                Enforce();

            // Not for a kerbal on EVA with an item: the window (engines, RCS, transfer the cargo) does not fit a kerbal.
            if (Locked && situation == Vessel.Situations.PRELAUNCH && !_launchDialogShown && vessel == FlightGlobals.ActiveVessel && !vessel.isEVA)
            {
                _launchDialogShown = true;
                ShowLaunchDialog();
            }
            _lastSituation = situation;
        }

        private static bool IsSurface(Vessel.Situations s) =>
            s == Vessel.Situations.LANDED || s == Vessel.Situations.SPLASHED || s == Vessel.Situations.PRELAUNCH;

        private static bool IsFlight(Vessel.Situations s) =>
            s == Vessel.Situations.FLYING || s == Vessel.Situations.SUB_ORBITAL ||
            s == Vessel.Situations.ORBITING || s == Vessel.Situations.ESCAPING;

        /// <summary>Engines that got lit anyway (action groups, other mods) are shut down; RCS is switched off.</summary>
        private void Enforce()
        {
            bool stopped = false;
            foreach (Part part in vessel.parts)
                foreach (PartModule m in part.Modules)
                {
                    if (m is ModuleEngines engine && engine.EngineIgnited)
                    {
                        engine.Shutdown();
                        stopped = true;
                    }
                    else if (m is ModuleRCS rcs && rcs.rcsEnabled)
                    {
                        rcs.rcsEnabled = false;
                        stopped = true;
                    }
                }
            if (stopped)
                ShowLockMessage();
        }

        public void ShowLockMessage()
        {
            if (Time.time < _nextLockMessage)
                return;
            _nextLockMessage = Time.time + 5f;
            ScreenMessages.PostScreenMessage(Localizer.Format("#KerbinNuclearBan_EnginesLocked", vessel.GetDisplayName()),
                5f, ScreenMessageStyle.UPPER_CENTER);
        }

        private void ShowLaunchDialog()
        {
            Vessel v = vessel;
            var dialog = new MultiOptionDialog(
                "KerbinNuclearBanLaunch",
                Localizer.Format("#KerbinNuclearBan_LaunchText", v.GetDisplayName(), _cargo.Blocking().Describe(8)),
                Localizer.Format("#KerbinNuclearBan_LaunchTitle"),
                HighLogic.UISkin,
                new DialogGUIButton(Localizer.Format("#KerbinNuclearBan_Recover"), () =>
                {
                    if (v != null && v.IsRecoverable)
                        GameEvents.OnVesselRecoveryRequested.Fire(v);
                }),
                new DialogGUIButton(Localizer.Format("#KerbinNuclearBan_Stay"), () => { }));
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), dialog, false, HighLogic.UISkin);
            Log.Info($"launch blocked: {v.vesselName}\n{_cargo.Describe(20)}");
        }
    }
}
