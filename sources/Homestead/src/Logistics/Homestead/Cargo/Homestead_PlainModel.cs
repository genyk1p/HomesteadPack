using System.Collections.Generic;
using UnityEngine;

namespace Homestead.Cargo
{
    /// <summary>
    /// What the game's loader leaves out of a part with a plain text model, a .dae (the module cargo frames,
    /// GameData/Homestead/Models/ModuleFrame, written by tools/gen_construction.py; the other parts have .mu models): a convex collider on
    /// every mesh, a material of a KSP shader (the loader's grey "Diffuse" takes no part highlight), and an object at the
    /// part's origin holding the model, which a length variant of B9PartSwitch scales (TRANSFORM) — the model itself has its
    /// pivot at its lowest point. Done once, on the prefab while the part compiles, before the game takes the part's
    /// collider, icon and drag cubes; every copy of the part is a clone of the prefab and has them.
    /// </summary>
    public class Homestead_PlainModel : PartModule
    {
        /// <summary>Name of the object at the part's origin holding the model; B9PartSwitch's TRANSFORM finds it by name.</summary>
        [KSPField]
        public string pivotName = "HomesteadModelPivot";

        /// <summary>Colour of the model, "r, g, b" from 0 to 1.</summary>
        [KSPField]
        public string color = "0.8, 0.8, 0.78";

        private const string Tag = "[Homestead] plain model";

        /// <summary>One material per colour, shared by every part of that colour.</summary>
        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            // A craft, a save, a part made in flight: the copy is a clone of the prefab and already has it all
            if (part.partInfo != null)
                return;
            Build();
        }

        private void Build()
        {
            Transform model = part.transform.Find("model");
            if (model == null)
            {
                Debug.LogError($"{Tag} {part.name}: no 'model' object — no collider, the part falls through the ground");
                return;
            }
            if (model.Find(pivotName) != null)
                return;
            MeshFilter[] filters = model.GetComponentsInChildren<MeshFilter>(true);
            if (filters.Length == 0)
            {
                Debug.LogError($"{Tag} {part.name}: no mesh in the model — no collider, the part falls through the ground");
                return;
            }

            // The objects the MODEL nodes made go under the pivot as they stand (same place, same scale)
            var pivot = new GameObject(pivotName) { layer = filters[0].gameObject.layer };
            pivot.transform.SetParent(model, false);
            var made = new List<Transform>();
            foreach (Transform child in model)
                if (child != pivot.transform)
                    made.Add(child);
            foreach (Transform child in made)
                child.SetParent(pivot.transform, true);

            Material material = MaterialOf(color);
            int colliders = 0;
            foreach (MeshFilter filter in filters)
            {
                if (filter.sharedMesh == null)
                    continue;
                if (filter.GetComponent<Collider>() == null)
                {
                    var collider = filter.gameObject.AddComponent<MeshCollider>();
                    collider.sharedMesh = filter.sharedMesh;
                    collider.convex = true;
                }
                colliders++;
                var renderer = filter.GetComponent<MeshRenderer>();
                if (renderer != null && material != null)
                    renderer.sharedMaterial = material;
            }
            if (colliders == 0)
                Debug.LogError($"{Tag} {part.name}: every mesh of the model is empty — no collider, the part falls through the ground");
        }

        /// <summary>Part names already reported by <see cref="OnStart"/>: one line a part, not one a copy.</summary>
        private static readonly HashSet<string> Reported = new HashSet<string>();

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            // The prefab's work, seen from a copy: the work may have been skipped without a word (a loader that no longer
            // compiles the prefab with partInfo unset, an exception half way), and then the part has no collider
            // anywhere under «model»: another module may put an object of its own between them (as Radiation/HomesteadWall does)
            Transform pivot = part.FindModelTransform(pivotName);
            if (pivot != null && pivot.GetComponentInChildren<Collider>(true) != null)
                return;
            string name = part.partInfo != null ? part.partInfo.name : part.name;
            if (Reported.Add(name))
                Debug.LogError($"{Tag} {name}: no '{pivotName}' with a collider under 'model' — the prefab was not prepared, the part " +
                               "falls through the ground and its length variants do not scale");
        }

        private static Material MaterialOf(string rgb)
        {
            if (Materials.TryGetValue(rgb, out Material known))
                return known;
            Shader shader = Shader.Find("KSP/Specular");
            if (shader == null)
                shader = Shader.Find("KSP/Diffuse");
            if (shader == null)
            {
                Debug.LogError($"{Tag}: no KSP shader found — the model keeps the loader's material");
                return null;
            }
            var material = new Material(shader) { name = "HomesteadPlainModel", color = ConfigNode.ParseColor(rgb) };
            // Without a texture the KSP shaders take their default "gray" one: the colour would show at half
            if (material.HasProperty("_MainTex"))
                material.SetTexture("_MainTex", Texture2D.whiteTexture);
            if (material.HasProperty("_SpecColor"))
                material.SetColor("_SpecColor", new Color(0.3f, 0.3f, 0.3f));
            if (material.HasProperty("_Shininess"))
                material.SetFloat("_Shininess", 0.3f);
            Materials[rgb] = material;
            return material;
        }
    }
}
