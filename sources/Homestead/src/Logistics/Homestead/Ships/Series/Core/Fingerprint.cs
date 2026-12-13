using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Homestead.Ships.Series.Core
{
    /// <summary>One copy of a launcher as its fingerprint sees it (todo/serial-tz.md Н-2; rules СЕР11): from a live part in the
    /// editor or a PART node of a craft file (Ships/Series/SeriesCopies.cs).</summary>
    public sealed class SeriesCopy
    {
        /// <summary>The copy's own id in its source (a craft's «name_craftID», a persistentId): only to tell links.</summary>
        public string Id;
        /// <summary>The game's part name.</summary>
        public string Part;
        /// <summary>TweakScale's currentScale, invariant text ("" — the part has none).</summary>
        public string Scale = "";
        /// <summary>The tanks: names of its resources with room, sorted, comma separated — the set, not the amounts.</summary>
        public string Tanks = "";
        /// <summary>Its dry price without the markup of experience (ShipCopies.DryBase), funds; may be below zero.</summary>
        public double Dry;
        /// <summary>Its dry mass, t.</summary>
        public double Mass;
        /// <summary>The work share of its part (LaborShare.cfg, ФН40).</summary>
        public double LaborShare;
        /// <summary>A fairing or a shroud (balance [serial].fairing_modules): its shape is built around the payload of the ship it
        /// stands in, so its price and mass are not compared.</summary>
        public bool Fairing;

        /// <summary>The exact part of the copy: part, scale, tanks — what the key is made of.</summary>
        public string Shape => Part + "|" + Scale + "|" + Tanks;

        /// <summary>The work in its price, funds (ФН40: work share × dry price, never below zero; rules СЕР5).</summary>
        public double Work => LaborShare * Math.Max(0, Dry);

        public override string ToString() => Shape + " " + Dry.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>A launcher's copies and the links between them (by index in <see cref="Copies"/>).</summary>
    public sealed class SeriesPiece
    {
        public readonly List<SeriesCopy> Copies = new List<SeriesCopy>();
        public readonly List<KeyValuePair<int, int>> Links = new List<KeyValuePair<int, int>>();

        /// <summary>Copies with the links given by their ids (parent id -> child ids); a link to an id not here is dropped.</summary>
        public static SeriesPiece Of(IEnumerable<SeriesCopy> copies, IEnumerable<KeyValuePair<string, string>> parentChild)
        {
            var piece = new SeriesPiece();
            piece.Copies.AddRange(copies);
            var index = new Dictionary<string, int>();
            for (int i = 0; i < piece.Copies.Count; i++)
                if (piece.Copies[i].Id != null) index[piece.Copies[i].Id] = i;
            if (parentChild != null)
                foreach (var kv in parentChild)
                    if (kv.Key != null && kv.Value != null && index.TryGetValue(kv.Key, out int a) && index.TryGetValue(kv.Value, out int b) && a != b)
                        piece.Links.Add(new KeyValuePair<int, int>(a, b));
            return piece;
        }

        public double Work => Copies.Sum(c => c.Work);
    }

    /// <summary>
    /// The fingerprint of a launcher (rules СЕР11, СЕР7, СЕР8): the key — the exact part: the copies' shapes (part, TweakScale scale,
    /// set of tanks) and the links between them as pairs without direction (the Root tool turns links, it does not change the
    /// launcher); the copies' dry price and mass are compared with the key's copies within a tolerance (balance [serial]
    /// fingerprint_tol), never put into the key: numbers at the edge of a rounding would give two keys. Fairings and shrouds are
    /// compared by shape only. The changed share of an edit and what it keeps of the series (СЕР7). Pure: no game types.
    /// </summary>
    public static class Fingerprint
    {
        /// <summary>The text the key is a hash of: sorted shapes, then sorted links «shape|shape» (each pair sorted).</summary>
        public static string Canonical(SeriesPiece piece)
        {
            var sb = new StringBuilder();
            foreach (var s in piece.Copies.Select(c => c.Shape).OrderBy(s => s, StringComparer.Ordinal))
                sb.Append(s).Append('\n');
            sb.Append("--\n");
            foreach (var e in piece.Links.Select(l => Pair(piece.Copies[l.Key].Shape, piece.Copies[l.Value].Shape)).OrderBy(s => s, StringComparer.Ordinal))
                sb.Append(e).Append('\n');
            return sb.ToString();
        }

        static string Pair(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? a + "<>" + b : b + "<>" + a;

        /// <summary>The launcher's key: 16 hex characters of SHA-256 of <see cref="Canonical"/>.</summary>
        public static string Key(SeriesPiece piece)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(Canonical(piece)));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        /// <summary>Two numbers equal within the share <paramref name="tol"/> of the larger (both near zero — equal).</summary>
        public static bool Near(double a, double b, double tol)
        {
            double big = Math.Max(Math.Abs(a), Math.Abs(b));
            return big < 1e-9 || Math.Abs(a - b) <= tol * big;
        }

        static bool Same(SeriesCopy a, SeriesCopy b, double tol) =>
            a.Shape == b.Shape && (a.Fairing || b.Fairing || Near(a.Dry, b.Dry, tol) && Near(a.Mass, b.Mass, tol));

        /// <summary>Pairs copies of <paramref name="a"/> and <paramref name="b"/> that are the same copy (shape; price and mass
        /// within <paramref name="tol"/>, a fairing by shape): by shape, cheapest with cheapest. Returns the unpaired of each.</summary>
        public static void Match(IList<SeriesCopy> a, IList<SeriesCopy> b, double tol, out List<SeriesCopy> onlyA, out List<SeriesCopy> onlyB)
        {
            onlyA = new List<SeriesCopy>();
            onlyB = new List<SeriesCopy>();
            var groupsB = b.GroupBy(c => c.Shape).ToDictionary(g => g.Key, g => g.OrderBy(c => c.Dry).ThenBy(c => c.Mass).ToList());
            foreach (var g in a.GroupBy(c => c.Shape))
            {
                var left = groupsB.TryGetValue(g.Key, out var lb) ? lb : new List<SeriesCopy>();
                foreach (var ca in g.OrderBy(c => c.Dry).ThenBy(c => c.Mass))
                {
                    int i = left.FindIndex(cb => Same(ca, cb, tol));
                    if (i >= 0) left.RemoveAt(i);
                    else onlyA.Add(ca);
                }
                groupsB[g.Key] = left;
            }
            foreach (var rest in groupsB.Values) onlyB.AddRange(rest);
        }

        /// <summary>Whether <paramref name="piece"/> is the launcher of <paramref name="key"/> with the copies
        /// <paramref name="keyCopies"/>: the same key, and every copy has its pair within <paramref name="tol"/>.</summary>
        public static bool Matches(SeriesPiece piece, string key, IList<SeriesCopy> keyCopies, double tol)
        {
            if (piece == null || keyCopies == null || Key(piece) != key) return false;
            Match(piece.Copies, keyCopies, tol, out var a, out var b);
            return a.Count == 0 && b.Count == 0;
        }

        /// <summary>
        /// Rules СЕР7: the share of changed work from <paramref name="anchor"/> to <paramref name="now"/> — (work of the anchor's
        /// copies not in the new one + work of the copies added) ÷ work of the larger of the two, at most 1. Copies are the same
        /// by <see cref="Match"/>.
        /// </summary>
        public static double ChangedShare(IList<SeriesCopy> anchor, IList<SeriesCopy> now, double tol)
        {
            Match(anchor, now, tol, out var gone, out var added);
            double big = Math.Max(anchor.Sum(c => c.Work), now.Sum(c => c.Work));
            if (!(big > 0)) return gone.Count + added.Count > 0 ? 1 : 0;
            return Math.Min(1, (gone.Sum(c => c.Work) + added.Sum(c => c.Work)) / big);
        }

        /// <summary>Rules СЕР7: what an edit keeps of the anchor's series — max(0, 1 − reset_per_share × s).</summary>
        public static double Keep(double changedShare, double resetPerShare) => Math.Max(0, 1 - resetPerShare * Math.Max(0, changedShare));
    }
}
