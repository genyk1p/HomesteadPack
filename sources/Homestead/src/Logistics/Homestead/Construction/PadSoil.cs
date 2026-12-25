using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// How the soil of a landing pad is seen: the ramps round a hard one (<see cref="SitePads"/>), the whole of it under one being built
    /// (<see cref="SitePadWorks"/>). The shape is the hard body's own (PadShape.Body), of the colour of the ground round it. Only a look.
    /// </summary>
    internal static class PadSoil
    {
        /// <summary>The picture of the soil is so wide, m, of so many points.</summary>
        const float GrainM = 6;
        const int GrainPoints = 256;

        /// <summary>The terrain draws its colour about twice as light as a part does (compared by eye at the Mun, 2026-12-23).</summary>
        const float Light = 1.9f;

        /// <summary>One for the game: it is the same for all.</summary>
        static Texture2D _grain;

        /// <summary>The body of soil <paramref name="deepM"/> high, its level top at the origin, the picture in metres: the ramps;
        /// <paramref name="square"/> — the top too. Goes with <see cref="Object"/>; who made it destroys it.</summary>
        internal static Mesh Shape(double deepM, double rampRun, bool square)
        {
            var points = PadShape.Body(deepM, rampRun).Select(p => new Vector3((float)p.E, (float)p.Up, (float)p.N)).ToList();
            const int arc = PadShape.ArcPoints;
            var v = new List<Vector3>();
            var faces = new List<int>();
            void Face(params Vector3[] c)
            {
                int at = v.Count;
                v.AddRange(c);
                for (int i = 1; i < c.Length - 1; i++) faces.AddRange(new[] { at, at + i, at + i + 1 });
            }
            for (int c = 0; c < 4; c++)
            {
                int next = (c + 1) % 4, foot = 4 + c * arc;
                Face(points[c], points[next], points[4 + next * arc], points[foot + arc - 1]);
                for (int i = 0; i < arc - 1; i++) Face(points[c], points[foot + i + 1], points[foot + i]);
            }
            if (square) Face(points[0], points[3], points[2], points[1]);
            var mesh = new Mesh { name = "HomesteadPadSoil" };
            mesh.SetVertices(v);
            mesh.SetTriangles(faces, 0);
            mesh.SetUVs(0, v.Select(p => new Vector2(p.x, p.z) / GrainM).ToList());
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>An empty object for a <see cref="Shape"/> under <paramref name="parent"/>.</summary>
        internal static GameObject Object(Transform parent, Material stuff)
        {
            var go = new GameObject("soil") { layer = PadGround.Layer };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = stuff;
            return go;
        }

        /// <summary>The soil of a pad, grey until the colour of the ground round it is read (<see cref="Colour"/>): each pad has its own.</summary>
        internal static Material Stuff()
        {
            if (_grain == null) _grain = Grain();
            var m = SitePlanes.Concrete(Color.white);
            m.name = "HomesteadSoil";
            m.mainTexture = _grain;
            if (m.HasProperty("_SpecColor")) m.SetColor("_SpecColor", Color.black);
            m.color = new Color(0.45f, 0.44f, 0.43f) * Light;
            return m;
        }

        /// <summary>The colour of the drawn ground beside the pad given to its soil; false — it is not drawn there yet.</summary>
        internal static bool Colour(Material soil, CelestialBody b, double lat, double lon, double about)
        {
            if (!(PadGround.ColourAt(b, lat, lon, about) is Color ground)) return false;
            soil.color = ground * Light;
            return true;
        }

        /// <summary>Grains and lumps, light grey, without a seam.</summary>
        static Texture2D Grain()
        {
            var t = new Texture2D(GrainPoints, GrainPoints, TextureFormat.RGB24, true) { name = "HomesteadSoil", wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            var random = new System.Random(7);
            var colours = new Color[GrainPoints * GrainPoints];
            var sums = new float[colours.Length];
            float all = 0;
            for (int cells = 8, k = 0; k < 5; cells *= 2, k++)
            {
                float weight = k == 4 ? 0.9f : 1f / (k + 1.5f);
                all += weight;
                var net = Enumerable.Range(0, cells * cells).Select(_ => (float)random.NextDouble()).ToArray();
                for (int y = 0; y < GrainPoints; y++)
                    for (int x = 0; x < GrainPoints; x++)
                    {
                        float fx = (float)x * cells / GrainPoints, fy = (float)y * cells / GrainPoints;
                        int ix = (int)fx, iy = (int)fy;
                        float u = Mathf.SmoothStep(0, 1, fx - ix), w = Mathf.SmoothStep(0, 1, fy - iy);
                        float N(int i, int j) => net[j % cells * cells + i % cells];
                        sums[y * GrainPoints + x] += weight * Mathf.Lerp(Mathf.Lerp(N(ix, iy), N(ix + 1, iy), u), Mathf.Lerp(N(ix, iy + 1), N(ix + 1, iy + 1), u), w);
                    }
            }
            for (int i = 0; i < colours.Length; i++)
            {
                float g = Mathf.Clamp01(0.62f + 0.75f * (sums[i] / all - 0.5f));
                colours[i] = new Color(g, g, g);
            }
            t.SetPixels(colours);
            t.Apply(true, true);
            return t;
        }
    }
}
