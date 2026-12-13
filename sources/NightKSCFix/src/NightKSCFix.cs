using System;
using HarmonyLib;
using UnityEngine;

namespace NightKSCFix
{
    /// <summary>
    /// At night the space center went black — the ground and the buildings with their lit windows, while the sky, the sea, the palms and
    /// the lamps stayed — after a flight low over the Mun or Minmus, until the game or the tracking station was loaded anew.
    ///
    /// The cause is the stock's PQS (the detailed surface of a body). Entering the space center, a flight or an editor, the game resets the
    /// spheres of the bodies it is not starting (PSystemSetup.SetPQSActive / SetPQSInactive): ResetSphere destroys the quads and clears
    /// isAlive and isStarted but not isActive, so the moon flown over stays «active» with nothing to show. The tracking station starts
    /// the spheres anew (StartSphere clears the flag) — that is why a visit there brought the space center back. In pure stock the
    /// waiting ResetAndWaitCoroutine would start them at the next scene change of any kind; with Kopernicus (it delays the coroutine
    /// until the switch is over) and KSP Community Fixes (its StopCoroutine really stops it) the next ResetSphere kills it first, so the
    /// flag outlived several flights. Environmental
    /// Visual Enhancements draws the eclipse shadow of every body whose sphere is active (CelestialShadows.LocalShadowComponent), over
    /// the whole screen; Kerbin is a caster for the Mun and Minmus, and at night the space center is in Kerbin's shadow — pure black
    /// (todo/black-ksc-repro-tz.md). Kopernicus by the same flag never unloads the moon's textures.
    ///
    /// A postfix on PQS.ResetSphere clears the flag: a sphere that is not alive is not active. The game does the same itself when it
    /// starts the sphere again (StartSphere). Nothing is written to a save.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class Loader : MonoBehaviour
    {
        private const string HarmonyId = "NightKSCFix";

        private void Start()
        {
            try
            {
                var target = AccessTools.Method(typeof(PQS), nameof(PQS.ResetSphere));
                if (target == null)
                {
                    Log.Warning("PQS.ResetSphere not found: nothing patched.");
                    return;
                }
                new Harmony(HarmonyId).Patch(target, postfix: new HarmonyMethod(typeof(Loader), nameof(Postfix)));
                Log.Info("patched PQS.ResetSphere: a reset sphere is not left active");
            }
            catch (Exception e)
            {
                Log.Error($"patching failed, the game left as is: {e}");
            }
        }

        private static void Postfix(PQS __instance)
        {
            if (!__instance.isActive || __instance.isAlive) return;
            __instance.isActive = false;
            Log.Info($"{__instance.name}: reset while active, cleared");
        }
    }
}
