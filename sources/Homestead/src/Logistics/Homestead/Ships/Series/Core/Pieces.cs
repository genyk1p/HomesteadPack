using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Ships.Series.Core
{
    /// <summary>A copy of a ship with its launcher mark (rules СЕР10): its parent by index (−1 — the root or a parent off the
    /// list), the key of the launcher it was marked with ("" — none) and the copy number (0 — none).</summary>
    public sealed class MarkedCopy
    {
        public int Parent = -1;
        public string Key = "";
        public int Inst;
    }

    /// <summary>One piece of a ship: connected copies with one launcher key and one number.</summary>
    public sealed class SeriesPiece2
    {
        public string Key;
        /// <summary>The number it came with (0 — none).</summary>
        public int Inst;
        /// <summary>The number it gets (<see cref="LauncherPieces.Renumber"/>).</summary>
        public int NewInst;
        /// <summary>Indices of its copies in the ship's list, in list order.</summary>
        public readonly List<int> Copies = new List<int>();
    }

    /// <summary>
    /// The launcher pieces of a ship (круг «serial», todo/serial-tz.md Н-10; rules СЕР2, СЕР10, СЕР12): copies marked with a key
    /// are cut into connected pieces of one key and one number — a piece is a copy of the launcher when it is the launcher's
    /// fingerprint (the game's side checks), else it was changed in the ship's craft. Numbers: the first piece of a (key,
    /// number) keeps it; a second piece with the same number (an Alt copy, a symmetry copy) and a piece without a number
    /// (the launcher's own craft, loaded and built on) get new ones after the highest of the key. Pure.
    /// </summary>
    public static class LauncherPieces
    {
        /// <summary>The marked copies cut into connected pieces of one key and one number (links: a copy and its parent with the
        /// same key and number), in the order of their first copy.</summary>
        public static List<SeriesPiece2> Split(IList<MarkedCopy> copies)
        {
            int n = copies.Count;
            var up = Enumerable.Range(0, n).ToArray();
            int Find(int i)
            {
                while (up[i] != i)
                {
                    up[i] = up[up[i]];
                    i = up[i];
                }
                return i;
            }
            bool Marked(int i) => !string.IsNullOrEmpty(copies[i].Key);
            for (int i = 0; i < n; i++)
            {
                int p = copies[i].Parent;
                if (!Marked(i) || p < 0 || p >= n || !Marked(p)) continue;
                if (copies[p].Key != copies[i].Key || copies[p].Inst != copies[i].Inst) continue;
                int a = Find(i), b = Find(p);
                if (a != b) up[Math.Max(a, b)] = Math.Min(a, b);
            }
            var byRoot = new Dictionary<int, SeriesPiece2>();
            var result = new List<SeriesPiece2>();
            for (int i = 0; i < n; i++)
            {
                if (!Marked(i)) continue;
                int r = Find(i);
                if (!byRoot.TryGetValue(r, out var piece))
                {
                    piece = new SeriesPiece2 { Key = copies[i].Key, Inst = copies[i].Inst };
                    byRoot[r] = piece;
                    result.Add(piece);
                }
                piece.Copies.Add(i);
            }
            return result;
        }

        /// <summary>Gives <see cref="SeriesPiece2.NewInst"/> to the pieces that are copies of their launcher
        /// (<paramref name="isCopy"/>): the first piece of a (key, number) keeps it, the rest get the next numbers after the
        /// highest number of the key among all its pieces. Pieces not copies get 0.</summary>
        public static void Renumber(IList<SeriesPiece2> pieces, Func<SeriesPiece2, bool> isCopy)
        {
            foreach (var g in pieces.GroupBy(p => p.Key))
            {
                int next = g.Max(p => p.Inst);
                var used = new HashSet<int>();
                foreach (var p in g)
                {
                    if (!isCopy(p))
                    {
                        p.NewInst = 0;
                        continue;
                    }
                    if (p.Inst > 0 && used.Add(p.Inst)) p.NewInst = p.Inst;
                    else
                    {
                        p.NewInst = ++next;
                        used.Add(p.NewInst);
                    }
                }
            }
        }
    }
}
