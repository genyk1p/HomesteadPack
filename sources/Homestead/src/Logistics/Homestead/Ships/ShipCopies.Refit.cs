using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Homestead.Finance;
using Homestead.Ships.Core;
using Exp = Homestead.Finance.Core.Experience;   // KSP has a namespace Experience (traits)
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// The copies of an edit of a ship of the store on the game's side (todo/refit-tz.md Р6, Р7; the counting is
    /// Ships/Core/RefitRules.cs):
    /// <list type="bullet">
    /// <item>the old copies (<see cref="OldCopies"/>): the editor's ship right after it loaded the craft of the store gives the
    /// copies' numbers, today's dry price without the markup and the build price (its parts — live, its items — their
    /// snapshots); everything the mod knows of a copy — record, wear, resources — comes from the craft of the store (РЕД4);</item>
    /// <item>the new copies (<see cref="NewCopies"/>): the editor's ship now, from its live parts and their items' snapshots
    /// (no SaveShip: the live estimate runs at every change);</item>
    /// <item>the craft of the store after the edit (<see cref="RefitCraft"/>).</item>
    /// </list>
    /// A copy's place is its path: the index of its part in the ship (the editor makes the parts in the order of the craft's
    /// PART nodes and SaveShip writes them in that order), then the slot of each container on the way to an item. A stack is
    /// one place with several pieces.
    /// </summary>
    internal static partial class ShipCopies
    {
        /// <summary>One place of a copy in the editor's ship: a part, or a stack of items in a slot.</summary>
        internal sealed class RefitPlace
        {
            public string Path;
            /// <summary>The live part (a part's place), or null (an item).</summary>
            public Part Part;
            /// <summary>The item's snapshot (an item's place), or null.</summary>
            internal Source Item;
            public int Pieces;
            public uint Id;
        }

        const string TweakScaleModule = "TweakScale";

        #region Places of the editor's ship
        /// <summary>The places of the editor's ship: each part, then the items in its first container (as the nodes count
        /// them, FromNode), deeper containers too.</summary>
        static IEnumerable<RefitPlace> Places(ShipConstruct ship)
        {
            for (int i = 0; i < ship.parts.Count; i++)
            {
                var p = ship.parts[i];
                if (p == null) continue;
                string path = i.ToString(Inv);
                yield return new RefitPlace { Path = path, Part = p, Pieces = 1, Id = p.persistentId };
                var inv = p.Modules.GetModule<ModuleInventoryPart>();
                if (inv?.storedParts == null) continue;
                foreach (StoredPart sp in inv.storedParts.Values)
                {
                    if (sp?.snapshot == null) continue;
                    foreach (var c in ItemPlaces(FromSnapshot(sp.snapshot), sp.snapshot.persistentId, Math.Min(Math.Max(1, sp.quantity), MaxQuantity),
                                 path + "/" + sp.slotIndex.ToString(Inv), 1))
                        yield return c;
                }
            }
        }

        static IEnumerable<RefitPlace> ItemPlaces(Source s, uint id, int pieces, string path, int depth)
        {
            yield return new RefitPlace { Path = path, Item = s, Pieces = pieces, Id = id };
            if (depth >= MaxDepth) yield break;
            foreach (var (slot, q, pn) in Slots(s.Inventory))
            {
                uint inner = 0;
                pn.TryGetValue("persistentId", ref inner);
                foreach (var c in ItemPlaces(FromNode(pn), inner, (int)Math.Min((long)pieces * q, MaxQuantity), path + "/" + slot.ToString(Inv), depth + 1))
                    yield return c;
            }
        }

        /// <summary>The stored items of an inventory node: slot, quantity, PART node.</summary>
        static IEnumerable<(int slot, int quantity, ConfigNode part)> Slots(ConfigNode inventory)
        {
            var sp = inventory?.GetNode("STOREDPARTS");
            if (sp == null) yield break;
            foreach (var item in sp.GetNodes("STOREDPART"))
            {
                var pn = item.GetNode("PART");
                if (pn == null) continue;
                int q = 1, slot = -1;
                item.TryGetValue("quantity", ref q);
                item.TryGetValue("slotIndex", ref slot);
                yield return (slot, Math.Min(Math.Max(1, q), MaxQuantity), pn);
            }
        }

        /// <summary>The PART node of a place in a craft (a part's node, or an item's snapshot node), or null.</summary>
        public static ConfigNode NodeAt(ConfigNode craft, string path)
        {
            var steps = path.Split('/');
            var parts = craft.GetNodes("PART");
            if (!int.TryParse(steps[0], NumberStyles.Integer, Inv, out int i) || i < 0 || i >= parts.Length) return null;
            var node = parts[i];
            for (int k = 1; k < steps.Length && node != null; k++)
            {
                if (!int.TryParse(steps[k], NumberStyles.Integer, Inv, out int slot)) return null;
                var inv = node.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == InventoryModule);
                node = Slots(inv).Where(x => x.slot == slot).Select(x => x.part).FirstOrDefault();
            }
            return node;
        }
        #endregion

        #region Numbers of a copy
        /// <summary>The copy's type (РЕД3): part name, its TweakScale size, rounded — a live part holds it as float, a node as text — and
        /// the cells of a battery that has a choice of them (БТ-К1).</summary>
        static string TypeOf(Part p)
        {
            double scale = double.NaN;
            var ts = p.Modules.Cast<PartModule>().FirstOrDefault(m => m != null && m.moduleName == TweakScaleModule);
            var f = ts?.Fields["currentScale"];
            if (f != null)
                try { scale = Convert.ToDouble(f.GetValue(ts), Inv); }
                catch (Exception e) { RefitWarnOnce("scale " + p.partInfo.name, $"{p.partInfo.name}: TweakScale size not read ({e.Message}) — compared without it"); }
            return CopyType.Make(p.partInfo.name, scale, B9Switch.Subtype(p, B9Switch.BatteryFill));
        }

        /// <summary>The size from <see cref="Source.Scale"/> (and the cells from <see cref="Source.Fill"/>), read from a node and from a snapshot alike: an item of a slot comes as a
        /// snapshot, and without its size it was never of one type with the same part on the hull — an item put onto the hull was
        /// «scrap + new» instead of a pair (РК-К10, T-КЛ4).</summary>
        static string TypeOf(Source s) => CopyType.Make(s.Info?.name ?? s.Name, s.Scale, s.Fill);

        /// <summary>The markup a live part's own work takes at the counter of now (as EditorCost, without its items), for its
        /// dry price <paramref name="dry"/>; a copy of a launcher in the vessel — × S(k) of its series too (круг «serial», СЕР5:
        /// new copies of a launcher merged in an edit cost as built).</summary>
        static double OwnMarkup(Part p, double dry)
        {
            var m = Finances.Model;
            var sc = FinanceScenario.Instance;
            if (m == null || sc == null || !Finances.Enabled || p.partInfo == null) return 0;
            double mult = Exp.Multiplier(m, sc.Pieces(Key(p)));
            if (Series.SeriesRegistry.SeriesOf(p, out double series)) mult *= series;
            return Exp.ModuleCost(m.LaborShare(p.partInfo.name), dry, mult);
        }

        const string ConfigureName = "Configure";
        static readonly BindingFlags AnyField = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>What Kerbalism's Configure modules of a live part add to its dry price and mass over the setups of the
        /// store's node (<see cref="SetupDelta"/>: in the editor Kerbalism fills empty slots with the setups unlocked now). The
        /// n-th Configure module of the part against the n-th of the node; a module switched off (a nested Configure its parent
        /// did not select: Kerbalism counts no price of it, DoConfigure «flag &amp;= enabled», but fills its slots all the same)
        /// adds nothing. Anything unclear — Kerbalism's fields not as expected, another count of Configure modules in the node,
        /// a selection not read — the whole part adds nothing, warned once: the old copy is then today's price with the setups
        /// the editor gave it, as before this check.</summary>
        static void EditorSetups(Part p, ConfigNode storeNode, out double cost, out double mass)
        {
            cost = 0;
            mass = 0;
            var live = p.Modules.Cast<PartModule>().Where(m => m != null && m.moduleName == ConfigureName).ToList();
            if (live.Count == 0) return;
            string part = p.partInfo.name;
            const string asGiven = ": the old copy is priced with the setups the editor gave it";
            var stored = storeNode.GetNodes("MODULE").Where(n => n.GetValue("name") == ConfigureName).ToArray();
            if (stored.Length != live.Count)
            {
                RefitWarnOnce("setups count " + part, $"{part}: {live.Count} Kerbalism Configure modules in the editor, {stored.Length} in the craft " +
                                                      "of the store" + asGiven);
                return;
            }
            double c = 0, m = 0;
            try
            {
                for (int k = 0; k < live.Count; k++)
                {
                    var pm = live[k];
                    if (!pm.enabled) continue;   // Kerbalism: flag &= enabled — a switched-off module has no price
                    string now = Field(pm, "cfg") as string;
                    string before = stored[k].GetValue("cfg");
                    if (now == before) continue;
                    var nowNames = SetupDelta.Decode(now);
                    var beforeNames = before == null ? null : SetupDelta.Decode(before);
                    if (nowNames == null || beforeNames == null)
                    {
                        RefitWarnOnce("setups cfg " + part, $"{part}: Kerbalism setups not read (cfg «{now}» / «{before}»)" + asGiven);
                        return;
                    }
                    var setups = Setups(Field(pm, "setups"));
                    var unlocked = Setups(Field(pm, "unlocked")).Select(s => s.Name);
                    SetupDelta.Delta(setups, unlocked, nowNames, beforeNames, UnitCosts(), out double dc, out double dm);
                    c += dc;
                    m += dm;
                }
            }
            catch (Exception e)
            {
                RefitWarnOnce("setups " + part, $"{part}: Kerbalism setups not read ({e.GetType().Name}: {e.Message})" + asGiven);
                return;
            }
            cost = c;
            mass = m;
        }

        static void RefitWarnOnce(string what, string text)
        {
            if (warnedExperience.Add("refit " + what)) Debug.LogWarning("[Homestead] refit: " + text);
        }

        /// <summary>A field of a Kerbalism object by name; missing — an exception (the caller warns), not a silent default.</summary>
        static object Field(object o, string name) =>
            (o.GetType().GetField(name, AnyField) ?? throw new MissingFieldException(o.GetType().Name, name)).GetValue(o);

        /// <summary>Kerbalism's ConfigureSetup objects as <see cref="Setup"/> (fields name, cost, mass, resources: name, amount,
        /// maxAmount as text). Not a list — an exception.</summary>
        static List<Setup> Setups(object list)
        {
            if (!(list is IEnumerable items)) throw new InvalidCastException("Kerbalism setups are not a list");
            var result = new List<Setup>();
            foreach (var o in items)
            {
                if (o == null) continue;
                var s = new Setup
                {
                    Name = (string)Field(o, "name") ?? "",
                    Cost = Convert.ToDouble(Field(o, "cost"), Inv),
                    Mass = Convert.ToDouble(Field(o, "mass"), Inv),
                };
                if (!(Field(o, "resources") is IEnumerable res)) throw new InvalidCastException("Kerbalism setup resources are not a list");
                foreach (var r in res)
                {
                    if (r == null) continue;
                    s.Resources.Add(Tuple.Create((string)Field(r, "name") ?? "", D(Convert.ToString(Field(r, "amount"), Inv), 0),
                        D(Convert.ToString(Field(r, "maxAmount"), Inv), 0)));
                }
                result.Add(s);
            }
            return result;
        }

        /// <summary>A live part's dry mass without its items (a container's module mass holds them with their resources), t. From
        /// the prefab's mass and the module masses now, not Part.mass: right after the editor loads a craft that is still the
        /// prefab's (seen in the game: a Mk1 pod 0,711 t, its Kerbalism modules' 0,11 t came a moment later).</summary>
        static double LiveOwnMass(Part p)
        {
            float prefab = p.partInfo?.partPrefab != null ? p.partInfo.partPrefab.mass : p.mass;
            double m = prefab + p.GetModuleMass(prefab, ModifierStagingSituation.CURRENT);
            var inv = p.Modules.GetModule<ModuleInventoryPart>();
            if (inv?.storedParts != null)
                foreach (StoredPart sp in inv.storedParts.Values)
                    if (sp?.snapshot != null)
                    {
                        var s = FromSnapshot(sp.snapshot);
                        m -= Math.Min(Math.Max(1, sp.quantity), MaxQuantity) * (DryMass(s) + s.ResMass);
                    }
            return Math.Max(0, m);
        }

        static Dictionary<string, double> Amounts(Source s)
        {
            var d = new Dictionary<string, double>();
            foreach (var a in s.Amounts)
            {
                d.TryGetValue(a.Key.name, out double was);
                d[a.Key.name] = was + a.Value;
            }
            return d;
        }

        /// <summary>A copy's numbers from a live part or an item's snapshot: type, today's dry price without the markup, the
        /// build price at the counter of now, dry mass; resources — from <paramref name="resources"/> (the store's for an old
        /// copy) or the place itself.</summary>
        static RefitCopy Numbers(RefitPlace place, uint id, Source resources)
        {
            var c = new RefitCopy { Id = id };
            if (place.Part != null)
            {
                var p = place.Part;
                c.Type = TypeOf(p);
                c.DryToday = DryBase(p);
                c.BuildPrice = c.DryToday + OwnMarkup(p, c.DryToday);
                c.DryMass = LiveOwnMass(p);
                if (Series.SeriesRegistry.SeriesOf(p, out double series)) c.Series = series;   // СР19: a new copy's work × S(k)
                if (resources == null)
                    foreach (PartResource r in p.Resources)
                        if (r?.info != null)
                        {
                            c.Resources.TryGetValue(r.resourceName, out double was);
                            c.Resources[r.resourceName] = was + r.amount;
                        }
            }
            else
            {
                var s = place.Item;
                var items = ItemSources(s);
                c.Item = true;
                c.Type = TypeOf(s);
                c.DryToday = OwnDry(s, items);
                c.BuildPrice = c.DryToday + ItemMarkup(Finances.Model, FinanceScenario.Instance, s, items);
                c.DryMass = OwnMass(s, items);
                if (resources == null) c.Resources = Amounts(s);
            }
            if (resources != null) c.Resources = Amounts(resources);
            return c;
        }
        #endregion

        #region Old and new copies
        /// <summary>
        /// Р6: the copies of the old ship, a piece each (a stack — its quantity). <paramref name="ship"/> — the editor's ship right
        /// after it loaded the craft (numbers, today's prices); <paramref name="store"/> — the craft of the store before any
        /// top-up (records, wear, resources, РЕД4, refit-B3). <paramref name="storeNodes"/> — the store's PART node of each piece.
        /// Null with <paramref name="why"/> when the two do not match (another craft was loaded first, a part dropped).
        /// </summary>
        public static List<RefitCopy> OldCopies(ShipConstruct ship, ConfigNode store, out List<ConfigNode> storeNodes, out string why)
        {
            why = null;
            storeNodes = new List<ConfigNode>();
            var list = new List<RefitCopy>();
            int storeParts = store.GetNodes("PART").Length;
            if (ship == null || ship.parts.Count != storeParts)
            {
                why = $"{ship?.parts.Count ?? 0} parts in the editor, {storeParts} in the craft of the store";
                return null;
            }
            double factor = RecoveryFactor(store);
            foreach (var place in Places(ship))
            {
                var node = NodeAt(store, place.Path);
                var s = node == null ? null : FromNode(node);
                string name = place.Part != null ? place.Part.partInfo?.name : place.Item.Info?.name ?? place.Item.Name;
                if (s == null || s.Name != name)
                {
                    why = $"{place.Path}: {name} in the editor, {s?.Name ?? "nothing"} in the craft of the store";
                    return null;
                }
                var c = Numbers(place, place.Id, s);
                if (place.Part != null)
                {
                    // the store's Kerbalism setups, not those the editor filled in on loading (SetupDelta)
                    EditorSetups(place.Part, node, out double setupCost, out double setupMass);
                    if (setupCost != 0 || setupMass != 0)
                    {
                        c.DryToday -= setupCost;
                        c.DryMass = Math.Max(0, c.DryMass - setupMass);
                        c.BuildPrice = c.DryToday + OwnMarkup(place.Part, c.DryToday);
                        Debug.Log($"[Homestead] refit: {name} — the editor's Kerbalism setups add {setupCost:F2} funds and " +
                                  $"{setupMass:F3} t over the store's: the old copy is priced without them");
                    }
                }
                Wear(s, out c.Wear, out c.Critical);
                if (s.Record != null)
                {
                    s.Record.TryGetValue("flown", ref c.Flown);
                    s.Record.TryGetValue(RefitKey, ref c.Refit);
                    c.Paid = D(s.Record.GetValue("paid"), double.NaN);
                    c.PaidResources = D(s.Record.GetValue("paidRes"), double.NaN);
                }
                c.Factor = factor;
                int pieces = place.Part != null ? 1 : place.Pieces;
                for (int k = 0; k < pieces; k++)
                {
                    list.Add(k == 0 ? c : Copy(c));
                    storeNodes.Add(node);
                }
            }
            return list;
        }

        /// <summary>The copies of the editor's ship now, a piece each, with the place of each piece.</summary>
        internal static List<RefitCopy> NewCopies(ShipConstruct ship, out List<RefitPlace> places)
        {
            places = new List<RefitPlace>();
            var list = new List<RefitCopy>();
            foreach (var place in Places(ship))
            {
                var c = Numbers(place, place.Id, null);
                int pieces = place.Part != null ? 1 : place.Pieces;
                for (int k = 0; k < pieces; k++)
                {
                    list.Add(k == 0 ? c : Copy(c));
                    places.Add(place);
                }
            }
            return list;
        }

        static RefitCopy Copy(RefitCopy c) => new RefitCopy
        {
            Id = c.Id, Type = c.Type, Item = c.Item, DryToday = c.DryToday, DryMass = c.DryMass, BuildPrice = c.BuildPrice,
            Resources = new Dictionary<string, double>(c.Resources), Wear = c.Wear, Critical = c.Critical, Flown = c.Flown,
            Refit = c.Refit, Paid = c.Paid, PaidResources = c.PaidResources, Factor = c.Factor, Replace = c.Replace, Series = c.Series,
        };

        /// <summary>Items of a craft (at any depth) whose part the game does not have: the editor would drop them and the edit
        /// would count them removed (refit-C16-r2). The parts themselves — FinanceScenario.MissingParts.</summary>
        public static List<string> MissingItems(ConfigNode craft)
        {
            var missing = new List<string>();
            foreach (var kv in PartNodes(craft))
            {
                string name = kv.Key.GetValue("name");
                if (string.IsNullOrEmpty(name)) continue;   // a part of the craft («part = name_id»), not an item
                if (PartLoader.getPartInfoByName(name) == null && !missing.Contains(name)) missing.Add(name);
            }
            return missing;
        }

        /// <summary>Today's price of a unit of each resource of the game.</summary>
        public static Dictionary<string, double> UnitCosts()
        {
            var d = new Dictionary<string, double>();
            var lib = PartResourceLibrary.Instance?.resourceDefinitions;
            if (lib != null)
                foreach (PartResourceDefinition r in lib)
                    if (r != null) d[r.name] = r.unitCost;
            return d;
        }
        #endregion

        #region Text of a craft («no changes», РЕД2 а)
        /// <summary>A craft as text for «no changes»: without the ship's name, without our module's nodes (its marks are
        /// cleared in the editor; the store's craft holds them) and without KSP-Recall's copies of the parts' world positions
        /// (<see cref="RecallPositions"/>).</summary>
        public static string RefitText(ConfigNode craft)
        {
            var c = craft.CreateCopy();
            c.RemoveValues("ship");
            StripRecords(c, 0);
            return Flat(c);
        }

        /// <summary>A node as text that stays the same through a save and a load of the game: names, values (trimmed, line breaks
        /// out — what the save file does to them) and nodes in order. ConfigNode.ToString of a node read back from the save
        /// differs from the node it was saved from (seen in the game: the same file, another ToString). Without the node's own
        /// name: the store keeps the editor's craft (SaveShip, no name) when an edit is done, the save writes it as «CRAFT», and
        /// the next scene reads it back so — seen in the game: a second edit of the same ship in one visit to the Space Center was
        /// refused «the ship of the store changed».</summary>
        public static string Flat(ConfigNode n)
        {
            var sb = new System.Text.StringBuilder();
            Flat(n, sb, 0);
            return sb.ToString();
        }

        static void Flat(ConfigNode n, System.Text.StringBuilder sb, int depth)
        {
            sb.Append('{').Append(depth == 0 ? "" : n.name).Append('\n');
            foreach (ConfigNode.Value v in n.values)
                sb.Append(v.name.Trim()).Append('=').Append((v.value ?? "").Replace("\r", "").Replace("\n", "").Trim()).Append('\n');
            if (depth < 64)
                foreach (ConfigNode c in n.nodes) Flat(c, sb, depth + 1);
            sb.Append("}\n");
        }

        /// <summary>KSP-Recall's AttachedOnEditor (installed with TweakScale) writes each part's world position and rotation into
        /// these at every save in the editor, a little different each time (the 6th–7th digit): with them «no changes» of an edit
        /// was never recognised — the edit went «done at once» (seen 2026-11-21, reserche_long_block_1). A moved part still counts:
        /// the part's own pos / rot stay in the text.</summary>
        static readonly string[] RecallPositions = { "originalPos", "originalRotation" };
        const string RecallModule = "AttachedOnEditor";

        static void StripRecords(ConfigNode n, int depth)
        {
            foreach (var m in n.GetNodes("MODULE").Where(m => m.GetValue("name") == ModuleName).ToList())
                n.RemoveNode(m);
            foreach (var m in n.GetNodes("MODULE").Where(m => m.GetValue("name") == RecallModule))
                foreach (var f in RecallPositions) m.RemoveValues(f);
            if (depth > MaxDepth + 4) return;
            foreach (ConfigNode child in n.nodes)
                StripRecords(child, depth + 1);
        }

        #endregion

        #region The craft after the edit (Р7 п. 4)
        /// <summary>Wear fields of a node copied from the store (РЕД4, refit-C5-r2): only these, the rest as the editor saved it.</summary>
        static readonly string[] FailureFields =
            { "ignitions", "operation_duration", "fail_duration", "last", "next", "needMaintenance", "enforce_breakdown", "broken", "critical", "last_inspection" };

        static string[] WearFieldsOf(string module)
        {
            if (module == ReliabilityModule || module == EngineFailuresModule) return FailureFields;
            if (IsBeam(module)) return new[] { "wearHours", "wearRate", "lastWearTime" };
            if (module == TelescopeModule) return new[] { "lastMaintained" };
            if (module == IgnitorModule) return new[] { "remainingIgnitions" };
            if (module == BatteryModule) return new[] { "baseCapacity", "damage", "failures", "lastUT", "drainRate" };   // its capacity comes back at the start
            return null;
        }

        /// <summary>The wear of a kept copy from its node in the craft of the store: module by name (Reliability by name and
        /// type, the n-th of a kind by order); a field missing in either node is left as it is.</summary>
        static void CopyWear(ConfigNode from, ConfigNode to)
        {
            var seen = new Dictionary<string, int>();
            foreach (var m in to.GetNodes("MODULE"))
            {
                string name = m.GetValue("name") ?? "";
                var fields = WearFieldsOf(name);
                if (fields == null) continue;
                string key = name == ReliabilityModule ? name + ":" + m.GetValue("type") : name;
                seen.TryGetValue(key, out int k);
                seen[key] = k + 1;
                var src = from.GetNodes("MODULE")
                    .Where(x => x.GetValue("name") == name && (name != ReliabilityModule || x.GetValue("type") == m.GetValue("type")))
                    .Skip(k).FirstOrDefault();
                if (src == null) continue;
                bool wasBroken = Bool(m, "broken");
                foreach (var f in fields)
                    if (m.HasValue(f) && src.HasValue(f)) m.SetValue(f, src.GetValue(f));
                // An Interstellar store switched to plain charge or back is the same battery: its wear stays, but the capacity and the drain
                // of the store's node are in the units of the other resource — BatteryAging takes both anew at the launch (БТ14). So does a
                // node from before BatteryAging 0.2.0 whose units are not known (a cabin that aged its plain charge and ages kWh now).
                if (name == BatteryModule && (AgedResource(from, src, out bool known) != AgedResource(to, m, out _) || !known))
                    foreach (var f in new[] { "baseCapacity", "drainRate" }) Set(m, f, "-1");
                // A Ctrl+Z renumbers the editor's parts (the pair then goes by type): a part saved broken, its modules off, may
                // get a twin's record that is not broken — its modules back on, else the engine stays off for good. The other
                // way Kerbalism switches the modules off itself at the start.
                if (wasBroken && !Bool(m, "broken") && fields == FailureFields)
                    SwitchOn(to.GetNodes("MODULE"), m);
            }
        }

        static void SetNumber(ConfigNode rec, string key, double v) => rec.SetValue(key, double.IsNaN(v) ? "" : v.ToString("R", Inv), true);

        /// <summary>
        /// Р7 п. 4: the craft of the store after the edit — the editor's craft (<paramref name="craft"/>, SaveShip of
        /// <paramref name="ship"/>) with the records of its copies. In order: every copy priced as a new ship's (PriceCopy: «paid»
        /// with the markup, «paidRes», the first level of its tanks — РЕД16 for all copies); a new copy's nodes as new; a kept
        /// copy — its record of the store (paid with the surcharge, the ceiling of РЕД8, marks; a stack — RefitRules.Stack) and
        /// the wear of its node there, or its nodes reset when it is serviced in the edit; then each part's «modCost» less what
        /// our price module added in the editor (the scrap and the maintenance read today's dry price from it). The recovery
        /// factor of the store's craft stays. Returns how many places had no record module (they recover at today's price).
        /// </summary>
        internal static int RefitCraft(ShipConstruct ship, ConfigNode craft, ConfigNode store, RefitResult result, List<RefitPlace> places,
            List<ConfigNode> oldNodes, double now)
        {
            Price(craft, out int noRecord);
            for (int start = 0; start < places.Count;)
            {
                var place = places[start];
                int end = start;
                while (end < places.Count && ReferenceEquals(places[end], place)) end++;
                var pieces = new List<RefitNew>();
                for (int j = start; j < end; j++) pieces.Add(result.New[j]);
                start = end;
                var node = NodeAt(craft, place.Path);
                var rec = node?.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == ModuleName);
                if (node == null) throw new InvalidOperationException($"no node at {place.Path} in the editor's craft");
                var kept = pieces.FirstOrDefault(p => p.Kind != RefitKind.New);
                if (kept == null)
                {
                    ResetPart(node, now, true);   // РЕД4: a new copy, new nodes (a clone or a craft from a file carries wear)
                    rec?.SetValue(RefitKey, true, true);
                    continue;
                }
                if (rec == null) continue;
                RefitRules.Stack(pieces, out bool flown, out bool refit, out double paid, out double paidRes);
                rec.SetValue("flown", flown, true);
                rec.SetValue(RefitKey, refit, true);
                SetNumber(rec, "paid", paid);
                SetNumber(rec, "paidRes", paidRes);
                var from = oldNodes[kept.Old];
                var fromRec = from.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == ModuleName);
                rec.SetValue("repairOnStart", fromRec?.GetValue("repairOnStart") ?? "", true);
                CopyWear(from, node);
                if (pieces.Any(p => p.ServiceShare > 0))
                    ResetPart(node, now, false);   // РЕД14: serviced in the edit
            }
            // the markup our module put into each part's module costs comes out (the price above already took it)
            var parts = craft.GetNodes("PART");
            for (int i = 0; i < parts.Length && i < ship.parts.Count; i++)
            {
                var p = ship.parts[i];
                if (p?.Modules.GetModule<Homestead_PartRecord>() == null) continue;
                double markup = EditorCost(p, out _, out _, out _);
                if (markup != 0) parts[i].SetValue("modCost", (D(parts[i].GetValue("modCost"), 0) - markup).ToString("R", Inv), true);
            }
            string factor = store.GetValue(RecoveryFactorKey);
            if (!string.IsNullOrEmpty(factor)) craft.SetValue(RecoveryFactorKey, factor, true);
            return noRecord;
        }
        #endregion
    }
}
