using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;

namespace Homestead.Yard.Core
{
    /// <summary>One part of the yard's table: the model's mass of the part and the tonnes of each material in it.</summary>
    public sealed class YardPartRow
    {
        /// <summary>mass_t of the model's part table — the part's config mass (gen_economy.py --strict checks it against the game).</summary>
        public double MassT;
        /// <summary>Tonnes of each material, in the order of <see cref="YardPartTable.Materials"/> (t_AL … t_SP of the table).</summary>
        public double[] Tonnes;
        /// <summary>EnrichedUranium of the part, units of the game's resource (nuclear_parts_out.csv; РС12); 0 — none.</summary>
        public double UraniumUnits;
    }

    /// <summary>
    /// What a part is built of on the colony's yard (todo/shipyard-roster-tz.md, Y-5, portion 7-6в-1; rules_roster.txt РС5, РС12,
    /// РС51): GameData/Homestead/Economy/YardParts.cfg, written by tools/gen_economy.py from the model's part tables (parts_out.csv,
    /// modparts_out.csv) and its uranium table (nuclear_parts_out.csv). Names as the game knows them («.» for a config's «_»).
    /// Pure: compiled into Homestead.Tests too, which read the same generated file.
    /// </summary>
    public sealed class YardPartTable
    {
        public const string NodeName = "HOMESTEAD_YARD_PARTS";
        public const string UraniumNodeName = "URANIUM";
        const string MaterialsKey = "materials", OutsideKey = "outside", UraniumKey = "uranium", MarginKey = "autoMargin";

        /// <summary>The materials in the order of a row's tonnes: the game's resource names.</summary>
        public string[] Materials = new string[0];
        /// <summary>РС51: the material of the whole dry mass of a part outside the tables (MaterialKits).</summary>
        public string Outside;
        /// <summary>РС12: the resource of a nuclear part's uranium (EnrichedUranium), counted in units of the game.</summary>
        public string Uranium;
        /// <summary>РС38: how much faster than the bottleneck the other materials gather at «Авто» (balance.toml [yard]
        /// auto_margin, 0,1); NaN — the table has no such key (then «Авто» does not fill: a hand-made table of the tests).</summary>
        public double AutoMargin = double.NaN;

        readonly Dictionary<string, YardPartRow> rows = new Dictionary<string, YardPartRow>(StringComparer.Ordinal);

        public int Count => rows.Count;
        public int UraniumCount => rows.Values.Count(r => r.UraniumUnits > 0);
        public IEnumerable<string> Names => rows.Keys;

        public bool TryGet(string part, out YardPartRow row)
        {
            row = null;
            return part != null && rows.TryGetValue(part, out row);
        }

        /// <summary>
        /// Reads the node <see cref="NodeName"/>. Anything wrong — a missing key, a row with the wrong count of numbers, a mass not
        /// above 0, a tonnage below 0, a part twice, uranium of a part not in the table — refuses the whole table
        /// (FormatException): the yard then does not take orders rather than count some parts as outside the tables.
        /// </summary>
        public static YardPartTable Parse(RawNode n)
        {
            if (n == null) throw new FormatException($"{NodeName}: no node");
            var t = new YardPartTable
            {
                Materials = (n.Get(MaterialsKey) ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray(),
                Outside = n.Get(OutsideKey)?.Trim(),
                Uranium = n.Get(UraniumKey)?.Trim(),
            };
            if (t.Materials.Length == 0 || t.Materials.Distinct(StringComparer.Ordinal).Count() != t.Materials.Length)
                throw new FormatException($"{NodeName}: «{MaterialsKey}» empty or with a material twice");
            if (string.IsNullOrEmpty(t.Outside) || Array.IndexOf(t.Materials, t.Outside) < 0)
                throw new FormatException($"{NodeName}: «{OutsideKey}» is not one of the materials");
            if (string.IsNullOrEmpty(t.Uranium) || Array.IndexOf(t.Materials, t.Uranium) >= 0)
                throw new FormatException($"{NodeName}: «{UraniumKey}» missing or one of the materials");
            string margin = n.Get(MarginKey);
            if (margin != null)
            {
                if (!Num(margin.Trim(), out double m) || m < 0 || m >= 1)
                    throw new FormatException($"{NodeName}: «{MarginKey}» {margin} is not a share from 0 up to 1");
                t.AutoMargin = m;
            }
            var bad = new List<string>();
            foreach (var kv in n.Values)
            {
                string key = kv.Key?.Trim();
                if (key == MaterialsKey || key == OutsideKey || key == UraniumKey || key == MarginKey) continue;
                var row = ParseRow(kv.Value, t.Materials.Length);
                if (string.IsNullOrEmpty(key) || row == null || t.rows.ContainsKey(key))
                    bad.Add(key ?? "(no name)");
                else
                    t.rows[key] = row;
            }
            var uranium = n.All(UraniumNodeName).ToList();
            if (uranium.Count > 1) bad.Add($"{UraniumNodeName} ×{uranium.Count}");
            foreach (var kv in uranium.SelectMany(u => u.Values))
            {
                string key = kv.Key?.Trim();
                if (key != null && t.rows.TryGetValue(key, out var row) && row.UraniumUnits == 0 && Num(kv.Value, out double u) && u > 0)
                    row.UraniumUnits = u;
                else
                    bad.Add($"{UraniumNodeName}: {key}");
            }
            if (bad.Count > 0)
                throw new FormatException($"{NodeName}: bad row of " + string.Join(", ", bad.Take(10)) +
                                          (bad.Count > 10 ? $" and {bad.Count - 10} more" : ""));
            if (t.rows.Count == 0)
                throw new FormatException($"{NodeName}: no parts");
            return t;
        }

        static YardPartRow ParseRow(string value, int materials)
        {
            var cells = (value ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (cells.Length != 1 + materials) return null;
            if (!Num(cells[0], out double mass) || !(mass > 0)) return null;
            var tonnes = new double[materials];
            for (int i = 0; i < materials; i++)
                if (!Num(cells[1 + i], out tonnes[i]) || tonnes[i] < 0)
                    return null;
            return new YardPartRow { MassT = mass, Tonnes = tonnes };
        }

        static bool Num(string s, out double v) =>
            double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) &&
            !double.IsInfinity(v);
    }

    /// <summary>A part of a ship, or a thing stored in its containers, as the yard counts it: its name and its own dry mass, t.</summary>
    public struct YardPiece
    {
        public string Name;
        public double DryMassT;

        public YardPiece(string name, double dryMassT)
        {
            Name = name;
            DryMassT = dryMassT;
        }
    }

    /// <summary>What a ship is built of on the yard: tonnes by material, uranium units, and which pieces were outside the tables.</summary>
    public sealed class ShipMaterials
    {
        /// <summary>Tonnes by material (every material of the table is a key, 0 if none).</summary>
        public readonly Dictionary<string, double> Tonnes = new Dictionary<string, double>(StringComparer.Ordinal);
        public double UraniumUnits;
        /// <summary>The uranium's resource (the table's <see cref="YardPartTable.Uranium"/>).</summary>
        public string Uranium;
        /// <summary>The sum of the pieces' dry masses, t (a piece with a bad mass counts 0).</summary>
        public double DryMassT;
        public int Pieces;
        /// <summary>РС51: pieces outside the tables, by name -> their dry mass, t (all of it is <see cref="YardPartTable.Outside"/>).</summary>
        public readonly Dictionary<string, double> OutsideT = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Pieces whose dry mass was not a number or below 0 (counted 0): a bug of the caller, the order should refuse.</summary>
        public readonly List<string> BadMass = new List<string>();

        public double TonnesOf(string material) => material != null && Tonnes.TryGetValue(material, out double t) ? t : 0;
    }

    /// <summary>
    /// The materials of a ship on the yard (Y-5; РС5, РС12, РС51). A part of the tables is built of the table's shares of its own
    /// dry mass on the ship: a part as in the table gets exactly its tonnes, a part heavier or lighter than its config (TweakScale,
    /// a variant of B9PartSwitch) the same shares of its mass, uranium too (решено разработчиком: the table has one mass a part).
    /// A part outside the tables — all its dry mass of the table's Outside (MaterialKits). The things in containers are pieces
    /// of their own (РВ2: by the same rules). Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class YardMaterials
    {
        public static ShipMaterials Sum(YardPartTable table, IEnumerable<YardPiece> pieces)
        {
            if (table == null) throw new ArgumentNullException(nameof(table));
            var m = new ShipMaterials { Uranium = table.Uranium };
            foreach (var name in table.Materials) m.Tonnes[name] = 0;
            foreach (var p in pieces ?? Enumerable.Empty<YardPiece>())
            {
                m.Pieces++;
                double mass = p.DryMassT;
                if (double.IsNaN(mass) || double.IsInfinity(mass) || mass < 0)
                {
                    m.BadMass.Add(p.Name ?? "(no name)");
                    continue;
                }
                m.DryMassT += mass;
                if (table.TryGet(p.Name, out var row))
                {
                    double k = mass / row.MassT;
                    for (int i = 0; i < table.Materials.Length; i++)
                        m.Tonnes[table.Materials[i]] += row.Tonnes[i] * k;
                    m.UraniumUnits += row.UraniumUnits * k;
                }
                else
                {
                    m.Tonnes[table.Outside] += mass;
                    string key = p.Name ?? "(no name)";
                    m.OutsideT[key] = (m.OutsideT.TryGetValue(key, out double was) ? was : 0) + mass;
                }
            }
            return m;
        }

        /// <summary>
        /// «Материалы по таблице» of the work's formula (Y-5: work = dry price − materials − EnrichedUranium × unitCost; РС5, РС12):
        /// the tonnes of each material at its price a tonne plus the uranium units at the uranium's unitCost — with the model's
        /// prices this is the model's materials_cost (parts_out.csv, ships_out.csv). shipyard_out.csv's labor_funds_7m is
        /// dry_cost − the seven materials only, without the uranium: it is dry_cost − this only for a ship without uranium.
        /// <paramref name="fundsPerT"/> — the game's price of a tonne (unitCost ÷ density). A material the ship needs without a
        /// price (missing, not a number, below 0) — NaN, its name in <paramref name="noPrice"/>.
        /// </summary>
        public static double Cost(ShipMaterials m, IDictionary<string, double> fundsPerT, double uraniumUnitCost, out string noPrice)
        {
            noPrice = null;
            if (m == null) return 0;
            double sum = 0;
            var missing = new List<string>();
            foreach (var kv in m.Tonnes)
            {
                if (!(kv.Value > 0)) continue;
                if (fundsPerT == null || !fundsPerT.TryGetValue(kv.Key, out double price) || !(price >= 0) || double.IsInfinity(price))
                    missing.Add(kv.Key);
                else
                    sum += kv.Value * price;
            }
            if (m.UraniumUnits > 0)
            {
                if (!(uraniumUnitCost >= 0) || double.IsInfinity(uraniumUnitCost))
                    missing.Add(m.Uranium ?? "uranium");
                else
                    sum += m.UraniumUnits * uraniumUnitCost;
            }
            if (missing.Count == 0) return sum;
            noPrice = string.Join(", ", missing);
            return double.NaN;
        }
    }
}
