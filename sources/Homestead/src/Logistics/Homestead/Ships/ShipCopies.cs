using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Ships.Core;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// The copies of parts on a ship — its parts and, recursively, the items stored in their containers (stacks count by
    /// quantity) — and the fields of <see cref="Homestead_PartRecord"/> in their nodes (todo/finance-module-tz.md Ф-12, Ф-16а
    /// г, д; ФН35):
    /// <list type="bullet">
    /// <item>queueing writes what was paid for each copy into the craft of the list (<see cref="Price"/>);</item>
    /// <item>a confirmed liftoff marks every copy on the ship flown and counts its experience (<see cref="MarkFlown(Vessel, PieceTally)"/>,
    /// ShipCopies.Experience.cs);</item>
    /// <item>a recovery reads them back (<see cref="Recovered(ProtoVessel)"/>).</item>
    /// </list>
    /// A stack of items in one slot has one snapshot: the game stacks by part and variant only, so items of different marks
    /// put on one stack share the stack's fields (Ф-16а, «Стек»: not taken apart, the money is small).
    /// Prices follow the game's own sums: a copy's total is ShipConstruction.GetPartCosts — part cost + module costs (a
    /// container's module cost holds its items, ModuleInventoryPart.GetModuleCost) − Σ maxAmount × unitCost + Σ amount ×
    /// unitCost; a copy's own dry part leaves its items out (they are copies of their own).
    /// </summary>
    internal static partial class ShipCopies
    {
        public const string ModuleName = nameof(Homestead_PartRecord);
        /// <summary>The record's mark «out of an edit of the store» (Homestead_PartRecord.refit, РЕД13).</summary>
        public const string RefitKey = nameof(Homestead_PartRecord.refit);
        /// <summary>A craft value: the recovery factor of the place a flown ship was put into the list from (its scrap
        /// counts its flown copies at it, as a recovery there would).</summary>
        public const string RecoveryFactorKey = "homesteadRecoveryFactor";

        /// <summary>The recovery factor saved in a craft of the list, 1 when none.</summary>
        public static double RecoveryFactor(ConfigNode craft) => Math.Min(1, Math.Max(0, D(craft?.GetValue(RecoveryFactorKey), 1)));
        const string InventoryModule = "ModuleInventoryPart";
        const string RecipeModule = nameof(Homestead_RecipeOptionController);
        /// <summary>Containers in containers (the game allows it): deeper than this is not walked.</summary>
        const int MaxDepth = 8;
        /// <summary>A stack of more than this many items is counted as this many (no stack in the game is near it).</summary>
        const int MaxQuantity = 1000;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>One copy as the game stores it: a part of a vessel (ProtoPartSnapshot), a part of a craft, a stored item.</summary>
        internal sealed class Source
        {
            public AvailablePart Info;
            public string Name;
            public double ModCost;
            /// <summary>Σ maxAmount × unitCost and Σ amount × unitCost of its resources.</summary>
            public double ResMax, ResNow;
            /// <summary>Σ amount × density of its resources, t.</summary>
            public double ResMass;
            /// <summary>Its module mass (a craft's «modMass») and, for a snapshot, its saved dry mass («mass», NaN when not
            /// saved), t.</summary>
            public double ModMass, SavedMass = double.NaN;
            /// <summary>Its TweakScale size («currentScale»); NaN — the part has none.</summary>
            public double Scale = double.NaN;
            /// <summary>The cells chosen for a battery that has the choice (B9Switch.BatteryFill), or null.</summary>
            public string Fill;
            /// <summary>The PART node it was read from (null for a ProtoPartSnapshot).</summary>
            public ConfigNode Node;
            public readonly List<KeyValuePair<PartResourceDefinition, double>> Amounts = new List<KeyValuePair<PartResourceDefinition, double>>();
            /// <summary>Values of our module (a live node of the craft or the snapshot: writing it writes them), or null.</summary>
            public ConfigNode Record;
            /// <summary>Values of its ModuleInventoryPart, or null.</summary>
            public ConfigNode Inventory;
            /// <summary>Values of its recipe changer (a module of a colony: the experience counter is per recipe), or null.</summary>
            public ConfigNode Recipe;

            /// <summary>As ShipConstruction.GetPartCosts: dry + resources, its items included.</summary>
            public double Total => Info == null ? 0 : Info.cost + ModCost - ResMax + ResNow;
        }

        /// <summary>A recovered copy with what the recovery window shows of it.</summary>
        public sealed class RecoveredCopy
        {
            public RecoveryCopy Copy;
            public AvailablePart Info;
            /// <summary>Its resources: definition and amount.</summary>
            public List<KeyValuePair<PartResourceDefinition, double>> Amounts;
        }

        static void AddResource(Source s, string name, double amount, double max)
        {
            var def = PartResourceLibrary.Instance?.GetDefinition(name);
            if (def == null)
            {
                Debug.LogWarning($"[Homestead] ships: no resource «{name}» in the game ({s.Name}): not counted");
                return;
            }
            s.ResMax += def.unitCost * max;
            s.ResNow += def.unitCost * amount;
            s.ResMass += def.density * amount;
            s.Amounts.Add(new KeyValuePair<PartResourceDefinition, double>(def, amount));
        }

        static Source FromSnapshot(ProtoPartSnapshot p)
        {
            var s = new Source
            {
                Name = p.partInfo?.name ?? p.partName,
                Info = p.partInfo ?? PartLoader.getPartInfoByName(p.partName),
                ModCost = p.moduleCosts,
                SavedMass = p.mass > 0 ? p.mass : double.NaN,
            };
            foreach (var r in p.resources)
                AddResource(s, r.resourceName, r.amount, r.maxAmount);
            foreach (var m in p.modules)
            {
                if (m.moduleName == ModuleName && s.Record == null) s.Record = m.moduleValues;
                else if (m.moduleName == InventoryModule && s.Inventory == null) s.Inventory = m.moduleValues;
                else if (m.moduleName == RecipeModule && s.Recipe == null) s.Recipe = m.moduleValues;
                else if (m.moduleName == TweakScaleModule && double.IsNaN(s.Scale)) s.Scale = D(m.moduleValues?.GetValue("currentScale"), double.NaN);
                else if (m.moduleName == B9Switch.ModuleName && m.moduleValues?.GetValue("moduleID") == B9Switch.BatteryFill) s.Fill = m.moduleValues.GetValue("currentSubtype");
            }
            return s;
        }

        /// <summary>A PART node of a craft («part = name_id») or of a stored item («name = name»).</summary>
        static Source FromNode(ConfigNode pn)
        {
            string name = pn.GetValue("name");
            if (string.IsNullOrEmpty(name))
            {
                name = pn.GetValue("part") ?? "";
                int bar = name.LastIndexOf('_');
                if (bar > 0) name = name.Substring(0, bar);
            }
            var s = new Source
            {
                Name = name, Info = PartLoader.getPartInfoByName(name), ModCost = D(pn.GetValue("modCost"), 0), Node = pn,
                ModMass = D(pn.GetValue("modMass"), 0), SavedMass = D(pn.GetValue("mass"), double.NaN),
            };
            foreach (var rn in pn.GetNodes("RESOURCE"))
                AddResource(s, rn.GetValue("name") ?? "", D(rn.GetValue("amount"), 0), D(rn.GetValue("maxAmount"), 0));
            foreach (var mn in pn.GetNodes("MODULE"))
            {
                string m = mn.GetValue("name");
                if (m == ModuleName && s.Record == null) s.Record = mn;
                else if (m == InventoryModule && s.Inventory == null) s.Inventory = mn;
                else if (m == RecipeModule && s.Recipe == null) s.Recipe = mn;
                else if (m == TweakScaleModule && double.IsNaN(s.Scale)) s.Scale = D(mn.GetValue("currentScale"), double.NaN);
                else if (m == B9Switch.ModuleName && mn.GetValue("moduleID") == B9Switch.BatteryFill) s.Fill = mn.GetValue("currentSubtype");
            }
            return s;
        }

        /// <summary>The items stored in a container: quantity and PART node.</summary>
        static IEnumerable<KeyValuePair<int, ConfigNode>> Items(ConfigNode inventory)
        {
            var sp = inventory?.GetNode("STOREDPARTS");
            if (sp == null) yield break;
            foreach (var item in sp.GetNodes("STOREDPART"))
            {
                var pn = item.GetNode("PART");
                if (pn == null) continue;
                int q = 1;
                item.TryGetValue("quantity", ref q);
                yield return new KeyValuePair<int, ConfigNode>(Math.Min(Math.Max(1, q), MaxQuantity), pn);
            }
        }

        /// <summary>Its dry part without its items, funds (may be below zero: a tank variant whose resources cost more).</summary>
        static double OwnDry(Source s, List<KeyValuePair<int, Source>> items)
        {
            if (s.Info == null) return 0;
            double d = s.Info.cost + s.ModCost - s.ResMax;
            foreach (var it in items) d -= it.Key * it.Value.Total;
            return d;
        }

        static List<KeyValuePair<int, Source>> ItemSources(Source s)
        {
            var list = new List<KeyValuePair<int, Source>>();
            foreach (var it in Items(s.Inventory))
                list.Add(new KeyValuePair<int, Source>(it.Key, FromNode(it.Value)));
            return list;
        }

        #region Price at queueing
        /// <summary>Writes into every copy of the craft what is paid for it now: «paid» — its own dry part, «paidRes» — its
        /// resources. Returns Σ over the copies (stacks by quantity), which is the ship's price; <paramref name="noRecord"/> —
        /// copies whose part has no record module (not patched: they recover as copies without the field).
        /// The markup of experience (step 3) is in the craft's module costs: a part's own in its «modCost», a stored item's —
        /// nested ones too — in the «modCost» of the part of the craft that holds it (an item's snapshot was taken without it,
        /// Ф-16а а). Each item takes its own markup at the counter of now — what that part's price module added when the craft
        /// was saved — out of that part's «paid» into its own (ФН68 п. 4: what was paid lives with the copy); the ship's price
        /// does not change.</summary>
        public static double Price(ConfigNode craft, out int noRecord)
        {
            noRecord = 0;
            double sum = 0;
            var m = Finance.Finances.Model;
            var sc = Finance.FinanceScenario.Instance;
            foreach (var pn in craft.GetNodes("PART"))
                sum += PriceCopy(FromNode(pn), 0, 0, m, sc, ref noRecord);
            return sum;
        }

        static double PriceCopy(Source s, int depth, double ownMarkup, Finance.Core.FinanceModel m, Finance.FinanceScenario sc,
                                ref int noRecord)
        {
            var items = depth < MaxDepth ? ItemSources(s) : new List<KeyValuePair<int, Source>>();
            var markups = new double[items.Count];
            double dry = OwnDry(s, items) + ownMarkup;
            for (int i = 0; i < items.Count; i++)
            {
                var itemItems = depth + 1 < MaxDepth ? ItemSources(items[i].Value) : new List<KeyValuePair<int, Source>>();
                markups[i] = ItemMarkup(m, sc, items[i].Value, itemItems);
                // Only a part of the craft holds markup in its module costs — that of all its items, nested ones too; a
                // stored container's snapshot holds none (its price module was off while it was being stored).
                if (depth == 0)
                    dry -= StoredMarkup(m, sc, items[i].Value, items[i].Key, depth + 1);
            }
            if (s.Record != null)
            {
                s.Record.SetValue("paid", dry.ToString("R", Inv), true);
                s.Record.SetValue("paidRes", s.ResNow.ToString("R", Inv), true);
                // A queued ship is bought new: a copy that came into the editor with marks of an old one (a revert to the
                // editor, a craft saved after it) starts again — its first level now (Ф28 А), not flown, not out of an edit.
                s.Record.SetValue(FirstLevelKey, Levels(s), true);
                s.Record.SetValue("flown", false, true);
                s.Record.SetValue(RefitKey, false, true);
            }
            else if (s.Info != null)
                noRecord++;
            double sum = dry + s.ResNow;
            for (int i = 0; i < items.Count; i++)
                sum += items[i].Key * PriceCopy(items[i].Value, depth + 1, markups[i], m, sc, ref noRecord);
            return sum;
        }
        #endregion

        #region Flown mark
        /// <summary>Marks every copy on a loaded vessel flown: its parts, their stored items and the items in its crew's
        /// pockets (they flew too: one taken out later and put into a container is a flown copy). Returns how many copies
        /// were newly marked. Each copy newly marked adds its share of a piece to <paramref name="tally"/> (step 3, ФН33;
        /// null — not counted).</summary>
        public static int MarkFlown(Vessel v, PieceTally tally)
        {
            if (v == null) return 0;
            if (!v.loaded) return MarkFlown(v.protoVessel, tally);
            int n = 0;
            foreach (Part p in v.parts)
            {
                if (p == null) continue;
                var rec = p.Modules.GetModule<Homestead_PartRecord>();
                if (rec != null && !rec.flown)
                {
                    rec.flown = true;
                    n++;
                    Count(tally, p);
                    tally?.AddLauncher(rec.launcher, rec.launcherInst);
                }
                else if (rec != null) tally?.AddLauncher(rec.launcher, rec.launcherInst, false);
                foreach (var inv in p.Modules.GetModules<ModuleInventoryPart>())
                    n += MarkStored(inv, tally);
                if (p.protoModuleCrew == null) continue;
                // A kerbal on EVA or in an external seat is a part: its own inventory (above) is its pockets, counted there.
                bool eva = p.Modules.GetModule<KerbalEVA>() != null;
                foreach (var k in p.protoModuleCrew)
                {
                    if (k == null) continue;
                    // A kerbal's inventory lives in the roster node and in a module of its own the game makes whenever it is
                    // asked for (a separate object, loaded from that node and saved back into it): all are marked, the pieces
                    // counted once — from that module, the newer of the two.
                    n += MarkStored(k.KerbalInventoryModule, eva ? null : tally);
                    n += MarkItems(k.InventoryNode, 1, 1, null);
                }
            }
            return n;
        }

        /// <summary>The same for a vessel that is not loaded: the values in its snapshot and its crew's inventories.</summary>
        public static int MarkFlown(ProtoVessel pv, PieceTally tally)
        {
            if (pv == null) return 0;
            int n = 0;
            foreach (var p in pv.protoPartSnapshots)
            {
                n += MarkSnapshot(p, 0, 1, tally);
                if (p.protoModuleCrew == null) continue;
                // A kerbal on EVA (or seated outside): its pockets are its part's inventory, counted with the snapshot above.
                bool eva = (p.partName ?? "").StartsWith("kerbalEVA", StringComparison.Ordinal);
                foreach (var k in p.protoModuleCrew)
                    if (k != null) n += MarkItems(k.InventoryNode, 1, 1, eva ? null : tally);
            }
            return n;
        }

        /// <summary>
        /// The same for a part's snapshot not on any vessel (a PART node — a container of the colony's yard falling on the node's
        /// warehouse, rules_roster.txt РС31, Е1) and its stored items, nested: each copy not marked yet is marked flown (that is also
        /// «counted») and adds its share of a piece to <paramref name="tally"/>.
        /// </summary>
        public static int MarkFlown(ConfigNode part, PieceTally tally) => MarkFlown(part, 1, tally);

        /// <summary>The same for a stack of <paramref name="quantity"/> copies kept by one snapshot (a warehouse place ×N arriving
        /// as a parcel, D-5а): each counted as many times as the stack holds it, as a launch counts a stored stack.</summary>
        public static int MarkFlown(ConfigNode part, int quantity, PieceTally tally)
        {
            if (part == null) return 0;
            int q = Math.Max(1, quantity);
            var s = FromNode(part);
            int n = 0;
            if (s.Record != null && Mark(s.Record) == 1)
            {
                n++;
                Count(tally, s, q);
            }
            return n + MarkItems(s.Inventory, 1, q, tally);
        }

        static int MarkStored(ModuleInventoryPart inv, PieceTally tally)
        {
            int n = 0;
            if (inv?.storedParts == null) return 0;
            foreach (StoredPart sp in inv.storedParts.Values)
                if (sp?.snapshot != null)
                    n += MarkSnapshot(sp.snapshot, 1, Math.Min(Math.Max(1, sp.quantity), MaxQuantity), tally);
            return n;
        }

        /// <summary>A part of an unloaded vessel (depth 0) or a stored item (a stack of <paramref name="quantity"/>).</summary>
        static int MarkSnapshot(ProtoPartSnapshot p, int depth, int quantity, PieceTally tally)
        {
            int n = 0;
            Source s = null;
            foreach (var m in p.modules)
            {
                if (m.moduleName == ModuleName)
                {
                    if (Mark(m.moduleValues) == 0)
                    {
                        if (tally != null)
                        {
                            int was = 0;
                            m.moduleValues?.TryGetValue("launcherInst", ref was);
                            tally.AddLauncher(m.moduleValues?.GetValue("launcher"), was, false);
                        }
                        continue;
                    }
                    n++;
                    if (tally != null)
                    {
                        Count(tally, s ?? (s = FromSnapshot(p)), quantity);
                        int inst = 0;
                        m.moduleValues?.TryGetValue("launcherInst", ref inst);
                        tally.AddLauncher(m.moduleValues?.GetValue("launcher"), inst);
                    }
                }
                else if (m.moduleName == InventoryModule && depth < MaxDepth)
                    n += MarkItems(m.moduleValues, depth + 1, quantity, tally);
            }
            return n;
        }

        static int MarkItems(ConfigNode inventory, int depth, int quantity, PieceTally tally)
        {
            int n = 0;
            foreach (var it in Items(inventory))
            {
                var s = FromNode(it.Value);
                int q = (int)Math.Min((long)quantity * it.Key, MaxQuantity);
                if (s.Record != null && Mark(s.Record) == 1)
                {
                    n++;
                    Count(tally, s, q);
                }
                if (depth < MaxDepth) n += MarkItems(s.Inventory, depth + 1, q, tally);
            }
            return n;
        }

        static int Mark(ConfigNode record)
        {
            bool was = false;
            if (record.TryGetValue("flown", ref was) && was) return 0;
            record.SetValue("flown", true, true);
            return 1;
        }
        #endregion

        #region Recovery
        static readonly HashSet<string> warnedMissing = new HashSet<string>();

        /// <summary>The copies of a vessel being recovered, as ФН35 counts them, and the items in its crew's pockets (the game
        /// pays for those too: ProtoVessel.GetAllProtoPartsFromCrew, KSPCF EVAKerbalRecovery) — flagged
        /// <see cref="RecoveryCopy.Pocket"/>. A kerbal on EVA is not a copy, its inventory is its pockets.</summary>
        public static List<RecoveredCopy> Recovered(ProtoVessel pv)
        {
            var list = new List<RecoveredCopy>();
            foreach (var p in pv.protoPartSnapshots)
            {
                var s = FromSnapshot(p);
                if (s.Info != null && s.Info.name.StartsWith("kerbalEVA", StringComparison.Ordinal))
                {
                    foreach (var it in ItemSources(s))
                        AddRecovered(list, it.Value, it.Key, 1, true);
                    continue;
                }
                AddRecovered(list, s, 1, 0, false);
                if (p.protoModuleCrew == null) continue;
                foreach (var k in p.protoModuleCrew)
                    if (k != null)
                        foreach (var it in Items(k.InventoryNode))
                            AddRecovered(list, FromNode(it.Value), it.Key, 1, true);
            }
            return list;
        }

        /// <summary>The copies of a ship of the list (its craft), for its scrapping: the same count as a recovery at the
        /// Space Center (distance factor 1).</summary>
        public static List<RecoveredCopy> Recovered(ConfigNode craft)
        {
            var list = new List<RecoveredCopy>();
            foreach (var pn in craft.GetNodes("PART"))
                AddRecovered(list, FromNode(pn), 1, 0, false);
            return list;
        }

        /// <summary>Adds a copy (<paramref name="count"/> of them for a stack) and its stored items. A part the game does not
        /// have (a mod or patch removed it — only in a craft of the list: the game drops such vessels) keeps what was paid for
        /// it, its price today is 0, the recovery window does not list it.</summary>
        static void AddRecovered(List<RecoveredCopy> list, Source s, int count, int depth, bool pocket)
        {
            if (s.Info == null && warnedMissing.Add(s.Name ?? ""))
                Debug.LogWarning($"[Homestead] ships: no part «{s.Name}» in the game: its copies count what was paid for them, " +
                                 "today's price 0");
            var items = depth < MaxDepth ? ItemSources(s) : new List<KeyValuePair<int, Source>>();
            double dry = OwnDry(s, items);
            bool flown = false, refit = false;
            string paid = null, paidRes = null;
            if (s.Record != null)
            {
                s.Record.TryGetValue("flown", ref flown);
                s.Record.TryGetValue(RefitKey, ref refit);
                paid = s.Record.GetValue("paid");
                paidRes = s.Record.GetValue("paidRes");
            }
            for (int i = 0; i < count; i++)
                list.Add(new RecoveredCopy
                {
                    Info = s.Info,
                    Amounts = s.Amounts,
                    Copy = new RecoveryCopy
                    {
                        // РЕД13: a copy out of an edit recovers as flown, at factor 1 until it flies
                        Flown = flown || refit, HomeOnly = refit && !flown,
                        Pocket = pocket, Paid = D(paid, double.NaN), PaidResources = D(paidRes, double.NaN),
                        DryToday = dry, Resources = s.ResNow,
                    },
                });
            foreach (var it in items)
                AddRecovered(list, it.Value, (int)Math.Min((long)count * it.Key, MaxQuantity), depth + 1, pocket);
        }
        #endregion

        static double D(string v, double fallback) =>
            !string.IsNullOrEmpty(v) && double.TryParse(v, NumberStyles.Float, Inv, out double d) && !double.IsNaN(d) && !double.IsInfinity(d)
                ? d : fallback;
    }
}
