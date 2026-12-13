using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UniAdapterMod.Core
{
    /// <summary>A colour of the shell: a node UNIADAPTER_COLOR of Looks.cfg (todo/adapter-look-tz.md, Ц).</summary>
    public sealed class LookColor
    {
        public string Id;
        /// <summary>The colour of a shell without a texture, 0…1.</summary>
        public double R, G, B;
        /// <summary>What multiplies a drawn texture: the key onTexture, or the colour itself. The default colour
        /// «unpainted» has 1, 1, 1 there: a texture as its author drew it.</summary>
        public double TintR, TintG, TintB;
        /// <summary>Highlight strength 0…1 (the shader's _SpecColor) and sharpness 0.03…1 (_Shininess).</summary>
        public double Specular, Shininess;
        /// <summary>The highlight takes the colour (gold foil, silver metal), not white; and on a texture the colour's
        /// highlight wins over the texture's.</summary>
        public bool Metal;
    }

    /// <summary>How a texture lies on one surface of the shell (outer wall, an end, inner wall).</summary>
    public struct Tile
    {
        /// <summary>Height of a tile along the surface, m: the surface gets the nearest whole number of tiles (at least
        /// one), so a long wall has the same density as a short one. 0 — one tile over the whole surface.</summary>
        public double Height;
        /// <summary>Width of a tile around ÷ its height. The tiles around are a whole number (no seam), the nearest to
        /// the circumference at the surface's mean radius ÷ (actual tile height × Aspect).</summary>
        public double Aspect;
        /// <summary>Tiles around whatever the size (a paint scheme: Saturn's four bands); 0 — by Aspect.</summary>
        public int Around;
    }

    /// <summary>A texture of one surface: a node UNIADAPTER_TEXTURE (the outer wall, the player's choice) or the single
    /// nodes UNIADAPTER_END and UNIADAPTER_INSIDE (the ends and the inner wall of every textured look).</summary>
    public sealed class LookTexture
    {
        public string Id;
        /// <summary>GameData paths without the extension. Main null — relief only (a normal map over the plain colour);
        /// Bump may be null. No specular map: KSP/Bumped Specular (Mapped) has neither _Color nor _SpecColor (checked
        /// in game), so a colour could not tint it; the highlight's mask is the main texture's alpha.</summary>
        public string Main, Bump;
        public Tile Tile;
        public double Specular, Shininess;
    }

    /// <summary>
    /// The looks the window offers (todo/adapter-look-tz.md): colours, textures of the outer wall, and the textures of
    /// the ends and the inner wall. Read from GameData/UniAdapter/Looks.cfg — a hand-written file, not the economy
    /// model's: nothing here changes mass, cost, strength, heat or drag.
    /// </summary>
    public sealed class AdapterLooks
    {
        /// <summary>The id of «no texture» (built in, not a node of the file).</summary>
        public const string NoTexture = "none";

        /// <summary>The colours in file order; the first one is the default (an empty or unknown id). Never empty.</summary>
        public readonly List<LookColor> Colors = new List<LookColor>();
        public readonly List<LookTexture> Textures = new List<LookTexture>();
        /// <summary>The ends and the inner wall of a textured look; null — those surfaces stay plain.</summary>
        public LookTexture End, Inside;

        public LookColor DefaultColor => Colors[0];

        /// <summary>The colour by id, or null.</summary>
        public LookColor Color(string id) => Colors.FirstOrDefault(c => c.Id == id);

        /// <summary>The texture by id, or null (also for <see cref="NoTexture"/>).</summary>
        public LookTexture Texture(string id) => Textures.FirstOrDefault(t => t.Id == id);

        static readonly string[] ColorKeys = { "id", "r", "g", "b", "onTexture", "specular", "shininess", "metal" };
        static readonly string[] TextureKeys = { "id", "main", "bump", "tile_height", "aspect", "around", "specular", "shininess" };

        /// <summary>The colour of the 0.6 shell, used when the file has no colour at all.</summary>
        public static LookColor BuiltInDefault() => new LookColor
        {
            Id = "none", R = 0.78, G = 0.78, B = 0.8, TintR = 1, TintG = 1, TintB = 1, Specular = 0.3, Shininess = 0.3,
        };

        /// <summary>
        /// The looks from the nodes of the file(s). A bad value skips its node with a line in <paramref name="errors"/>
        /// — never the whole list: a typo in one colour must not take the others away. An unknown key (a misspelt
        /// name: its value would silently fall back to the default) or a key given twice (the first is used) is a line
        /// too, the node stays. Duplicate ids: the first wins. No usable colour — the built-in default.
        /// </summary>
        public static AdapterLooks Parse(IEnumerable<RawNode> colors, IEnumerable<RawNode> textures,
            IEnumerable<RawNode> ends, IEnumerable<RawNode> insides, List<string> errors)
        {
            var l = new AdapterLooks();
            foreach (RawNode n in colors ?? Enumerable.Empty<RawNode>())
            {
                LookColor c = ParseColor(n, errors);
                if (c == null) continue;
                if (l.Color(c.Id) != null) errors.Add($"UNIADAPTER_COLOR {c.Id}: a second colour of this id — skipped");
                else l.Colors.Add(c);
            }
            if (l.Colors.Count == 0)
            {
                errors.Add("no usable UNIADAPTER_COLOR — the built-in light grey only");
                l.Colors.Add(BuiltInDefault());
            }
            foreach (RawNode n in textures ?? Enumerable.Empty<RawNode>())
            {
                LookTexture t = ParseTexture(n, "UNIADAPTER_TEXTURE", needId: true, errors);
                if (t == null) continue;
                if (t.Id == NoTexture || l.Texture(t.Id) != null)
                    errors.Add($"UNIADAPTER_TEXTURE {t.Id}: the id is taken — skipped");
                else l.Textures.Add(t);
            }
            l.End = Single(ends, "UNIADAPTER_END", errors);
            l.Inside = Single(insides, "UNIADAPTER_INSIDE", errors);
            return l;
        }

        static LookTexture Single(IEnumerable<RawNode> nodes, string name, List<string> errors)
        {
            List<RawNode> list = (nodes ?? Enumerable.Empty<RawNode>()).ToList();
            if (list.Count > 1) errors.Add($"{name}: {list.Count} nodes, the first is used");
            if (list.Count == 0) return null;
            LookTexture t = ParseTexture(list[0], name, needId: false, errors);
            if (t != null && t.Main == null)
            {
                errors.Add($"{name}: no main texture — the surface stays plain");
                return null;
            }
            return t;
        }

        static LookColor ParseColor(RawNode n, List<string> errors)
        {
            string id = n.Get("id")?.Trim();
            if (string.IsNullOrEmpty(id))
            {
                errors.Add("UNIADAPTER_COLOR without an id — skipped");
                return null;
            }
            string where = "UNIADAPTER_COLOR " + id;
            CheckKeys(n, ColorKeys, where, errors);
            var c = new LookColor { Id = id };
            if (!Unit(n, "r", where, errors, out c.R) | !Unit(n, "g", where, errors, out c.G) |
                !Unit(n, "b", where, errors, out c.B))
                return null;
            c.TintR = c.R; c.TintG = c.G; c.TintB = c.B;
            string tint = n.Get("onTexture");
            if (tint != null && !Triple(tint, out c.TintR, out c.TintG, out c.TintB))
            {
                errors.Add($"{where}: onTexture «{tint}» is not three numbers 0…1 — skipped");
                return null;
            }
            if (!Optional(n, "specular", 0.3, 0, 1, where, errors, out c.Specular) ||
                !Optional(n, "shininess", 0.3, 0.03, 1, where, errors, out c.Shininess))
                return null;
            string metal = n.Get("metal");
            if (metal != null && !bool.TryParse(metal.Trim(), out c.Metal))
            {
                errors.Add($"{where}: metal «{metal}» is not true / false — skipped");
                return null;
            }
            return c;
        }

        static LookTexture ParseTexture(RawNode n, string name, bool needId, List<string> errors)
        {
            string id = n.Get("id")?.Trim();
            if (needId && string.IsNullOrEmpty(id))
            {
                errors.Add($"{name} without an id — skipped");
                return null;
            }
            string where = needId ? name + " " + id : name;
            CheckKeys(n, TextureKeys, where, errors);
            var t = new LookTexture
            {
                Id = needId ? id : name,
                Main = Path(n.Get("main")), Bump = Path(n.Get("bump")),
            };
            if (t.Main == null && t.Bump == null)
            {
                errors.Add($"{where}: neither main nor bump — skipped");
                return null;
            }
            if (!Optional(n, "tile_height", 1.25, 0, 100, where, errors, out t.Tile.Height) ||
                !Optional(n, "aspect", 1, 0.05, 20, where, errors, out double aspect) ||
                !Optional(n, "around", 0, 0, 256, where, errors, out double around) ||
                !Optional(n, "specular", 0.5, 0, 1, where, errors, out t.Specular) ||
                !Optional(n, "shininess", 0.3, 0.03, 1, where, errors, out t.Shininess))
                return null;
            if (around != Math.Floor(around))
            {
                errors.Add($"{where}: around {around} is not a whole number — skipped");
                return null;
            }
            t.Tile.Aspect = aspect;
            t.Tile.Around = (int)around;
            return t;
        }

        static string Path(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        static void CheckKeys(RawNode n, string[] known, string where, List<string> errors)
        {
            var seen = new HashSet<string>();
            foreach (var v in n.Values)
            {
                if (Array.IndexOf(known, v.Key) < 0)
                    errors.Add($"{where}: unknown key «{v.Key}» — ignored (keys: {string.Join(", ", known)})");
                else if (!seen.Add(v.Key))
                    errors.Add($"{where}: «{v.Key}» given twice — the first is used");
            }
        }

        static bool Unit(RawNode n, string key, string where, List<string> errors, out double v)
        {
            string s = n.Get(key);
            if (s != null && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) &&
                v >= 0 && v <= 1)
                return true;
            errors.Add($"{where}: {key} «{s}» is not a number 0…1 — skipped");
            v = 0;
            return false;
        }

        static bool Optional(RawNode n, string key, double fallback, double min, double max, string where,
            List<string> errors, out double v)
        {
            string s = n.Get(key);
            v = fallback;
            if (s == null) return true;
            if (double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= min &&
                v <= max)
                return true;
            errors.Add($"{where}: {key} «{s}» is not a number {min}…{max} — skipped");
            return false;
        }

        static bool Triple(string s, out double a, out double b, out double c)
        {
            a = b = c = 0;
            string[] p = s.Split(',');
            if (p.Length != 3) return false;
            var v = new double[3];
            for (int i = 0; i < 3; i++)
                if (!double.TryParse(p[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) ||
                    !(v[i] >= 0 && v[i] <= 1))
                    return false;
            a = v[0]; b = v[1]; c = v[2];
            return true;
        }
    }
}
