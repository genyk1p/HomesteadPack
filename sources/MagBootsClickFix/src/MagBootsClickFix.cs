using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MagBootsClickFix
{
    /// <summary>
    /// After a kerbal wore the magnetic boots of G3MagnetBoots (0.8.2) outside, a right click on a part opened no window, in flight and in
    /// the editors, and the editor's tools took no part, until the game was restarted; turning the camera helped at times.
    ///
    /// To look for a hull under the feet that mod keeps a sphere collider of its own, «G3MagBoots_SpherecastProbe»: it is moved to
    /// the kerbal and given to Physics.ComputePenetration. The object is made with HideFlags.HideAndDontSave, so it outlives every scene
    /// and stays where a search last found something near. In the first second after letting go of a ladder the radius is 10.25 m
    /// instead of 0.25, and a search with nothing near changes neither the place nor the radius: that is how a 20 m ball is left by
    /// the ship. It is a trigger, but the rays the game finds the part under the mouse with (Mouse.CheckHoveredPart,
    /// EditorLogic.pickPart) take triggers too: the ray ends on the sphere, which belongs to no part.
    ///
    /// The only method that uses the sphere is HullTargeting.ResolveSpherecastOrigin. A prefix and a postfix on it keep the collider on
    /// for the time of the method and off otherwise, so no ray can meet it and the boots reckon as before. Moving the sphere to another
    /// layer is not enough: on «Ignore Raycast» the right click works, but the offset, rotate and root tools of the editor ask for that
    /// layer on purpose (pickPart with the mask | 4). Nothing is written to a save.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class Loader : MonoBehaviour
    {
        private const string HarmonyId = "MagBootsClickFix";
        private const string Target = "G3MagnetBoots.HullTargeting.ResolveSpherecastOrigin";

        private static AccessTools.FieldRef<SphereCollider> probe;
        private static bool seen;

        private void Start()
        {
            var boots = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.assembly.GetName().Name == "G3MagnetBoots");
            if (boots == null)
            {
                Log.Info("G3MagnetBoots is not installed: nothing to patch");
                return;
            }
            try
            {
                Version version = boots.assembly.GetName().Version;
                Type targeting = boots.assembly.GetType("G3MagnetBoots.HullTargeting");
                var resolve = targeting == null ? null : AccessTools.DeclaredMethod(targeting, "ResolveSpherecastOrigin",
                    new[] { typeof(KerbalEVA), typeof(Vector3), typeof(float), typeof(int) });
                var field = targeting == null ? null : AccessTools.DeclaredField(targeting, "_probeSphere");
                if (resolve == null || field == null || !field.IsStatic || field.FieldType != typeof(SphereCollider))
                {
                    Log.Warning($"{Target} is not what it was in G3MagnetBoots 0.8.2 (installed {version}): nothing patched. " +
                                "The author may have fixed the clicks; if not, this mod needs an update.");
                    return;
                }
                probe = AccessTools.StaticFieldRefAccess<SphereCollider>(field);
                new Harmony(HarmonyId).Patch(resolve, prefix: new HarmonyMethod(typeof(Loader), nameof(Prefix)),
                    postfix: new HarmonyMethod(typeof(Loader), nameof(Postfix)));
                Log.Info($"patched {Target} (G3MagnetBoots {version}): its sphere is on only while it is used");
            }
            catch (Exception e)
            {
                Log.Error($"patching failed, G3MagnetBoots left as is: {e}");
            }
        }

        // Both run at every search for a hull (each physics step of a kerbal with the boots on). The sphere is made, switched on, by the
        // first search itself: there is none yet in the prefix then.
        private static void Prefix()
        {
            SphereCollider sphere = probe();
            if (sphere != null) sphere.enabled = true;
        }

        private static void Postfix()
        {
            SphereCollider sphere = probe();
            if (sphere == null) return;
            sphere.enabled = false;
            if (seen) return;
            seen = true;
            Log.Info($"{sphere.name} is made and switched off until the next search");
        }
    }
}
