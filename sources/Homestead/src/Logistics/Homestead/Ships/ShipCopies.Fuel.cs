using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// Resources of a flown ship of the list (todo/finance-module-tz.md, decisions Ф28 А and Ф29 А of the questions Д-fin-9 and
    /// Д-fin-10):
    /// <list type="bullet">
    /// <item>at its queueing every copy keeps the level of its resources (field «resFirst» of Homestead_PartRecord, written by
    /// ShipCopies.PriceCopy; a flown ship is never queued again, so this is its first level);</item>
    /// <item>«to the list» carries the ceiling of what is left (<see cref="CarryResourceCeiling"/>): «paidRes» of the flown copies
    /// becomes what the rest would have brought there — burnt resources leave the ceiling, so it never piles up;</item>
    /// <item>its rollout tops the tanks up to the first level at today's prices (<see cref="TopUp"/>): a tank empty at the
    /// first queueing stays empty, nothing above the level is drained; what the top-up costs is added to «paidRes».</item>
    /// </list>
    /// Copies without the fields (a ship from before 0.7.1, a part made in flight) are left as they are.
    /// </summary>
    internal static partial class ShipCopies
    {
        public const string FirstLevelKey = "resFirst";

        /// <summary>«name=amount;…» of a copy's resources, invariant numbers.</summary>
        static string Levels(Source s) =>
            string.Join(";", s.Amounts.Select(a => a.Key.name + "=" + a.Value.ToString("R", Inv)));

        static Dictionary<string, double> ParseLevels(string text)
        {
            var d = new Dictionary<string, double>();
            if (string.IsNullOrEmpty(text)) return d;
            foreach (var pair in text.Split(';'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                if (double.TryParse(pair.Substring(eq + 1), NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v))
                    d[pair.Substring(0, eq)] = Math.Max(0, v);
            }
            return d;
        }


        /// <summary>All copies of a craft, its stored items too: PART node and how many pieces it stands for (a stack is one
        /// node; its fields are per piece).</summary>
        static IEnumerable<KeyValuePair<ConfigNode, int>> PartNodes(ConfigNode craft)
        {
            foreach (var pn in craft.GetNodes("PART"))
                foreach (var n in WithItems(pn, 1, 0))
                    yield return n;
        }

        static IEnumerable<KeyValuePair<ConfigNode, int>> WithItems(ConfigNode pn, int quantity, int depth)
        {
            yield return new KeyValuePair<ConfigNode, int>(pn, quantity);
            if (depth >= MaxDepth) yield break;
            var inv = pn.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == InventoryModule);
            foreach (var it in Items(inv))
                foreach (var n in WithItems(it.Value, (int)Math.Min((long)quantity * it.Key, MaxQuantity), depth + 1))
                    yield return n;
        }

        /// <summary>Mass, t, of the resources in a craft: in its parts' own tanks and in the parts stored in their inventories (a stack by
        /// its quantity). The game counts the second into the mass of the part that holds them (ModuleInventoryPart.GetModuleMass).</summary>
        public static void ResourceMass(ConfigNode craft, out double own, out double stored)
        {
            own = stored = 0;
            foreach (var pn in craft.GetNodes("PART"))
            {
                bool item = false;   // the part itself comes first
                foreach (var kv in WithItems(pn, 1, 0))
                {
                    double t = kv.Value * FromNode(kv.Key).ResMass;
                    if (item) stored += t; else own += t;
                    item = true;
                }
            }
        }

        /// <summary>
        /// Ф28 А: what the top-up of a flown ship to the level of its first queueing costs today (Σ missing × unitCost; a stack
        /// of items counts by its quantity). With <paramref name="apply"/> the craft's tanks are filled and «paidRes» of each
        /// copy grows by its top-up (Ф29 А: the top-up is paid for). <paramref name="units"/> — what is added, by resource.
        /// </summary>
        public static double TopUp(ConfigNode craft, bool apply, Dictionary<string, double> units = null)
        {
            double cost = 0;
            foreach (var pn in craft.GetNodes("PART"))
                cost += TopUpCopy(pn, 1, 0, apply, units);
            return cost;
        }

        static double TopUpCopy(ConfigNode pn, int quantity, int depth, bool apply, Dictionary<string, double> units)
        {
            double cost = 0;
            var s = FromNode(pn);
            string levels = s.Record?.GetValue(FirstLevelKey);
            // the level of an older save (Saves/Core/ReplacedResource): the tank turns over when the ship loads, a ship still in the store holds the old resource
            if (pn.GetNodes("RESOURCE").All(r => r.GetValue("name") != Homestead.Saves.Core.ReplacedResource.From))
                levels = Homestead.Saves.Core.ReplacedResource.Amounts(levels, ';', Homestead.Saves.Core.ReplacedResource.Share);
            var first = ParseLevels(levels);
            if (first.Count > 0)
            {
                double mine = 0;
                foreach (var rn in pn.GetNodes("RESOURCE"))
                {
                    string name = rn.GetValue("name") ?? "";
                    if (!first.TryGetValue(name, out double level)) continue;
                    var def = PartResourceLibrary.Instance?.GetDefinition(name);
                    if (def == null) continue;
                    double amount = D(rn.GetValue("amount"), 0), max = D(rn.GetValue("maxAmount"), 0);
                    if (max <= 0) continue;   // no room now (a tank switched in flight): nothing fits, nothing is charged
                    double target = Math.Min(level, max);
                    if (amount >= target - 1e-9) continue;
                    double add = target - amount;
                    mine += add * def.unitCost;
                    if (units != null)
                    {
                        units.TryGetValue(name, out double was);
                        units[name] = was + add * quantity;
                    }
                    if (apply) rn.SetValue("amount", target.ToString("R", Inv), true);
                }
                if (apply && mine > 0)
                    s.Record.SetValue("paidRes", (Math.Max(0, D(s.Record.GetValue("paidRes"), 0)) + mine).ToString("R", Inv), true);
                cost += quantity * mine;
            }
            if (depth < MaxDepth)
                foreach (var it in Items(s.Inventory))
                    cost += TopUpCopy(it.Value, (int)Math.Min((long)quantity * it.Key, MaxQuantity), depth + 1, apply, units);
            return cost;
        }

        /// <summary>
        /// Ф29 А, «to the list» without money: the ceiling of a flown ship's resources becomes what they would have brought at
        /// this recovery — min(Σ left × factor, Σ ceilings) over its flown copies with the field, shared by what is left in
        /// them. Copies that have not flown keep theirs (their ceiling is what was paid). Returns the new ceiling.
        /// </summary>
        public static double CarryResourceCeiling(ConfigNode craft, double factor)
        {
            var flown = new List<KeyValuePair<Source, int>>();
            foreach (var kv in PartNodes(craft))
            {
                var s = FromNode(kv.Key);
                bool f = false;
                if (s.Record == null || !s.Record.TryGetValue("flown", ref f) || !f) continue;
                if (string.IsNullOrEmpty(s.Record.GetValue("paidRes"))) continue;
                flown.Add(new KeyValuePair<Source, int>(s, kv.Value));
            }
            double sumLeft = flown.Sum(x => x.Value * Math.Max(0, x.Key.ResNow));
            double ceiling = flown.Sum(x => x.Value * Math.Max(0, D(x.Key.Record.GetValue("paidRes"), 0)));
            double carried = Math.Min(sumLeft * Math.Max(0, factor), ceiling);
            foreach (var x in flown)
            {
                // per piece, as «paidRes» is
                double perPiece = sumLeft > 0 ? carried * Math.Max(0, x.Key.ResNow) / sumLeft : 0;
                x.Key.Record.SetValue("paidRes", perPiece.ToString("R", Inv), true);
            }
            return carried;
        }

        /// <summary>A ship loaded into the editor (Ships/PocketsWatch.cs): every copy there is new — «flown», «refit», «paid»,
        /// «paidRes», «resFirst» and «repairOnStart» of its parts and of the items in their containers are cleared. Returns how
        /// many copies had a mark.</summary>
        public static int ClearMarks(ShipConstruct ship)
        {
            int n = 0;
            foreach (Part p in ship.parts)
            {
                if (p == null) continue;
                var rec = p.Modules.GetModule<Homestead_PartRecord>();
                if (rec != null && (rec.flown || rec.refit || !string.IsNullOrEmpty(rec.paid) || !string.IsNullOrEmpty(rec.paidRes)
                                    || !string.IsNullOrEmpty(rec.resFirst) || !string.IsNullOrEmpty(rec.repairOnStart)))
                {
                    rec.flown = false;
                    rec.refit = false;
                    rec.paid = rec.paidRes = rec.resFirst = rec.repairOnStart = "";
                    n++;
                }
                foreach (var inv in p.Modules.GetModules<ModuleInventoryPart>())
                    if (inv.storedParts != null)
                        foreach (StoredPart sp in inv.storedParts.Values)
                            if (sp?.snapshot != null)
                                n += ClearSnapshot(sp.snapshot, 1);
            }
            return n;
        }

        static int ClearSnapshot(ProtoPartSnapshot p, int depth)
        {
            int n = 0;
            foreach (var m in p.modules)
            {
                if (m.moduleName == ModuleName) n += ClearRecord(m.moduleValues);
                else if (m.moduleName == InventoryModule && depth < MaxDepth) n += ClearItems(m.moduleValues, depth + 1);
            }
            return n;
        }

        static int ClearItems(ConfigNode inventory, int depth)
        {
            int n = 0;
            foreach (var it in Items(inventory))
            {
                var s = FromNode(it.Value);
                if (s.Record != null) n += ClearRecord(s.Record);
                if (depth < MaxDepth) n += ClearItems(s.Inventory, depth + 1);
            }
            return n;
        }

        static int ClearRecord(ConfigNode record)
        {
            bool flown = false, refit = false;
            record.TryGetValue("flown", ref flown);
            record.TryGetValue(RefitKey, ref refit);
            bool marked = flown || refit;
            foreach (var key in new[] { "paid", "paidRes", FirstLevelKey, "repairOnStart" })
                marked |= !string.IsNullOrEmpty(record.GetValue(key));
            if (!marked) return 0;
            record.SetValue("flown", false, true);
            record.SetValue(RefitKey, false, true);
            foreach (var key in new[] { "paid", "paidRes", FirstLevelKey, "repairOnStart" })
                record.SetValue(key, "", true);
            return 1;
        }
    }
}
