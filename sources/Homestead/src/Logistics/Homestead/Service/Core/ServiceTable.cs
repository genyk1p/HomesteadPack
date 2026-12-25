using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;

// The maintenance of ships away from Kerbin (todo/eng-tz.md Э9). No KSP or Unity types: compiled into Homestead.Tests too.
namespace Homestead.Service.Core
{
    /// <summary>Where a wear node is serviced (ДП19): in flight from repair kits and materials; in a workshop; only a yard or Kerbin.</summary>
    public enum ServicePlace { Kit, Shop, Yard }

    /// <summary>A step of complexity (ДП19, ДП20, ДВ5): the kits a node takes as tools, who goes out to it, who else is on board.</summary>
    public sealed class ServiceStep
    {
        public int N;
        public int Kits;
        /// <summary>The kerbal outside, in Kerbalism's CrewSpecs («Engineer@1»).</summary>
        public string Eva;
        /// <summary>All of these on board (each a CrewSpecs of its own; none — empty).</summary>
        public string[] Board = new string[0];
    }

    /// <summary>One wear node of a part: its step and place; a sample — the node is serviced as that part × the multiplier (Э9ж).</summary>
    public sealed class ServiceNode
    {
        public string Type;
        public ServiceStep Step;
        public ServicePlace Place;
        public string Sample;
        public double SampleMult = 1;
        /// <summary>The battery of the part (our mod BatteryAging; БТ15): its place is that of the copy (<see cref="PlaceOf"/>) — it goes by the
        /// battery's mass with the copy's size and cells —, its materials are the battery's own, and it takes no share of the part from the
        /// other nodes.</summary>
        public bool Battery;
        /// <summary>The battery's mass at the part's own size, t; NaN — the part is the battery.</summary>
        public double BatteryT = double.NaN;

        /// <summary>Where the node is serviced on a copy whose battery weighs <paramref name="batteryT"/>: by a kerbal outside up to what a kerbal
        /// carries, heavier — in a workshop. Any other node: the table's place.</summary>
        public ServicePlace PlaceOf(double batteryT, double carryT) =>
            !Battery ? Place : batteryT <= carryT ? ServicePlace.Kit : ServicePlace.Shop;
    }

    /// <summary>
    /// The table of wear nodes (GameData/Homestead/Service/Nodes.cfg, written by tools/gen_service.py from the economy model): per
    /// part as the game knows it, how many wear nodes it has and those that need maintenance; and its battery (БТ15).
    /// </summary>
    public sealed class ServiceTable
    {
        public const string NodeName = "HOMESTEAD_SERVICE";
        /// <summary>The battery's node (<see cref="ServiceNode.Battery"/>): the name of BatteryAging's module.</summary>
        public const string BatteryType = "ModuleBatteryAging";

        sealed class Row
        {
            public int NodesOnPart;
            public ServiceNode[] Nodes;
        }

        /// <summary>ДВ3 Б: the least share of a node a maintenance renews (0,1).</summary>
        public double LeastShare { get; private set; }
        /// <summary>Units of a material in a litre of its tank (1).</summary>
        public double UnitsPerLitre { get; private set; }
        /// <summary>A workshop (ДП21, Э9д): tonnes of work a day with all its output free; the Maintenance a module gives; its power on
        /// board a ship, kW.</summary>
        public double WorkshopTPerDay { get; private set; }
        public double WorkshopOutput { get; private set; }
        public double WorkshopKW { get; private set; }
        /// <summary>The heaviest battery changed in flight, t (what a kerbal outside may carry); the part whose materials a battery is made of.</summary>
        public double CarryT { get; private set; }
        public string BatteryLike { get; private set; }
        /// <summary>ДВ8 Б: litres of each material in a litre of the mixed tank; 1 in all.</summary>
        public readonly Dictionary<string, double> Mix = new Dictionary<string, double>(StringComparer.Ordinal);
        readonly Dictionary<int, ServiceStep> steps = new Dictionary<int, ServiceStep>();
        readonly Dictionary<string, Row> rows = new Dictionary<string, Row>(StringComparer.Ordinal);

        public int Parts => rows.Count;
        public int Nodes => rows.Values.Sum(r => r.Nodes.Length);
        public IEnumerable<string> PartNames => rows.Keys;

        static readonly ServiceNode[] none = new ServiceNode[0];

        /// <summary>The part's nodes that need maintenance (none for a part not in the table).</summary>
        public ServiceNode[] Of(string part) => part != null && rows.TryGetValue(part, out var r) ? r.Nodes : none;

        public ServiceNode Find(string part, string type) => Of(part).FirstOrDefault(n => n.Type == type);

        /// <summary>How many wear nodes the part has: each is served as an equal share of the part (ДП21).</summary>
        public int NodesOnPart(string part) => part != null && rows.TryGetValue(part, out var r) ? r.NodesOnPart : 1;

        /// <summary>Has the part a node of this place. A battery counts as «kit» however heavy: the button «ТО корабля» is on the battery itself
        /// (its real place is the copy's, <see cref="ServiceNode.PlaceOf"/>).</summary>
        public bool Has(string part, ServicePlace place) => Of(part).Any(n => n.Place == place);

        /// <summary>Reads the node <see cref="NodeName"/>. Anything wrong refuses the whole table (FormatException): a ship's
        /// maintenance then says it is off rather than count some nodes wrong. <paramref name="batteries"/> — with the block BATTERIES: only when
        /// the mod whose module they are is there.</summary>
        public static ServiceTable Parse(RawNode n, bool batteries)
        {
            if (n == null) throw new FormatException(NodeName + ": no node");
            var t = new ServiceTable { LeastShare = Num(n, "share"), UnitsPerLitre = Num(n, "unitsPerLitre") };
            if (!(t.LeastShare > 0) || t.LeastShare > 1) throw new FormatException(NodeName + ": «share» is not a share above 0 up to 1");
            if (!(t.UnitsPerLitre > 0)) throw new FormatException(NodeName + ": «unitsPerLitre» is not above 0");
            var shop = n.All("WORKSHOP").ToList();
            if (shop.Count != 1) throw new FormatException(NodeName + ": not one WORKSHOP");
            t.WorkshopTPerDay = Num(shop[0], "tPerDay");
            t.WorkshopOutput = Num(shop[0], "output");
            t.WorkshopKW = Num(shop[0], "kW");
            if (!(t.WorkshopTPerDay > 0) || !(t.WorkshopOutput > 0) || !(t.WorkshopKW >= 0)) throw new FormatException(NodeName + ": bad WORKSHOP");
            foreach (var s in n.All("STEP"))
            {
                int no = Whole(s, "n"), kits = Whole(s, "kits");
                string eva = (s.Get("eva") ?? "").Trim();
                if (no < 1 || kits < 0 || eva.Length == 0 || t.steps.ContainsKey(no))
                    throw new FormatException($"{NodeName}: bad or repeated STEP {no}");
                t.steps[no] = new ServiceStep
                {
                    N = no, Kits = kits, Eva = eva,
                    Board = (s.Get("board") ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray(),
                };
            }
            foreach (var kv in n.All("MIX").SelectMany(x => x.Values))
            {
                if (!Parse(kv.Value, out double v) || v < 0 || string.IsNullOrEmpty(kv.Key) || t.Mix.ContainsKey(kv.Key))
                    throw new FormatException($"{NodeName}: bad MIX of «{kv.Key}»");
                t.Mix[kv.Key] = v;
            }
            if (t.Mix.Count == 0 || Math.Abs(t.Mix.Values.Sum() - 1) > 1e-3)
                throw new FormatException(NodeName + ": MIX missing or not 1 in all");
            var bad = new List<string>();
            foreach (var kv in n.All("PARTS").SelectMany(p => p.Values))
            {
                var row = t.ParseRow(kv.Value);
                if (string.IsNullOrEmpty(kv.Key) || row == null || t.rows.ContainsKey(kv.Key)) bad.Add(kv.Key ?? "(no name)");
                else t.rows[kv.Key] = row;
            }
            if (bad.Count > 0)
                throw new FormatException($"{NodeName}: bad row of {string.Join(", ", bad.Take(10))}" + (bad.Count > 10 ? $" and {bad.Count - 10} more" : ""));
            if (t.rows.Count == 0) throw new FormatException(NodeName + ": no parts");
            if (batteries) t.AddBatteries(n);
            return t;
        }

        /// <summary>The block BATTERIES: a node more on each of its parts, after their rows were checked. It is not one of «nodes on the part»: the
        /// others share the part's mass as they did (БТ15 (7)).</summary>
        void AddBatteries(RawNode n)
        {
            var blocks = n.All("BATTERIES").ToList();
            if (blocks.Count != 1) throw new FormatException($"{NodeName}: {blocks.Count} BATTERIES, not one");
            var b = blocks[0];
            CarryT = Num(b, "carryT");
            BatteryLike = (b.Get("like") ?? "").Trim();
            if (!(CarryT > 0) || BatteryLike.Length == 0 || !steps.TryGetValue(Whole(b, "step"), out var step)) throw new FormatException(NodeName + ": bad step, carryT or like of BATTERIES");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in b.Values.Where(x => x.Key != "step" && x.Key != "carryT" && x.Key != "like"))
            {
                double kg = double.NaN;
                if (string.IsNullOrEmpty(kv.Key) || !seen.Add(kv.Key) || (kv.Value ?? "").Trim() != "self" && (!Parse(kv.Value, out kg) || !(kg > 0)))
                    throw new FormatException($"{NodeName}: bad or repeated battery of «{kv.Key}»");
                var node = new ServiceNode { Type = BatteryType, Step = step, Place = ServicePlace.Kit, Battery = true, BatteryT = kg / 1000 };
                rows[kv.Key] = rows.TryGetValue(kv.Key, out var r)
                    ? new Row { NodesOnPart = r.NodesOnPart, Nodes = r.Nodes.Concat(new[] { node }).ToArray() }
                    : new Row { NodesOnPart = 0, Nodes = new[] { node } };
            }
        }

        /// <summary>«nodes on the part» then «type:step:place[:sample*multiplier]» per node; null — bad.</summary>
        Row ParseRow(string value)
        {
            var cells = (value ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (cells.Length < 2 || !int.TryParse(cells[0], NumberStyles.None, CultureInfo.InvariantCulture, out int count)) return null;
            var nodes = new List<ServiceNode>();
            foreach (string cell in cells.Skip(1))
            {
                var f = cell.Split(':');
                if (f.Length < 3 || f.Length > 4 || f[0].Length == 0 || nodes.Any(x => x.Type == f[0])) return null;
                if (!int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out int step) || !steps.TryGetValue(step, out var s)) return null;
                var node = new ServiceNode { Type = f[0], Step = s };
                switch (f[2])
                {
                    case "kit": node.Place = ServicePlace.Kit; break;
                    case "shop": node.Place = ServicePlace.Shop; break;
                    case "yard": node.Place = ServicePlace.Yard; break;
                    default: return null;
                }
                if (f.Length == 4)
                {
                    int star = f[3].LastIndexOf('*');
                    if (star <= 0 || !Parse(f[3].Substring(star + 1), out double mult) || !(mult > 0)) return null;
                    node.Sample = f[3].Substring(0, star);
                    node.SampleMult = mult;
                }
                nodes.Add(node);
            }
            return count < nodes.Count ? null : new Row { NodesOnPart = count, Nodes = nodes.ToArray() };
        }

        static double Num(RawNode n, string key) => Parse(n.Get(key), out double v) ? v : double.NaN;

        static int Whole(RawNode n, string key) =>
            int.TryParse((n.Get(key) ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : -1;

        static bool Parse(string s, out double v) =>
            double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
