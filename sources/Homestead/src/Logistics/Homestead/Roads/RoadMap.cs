using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Homestead.Bases;
using Homestead.Roads.Core;
using Homestead.UI;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>The ground of a view of the map: its heights at every other texel, a few milliseconds a frame; low — dark, high — light, the slopes shaded from the north-west, the sea blue,
    /// what the altimeter has not surveyed — grey. Kept for the session: a view looked at again is there at once.</summary>
    internal sealed class RoadGroundMap
    {
        public const int W = 348, H = 174;
        const int Kept = 12;
        static readonly List<RoadGroundMap> _kept = new List<RoadGroundMap>();

        readonly string _key;
        readonly CelestialBody _body;
        readonly GroundView _view;
        readonly float[] _h = new float[W * H];
        readonly bool[] _seen = new bool[W * H];
        readonly Func<double, double, double> _height;
        readonly Stopwatch _watch = new Stopwatch();
        Color32[] _colours;
        float _seenAt;
        bool _dark;
        int _next;

        public bool Done => _next >= W * H;

        RoadGroundMap(string key, CelestialBody body, GroundView view)
        {
            _key = key;
            _body = body;
            _view = view.Copy();
            _height = Terrain.Height(body);
        }

        internal static RoadGroundMap Of(CelestialBody body, GroundView view)
        {
            string key = FormattableString.Invariant($"{body.name}|{view.Zoom}|{(view.Zoom == 0 ? 0 : view.Lat):F4}|{(view.Zoom == 0 ? 0 : view.Lon):F4}");
            var m = _kept.FirstOrDefault(x => x._key == key && x._body == body);
            if (m == null) m = new RoadGroundMap(key, body, view);
            else _kept.Remove(m);
            _kept.Add(m);
            if (_kept.Count > Kept) _kept.RemoveAt(0);
            return m;
        }

        /// <summary>Another save: what is surveyed is its own.</summary>
        internal static void Clear() => _kept.Clear();

        /// <summary>A portion of the heights; true — the last one was in it.</summary>
        internal bool Step(double ms)
        {
            if (Done) return false;
            var scanned = ScanGate.Altimetry(_body);
            _watch.Reset();
            _watch.Start();
            while (!Done)
            {
                _view.At((_next % W + 0.5) / W, (_next / W + 0.5) / H, out double lat, out double lon);
                _h[_next] = (float)_height(lat, lon);
                _seen[_next] = scanned == null || scanned(lat, lon);
                _dark |= !_seen[_next];
                _next++;
                if (_next % 256 == 0 && _watch.Elapsed.TotalMilliseconds >= ms) break;
            }
            _colours = null;
            _seenAt = Time.realtimeSinceStartup;
            return Done;
        }

        /// <summary>The survey goes on while the tab is open: what was grey is asked again every half a minute. True — something changed.</summary>
        internal bool LookAgain()
        {
            if (!Done || !_dark || Time.realtimeSinceStartup - _seenAt < 30) return false;
            _seenAt = Time.realtimeSinceStartup;
            var scanned = ScanGate.Altimetry(_body);
            bool changed = false;
            _dark = false;
            for (int i = 0; i < _seen.Length; i++)
            {
                if (_seen[i]) continue;
                _view.At((i % W + 0.5) / W, (i / W + 0.5) / H, out double lat, out double lon);
                if (scanned == null || scanned(lat, lon)) _seen[i] = changed = true;
                else _dark = true;
            }
            if (changed) _colours = null;
            return changed;
        }

        internal double HeightAt(double u, double v, out bool seen)
        {
            int i = Math.Max(0, Math.Min(W - 1, (int)(u * W))), j = Math.Max(0, Math.Min(H - 1, (int)(v * H)));
            seen = Done && _seen[j * W + i];
            return _h[j * W + i];
        }

        /// <summary>The heights with each texel shared with its neighbours: the picture is of the ground, not of single points of it.</summary>
        float[] Smooth()
        {
            var s = new float[W * H];
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    int k = j * W + i;
                    if (k >= _next) return s;
                    float sum = _h[k] * 2;
                    int n = 2;
                    if (i > 0) { sum += _h[k - 1]; n++; }
                    if (i < W - 1 && k + 1 < _next) { sum += _h[k + 1]; n++; }
                    if (j > 0) { sum += _h[k - W]; n++; }
                    if (k + W < _next) { sum += _h[k + W]; n++; }
                    s[k] = sum / n;
                }
            return s;
        }

        internal Color32[] Colours()
        {
            if (_colours != null) return _colours;
            var c = _colours = new Color32[W * H];
            var h = Smooth();
            var sorted = new List<float>();
            for (int i = 0; i < _next; i += 7)
                if (!(_body.ocean && _h[i] < 0)) sorted.Add(_h[i]);
            sorted.Sort();
            float low = sorted.Count > 0 ? sorted[sorted.Count / 50] : 0, high = sorted.Count > 0 ? sorted[sorted.Count - 1 - sorted.Count / 50] : 1;
            float span = Math.Max(1, high - low), steep = 0;
            int n = 0;
            for (int k = W + 1; k < _next; k += 5, n++) steep += Math.Abs(h[k] - h[k - 1]) + Math.Abs(h[k] - h[k - W]);
            // twice the usual slope of this view is all but the strongest shade: a cratered body from afar is not a noise of black and white
            float scale = n > 0 && steep > 0 ? 0.11f / (steep / n) : 0;
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    int k = j * W + i;
                    if (k >= _next || !_seen[k])
                    {
                        c[k] = HsStyle.MapUnknown;
                        continue;
                    }
                    if (_body.ocean && _h[k] < 0)
                    {
                        c[k] = HsStyle.MapSea;
                        continue;
                    }
                    float t = Mathf.Clamp01((h[k] - low) / span);
                    // the light comes from the north-west: a slope down to the south-east is dark
                    float dx = i > 0 ? h[k] - h[k - 1] : 0, dy = j > 0 ? h[k] - h[k - W] : 0;
                    float shade = Mathf.Clamp((dx - dy) * scale, -0.4f, 0.4f);
                    var col = t < 0.5f ? Color.Lerp(HsStyle.MapLow, HsStyle.MapMiddle, t * 2) : Color.Lerp(HsStyle.MapMiddle, HsStyle.MapHigh, t * 2 - 1);
                    c[k] = shade > 0 ? Color.Lerp(col, Color.white, shade * 0.6f) : Color.Lerp(col, Color.black, -shade);
                }
            return c;
        }
    }

    /// <summary>The picture itself: the ground at double size with the ways, the routes and the bases over it.</summary>
    internal sealed class RoadCanvas
    {
        public const int W = RoadGroundMap.W * 2, H = RoadGroundMap.H * 2;
        readonly Color32[] _px = new Color32[W * H];
        Texture2D _tex;

        internal Texture2D Texture
        {
            get
            {
                if (_tex == null) _tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { name = "HomesteadRoadMap", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                return _tex;
            }
        }

        internal void Destroy()
        {
            if (_tex != null) UnityEngine.Object.Destroy(_tex);
            _tex = null;
        }

        internal void Ground(Color32[] half)
        {
            // a texel between two of the ground is half of each
            for (int j = 0; j < H; j++)
            {
                int low = j / 2 * RoadGroundMap.W, high = Math.Min(RoadGroundMap.H - 1, (j + 1) / 2) * RoadGroundMap.W, at = j * W;
                for (int i = 0; i < W; i++)
                {
                    int left = i / 2, right = Math.Min(RoadGroundMap.W - 1, (i + 1) / 2);
                    Color32 a = half[low + left], b = half[low + right], c = half[high + left], d = half[high + right];
                    _px[at + i] = new Color32((byte)((a.r + b.r + c.r + d.r) / 4), (byte)((a.g + b.g + c.g + d.g) / 4), (byte)((a.b + b.b + c.b + d.b) / 4), 255);
                }
            }
        }

        void Put(int x, int y, Color32 c)
        {
            if (x >= 0 && y >= 0 && x < W && y < H) _px[y * W + x] = c;
        }

        internal void Dot(double u, double v, float r, Color32 c)
        {
            int x0 = (int)Math.Floor(u * W), y0 = (int)Math.Floor(v * H), n = (int)Math.Ceiling(r);
            for (int y = -n; y <= n; y++)
                for (int x = -n; x <= n; x++)
                    if (x * x + y * y <= r * r + 0.3f) Put(x0 + x, y0 + y, c);
        }

        internal void Ring(double u, double v, float r, Color32 c)
        {
            for (int k = 0; k < 90; k++) Dot(u + r * Math.Cos(k * Math.PI / 45) / W, v + r * Math.Sin(k * Math.PI / 45) / H, 1, c);
        }

        /// <summary>A line through places of the ground; <paramref name="dash"/> — texels on and off, 0 — whole.</summary>
        internal void Line(GroundView view, IList<double[]> track, float width, Color32 c, int dash = 0)
        {
            double run = 0;
            for (int i = 1; i < track.Count; i++)
            {
                if (!view.Place(track[i - 1][0], track[i - 1][1], out double u1, out double v1) || !view.Place(track[i][0], track[i][1], out double u2, out double v2)) continue;
                if (view.Zoom == 0 && Math.Abs(u2 - u1) > 0.5) continue;   // round the edge of the whole body
                if (Math.Max(u1, u2) < 0 || Math.Min(u1, u2) > 1 || Math.Max(v1, v2) < 0 || Math.Min(v1, v2) > 1) continue;
                double x = (u2 - u1) * W, y = (v2 - v1) * H, length = Math.Sqrt(x * x + y * y);
                int steps = Math.Max(1, (int)Math.Min(4000, length * 1.5));
                for (int s = 0; s <= steps; s++)
                {
                    double t = (double)s / steps;
                    if (dash > 0 && (int)((run + length * t) / dash) % 2 == 1) continue;
                    if (width <= 1) Put((int)((u1 + (u2 - u1) * t) * W), (int)((v1 + (v2 - v1) * t) * H), c);
                    else Dot(u1 + (u2 - u1) * t, v1 + (v2 - v1) * t, width / 2, c);
                }
                run += length;
            }
        }

        internal void Show()
        {
            Texture.SetPixels32(_px);
            Texture.Apply(false);
        }

        /// <summary>The shortest way over the ground between two places, as a track.</summary>
        internal static List<double[]> Arc(double lat1, double lon1, double lat2, double lon2, int parts = 32)
        {
            var from = Vector(lat1, lon1);
            var to = Vector(lat2, lon2);
            var list = new List<double[]>();
            double arc = Math.Acos(Math.Max(-1, Math.Min(1, from.x * to.x + from.y * to.y + from.z * to.z)));
            for (int i = 0; i <= parts; i++)
            {
                double t = (double)i / parts, sin = Math.Sin(arc);
                double a = sin > 1e-9 ? Math.Sin((1 - t) * arc) / sin : 1 - t, b = sin > 1e-9 ? Math.Sin(t * arc) / sin : t;
                double x = from.x * a + to.x * b, y = from.y * a + to.y * b, z = from.z * a + to.z * b;
                list.Add(new[] { Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI });
            }
            return list;
        }

        static Vector3d Vector(double lat, double lon)
        {
            double a = lat * Math.PI / 180, b = lon * Math.PI / 180;
            return new Vector3d(Math.Cos(a) * Math.Cos(b), Math.Cos(a) * Math.Sin(b), Math.Sin(a));
        }
    }
}
