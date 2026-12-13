using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KerbinNuclearBan
{
    /// <summary>
    /// Reads the settings and installs the hooks once, at the main menu:
    /// - ModuleEngines.Activate: a locked vessel's engines do not light (staging, action groups, the part menu).
    /// - Part.explode: a part with forbidden cargo blowing up in the home atmosphere or on its surface
    ///   (impact, overheating, burning up on entry) is a crash.
    /// - onVesselWillDestroy: a vessel on rails destroyed in the home atmosphere (in any scene) is a crash too.
    /// - vessel splits (EVA, decoupling, undocking): the new vessel takes over the old one's place on the ban.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class Loader : MonoBehaviour
    {
        private const string HarmonyId = "KerbinNuclearBan";

        /// <summary>Vessels the player asked to recover: their removal is not a crash.</summary>
        private static readonly HashSet<Guid> Recovering = new HashSet<Guid>();

        private void Start()
        {
            DontDestroyOnLoad(this);
            Settings.Load();
            try
            {
                var harmony = new Harmony(HarmonyId);
                harmony.Patch(AccessTools.Method(typeof(ModuleEngines), nameof(ModuleEngines.Activate)),
                    prefix: new HarmonyMethod(typeof(Loader), nameof(ActivatePrefix)));
                harmony.Patch(AccessTools.Method(typeof(Part), nameof(Part.explode), new[] { typeof(float) }),
                    prefix: new HarmonyMethod(typeof(Loader), nameof(ExplodePrefix)));
                Log.Info("patched ModuleEngines.Activate and Part.explode");
            }
            catch (Exception e)
            {
                Log.Error($"patching failed: {e}");
            }
            // Instance methods only: EventData.Add throws on a static method (it reads the delegate's target). In 0.1.0
            // OnRecoveryRequested and OnVesselWillDestroy were static; the first Add threw, so none of 0.1.0's three
            // subscriptions happened.
            GameEvents.OnVesselRecoveryRequested.Add(OnRecoveryRequested);
            GameEvents.onVesselWillDestroy.Add(OnVesselWillDestroy);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
            GameEvents.onLevelWasLoaded.Add(OnSceneLoaded);
            GameEvents.onCrewOnEva.Add(OnCrewOnEva);
            GameEvents.onPartDeCoupleNewVesselComplete.Add(OnSplit);
            GameEvents.onVesselsUndocking.Add(OnSplit);
        }

        /// <summary>
        /// A kerbal stepping out of a hatch is spawned a little above the ground and falls: without this the new EVA
        /// vessel would see "flight, then surface" and pay the landing penalty for the items it carries.
        /// </summary>
        private void OnCrewOnEva(GameEvents.FromToAction<Part, Part> action) =>
            OnSplit(action.from == null ? null : action.from.vessel, action.to == null ? null : action.to.vessel);

        /// <summary>
        /// A new vessel split off another one: decoupling (also a kerbal leaving an external seat, Part.decouple),
        /// undocking, EVA. See BanVesselModule.InheritFrom.
        /// </summary>
        private void OnSplit(Vessel from, Vessel to)
        {
            try
            {
                BanVesselModule ban = ModuleOf(to);
                if (from != null && ban != null && from != to)
                    ban.InheritFrom(from);
            }
            catch (Exception e)
            {
                Log.Error($"split check failed: {e}");
            }
        }

        /// <summary>
        /// From a scene change request until the next scene is loaded. Parts torn down with the old flight scene can
        /// collide and explode: seen 2026-11-10 when a vessel was launched from flight (kRPC, FLIGHT -> FLIGHT) while a
        /// vessel with forbidden cargo stood on the pad; the container exploded right after "Scene Change" and cost
        /// reputation. That is no crash.
        /// </summary>
        private static bool _sceneChanging;

        private void OnSceneLoadRequested(GameScenes scene)
        {
            Recovering.Clear();
            _sceneChanging = true;
            // The disaster in progress (Penalties.LastCrash) is kept: debris of a breakup still falling when the player
            // leaves for the space center dies on rails there and must not pay again. A save loaded from before the
            // disaster starts a new one anyway (Penalties.Recent wants now >= last).
        }

        // Not "OnLevelWasLoaded": Unity treats a method of that name as its own (obsolete) message and logs a script error.
        private void OnSceneLoaded(GameScenes scene) => _sceneChanging = false;

        private static BanVesselModule ModuleOf(Vessel v) => v == null ? null : v.FindVesselModuleImplementing<BanVesselModule>();

        private static bool ActivatePrefix(ModuleEngines __instance)
        {
            try
            {
                BanVesselModule ban = ModuleOf(__instance.vessel);
                if (ban == null || !ban.Locked)
                    return true;
                ban.ShowLockMessage();
                return false;
            }
            catch (Exception e)
            {
                Log.Error($"Activate check failed: {e}");
                return true;
            }
        }

        private static void ExplodePrefix(Part __instance)
        {
            try
            {
                if (__instance == null || __instance.State == PartStates.DEAD || !HighLogic.LoadedSceneIsFlight || _sceneChanging)
                    return;
                Vessel v = __instance.vessel;
                if (!InHomeAir(v))
                    return;
                Cargo cargo = Cargo.Of(__instance);
                if (cargo.Any)
                    Penalties.Crash(v.GetDisplayName(), cargo);
            }
            catch (Exception e)
            {
                Log.Error($"explosion check failed: {e}");
            }
        }

        private void OnRecoveryRequested(Vessel v)
        {
            if (v != null)
                Recovering.Add(v.id);
        }

        /// <summary>
        /// Vessel.Die: in any scene (Vessel.CheckKill runs in the space center and the tracking station too: on rails in
        /// air above 1 kPa, or through the terrain). The tracking station's Terminate and Recover do not call Die.
        /// </summary>
        private void OnVesselWillDestroy(Vessel v)
        {
            try
            {
                // A loaded vessel off rails is covered part by part in ExplodePrefix. A loaded one on rails (left 10-15 km
                // behind, between the pack and unload ranges) is killed by CheckKill without exploding.
                if (v == null || v.loaded && !v.packed || Recovering.Contains(v.id))
                    return;
                // Not by situation: an unloaded vessel's situation follows its orbit, a hyperbolic entry stays ESCAPING.
                if (v.LandedOrSplashed || !InHomeAir(v))
                    return;
                Cargo cargo = v.loaded ? Cargo.Of(v.parts) : Cargo.Of(v.protoVessel);
                if (cargo.Any)
                    Penalties.Crash(v.GetDisplayName(), cargo);
            }
            catch (Exception e)
            {
                Log.Error($"vessel removal check failed: {e}");
            }
        }

        /// <summary>In the home body's atmosphere or on its surface.</summary>
        private static bool InHomeAir(Vessel v)
        {
            CelestialBody home = FlightGlobals.GetHomeBody();
            if (v == null || home == null || v.mainBody != home)
                return false;
            return v.LandedOrSplashed || home.atmosphere && v.altitude < home.atmosphereDepth;
        }
    }
}
