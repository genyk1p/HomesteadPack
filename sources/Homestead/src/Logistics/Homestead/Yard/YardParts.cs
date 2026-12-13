using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Homestead.Trials;
using Homestead.Yard.Core;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// The yard's table of materials by part in the game (todo/shipyard-roster-tz.md, Y-5, portion 7-6в-1): node
    /// HOMESTEAD_YARD_PARTS of GameData/Homestead/Economy/YardParts.cfg (tools/gen_economy.py), read once, and the game's price of
    /// a tonne of each material. The placing of a ship (7-6в-2) sums its parts with <see cref="YardMaterials"/>; until then the MCP
    /// procedures below show the table against the game.
    /// </summary>
    public static class YardParts
    {
        static YardPartTable table;
        static bool tried;

        /// <summary>The table; null — and one error in KSP.log — when the file is missing or a row is bad: the yard then takes no
        /// orders rather than count the ship's parts as outside the tables.</summary>
        public static YardPartTable Table
        {
            get
            {
                if (tried) return table;
                tried = true;
                try
                {
                    var nodes = GameDatabase.Instance.GetConfigNodes(YardPartTable.NodeName);
                    if (nodes == null || nodes.Length != 1)
                    {
                        Debug.LogError($"[Homestead] yard: {nodes?.Length ?? 0} {YardPartTable.NodeName} nodes in GameData (need one, " +
                                       "GameData/Homestead/Economy/YardParts.cfg) — the yard takes no orders");
                        return null;
                    }
                    table = YardPartTable.Parse(TrialsScenario.ToRaw(nodes[0]));
                    Debug.Log($"[Homestead] yard: materials of {table.Count} parts read ({table.UraniumCount} with " +
                              $"{table.Uranium}), materials {string.Join(", ", table.Materials)}, outside the tables {table.Outside}");
                }
                catch (FormatException e)
                {
                    Debug.LogError($"[Homestead] yard: {e.Message} — the yard takes no orders (run KSPMods/Homestead/tools/gen_economy.py)");
                    table = null;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] yard: reading the materials of parts failed (a bug) — the yard takes no orders: {e}");
                    table = null;
                }
                return table;
            }
        }

        /// <summary>The game's price of a tonne of a resource (unitCost ÷ density of its definition); NaN — no definition or no
        /// density.</summary>
        public static double FundsPerT(string resource)
        {
            var def = resource == null ? null : PartResourceLibrary.Instance?.GetDefinition(resource);
            return def != null && def.density > 0 ? def.unitCost / def.density : double.NaN;
        }

        /// <summary>The game's price of a unit of a resource; NaN — no definition.</summary>
        public static double UnitCost(string resource)
        {
            var def = resource == null ? null : PartResourceLibrary.Instance?.GetDefinition(resource);
            return def != null ? def.unitCost : double.NaN;
        }

        /// <summary>«Материалы по таблице» of a ship at the game's prices (Y-5; <see cref="YardMaterials.Cost"/>).</summary>
        public static double Cost(ShipMaterials m, out string noPrice)
        {
            var t = Table;
            var prices = new Dictionary<string, double>();
            foreach (var name in t?.Materials ?? new string[0])
                prices[name] = FundsPerT(name);
            return YardMaterials.Cost(m, prices, UnitCost(m?.Uranium ?? t?.Uranium), out noPrice);
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Yard.YardParts)

        /// <summary>The table against the game: its parts the game has not, parts whose config mass is not the table's, the
        /// materials' prices.</summary>
        public static string McpCheck()
        {
            var t = Table;
            if (t == null) return "no table (see KSP.log: [Homestead] yard)";
            var sb = new StringBuilder();
            sb.AppendLine($"table: {t.Count} parts, {t.UraniumCount} with {t.Uranium}; outside the tables -> {t.Outside}");
            var gone = new List<string>();
            var other = new List<string>();
            var otherDry = new List<string>();
            int hidden = 0;
            foreach (var name in t.Names)
            {
                var ap = PartLoader.getPartInfoByName(name);
                if (ap?.partPrefab == null)
                {
                    gone.Add(name);
                    continue;
                }
                if (ap.TechHidden) hidden++;
                t.TryGet(name, out var row);
                double tol = Math.Max(1e-6, 1e-6 * row.MassT);
                if (Math.Abs(ap.partPrefab.mass - row.MassT) > tol)
                    other.Add($"{name} {F(ap.partPrefab.mass)} t, table {F(row.MassT)} t");
                double dry = PrefabDryT(ap);
                if (Math.Abs(dry - row.MassT) > tol)
                    otherDry.Add($"{name} {F(dry)} t, table {F(row.MassT)} t");
            }
            sb.AppendLine($"not parts of the game: {gone.Count}{(gone.Count > 0 ? " — " + string.Join(", ", gone.Take(20)) : "")}");
            sb.AppendLine($"prefab Part.mass not the table's: {other.Count}{(other.Count > 0 ? " — " + string.Join("; ", other.Take(20)) : "")}");
            sb.AppendLine($"prefab dry mass (with the modules' mass) not the table's: {otherDry.Count}" +
                          (otherDry.Count > 0 ? " — " + string.Join("; ", otherDry.Take(30)) : ""));
            sb.AppendLine($"hidden (TechHidden) among them: {hidden}");
            int loaded = PartLoader.LoadedPartsList?.Count ?? 0;
            int outside = PartLoader.LoadedPartsList?.Count(ap => ap != null && !t.TryGet(ap.name, out _) && !ap.TechHidden) ?? 0;
            sb.AppendLine($"parts of the game: {loaded}; not hidden and outside the tables: {outside}");
            foreach (var name in t.Materials)
                sb.AppendLine($"  {name}: {F(FundsPerT(name))} funds a t");
            sb.Append($"  {t.Uranium}: {F(UnitCost(t.Uranium))} funds a unit");
            return sb.ToString();
        }

        /// <summary>
        /// The materials of a craft file, each part at its table mass (the config's — as the model's ships_out.csv counts it; a part
        /// outside the tables at <see cref="PrefabDryT"/>): the parts of its PART nodes and the things stored in their inventories.
        /// Also the sum of <see cref="PrefabDryT"/> and the parts where it differs most from the table — the prefab's modules are
        /// not a placed part's (a tank switch of a prefab is not set up), so only a loaded ship gives the dry mass the placing of
        /// 7-6в-2 counts. <paramref name="path"/> — a .craft file, absolute or relative to the game's folder.
        /// </summary>
        public static string McpCraft(string path)
        {
            var t = Table;
            if (t == null) return "no table (see KSP.log: [Homestead] yard)";
            string full = Path.IsPathRooted(path) ? path : Path.Combine(KSPUtil.ApplicationRootPath, path);
            if (!File.Exists(full)) return $"no file {full}";
            var craft = ConfigNode.Load(full);
            if (craft == null) return $"not a config: {full}";
            var pieces = new List<YardPiece>();
            var unknown = new List<string>();
            var prefab = new Dictionary<string, double[]>();   // name -> table mass, prefab dry mass, count
            int stored = 0;
            foreach (ConfigNode part in craft.GetNodes("PART"))
            {
                Add(t, PartName(part.GetValue("part")), pieces, unknown, prefab);
                foreach (ConfigNode module in part.GetNodes("MODULE"))
                {
                    if (module.GetValue("name") != "ModuleInventoryPart") continue;
                    foreach (ConfigNode slot in module.GetNode("STOREDPARTS")?.GetNodes("STOREDPART") ?? new ConfigNode[0])
                    {
                        int qty = int.TryParse(slot.GetValue("quantity"), out int q) && q > 0 ? q : 1;
                        for (int i = 0; i < qty; i++)
                            Add(t, slot.GetValue("partName"), pieces, unknown, prefab);
                        stored += qty;
                    }
                }
            }
            var m = YardMaterials.Sum(t, pieces);
            double cost = Cost(m, out string noPrice);
            var sb = new StringBuilder();
            sb.AppendLine($"{Path.GetFileName(full)}: {m.Pieces} pieces ({stored} stored), dry {F(m.DryMassT)} t (table masses)");
            foreach (var name in t.Materials)
                sb.AppendLine($"  {name}: {F(m.TonnesOf(name))} t");
            sb.AppendLine($"  {t.Uranium}: {F(m.UraniumUnits)} units");
            sb.AppendLine($"materials at the game's prices: {(noPrice == null ? F(cost) : "no price of " + noPrice)} funds");
            sb.AppendLine($"outside the tables: {m.OutsideT.Count}" +
                          (m.OutsideT.Count > 0 ? " — " + string.Join(", ", m.OutsideT.Select(kv => $"{kv.Key} {F(kv.Value)} t")) : ""));
            sb.AppendLine($"not parts of the game (not counted): {unknown.Count}" + (unknown.Count > 0 ? " — " + string.Join(", ", unknown) : ""));
            double prefabSum = prefab.Values.Sum(v => v[1] * v[2]);
            var most = prefab.Where(kv => Math.Abs(kv.Value[1] - kv.Value[0]) > 1e-6)
                .OrderByDescending(kv => Math.Abs(kv.Value[1] - kv.Value[0]) * kv.Value[2]).Take(10)
                .Select(kv => $"{kv.Key} ×{kv.Value[2]}: {F(kv.Value[1])} t, table {F(kv.Value[0])} t");
            sb.Append($"prefab dry masses (with the modules' mass): {F(prefabSum)} t; most other than the table: " + string.Join("; ", most));
            return sb.ToString();
        }

        /// <summary>«part = name_persistentId» of a craft's PART -> the part's name (the id after the last «_»).</summary>
        static string PartName(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            int i = value.LastIndexOf('_');
            return i > 0 && value.Substring(i + 1).All(char.IsDigit) ? value.Substring(0, i) : value;
        }

        static void Add(YardPartTable t, string name, List<YardPiece> pieces, List<string> unknown, Dictionary<string, double[]> prefab)
        {
            var ap = string.IsNullOrEmpty(name) ? null : PartLoader.getPartInfoByName(name);
            if (ap?.partPrefab == null)
            {
                unknown.Add(name ?? "(no name)");
                return;
            }
            // by the game's name: an old name of a craft is the game's new part (liquidEngine1-2 -> liquidEngineMainsail.v2)
            double dry = PrefabDryT(ap);
            double mass = t.TryGet(ap.name, out var row) ? row.MassT : dry;
            pieces.Add(new YardPiece(ap.name, mass));
            if (!prefab.TryGetValue(ap.name, out var v)) prefab[ap.name] = v = new[] { mass, dry, 0.0 };
            v[2]++;
        }

        /// <summary>The prefab's dry mass, t: its Part.mass and its modules' mass, as the stock sums a ship's dry mass (some parts
        /// keep a part of their mass in a module: a Bluedog part's Part.mass is even below 0). Seen in the game (2026-11-29): 240
        /// parts of the table differ from their config mass so, and moon_crew_1 sums 143 t against 186 t of the config — the
        /// prefab's modules (tank switches) are not those of a placed part, so this is only a hint; the placing counts a loaded
        /// ship. The prefab's inventory is empty, so no stored things are in it.</summary>
        public static double PrefabDryT(AvailablePart ap)
        {
            var p = ap?.partPrefab;
            if (p == null) return double.NaN;
            return p.mass + p.GetModuleMass(p.mass, ModifierStagingSituation.CURRENT);
        }

        static string F(double v) => double.IsNaN(v) ? "NaN" : v.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
