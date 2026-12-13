using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Ships.Series.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The series of launchers (круг «serial», todo/serial-tz.md Н-3; rules СЕР3, СЕР4, СЕР7, СЕР11): per key of a launcher —
    /// k (built copies; fractional after an edit), its anchor (the version k last grew on: an edit counts its changed share from
    /// there), the tonnes of its rating and its copies (what a piece is compared with: price and mass within the tolerance are not
    /// in the key). Saved as node SERIES next to EXPERIENCE, read and written first with it; a node that could not be read is
    /// written back as it was (never replaced by an empty one, as EXPERIENCE). k never goes down: an edit and a deleted file do
    /// not touch it (СЕР7). The game's side is Ships/Series/SeriesRegistry.cs.
    /// </summary>
    public partial class FinanceScenario
    {
        /// <summary>One launcher of the series.</summary>
        public sealed class Launcher
        {
            public string Key;
            /// <summary>Built copies (СЕР4), fractional after an edit (СЕР7).</summary>
            public double K;
            /// <summary>The key of the version this one counts an edit from (itself once it has built a copy).</summary>
            public string Anchor;
            /// <summary>Tonnes of its rating (LauncherRating), 0 — not known.</summary>
            public int Tonnes;
            /// <summary>The name of its file in the folder when last seen (for the windows; several files may share a key).</summary>
            public string Name = "";
            /// <summary>Taken in as an edit of a launcher from a file not saved by LauncherRating's button (СЕР1, Br2-2): its rating
            /// may be old. Cleared when LauncherRating saves it.</summary>
            public bool ByStock;
            public readonly List<SeriesCopy> Copies = new List<SeriesCopy>();
        }

        readonly Dictionary<string, Launcher> launchers = new Dictionary<string, Launcher>();
        /// <summary>The saved SERIES node when it could not be read: written back as it was.</summary>
        ConfigNode unreadSeries;
        /// <summary>Nodes of SERIES this version does not read (ROUTE_DRAFT of stage 4): kept as they are.</summary>
        readonly List<ConfigNode> otherSeries = new List<ConfigNode>();

        public Launcher SeriesLauncher(string key) => key != null && launchers.TryGetValue(key, out var l) ? l : null;

        public IEnumerable<Launcher> SeriesLaunchers => launchers.Values;

        /// <summary>Whether the series could be read (a node it could not read is kept, nothing new is written into it).</summary>
        public bool SeriesReadable => unreadSeries == null;

        /// <summary>A new launcher, or the one of this key.</summary>
        public Launcher AddSeriesLauncher(string key, double k, string anchor, int tonnes, string name, IEnumerable<SeriesCopy> copies)
        {
            if (launchers.TryGetValue(key, out var was)) return was;
            var l = new Launcher { Key = key, K = Math.Max(0, k), Anchor = string.IsNullOrEmpty(anchor) ? key : anchor, Tonnes = tonnes, Name = name ?? "" };
            l.Copies.AddRange(copies);
            launchers[key] = l;
            return l;
        }

        /// <summary>Rules СЕР4: built copies of <paramref name="key"/> (a liftoff, a trip of a route); its anchor is itself from
        /// now on (an edit counts from the last version that grew).</summary>
        public void AddSeriesUnits(string key, double units)
        {
            if (!(units > 0) || double.IsInfinity(units) || !launchers.TryGetValue(key, out var l)) return;
            l.K += units;
            l.Anchor = l.Key;
        }

        /// <summary>For tests through MCP: k of a launcher set by hand.</summary>
        public void SetSeriesK(string key, double k)
        {
            if (launchers.TryGetValue(key, out var l)) l.K = Math.Max(0, k);
        }

        static readonly CultureInfo SeriesInv = CultureInfo.InvariantCulture;

        /// <summary>For tests through MCP (McpSeries, todo/serial-tz.md СЕР-М): the launchers of the series, one a line
        /// «key k anchor tonnes copies name»; with <paramref name="setKey"/> — its k set to <paramref name="setK"/> first.</summary>
        public string McpSeries(string setKey = "", double setK = -1)
        {
            if (!string.IsNullOrEmpty(setKey) && setK >= 0)
            {
                if (!launchers.ContainsKey(setKey)) return "no launcher " + setKey;
                SetSeriesK(setKey, setK);
            }
            return string.Join("\n", launchers.Values.OrderBy(l => l.Name, StringComparer.Ordinal).Select(l =>
                $"{l.Key} {l.K.ToString("0.####", SeriesInv)} {l.Anchor} {l.Tonnes} {l.Copies.Count} {l.Name}"));
        }

        /// <summary>A number of SERIES: missing — 0; there but unreadable — thrown, so the whole node is kept as it was (a k read
        /// as 0 would be written back as 0 and the series lost).</summary>
        static double Strict(ConfigNode n, string key)
        {
            string s = n.GetValue(key);
            if (s == null) return 0;
            if (double.TryParse(s, NumberStyles.Float, SeriesInv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)) return v;
            throw new FormatException($"SERIES {n.name}: {key} = «{s}»");
        }

        void LoadSeries(ConfigNode node)
        {
            launchers.Clear();
            otherSeries.Clear();
            unreadSeries = null;
            var sn = node.GetNode("SERIES");
            if (sn == null) return;
            try
            {
                foreach (var ln in sn.GetNodes("LAUNCHER"))
                {
                    string key = ln.GetValue("key");
                    if (string.IsNullOrEmpty(key)) continue;
                    var l = new Launcher
                    {
                        Key = key, K = Math.Max(0, Strict(ln, "k")), Anchor = ln.GetValue("anchor") ?? key, Tonnes = (int)Strict(ln, "tonnes"),
                        Name = ln.GetValue("name") ?? "", ByStock = ln.GetValue("byStock") == "True",
                    };
                    var cn = ln.GetNode("COPIES");
                    if (cn != null)
                        foreach (var c in cn.GetNodes("COPY"))
                            l.Copies.Add(new SeriesCopy
                            {
                                Part = c.GetValue("part") ?? "", Scale = c.GetValue("scale") ?? "", Tanks = c.GetValue("tanks") ?? "",
                                Dry = Strict(c, "dry"), Mass = Strict(c, "mass"), Fairing = c.GetValue("fairing") == "1",
                                LaborShare = Finances.Model?.LaborShare(c.GetValue("part") ?? "") ?? 0,
                            });
                    launchers[key] = l;
                }
                foreach (var other in sn.GetNodes())
                    if (other.name != "LAUNCHER") otherSeries.Add(other.CreateCopy());
            }
            catch (Exception e)
            {
                launchers.Clear();
                otherSeries.Clear();
                unreadSeries = sn.CreateCopy();
                Debug.LogError($"[Homestead] series: the launchers' series not read — kept in the save as it is; launchers have no " +
                               $"series until the game is loaded again: {e}");
            }
        }

        void SaveSeries(ConfigNode node)
        {
            if (unreadSeries != null)
            {
                node.AddNode("SERIES", unreadSeries.CreateCopy());
                return;
            }
            if (launchers.Count == 0 && otherSeries.Count == 0) return;
            var sn = node.AddNode("SERIES");
            foreach (var l in launchers.Values.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var ln = sn.AddNode("LAUNCHER");
                ln.AddValue("key", l.Key);
                ln.AddValue("k", l.K.ToString("R", SeriesInv));
                ln.AddValue("anchor", l.Anchor);
                ln.AddValue("tonnes", l.Tonnes);
                ln.AddValue("name", l.Name);
                if (l.ByStock) ln.AddValue("byStock", "True");
                var cn = ln.AddNode("COPIES");
                foreach (var c in l.Copies)
                {
                    var n = cn.AddNode("COPY");
                    n.AddValue("part", c.Part);
                    n.AddValue("scale", c.Scale);
                    n.AddValue("tanks", c.Tanks);
                    n.AddValue("dry", c.Dry.ToString("R", SeriesInv));
                    n.AddValue("mass", c.Mass.ToString("R", SeriesInv));
                    if (c.Fairing) n.AddValue("fairing", "1");
                }
            }
            foreach (var other in otherSeries) sn.AddNode(other.CreateCopy());
        }
    }
}
