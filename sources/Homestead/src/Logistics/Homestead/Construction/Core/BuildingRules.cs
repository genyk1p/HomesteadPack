using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// The buildings seen on the ground where the modules of a base stand (todo/base-look-tz.md, todo/base-look-2-tz.md). No KSP or Unity types,
// compiled into Homestead.Tests too. The game's side - Construction/SitePlanes.cs, SiteBuildings.cs, SiteFrames.cs.
namespace Homestead.Construction.Core
{
    /// <summary>Where a building takes the line of a camp (<see cref="CampNet"/>), m, the model's axes: the place of the pipes, the way out of
    /// the building (a unit along x or z).</summary>
    public struct LinePort
    {
        public double X, Z, DX, DZ;
    }

    /// <summary>A socket of a leg, m, the model's axes: its place, the height of the leg's top; how many times thicker than a usual one.</summary>
    public struct LegSocket
    {
        public double X, Z, Y, Thick;
    }

    /// <summary>How the modules of some recipes look: a BUILDING of HOMESTEAD_BUILDINGS; or what stands round the buildings
    /// (<see cref="AroundRules"/>, <see cref="MastRules"/>): a DEPOT, a PAD, a TOWER of it, a MAST, an END, a WIRE of its LINE, the pieces of
    /// a ROAD and of a ROPEWAY (Roads/SiteWays) — these have no recipes.</summary>
    public sealed class BuildingLook
    {
        public string Model;
        public List<string> Recipes = new List<string>();
        /// <summary>The recipe is of two parts (a small drill, a large one): the look of this one; null — of any.</summary>
        public string Part;
        /// <summary>It has a floor and sockets of legs of its own (<see cref="Legs"/>); false — without a slab it stands on the common frame.</summary>
        public bool Own;
        public List<LegSocket> Legs = new List<LegSocket>();
        /// <summary>null — it takes no line.</summary>
        public LinePort? Port;
        /// <summary>The model in every other cell its module holds (panels, radiators); null — none.</summary>
        public string Field;
        /// <summary>Its face looks to the equator, not to the depot (panels that do not turn).</summary>
        public bool ToEquator;
        /// <summary>The node of the model the player's flag flies on; the node with its real light; null — none.</summary>
        public string Flag, Light;
        /// <summary>The wires of a power line are fixed here, the middle between the two, m, the model's axes; the line goes to its −z.</summary>
        public double WireY, WireZ;
        /// <summary>The length of the model of the wires, of a rope, of a piece of a bridge, m; 0 — not given.</summary>
        public double LengthM;
        /// <summary>Where the level surface of a pad's model is, m over its zero.</summary>
        public double TopM;
        /// <summary>The models of a pad of concrete while it is built, their zero and top as the pad's own: the forms with the rebar on the soil, the wet
        /// concrete in them; null — none.</summary>
        public string Forms, Wet;
        /// <summary>The two ropes of a ropeway go through it (a mast, a station) or out of its front (a yard): half the way between them, their height,
        /// how far along z from its middle they come out, m, the model's axes; none — <see cref="HasRope"/> is false.</summary>
        public double RopeX, RopeY, RopeZ;
        public bool HasRope;
        /// <summary>The node of the model with the cargo of a truck; null — none.</summary>
        public string Box;

        /// <summary>A BUILDING by its <paramref name="values"/> (all the values of a key); what is wrong goes to <paramref name="problems"/>, the
        /// rest counts. Null — no model. <paramref name="node"/> — another node than a BUILDING: it has no recipes.</summary>
        public static BuildingLook Read(Func<string, IEnumerable<string>> values, ICollection<string> problems, string node = null)
        {
            List<string> All(string key) => (values(key) ?? new string[0]).Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).ToList();
            string One(string key) => All(key).FirstOrDefault();
            var look = new BuildingLook { Model = One("model"), Recipes = All("recipe"), Part = One("part"), Field = One("field"), Flag = One("flag"), Light = One("light"), Box = One("box"), Forms = One("forms"), Wet = One("wet") };
            if (look.Model == null)
            {
                problems.Add($"a {node ?? "BUILDING"} without a model ({(look.Recipes.Count == 0 ? "no recipes" : string.Join(", ", look.Recipes.ToArray()))})");
                return null;
            }
            if (node == null && look.Recipes.Count == 0) problems.Add($"{look.Model}: no recipe");
            if (node != null && look.Recipes.Count > 0) problems.Add($"{look.Model}: a {node} has no recipes");
            double[] Numbers(string key, string text, int count = 4)
            {
                var n = text.Split(',').Select(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN).ToArray();
                if (n.Length == count && !n.Any(v => double.IsNaN(v) || double.IsInfinity(v))) return n;
                problems.Add($"{look.Model}: {key} = {text}: not {count} number(s)");
                return null;
            }
            bool Word(string key, string word)
            {
                string v = One(key);
                if (v != null && v != word) problems.Add($"{look.Model}: {key} = {v}: only «{word}» is known");
                return v == word;
            }
            look.Own = Word("ground", "own");
            look.ToEquator = Word("face", "equator");
            foreach (string text in All("leg"))
                if (Numbers("leg", text) is double[] n) look.Legs.Add(new LegSocket { X = n[0], Z = n[1], Y = n[2], Thick = n[3] });
            if (One("port") is string port && Numbers("port", port) is double[] p)
                if (Math.Abs(p[2]) + Math.Abs(p[3]) == 1 && p[2] * p[3] == 0) look.Port = new LinePort { X = p[0], Z = p[1], DX = p[2], DZ = p[3] };
                else problems.Add($"{look.Model}: port = {port}: the way out is not along x or z");
            if (One("wire") is string wire && Numbers("wire", wire, 2) is double[] w) (look.WireY, look.WireZ) = (w[0], w[1]);
            if (One("rope") is string rope && Numbers("rope", rope, 3) is double[] r)
            {
                (look.RopeX, look.RopeY, look.RopeZ) = (r[0], r[1], r[2]);
                look.HasRope = true;
            }
            if (One("length") is string length && Numbers("length", length, 1) is double[] m) look.LengthM = m[0];
            if (One("top") is string top && Numbers("top", top, 1) is double[] t) look.TopM = t[0];
            return look;
        }
    }

    /// <summary>Which model a module of a recipe is shown by (GameData, HOMESTEAD_BUILDINGS { BUILDING { model; recipe ... } }): a new
    /// building is files and a record there, no code.</summary>
    public sealed class BuildingList
    {
        /// <summary>The looks of a recipe by the part, "" — of any part.</summary>
        readonly Dictionary<string, Dictionary<string, BuildingLook>> _looks = new Dictionary<string, Dictionary<string, BuildingLook>>(StringComparer.Ordinal);

        public int Recipes => _looks.Count;
        public IEnumerable<BuildingLook> Looks => _looks.Values.SelectMany(l => l.Values).Distinct();
        public IEnumerable<string> Models => Looks.Select(l => l.Model).Distinct();

        /// <summary>The looks of the recipe differ by the part.</summary>
        public bool ByPart(string recipeKey) => Of(recipeKey)?.Keys.Any(k => k.Length > 0) == true;

        /// <summary>The look of a recipe: the one of the part <paramref name="part"/> (null — not known), else the one of any part; null — none is
        /// made for it yet.</summary>
        public BuildingLook LookOf(string recipeKey, string part = null)
        {
            var of = Of(recipeKey);
            if (of == null) return null;
            return of.TryGetValue(Name(part), out var look) || of.TryGetValue("", out look) ? look : null;
        }

        /// <summary>One BUILDING (null — it did not read); its recipe shown already goes to <paramref name="problems"/>, the rest of it
        /// counts.</summary>
        public void Add(BuildingLook look, ICollection<string> problems)
        {
            if (look == null) return;
            foreach (var key in look.Recipes)
            {
                if (!_looks.TryGetValue(key, out var of)) _looks[key] = of = new Dictionary<string, BuildingLook>(StringComparer.Ordinal);
                if (!of.TryGetValue(Name(look.Part), out var has)) of[Name(look.Part)] = look;
                else if (has != look) problems.Add($"{key} is shown by {has.Model}, not by {look.Model} too");
            }
        }

        Dictionary<string, BuildingLook> Of(string recipeKey) => !string.IsNullOrEmpty(recipeKey) && _looks.TryGetValue(recipeKey, out var l) ? l : null;

        /// <summary>The game changes «_» in the names of parts to «.».</summary>
        static string Name(string part) => (part ?? "").Replace('_', '.');
    }

    public static class BuildingRules
    {
        /// <summary>The windows and lamps are lit from the star lower than this over the horizon, degrees, until it is higher than
        /// <see cref="DarkAboveDeg"/> (the gap — no blinking at dawn).</summary>
        public const double LitBelowDeg = 3, DarkAboveDeg = 5;

        public static bool Lit(bool lit, double starDeg) => starDeg < LitBelowDeg || lit && starDeg <= DarkAboveDeg;

        /// <summary>Without a slab: the floor of a building on the common frame, of one with legs of its own and of a piece of a field, m over the
        /// highest point of the ground under it.</summary>
        public const double FrameFloorM = 0.35, OwnFloorM = 0.1;

        /// <summary>The sockets of the common frame: three legs along each long side.</summary>
        public static readonly IList<LegSocket> FrameLegs = new[] { -1.75, 1.75 }
            .SelectMany(x => new[] { -3.6, 0, 3.6 }.Select(z => new LegSocket { X = x, Z = z, Y = -0.36, Thick = 1 })).ToList().AsReadOnly();

        /// <summary>A leg shorter than this is only its foot, m.</summary>
        public const double ShortLegM = 0.15;

        /// <summary>
        /// A building lies along its slab either way round: true — the way turned by 180° from the slab's angle, for its door to look to
        /// the depot. <paramref name="angleDeg"/> — the slab's long side, from the north to the east, the model's +z lies along it and its
        /// door looks to −z; <paramref name="east"/>, <paramref name="north"/> — the cell's middle from the depot, m.
        /// </summary>
        public static bool Turned(double angleDeg, double east, double north)
        {
            double a = angleDeg * Math.PI / 180;
            return Math.Sin(a) * east + Math.Cos(a) * north < -1e-6;
        }

        /// <summary>The same for a building whose face (−z) looks to the equator: north of it — to the south, south of it — to the north.</summary>
        public static bool TurnedToEquator(double angleDeg, double latitude) => Math.Cos(angleDeg * Math.PI / 180) * (latitude < 0 ? -1 : 1) < -1e-6;

        /// <summary>The pieces of a field fill their cells side by side: they lie along the plan's grid, the nearest way to their building's
        /// angle (a slab lies across the slope, at any), degrees.</summary>
        public static double FieldAngle(double angleDeg) => Math.Round(angleDeg / 90) * 90;

        /// <summary>The cells of the modules' fields to show, no more than <paramref name="most"/>: the smaller fields whole — a large one near by
        /// does not leave a solar station without its panels —, the rest by the cells of the larger ones nearest to the vessel.</summary>
        public static List<T> FieldsShown<T, TModule>(IEnumerable<T> cells, Func<T, TModule> module, Func<T, double> far, int most)
        {
            var shown = new List<T>();
            var larger = new List<T>();
            foreach (var field in cells.GroupBy(module).OrderBy(f => f.Count()).ThenBy(f => f.Key))
                if (larger.Count == 0 && shown.Count + field.Count() <= most) shown.AddRange(field);
                else larger.AddRange(field);
            shown.AddRange(larger.OrderBy(far).Take(most - shown.Count));
            return shown;
        }
    }
}
