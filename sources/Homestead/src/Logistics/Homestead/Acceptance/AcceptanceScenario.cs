using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Acceptance.Core;
using UnityEngine;

namespace Homestead.Acceptance
{
    /// <summary>
    /// The acceptance of ships in the save and in the game's events (todo/accept-tz.md, Д8-1): SCENARIO AcceptanceScenario { MEASURE {…} }.
    /// MEASURE is there only in a game saved while a ship was being measured: the way back of its tanks (RollbackRecord). Whatever
    /// scene such a game opens in, and whatever the switch says, the tanks are put right at once — in the game's snapshots as they
    /// are loaded, and in the live ship in the first frame it is there (Cr2-2: the pause menu saves before it leaves the scene; a
    /// ship recovered from the space center would be paid for what the mod had put in its tanks).
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.EDITOR)]
    public class AcceptanceScenario : ScenarioModule
    {
        const string Node = "MEASURE", BookedNode = "BOOKED";
        const float Patience = 30;   // real seconds to wait for the ship to be live after a load

        RollbackRecord pending;
        /// <summary>The booking of a measurement (or of its result, not taken yet) of the loaded game: given back to its node once the
        /// nodes are read.</summary>
        readonly Dictionary<string, int> booking = new Dictionary<string, int>(StringComparer.Ordinal);
        string bookingBody, bookingBiome;
        float pendingSince;

        static AcceptanceScenario instance;

        /// <summary>The way back of a ship whose tanks were not all given back: tried again, and saved with the game.</summary>
        internal static void Keep(RollbackRecord way)
        {
            if (way == null || instance == null) return;
            instance.pending = way;
            instance.pendingSince = Time.realtimeSinceStartup;
        }

        public override void OnAwake()
        {
            base.OnAwake();
            instance = this;
            AcceptanceRun.DropStale();
            GameEvents.onTimeWarpRateChanged.Add(OnRate);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLeaving);
            GameEvents.onVesselChange.Add(OnVesselChange);
            GameEvents.OnVesselRecoveryRequested.Add(OnRecovery);
            GameEvents.OnGameSettingsApplied.Add(OnSettings);
            GameEvents.onVesselWasModified.Add(OnModified);
            GameEvents.onVesselDestroy.Add(OnGone);
            // a lock that outlived its scene (an error on the way) would leave the player without controls
            InputLockManager.RemoveControlLock("HomesteadAcceptance");
        }

        void OnDestroy()
        {
            GameEvents.onTimeWarpRateChanged.Remove(OnRate);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLeaving);
            GameEvents.onVesselChange.Remove(OnVesselChange);
            GameEvents.OnVesselRecoveryRequested.Remove(OnRecovery);
            GameEvents.OnGameSettingsApplied.Remove(OnSettings);
            GameEvents.onVesselWasModified.Remove(OnModified);
            GameEvents.onVesselDestroy.Remove(OnGone);
            if (instance == this) instance = null;
        }

        // instance handlers: a static one breaks EventData.Add (memory reference_ksp_gameevents_instance)
        void OnRate() => AcceptanceRun.OnWarp();

        void OnVesselChange(Vessel v)
        {
            if (AcceptanceRun.Current != null && v != AcceptanceRun.Ship) AcceptanceRun.End(MeasureFail.OtherVessel);
        }

        void OnRecovery(Vessel v)
        {
            if (AcceptanceRun.Current != null && v == AcceptanceRun.Ship) AcceptanceRun.End(MeasureFail.Recovered);
        }

        /// <summary>Docked, undocked, a part gone: the step would see it too, but the tanks go back at once.</summary>
        void OnModified(Vessel v)
        {
            if (AcceptanceRun.Swapped && v == AcceptanceRun.Ship) AcceptanceRun.End(MeasureFail.Parts);
        }

        void OnGone(Vessel v)
        {
            if (AcceptanceRun.Current != null && v == AcceptanceRun.Ship && !HighLogic.LoadedSceneIsEditor) AcceptanceRun.End(MeasureFail.Parts);
        }

        void OnSettings()
        {
            if (!Bases.BasesOptions.AcceptanceOn && AcceptanceRun.Current != null) AcceptanceRun.End(MeasureFail.SwitchedOff);
        }

        /// <summary>The scene goes (the pause menu, the recovery, a quickload): the live tanks and the game's snapshot of the ship —
        /// the next scene starts from it, taken before this event.</summary>
        void OnSceneLeaving(GameScenes to)
        {
            try
            {
                if (!AcceptanceRun.Swapped) return;
                var way = AcceptanceRun.Way();
                int found = way.ApplyProto(Snapshots(way.Vessel));
                Debug.Log($"[Homestead] acceptance: the scene goes in the middle of a measurement — {found} tanks of {way.Name} put right in the game's snapshot");
            }
            catch (Exception e)
            {
                // the save's own record (MEASURE) puts them right in the next scene
                Debug.LogError($"[Homestead] acceptance: the scene goes in the middle of a measurement, its snapshot NOT put right: {e}");
            }
            finally
            {
                AcceptanceRun.End(MeasureFail.SceneLeft);
            }
        }

        void Update()
        {
            AcceptanceRun.Frame();
            if (pending != null) PutRight();
            if (booking.Count > 0 && Routes.Fleets.Registry?.IsLoaded == true) ShipJoining.Release(bookingBody, bookingBiome, booking);
        }

        // ------------------------------------------------------------------ the save

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            try
            {
                var way = AcceptanceRun.Swapped ? AcceptanceRun.Way() : pending;
                way?.Save(node.AddNode(Node));
                bool mine = AcceptanceRun.Booked.Count > 0;
                var held = mine ? AcceptanceRun.Booked : booking;
                if (held.Count == 0) return;
                var b = node.AddNode(BookedNode);
                b.AddValue("body", mine ? AcceptanceRun.BookedBody : bookingBody);
                b.AddValue("biome", mine ? AcceptanceRun.BookedBiome : bookingBiome);
                foreach (var x in held) b.AddValue("steps", x.Key + " " + x.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] acceptance: the way back of the ship under measurement NOT saved: {e}");
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            Homestead.Saves.ConfigSaveNode.Convert(node, "acceptance", Homestead.Saves.Core.HydrazineSave.Booked);
            pending = null;
            booking.Clear();
            var b = node.GetNode(BookedNode);
            if (b != null)
                try
                {
                    bookingBody = b.GetValue("body");
                    bookingBiome = b.GetValue("biome");
                    foreach (var line in b.GetValues("steps"))
                    {
                        int at = line.LastIndexOf(' ');
                        booking[line.Substring(0, at)] = int.Parse(line.Substring(at + 1), System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] acceptance: the booking of a measurement not read — it stays in its node: {e}\n{b}");
                }
            var n = node.GetNode(Node);
            if (n == null) return;
            try
            {
                pending = RollbackRecord.Load(n);
                pendingSince = Time.realtimeSinceStartup;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] acceptance: the way back of a ship under measurement not read — its tanks stay as they were saved: {e}\n{n}");
                Messenger.DisplayMessage(AcceptanceRun.L("NotBack", n.GetValue("name") ?? "?"));
                return;
            }
            try
            {
                int found = pending.ApplyProto(Snapshots(pending.Vessel));
                Debug.Log($"[Homestead] acceptance: the game was saved while {pending.Name} was measured — {found} tanks put right in its snapshot");
            }
            catch (Exception e)
            {
                // still pending: the live ship is tried in the first frames
                Debug.LogError($"[Homestead] acceptance: the tanks of {pending.Name} NOT put right in the snapshot: {e}");
            }
        }

        static List<ProtoVessel> Snapshots(Guid vessel)
        {
            var list = new List<ProtoVessel>();
            var saved = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (saved != null) list.AddRange(saved.Where(p => p != null && p.vesselID == vessel));
            return list;
        }

        /// <summary>The ship of the loaded game: live parts once it is loaded, its snapshot where it is not. Then nothing is pending.</summary>
        void PutRight()
        {
            var v = HighLogic.LoadedSceneIsEditor || FlightGlobals.fetch == null ? null
                : FlightGlobals.Vessels.FirstOrDefault(x => x != null && x.id == pending.Vessel);
            if (v == null || HighLogic.LoadedSceneIsFlight && v.loaded && v.parts.Count == 0)
            {
                if (Time.realtimeSinceStartup - pendingSince <= Patience) return;
                // no such ship in this scene (the editor has none): its snapshot was put right as it was loaded
                Debug.LogWarning($"[Homestead] acceptance: {pending.Name} is not in this scene — only its snapshot was put right");
                pending = null;
                return;
            }
            var way = pending;
            pending = null;   // once: an error must not come again every frame
            int found = 0;
            try
            {
                found = v.loaded ? way.ApplyLive(v.parts) : way.ApplyProto(new[] { v.protoVessel });
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] acceptance: {way.Name} after the load: {e}");
            }
            Debug.Log($"[Homestead] acceptance: {way.Name} after the load: {found} {(v.loaded ? "live" : "unloaded")} tanks as before the measurement");
            Messenger.DisplayMessage(found > 0 ? AcceptanceRun.L("Ended", AcceptanceRun.L("Why_Loaded", "")) : AcceptanceRun.L("NotBack", way.Name));
        }
    }

    /// <summary>Patches once all mods are loaded (Kerbalism's types are there by the main menu).</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class AcceptanceStart : MonoBehaviour
    {
        void Awake()
        {
            KerbalismSide.Patch();
            Destroy(this);
        }
    }
}
