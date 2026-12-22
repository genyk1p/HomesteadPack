using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;

namespace Homestead.Construction.Core
{
    /// <summary>How a part travels in pieces (rules_pieces.txt ПК1, ПК2): whole, or panels of at most panel_t.</summary>
    public enum PieceRule
    {
        Whole,
        Panel,
    }

    /// <summary>
    /// The pieces of parts and of modules' recipes (todo/pieces-tz.md, П1; ТК11 А; rules_pieces.txt ПК1–ПК5, ПК18): node
    /// HOMESTEAD_PIECES of GameData/Homestead/Pieces/pieces.cfg (KSPMods/Homestead/tools/gen_economy.py). A part by its name in the
    /// game's form (dots), a module of a colony by its part and RecipeKey — the keys of Departments.cfg. Read by the VAB's tooltip
    /// (П3) and the place on the warehouse (П4: its K, Construction/PlacePieces.cs); the parcel (П6) and the crane (П8) will.
    /// </summary>
    public sealed class PieceTable
    {
        public const string NodeName = "HOMESTEAD_PIECES";

        readonly Dictionary<string, KeyValuePair<PieceRule, double>> parts = new Dictionary<string, KeyValuePair<PieceRule, double>>(StringComparer.Ordinal);
        readonly Dictionary<string, Dictionary<string, double>> recipes = new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);

        /// <summary>ПК2: the largest panel of a «panel» part, t.</summary>
        public double PanelT { get; private set; }
        public int PartCount => parts.Count;
        public int RecipeCount { get; private set; }

        /// <summary>The record of a part (the game's name); false — no record (ТК10: whole, with all it holds).</summary>
        public bool TryPart(string part, out PieceRule rule, out double t)
        {
            rule = PieceRule.Whole;
            t = 0;
            if (part == null || !parts.TryGetValue(part, out var r)) return false;
            rule = r.Key;
            t = r.Value;
            return true;
        }

        /// <summary>The piece of a module's recipe, t; false — the list has not the pair.</summary>
        public bool TryRecipe(string part, string recipeKey, out double t)
        {
            t = 0;
            return part != null && recipeKey != null && recipes.TryGetValue(part, out var r) && r.TryGetValue(recipeKey, out t);
        }

        /// <summary>A module of a colony: the list has records of its recipes.</summary>
        public bool IsModule(string part) => part != null && recipes.ContainsKey(part);

        /// <summary>The recipes of a module and their pieces, RecipeKey -> t (empty — not a module).</summary>
        public IEnumerable<KeyValuePair<string, double>> RecipesOf(string part) =>
            part != null && recipes.TryGetValue(part, out var r) ? r : Enumerable.Empty<KeyValuePair<string, double>>();

        /// <summary>Every recipe of every module: part, RecipeKey, t (the containers' line: which modules a box does not take).</summary>
        public IEnumerable<KeyValuePair<KeyValuePair<string, string>, double>> AllRecipes()
        {
            foreach (var m in recipes)
                foreach (var r in m.Value)
                    yield return new KeyValuePair<KeyValuePair<string, string>, double>(new KeyValuePair<string, string>(m.Key, r.Key), r.Value);
        }

        static double Number(string text, string what, bool zeroOk)
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || double.IsNaN(v) ||
                double.IsInfinity(v) || v < 0 || !zeroOk && v == 0)
                throw new FormatException($"{NodeName}: {what} «{text ?? "missing"}» is not a number of tonnes {(zeroOk ? "of 0 or more" : "above 0")}");
            return v;
        }

        /// <summary>Reads the list; throws FormatException with what is wrong (the caller logs it once; the tooltip then says «no
        /// record», a parcel refuses — П1).</summary>
        public static PieceTable Parse(RawNode node)
        {
            if (node == null)
                throw new FormatException($"no {NodeName} node");
            var t = new PieceTable { PanelT = Number(node.Get("panel_t"), "panel_t", false) };
            foreach (var p in node.All("PIECE_PART"))
            {
                string name = p.Get("name")?.Trim(), rule = p.Get("rule")?.Trim();
                if (string.IsNullOrEmpty(name))
                    throw new FormatException($"{NodeName}: a PIECE_PART without a name");
                if (t.parts.ContainsKey(name))
                    throw new FormatException($"{NodeName}: PIECE_PART {name} twice");
                PieceRule r;
                if (rule == "whole") r = PieceRule.Whole;
                else if (rule == "panel") r = PieceRule.Panel;
                else throw new FormatException($"{NodeName}: PIECE_PART {name}: rule «{rule ?? "missing"}» (whole or panel)");
                // a flag weighs 0 in the model's table
                t.parts[name] = new KeyValuePair<PieceRule, double>(r, Number(p.Get("t"), $"PIECE_PART {name} t", true));
            }
            foreach (var m in node.All("PIECE_RECIPE"))
            {
                string part = m.Get("module")?.Trim(), key = m.Get("recipe")?.Trim();
                if (string.IsNullOrEmpty(part) || string.IsNullOrEmpty(key))
                    throw new FormatException($"{NodeName}: a PIECE_RECIPE without module or recipe");
                if (t.parts.ContainsKey(part))
                    throw new FormatException($"{NodeName}: {part} has a PIECE_PART and recipes — a module's pieces are its recipes'");
                if (!t.recipes.TryGetValue(part, out var rs))
                    t.recipes[part] = rs = new Dictionary<string, double>(StringComparer.Ordinal);
                if (rs.ContainsKey(key))
                    throw new FormatException($"{NodeName}: PIECE_RECIPE {part} {key} twice");
                rs[key] = Number(m.Get("t"), $"PIECE_RECIPE {part} {key} t", false);
                t.RecipeCount++;
            }
            return t;
        }
    }

    /// <summary>
    /// One part of a place on a warehouse as the pieces see it (П4; ПК7): the place's root or an item of an inventory, at any
    /// depth. The game's side reads it from the snapshot (Construction/PlacePieces.cs).
    /// </summary>
    public sealed class PieceItem
    {
        /// <summary>The part's name in the game's form (dots).</summary>
        public string Name;
        /// <summary>A module of a colony: the recipe its snapshot saved (or its converter's one); null — no recipe.</summary>
        public string RecipeKey;
        /// <summary>Its own dry mass, t: the snapshot's mass without the items it holds (with their resources, × their stacks) —
        /// a stock snapshot's mass holds them; a module of a colony — its recipe's mass (А2).</summary>
        public double DryT;
        /// <summary>Its resources the game does not let transfer (transfer NONE) with mass, t (ПК4).</summary>
        public double LockedT;
        /// <summary>It holds such a resource, or one the game's library has not (П4: counted as NONE, its mass unknown).</summary>
        public bool Locked;
        /// <summary>All its resources, t: a part without a record goes whole with them (ТК10).</summary>
        public double ResourcesT;
        /// <summary>7.5: how much of its recipe's module it is — a half of a solar station taken down, 0.5: its piece is of the half.</summary>
        public double Share = 1;
        /// <summary>The stack it is in (StoredPart.quantity): each one is its own piece (ПК7).</summary>
        public int Quantity = 1;
        public readonly List<PieceItem> Items = new List<PieceItem>();
    }

    /// <summary>The largest piece of a place (ПК7, ПК8): K, whose it is — the part's name (dots) and a module's recipe — and
    /// whether that is a part without a record (whole with all it holds, ТК10).</summary>
    public sealed class PlacePiece
    {
        public double T;
        public string Of;
        public string Recipe;
        public bool NoRecord;
        /// <summary>Parts (and «part|recipe» pairs) of the place the list has no record of — said in KSP.log once a session.</summary>
        public readonly List<string> Missing = new List<string>();
    }

    /// <summary>A place taken apart (П7, <see cref="PieceRules.Split"/>): the item of the root's inventory that holds K (its index
    /// there, its part), K, the mass it takes away with its stack and all it holds, t, and the K of the rest.</summary>
    public sealed class PieceSplit
    {
        public int Index;
        public string ItemName;
        public double ItemK, ItemT, RestK;
    }

    /// <summary>The piece of one part as the game has it (ПК1, ПК2, ПК4): pure, compiled into Homestead.Tests too.</summary>
    public static class PieceRules
    {
        /// <summary>
        /// The piece of a part, t: <paramref name="dryT"/> — its own dry mass (without the items it holds, ПК7);
        /// <paramref name="lockedT"/> — its resources the game does not let transfer (transfer NONE: solid fuel, ablator, nuclear
        /// fuel…; ПК4), they travel in their part. Whole — all of it; panel — at most <paramref name="panelT"/>, but a part with
        /// such a resource is whole (ПК4; <paramref name="locked"/> — it has one whose mass is unknown). No record — whole (ТК10).
        /// Negative or not a number counts as 0.
        /// </summary>
        public static double PartPiece(bool listed, PieceRule rule, double dryT, double lockedT, double panelT, bool locked = false)
        {
            double dry = Clean(dryT), lockedMass = Clean(lockedT);
            if (!listed || rule == PieceRule.Whole || lockedMass > 0 || locked) return dry + lockedMass;
            return Math.Min(dry, Clean(panelT));
        }

        /// <summary>
        /// The place's K (П4; ПК7): the heaviest piece among its parts — the root and every item of its inventories, at any depth.
        /// A module of a colony — its recipe's piece; a part with a record — by its rule on its own dry mass and its resources the
        /// game does not transfer (the items it holds are pieces of their own, a stack of N — one item's piece); a part without a
        /// record (and a module whose recipe the list has not) — whole, with its resources and all it holds (ТК10), its items not
        /// walked. Equal pieces — the first one found (the root before its items). <paramref name="table"/> null — no list:
        /// the caller must not count a place then (П1: a parcel refuses).
        /// </summary>
        public static PlacePiece OfPlace(PieceItem root, PieceTable table)
        {
            if (table == null) throw new ArgumentNullException(nameof(table));
            var best = new PlacePiece { T = -1 };
            if (root != null) Walk(root, table, best);
            if (best.T < 0) best.T = 0;
            return best;
        }

        static void Walk(PieceItem item, PieceTable table, PlacePiece best)
        {
            double t;
            string recipe = null;
            bool noRecord = false;
            if (item.RecipeKey != null && table.TryRecipe(item.Name, item.RecipeKey, out t))
            {
                recipe = item.RecipeKey;
                t *= item.Share;
            }
            else if (table.TryPart(item.Name, out var rule, out _))
                t = PartPiece(true, rule, item.DryT, item.LockedT, table.PanelT, item.Locked);
            else
            {
                noRecord = true;
                recipe = item.RecipeKey;
                t = FullT(item);
                string what = item.RecipeKey != null && table.IsModule(item.Name) ? $"{item.Name}|{item.RecipeKey}" : item.Name ?? "?";
                if (!best.Missing.Contains(what)) best.Missing.Add(what);
            }
            if (t > best.T)
            {
                best.T = t;
                best.Of = item.Name;
                best.Recipe = recipe;
                best.NoRecord = noRecord;
            }
            if (noRecord) return;   // its items are inside its piece
            foreach (var i in item.Items)
                if (i != null) Walk(i, table, best);
        }

        /// <summary>
        /// П7 (ПК18): the place taken apart — the item of the root's own inventory (the first level, as «Вынуть» takes it out, the
        /// whole stack) that holds the place's K, the mass it takes away (with all it holds) and the K of the rest without it. Null —
        /// K is the root's own (a part without a record holds its items inside its piece), or no item holds it. The rest's K may be
        /// as large (another item of the same piece): the caller compares.
        /// </summary>
        public static PieceSplit Split(PieceItem root, PieceTable table)
        {
            if (root == null) return null;
            var whole = OfPlace(root, table);
            if (whole.T <= 0) return null;
            for (int i = 0; i < root.Items.Count; i++)
            {
                var item = root.Items[i];
                if (item == null || OfPlace(item, table).T < whole.T - Tolerance) continue;
                var rest = new PieceItem
                {
                    Name = root.Name, RecipeKey = root.RecipeKey, DryT = root.DryT, LockedT = root.LockedT, Locked = root.Locked,
                    ResourcesT = root.ResourcesT, Quantity = root.Quantity,
                };
                rest.Items.AddRange(root.Items.Where((_, j) => j != i));
                var restK = OfPlace(rest, table);
                // the root's own piece as large: taking the item out does not lower K (and a whole root's items are in its piece)
                if (restK.Of == root.Name && restK.T >= whole.T - Tolerance) return null;
                return new PieceSplit
                {
                    Index = i, ItemName = item.Name, ItemK = whole.T, ItemT = FullT(item) * Math.Max(1, item.Quantity), RestK = restK.T,
                };
            }
            return null;
        }

        /// <summary>A part with all it holds, t: its dry mass, its resources and its items with theirs, each × its stack.</summary>
        public static double FullT(PieceItem item)
        {
            if (item == null) return 0;
            double t = Clean(item.DryT) + Clean(item.ResourcesT);
            foreach (var i in item.Items)
                if (i != null) t += FullT(i) * Math.Max(1, i.Quantity);
            return t;
        }

        /// <summary>What a brigade or a crane lifts unpacking or packing a module of <paramref name="massT"/> t whose piece is
        /// <paramref name="pieceT"/> (П8, ПК15, the player's ТК12 А — the brigade sets it up piece by piece): the piece, never more
        /// than the whole; the piece not counted (NaN, or not above 0 — a module's piece always is) — the whole; the whole not known
        /// (0: the module did not read) — the piece. Unloading and loading a vessel lift the whole place (Р32) — not this.</summary>
        public static double LiftT(double pieceT, double massT)
        {
            if (!IsPiece(pieceT)) return massT;
            return massT > 0 ? Math.Min(pieceT, massT) : pieceT;
        }

        /// <summary>A counted piece of a module: a number above 0 (NaN — not counted; a recipe's piece is never 0, PieceTable.Parse).
        /// The texts say «its piece weighs» only then, else «the module weighs».</summary>
        public static bool IsPiece(double pieceT) => pieceT > 0 && !double.IsInfinity(pieceT);

        /// <summary>The smallest container of <paramref name="payloadsT"/> (t) that takes a piece of <paramref name="pieceT"/> t
        /// (ПК9, ПК18 б); NaN — none does.</summary>
        public static double SmallestContainer(double pieceT, IEnumerable<double> payloadsT)
        {
            double best = double.NaN;
            if (payloadsT == null) return best;
            foreach (var p in payloadsT)
                if (p > 0 && Fits(pieceT, p) && (double.IsNaN(best) || p < best)) best = p;
            return best;
        }

        static double Clean(double v) => double.IsNaN(v) || double.IsInfinity(v) || v < 0 ? 0 : v;

        /// <summary>The largest piece a container of <paramref name="payloadT"/> t takes (ПК9: K ≤ its payload, a piece just its
        /// size goes in — the tolerance of ParcelMath, 1e-6 t).</summary>
        public static bool Fits(double pieceT, double payloadT) => pieceT <= payloadT + Tolerance;

        /// <summary>ParcelMath's tolerance, t (todo/pieces-tz.md П6: «кусок ровно в размер контейнера влезает»).</summary>
        public const double Tolerance = 1e-6;
    }
}
