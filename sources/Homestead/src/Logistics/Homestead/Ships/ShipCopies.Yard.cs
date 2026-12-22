using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.Yard.Core;
using Exp = Homestead.Finance.Core.Experience;   // KSP has a namespace Experience (traits)

namespace Homestead.Ships
{
    internal static partial class ShipCopies
    {
        /// <summary>A craft's copies for the colony's yard and the craft's numbers as the VAB knows them.</summary>
        public sealed class YardCraftCopies
        {
            public readonly List<YardCopy> Copies = new List<YardCopy>();
            /// <summary>The dry mass with the items in its containers, t: Σ over its PART nodes of the prefab's mass + «modMass»
            /// (the VAB's Part.mass when it saved the craft; ShipTemplate counts it so).</summary>
            public double DryMassT;
            /// <summary>Its PART nodes.</summary>
            public int Parts;
            /// <summary>Parts whose record module has no «markup» (a craft saved with it before Homestead 0.8.102): their
            /// «modCost» holds an unknown markup of experience, so the craft is not priced.</summary>
            public readonly SortedSet<string> NoMarkup = new SortedSet<string>();
            /// <summary>Stamping: copies whose part has no record module in the game (not patched) — their «paid» is not kept.</summary>
            public int NoRecord;
        }

        /// <summary>
        /// The copies of a craft for the colony's yard (todo/shipyard-roster-tz.md, Y-5, portion 7-6в-2а): every part of its PART
        /// nodes and every item stored in them (nested, a stack by its quantity), each with its own dry mass (<see cref="OwnMass"/>:
        /// prefab's + «modMass», its items left out) and dry price (<see cref="OwnDry"/> without the markup of experience the
        /// editor put into the part's «modCost» — the record's «markup»; an item's snapshot holds none), its work share and
        /// multiplier of experience now, its Shielding and Ablator in funds (РС22 б). From the file, not a ship loaded outside
        /// the editor: there a module that sets itself up when its part starts gives the wrong mass and cost — B9PartSwitch's
        /// tank variants (seen in the game 2026-11-29: a Saturn S-IC tank 54 t against 34 t in the VAB, its module mass 0),
        /// InterstellarFuelSwitch (dryMass − initialMass, initialMass set at its start), Kerbalism's Configure (extra mass and
        /// cost set when it configures).
        /// </summary>
        /// <param name="stamp">Write into each copy's record what the order pays for it (РС13, РС25): «paid» — its work × multiplier,
        /// «paidRes» — its Shielding and Ablator (a stack's item: one piece's), its tanks' level as its first (Ф28 А), not flown,
        /// not out of an edit; a copy whose file has no record (a craft saved before the record module) gets one when its part
        /// has the module in the game — else a ship from the yard would recover it at today's price, materials and all. The craft
        /// is the order's own snapshot, so it changes the snapshot only.</param>
        public static YardCraftCopies YardCopies(ConfigNode craft, FinanceModel m, FinanceScenario sc, bool stamp = false)
        {
            var r = new YardCraftCopies();
            bool experience = Finances.Enabled && sc != null;
            foreach (var pn in craft.GetNodes("PART"))
            {
                r.Parts++;
                var s = FromNode(pn);
                if (s.Info == null) continue;   // the caller refuses a craft with a part the game has not
                r.DryMassT += DryMass(s);
                double markup = 0;
                if (s.Record != null)
                {
                    string text = s.Record.GetValue("markup");
                    if (string.IsNullOrEmpty(text) ||
                        !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out markup) || double.IsNaN(markup))
                    {
                        r.NoMarkup.Add(s.Info.name);
                        markup = 0;
                    }
                }
                Add(r, s, 1, 0, markup, m, sc, experience, stamp);
            }
            return r;
        }

        /// <summary>The work in money of every part of a flying ship by its flight id (todo/eng-tz.md Э9г): its work share × its own dry price ×
        /// the experience at its counter now — without its tanks, its items and any material —, and the dry mass of the ship with its
        /// items, t. Outside the editor a part's price holds no markup of experience (Homestead_PartRecord).</summary>
        public static Dictionary<uint, double> WorkOf(ProtoVessel pv, FinanceModel m, FinanceScenario sc, out double dryT)
        {
            var d = new Dictionary<uint, double>();
            dryT = 0;
            bool experience = Finances.Enabled && sc != null;
            foreach (var p in pv.protoPartSnapshots)
            {
                var s = FromSnapshot(p);
                dryT += Math.Max(0, DryMass(s));
                if (s.Info == null) continue;
                double work = Exp.Work(m.LaborShare(s.Info.name), Math.Max(0, OwnDry(s, ItemSources(s))));
                d[p.flightID] = work * (experience ? Math.Max(0, Exp.Multiplier(m, sc.Pieces(Key(s)))) : 1);
            }
            return d;
        }

        static void Add(YardCraftCopies r, Source s, int quantity, int depth, double markup, FinanceModel m, FinanceScenario sc, bool experience,
                        bool stamp)
        {
            var list = r.Copies;
            if (s.Info == null) return;   // the caller refuses a craft with a part the game has not (its names cover the items)
            var items = depth < MaxDepth ? ItemSources(s) : new List<KeyValuePair<int, Source>>();
            var c = new YardCopy
            {
                Name = s.Info.name, Key = Key(s), RecipeKey = RecipeKeyOf(s), Quantity = quantity, Depth = depth, OwnMassT = OwnMass(s, items),
                OwnDry = OwnDry(s, items) - markup, LaborShare = m.LaborShare(s.Info.name),
            };
            c.Mult = experience ? Exp.Multiplier(m, sc.Pieces(c.Key)) : 1;
            foreach (var a in s.Amounts)
                if (a.Key != null && IsShieldAblator(a.Key.name))
                    c.ShieldAblatorFunds += a.Value * a.Key.unitCost;
            list.Add(c);
            if (stamp)
            {
                if (s.Record == null && s.Node != null && s.Info.partPrefab?.Modules.GetModule<Homestead_PartRecord>() != null)
                {
                    s.Record = s.Node.AddNode("MODULE");
                    s.Record.AddValue("name", ModuleName);
                }
                if (s.Record != null)
                {
                    s.Record.SetValue("paid", (Exp.Work(c.LaborShare, c.OwnDry) * Math.Max(0, c.Mult)).ToString("R", Inv), true);
                    s.Record.SetValue("paidRes", Math.Max(0, c.ShieldAblatorFunds).ToString("R", Inv), true);
                    s.Record.SetValue(FirstLevelKey, Levels(s), true);
                    s.Record.SetValue("flown", false, true);
                    s.Record.SetValue(RefitKey, false, true);
                }
                else
                    r.NoRecord += quantity;
            }
            foreach (var it in items)
                Add(r, it.Value, (int)Math.Min((long)quantity * it.Key, MaxQuantity), depth + 1, 0, m, sc, experience, stamp);
        }

        /// <summary>D-7 (ОТ16): the RecipeKey of a module of a colony's copy — its chosen option's (the saved index and key, as its
        /// start finds them), or its converter's own (a module without a changer); null — no module of a colony.</summary>
        static string RecipeKeyOf(Source s)
        {
            var prefab = s.Info?.partPrefab;
            if (prefab == null) return null;
            if (prefab.Modules.GetModule<Homestead_RecipeOptionController>() != null)
            {
                var options = prefab.FindModulesImplementing<Homestead_RecipeOption>();
                if (options.Count > 0) return options[SnapshotRecipe(s)].RecipeKey;
            }
            var converter = prefab.FindModuleImplementing<Homestead_AbstractPartModule>();
            return string.IsNullOrEmpty(converter?.RecipeKey) ? null : converter.RecipeKey;
        }

        static bool IsShieldAblator(string resource) => resource == ResourceClass.Shielding || resource == ResourceClass.Ablator;

        /// <summary>The names of the craft's parts and stored items (nested) as the game knows them — a craft's old name is the
        /// game's new part (liquidEngine1-2 is liquidEngineMainsail.v2); a name the game has not stays as written.</summary>
        public static List<string> CraftNames(ConfigNode craft)
        {
            var names = new List<string>();
            foreach (var pn in craft.GetNodes("PART"))
                AddNames(FromNode(pn), 0, names);
            return names;
        }

        static void AddNames(Source s, int depth, List<string> names)
        {
            names.Add(s.Info?.name ?? s.Name);
            if (depth < MaxDepth)
                foreach (var it in ItemSources(s))
                    AddNames(it.Value, depth + 1, names);
        }
    }
}
