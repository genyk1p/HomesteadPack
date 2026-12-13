using System;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The kerbals' hatch of the construction's own cabins — the brigade's module, the drones', the crane operator's cab (their model, the
    /// round containers', has no airlock): the stock EVA uses a trigger collider tagged «Airlock» — the kerbal comes out 0,18 m behind it,
    /// facing it, and boards when he touches it (FlightEVA.spawnEVA, KerbalEVA's trigger). A box on the side near the bottom,
    /// <see cref="Out"/> out of the hull, facing the axis, on the stock hatches' layer.
    /// </summary>
    internal static class PartHatch
    {
        /// <summary>The hatch's object at the part's origin (a thick wall moves it out: Radiation/HomesteadWall.MoveHatch). The name is
        /// of the first part that had it.</summary>
        internal const string Name = "HomesteadBrigadeAirlock";
        /// <summary>How far outside the hull the hatch stands, m. The kerbal comes out 0,18 m further, and his body is about
        /// 0,3 m thick: nearer, he overlaps the hull and is thrown off at metres a second when his second without collisions
        /// ends (seen in the game at 0,05 m; the Mk1-3 pod's hatch stands about 0,2 m out of its cone).</summary>
        const float Out = 0.35f;
        /// <summary>«Part Triggers» — the layer of the stock hatches (21 in KSP 1.12), if its name is not found.</summary>
        const int PartTriggersLayer = 21;

        /// <summary>Makes the hatch of <paramref name="part"/> — its prefab's only, while the game loads its parts (a call at another time
        /// does nothing): every copy of the part is cloned with it, and Part.Awake of the copy takes it as its airlock (the first
        /// collider tagged «Airlock»). <paramref name="height"/> — along the axis from the part's origin, <paramref name="radius"/> —
        /// the hull's, m.</summary>
        internal static void Add(Part part, float height, float radius)
        {
            if (HighLogic.LoadedScene != GameScenes.LOADING) return;
            try
            {
                if (part == null || part.transform.Find(Name) != null) return;
                var go = new GameObject(Name);
                go.transform.SetParent(part.transform, false);
                // on +Z: the surface-attach node is on −Z (a module mounted sideways would have its parent across the hatch, and
                // the stock EVA refuses an obstructed one); forward (−Z) into the part — the kerbal faces the hatch
                go.transform.localPosition = new Vector3(0, height, radius + Out);
                go.transform.localRotation = Quaternion.Euler(0, 180, 0);
                // the layer of the stock hatches (the Mk1-3 pod's airlock, read in the game): on the hull's layer the kerbal's
                // trigger never sees it and he cannot board
                int layer = LayerMask.NameToLayer("Part Triggers");
                go.layer = layer >= 0 ? layer : PartTriggersLayer;
                var box = go.AddComponent<BoxCollider>();
                box.isTrigger = true;
                // deep enough to reach back to the hull: a kerbal standing at the wall touches it and may board
                box.size = new Vector3(1.0f, 1.4f, 2 * Out + 0.2f);
                go.tag = "Airlock";
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] construction: {part?.partInfo?.name ?? part?.name}: the hatch not made — its kerbals cannot go out: {e}");
            }
        }
    }
}
