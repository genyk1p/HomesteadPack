using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// A hopper whose vessel is gone (recovered, destroyed, deleted in the tracking station) still holds its inputs in its depot:
    /// at each scene with real vessels (flight, space center, tracking station) the hoppers of the registry whose part is on no
    /// vessel are taken off and their inputs given back to the depot. This was done by the old colonies window (the original
    /// mod's ScenarioMonitor, which every scene had); the window moved to the new interface (roadmap item 36, step 7), the check
    /// moved here. Since then the inputs go back straight into the depot's streams (they went through NegotiateConsumer with
    /// negative amounts, which a depot in deficit refused — the hopper was taken off and its inputs stayed booked forever), and a
    /// hopper that fails is said and skipped, not the end of the check.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class MissingHoppers : MonoBehaviour
    {
        void Start()
        {
            var scene = HighLogic.LoadedScene;
            // the editor has no vessels in FlightGlobals: every hopper there would look missing (the original mod wiped the whole
            // list on each VAB/SPH visit, giving their resources back while the parts stayed connected)
            if (scene != GameScenes.FLIGHT && scene != GameScenes.SPACECENTER && scene != GameScenes.TRACKSTATION)
            {
                Destroy(this);
                return;
            }
            var scenario = FindObjectOfType<Homestead_ScenarioModule>();
            var registry = scenario?.ServiceManager?.GetService<IRegistryCollection>();
            if (registry == null)
            {
                Debug.LogError($"[Homestead] missing hoppers: no colonies registry in scene {scene} — hoppers of gone vessels are not checked");
                Destroy(this);
                return;
            }
            StartCoroutine(Check(registry));
        }

        IEnumerator Check(IRegistryCollection registry)
        {
            while (!registry.IsLoaded)
            {
                yield return null;
            }
            if (FlightGlobals.Vessels == null || FlightGlobals.Vessels.Count == 0)
            {
                Debug.Log("[Homestead] missing hoppers: skipped (scene " + HighLogic.LoadedScene + ", no vessel list).");
                yield break;
            }

            var hoppers = registry.GetHoppers();   // a copy: RemoveHopper does not change it
            if (hoppers.Count > 0)
            {
                var hopperIds = HopperIds();
                foreach (var hopper in hoppers)
                {
                    if (hopperIds.Contains(hopper.Id)) continue;
                    try
                    {
                        TakeOff(registry, hopper);
                    }
                    catch (Exception e)
                    {
                        // its recipe did not read (a broken save) or the like: the others are still checked
                        Debug.LogError($"[Homestead] missing hoppers: hopper {hopper.Id} of a gone vessel not taken off: {e}");
                    }
                }
            }
            Destroy(this);
        }

        /// <summary>A hopper whose vessel is gone: its inputs back into its depot's outgoing streams (not below 0: KSP.log says, the
        /// save's sums differ), then it leaves the registry.</summary>
        static void TakeOff(IRegistryCollection registry, HopperMetadata hopper)
        {
            var depot = hopper.Depot;
            string where = depot == null ? "no depot" : depot.Body + ":" + depot.Biome;
            Debug.LogWarning($"[Homestead] missing hoppers: hopper {hopper.Id} ({where}) is on no vessel: its inputs go back to the depot");
            var inputs = hopper.Recipe?.InputIngredients;
            if (depot == null || inputs == null)
                Debug.LogError($"[Homestead] missing hoppers: hopper {hopper.Id}: its depot or recipe is unknown — nothing given back");
            else
            {
                var streams = depot.GetResources();
                foreach (var input in inputs)
                {
                    var s = streams.FirstOrDefault(x => x.ResourceName == input.Key);
                    int had = s?.Outgoing ?? 0;
                    if (had < input.Value)
                        Debug.LogError($"[Homestead] missing hoppers: hopper {hopper.Id} ({where}): {input.Key} goes out {had} < its {input.Value} — the save's sums differ");
                    if (s != null) s.Outgoing = Math.Max(0, had - input.Value);
                }
            }
            registry.RemoveHopper(hopper.Id);
        }

        static List<string> HopperIds()
        {
            var hopperIds = new List<string>();
            foreach (var vessel in FlightGlobals.Vessels)
            {
                if (vessel.loaded)
                {
                    hopperIds.AddRange(vessel.FindPartModulesImplementing<Homestead_HopperModule>().Select(m => m.HopperId));
                    continue;
                }
                foreach (var part in vessel.protoVessel.protoPartSnapshots)
                {
                    foreach (var module in part.modules)
                    {
                        if (module.moduleName != "Homestead_HopperModule") continue;
                        var id = module.moduleValues.GetValue("HopperId") ?? string.Empty;
                        if (!string.IsNullOrEmpty(id))
                        {
                            hopperIds.Add(id);
                        }
                    }
                }
            }
            return hopperIds;
        }
    }
}
