using System;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The kerbals' hatch of the construction's own cabins — the brigade's module, the drones', the crane operator's cab (their models,
    /// Models/Craft, have the door drawn on +Z and no airlock): the stock EVA uses a trigger collider tagged «Airlock» — the kerbal comes out
    /// 0,18 m behind it, facing it, and boards when he touches it (FlightEVA.spawnEVA, KerbalEVA's trigger). A box on the side near the
    /// bottom, <see cref="Out"/> out of the hull, facing the axis, on the stock hatches' layer. At it — a rail, a trigger tagged «Ladder», as
    /// the stock pods have: the kerbal who comes out takes hold of it at once. Without it he fell from the door: 0,65 m on Kerbin is 3,5 m/s,
    /// and from there on he falls over and lies for seconds.
    /// <para>
    /// To try a hatch: FlightEVA.spawnEVA must be called from Update, as the game's own buttons do. From a physics step (every call of the
    /// MCP server is one) the kerbal's body and his ragdoll collide with each other before KerbalEVA starts, and he flies off at up to
    /// 25 m/s from any hatch, the Mk1-3 pod's too (todo/cabin-hatch-kick.md).
    /// </para>
    /// </summary>
    internal static class PartHatch
    {
        /// <summary>The hatch's object at the part's origin (a thick wall moves it out with its rail: Radiation/HomesteadWall.MoveHatch). The
        /// name is of the first part that had it.</summary>
        internal const string Name = "HomesteadBrigadeAirlock";
        /// <summary>How far outside the hull the hatch stands, m. The kerbal comes out 0,18 m further and then hangs on the rail with his middle
        /// in the hatch's plane; his helmet reaches about 0,3 m forward.</summary>
        const float Out = 0.35f;
        /// <summary>
        /// The rail's lower and upper ends from the hatch's middle, m. The kerbal comes out with his middle at the hatch's and slides down by s
        /// while he takes hold: 0,2 m on Kerbin, 0,16 on Laythe, 0,03 on the Mun, 0,35 on Eve. Two things of his matter on the triggers' layer:
        /// <para>— the ladder feelers, 0,15–0,25 m over and under his middle. Both must touch the rail, or he hangs at «the ladder's end», where
        /// the game does not offer to board till he climbs a little: the lower end under −0,15 − s (Eve is left out);</para>
        /// <para>— a ball of 0,2 m on his chest that finds ladders, up to 0,26 m over his middle. It must not touch the rail as he stands on the
        /// ground by a brigade's module, his middle 0,65 m under the hatch's: with a ladder at hand the game offers to grab it, not to board.
        /// (By the operator's cab standing on the ground itself, its hatch 0,68 m up, it does: grab first, then board, as at the stock pods.)</para>
        /// </summary>
        const float RailFrom = -0.36f, RailTo = 0.6f;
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
                // deep enough to reach back to the hull: a kerbal standing at the wall touches it
                var hatch = Trigger(part.transform, Name, "Airlock", new Vector3(1.0f, 1.4f, 2 * Out + 0.2f));
                // on +Z: the surface-attach node is on −Z (a module mounted sideways would have its parent across the hatch, and
                // the stock EVA refuses an obstructed one); forward (−Z) into the part — the kerbal faces the hatch
                hatch.localPosition = new Vector3(0, height, radius + Out);
                hatch.localRotation = Quaternion.Euler(0, 180, 0);
                // its axes are the hatch's: the kerbal on it faces the part, head up
                var rail = Trigger(hatch, "HomesteadHatchRail", "Ladder", new Vector3(0.2f, RailTo - RailFrom, 0.3f));
                rail.localPosition = new Vector3(0, (RailFrom + RailTo) / 2, 0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] construction: {part?.partInfo?.name ?? part?.name}: the hatch not made — its kerbals cannot go out: {e}");
            }
        }

        /// <summary>A box the kerbal's triggers see: on the layer of the stock hatches and ladders (the Mk1-3 pod's, read in the game) — on the
        /// hull's layer they never meet it.</summary>
        static Transform Trigger(Transform parent, string name, string tag, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            int layer = LayerMask.NameToLayer("Part Triggers");
            go.layer = layer >= 0 ? layer : PartTriggersLayer;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            go.tag = tag;
            return go.transform;
        }
    }
}
