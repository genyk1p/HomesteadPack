using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Homestead.Finance;
using Homestead.Finance.Core;
using Exp = Homestead.Finance.Core.Experience;   // KSP has a namespace Experience (traits)
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// Experience of parts on the game's side (step 3, todo/finance-module-tz.md Ф-15, Ф-16, Ф-16а; rules ФН32–ФН34, ФН40,
    /// ФН68); the formulas are Finance/Core/Experience.cs.
    /// <list type="bullet">
    /// <item>Counting: a copy newly marked flown at its ship's liftoff (<see cref="MarkFlown(Vessel, PieceTally)"/>) adds its
    /// share of a piece to the counter of its part. The mark «flown» is the mark «counted» of ФН68 п. 3 (the same meaning: a
    /// copy that flew gives no experience again, on any ship, after any recovery or relaunch), so one saved field serves both.</item>
    /// <item>Price: in the editor <see cref="Homestead_PartRecord"/> adds the markup of a part's work by the counter of now
    /// (<see cref="EditorCost"/>), and a container adds the markup of its stored items; the price at queueing is the craft's
    /// price, so the markup is paid then and stays in the copies' «paid» (<see cref="PriceCopy"/> moves an item's markup from
    /// its container to the item).</item>
    /// </list>
    /// A copy's dry price: the part's cost + the costs of its other modules (not ours, not ModuleInventoryPart: its items are
    /// copies of their own) − Σ maxAmount × unitCost of its resources — for a live part <see cref="DryBase"/>, for a snapshot
    /// or a stored item <see cref="OwnDry"/> (the same number: a snapshot's module costs hold no markup, ours is 0 outside the
    /// editor and while a part is being stored).
    /// </summary>
    internal static partial class ShipCopies
    {
        const string AdapterModule = "UniAdapter";

        /// <summary>Pieces newly flown at one liftoff, by counter key.</summary>
        public sealed class PieceTally
        {
            public readonly Dictionary<string, double> Pieces = new Dictionary<string, double>();
            /// <summary>Copies counted (a stack by its quantity), for the log.</summary>
            public int Copies;

            public void Add(string key, double n, int copies)
            {
                Copies += copies;
                if (string.IsNullOrEmpty(key) || !(n > 0) || double.IsInfinity(n)) return;
                Pieces.TryGetValue(key, out double was);
                Pieces[key] = was + n;
            }

            public double Total => Pieces.Values.Sum();

            /// <summary>Круг «serial» (Н-13, СЕР4): copies of launchers newly flown, «key#number» — each one built copy of its
            /// launcher (counted by the marks on the ship, Cr2-8).</summary>
            public readonly HashSet<string> Launchers = new HashSet<string>();

            /// <summary>Copies of launchers some copies of which had flown before this liftoff: not new copies (СЕР4, СЕР5 — a
            /// re-flight, also when one part of it was renewed in an edit).</summary>
            public readonly HashSet<string> FlownLaunchers = new HashSet<string>();

            public void AddLauncher(string key, int inst, bool newlyFlown = true)
            {
                if (string.IsNullOrEmpty(key) || inst <= 0) return;
                string id = key + "#" + inst.ToString(System.Globalization.CultureInfo.InvariantCulture);
                (newlyFlown ? Launchers : FlownLaunchers).Add(id);
            }
        }

        #region Dry price, share of a piece, counter key
        /// <summary>A live part's dry price as the price module sees it (Ф-16, «база работы»). May be below zero (a tank
        /// variant whose resources cost more than the tank).</summary>
        public static double DryBase(Part p) => DryBase(p, p.partInfo);

        static double DryBase(Part p, AvailablePart info)
        {
            double d = info.cost;
            foreach (PartModule m in p.Modules)
                if (m is IPartCostModifier c && !(m is Homestead_PartRecord) && !(m is ModuleInventoryPart))
                    d += c.GetModuleCost(info.cost, ModifierStagingSituation.CURRENT);
            foreach (PartResource r in p.Resources)
                if (r?.info != null)
                    d -= r.maxAmount * r.info.unitCost;
            return d;
        }

        static readonly Dictionary<AvailablePart, double> sourceDry = new Dictionary<AvailablePart, double>();
        static readonly Dictionary<AvailablePart, double> refCosts = new Dictionary<AvailablePart, double>();
        static readonly Dictionary<AvailablePart, string[]> recipeNames = new Dictionary<AvailablePart, string[]>();
        static readonly HashSet<string> warnedExperience = new HashSet<string>();

        static void WarnOnce(string what, string text)
        {
            if (warnedExperience.Add(what)) Debug.LogWarning("[Homestead] experience: " + text);
        }

        /// <summary>
        /// One piece of the part (ФН34; Ф7: a copy as the VAB places it from its list, unswitched, is one piece; Д-fin-11): the dry
        /// price of such a copy as measured in the game (<see cref="PieceTable"/>: the parts where it differs from the config —
        /// B9 tanks whose fuel the switch puts on a copy only), else the config's (<see cref="ConfigDry"/>). Not the prefab with
        /// its price modules: their answer on a prefab is not a copy's (InterstellarFuelSwitch adds 1/8 of the part's cost there).
        /// </summary>
        public static double SourceDry(AvailablePart info)
        {
            if (sourceDry.TryGetValue(info, out double d)) return d;
            if (!PieceTable.TryGet(info, out d))
                d = ConfigDry(info);
            return sourceDry[info] = d;
        }

        /// <summary>The part's dry price as configured: its cost without the full tanks of its prefab (Σ maxAmount × unitCost),
        /// no price modules — as the model's tables count it.</summary>
        internal static double ConfigDry(AvailablePart info)
        {
            double d = info.cost;
            try
            {
                if (info.partPrefab != null)
                    foreach (PartResource r in info.partPrefab.Resources)
                        if (r?.info != null) d -= r.maxAmount * r.info.unitCost;
            }
            catch (Exception e)
            {
                d = info.cost;
                WarnOnce("prefab " + info.name, $"{info.name}: the tanks of its prefab not read ({e.GetType().Name}: {e.Message}) — " +
                                                $"one piece is its part cost, {d:F0}");
            }
            return d;
        }

        /// <summary>ref_cost of a universal adapter (MODULE UniAdapter of the part's config, Ф-15): NaN — not an adapter; 0 — an
        /// adapter without it (warned once: its copies give no experience).</summary>
        public static double RefCost(AvailablePart info)
        {
            if (refCosts.TryGetValue(info, out double rc)) return rc;
            rc = double.NaN;
            if (info.partConfig != null)
                foreach (var mn in info.partConfig.GetNodes("MODULE"))
                    if (mn.GetValue("name") == AdapterModule)
                    {
                        rc = D(mn.GetValue("ref_cost"), 0);
                        if (!(rc > 0))
                        {
                            rc = 0;
                            WarnOnce("ref_cost " + info.name, $"{info.name}: a universal adapter without ref_cost in its config — its " +
                                                              "copies give no experience (Ф-15)");
                        }
                        break;
                    }
            return refCosts[info] = rc;
        }

        /// <summary>How much of a piece a copy of this dry price is (ФН34; the adapter against its ref_cost; a module of a colony
        /// against its recipe's price, А2 — its counter is per recipe, Key).</summary>
        public static double PieceShare(FinanceModel m, AvailablePart info, double copyDry, int recipe = 0)
        {
            double rc = RefCost(info);
            if (!double.IsNaN(rc)) return Exp.AdapterPieceShare(m, copyDry, rc);
            double src = RecipeSourceDry(info, recipe);
            return Exp.PieceShare(m, copyDry, double.IsNaN(src) ? SourceDry(info) : src);
        }

        /// <summary>А2: the dry price of a module of a colony with the recipe <paramref name="index"/> — one piece of that recipe's
        /// counter: the part's own piece (SourceDry: the config's cost without tanks, or as measured) with the recipe's price instead of
        /// the config's (Homestead_RecipeOption ModuleCost); NaN — not such a part, or a recipe without a price (then SourceDry).</summary>
        static double RecipeSourceDry(AvailablePart info, int index)
        {
            var prefab = info?.partPrefab;
            if (prefab == null || prefab.Modules.GetModule<Homestead_RecipeOptionController>() == null) return double.NaN;
            var options = prefab.FindModulesImplementing<Homestead_RecipeOption>();
            if (options.Count == 0) return double.NaN;
            var o = options[index >= 0 && index < options.Count ? index : 0];
            if (!(o.ModuleCost > 0)) return double.NaN;
            return SourceDry(info) + (o.ModuleCost - info.cost);
        }

        /// <summary>The recipe <paramref name="index"/> of a module of a colony (its Homestead_RecipeOption modules in order) as
        /// a counter's name: its inputs and outputs («in>out»), which no language changes — the game puts the current
        /// language's text into RecipeDisplayName when it loads the configs, so a counter by it would start again from zero
        /// in another language. Null for a part without a recipe changer.</summary>
        static string Recipe(AvailablePart info, int index)
        {
            if (!recipeNames.TryGetValue(info, out var names))
            {
                var prefab = info.partPrefab;
                names = prefab != null && prefab.Modules.GetModule<Homestead_RecipeOptionController>() != null
                    ? prefab.FindModulesImplementing<Homestead_RecipeOption>().Select(o => o.InputResources + ">" + o.OutputResources).ToArray()
                    : null;
                recipeNames[info] = names;
            }
            if (names == null || names.Length == 0) return null;
            return names[index >= 0 && index < names.Length ? index : 0];
        }

        /// <summary>The recipe of a module of a colony stored as a snapshot: its saved index, found again by its saved key as the
        /// part's start finds it (Homestead_RecipeOptionController.ResolveRecipe); 0 for other parts.</summary>
        static int SnapshotRecipe(Source s)
        {
            var prefab = s.Info?.partPrefab;
            if (prefab == null || s.Recipe == null || prefab.Modules.GetModule<Homestead_RecipeOptionController>() == null) return 0;
            int i = 0;
            s.Recipe.TryGetValue(Homestead_RecipeOptionController.SelectedRecipeField, ref i);
            return Homestead_RecipeOptionController.ResolveRecipe(prefab.FindModulesImplementing<Homestead_RecipeOption>(), i,
                s.Recipe.GetValue(Homestead_RecipeOptionController.SelectedRecipeKeyField));
        }

        /// <summary>The counter of a module of a colony with its recipe <paramref name="index"/> (its Homestead_RecipeOption modules in
        /// order; a part without a recipe changer — by its name): the key the price of a build on the spot reads (D-4, ОТ24) — the
        /// same as a copy of it flown from the VAB counts to.</summary>
        public static string ModuleKey(AvailablePart info, int index) => Exp.Key(info.name, Recipe(info, index));

        /// <summary>A saved counter under the name it has now: one of a part that got a recipe changer since (the Science Module before
        /// 0.9.1 had one recipe and counted by its name) belongs to its first recipe, the one it had. Others — as they are.</summary>
        public static string KeyNow(string saved)
        {
            var info = string.IsNullOrEmpty(saved) ? null : PartLoader.getPartInfoByName(saved);   // «part@recipe» is no part's name
            return info == null ? saved : ModuleKey(info, 0);
        }

        /// <summary>The counter of a live part: its name, and the recipe chosen for a module of a colony.</summary>
        public static string Key(Part p)
        {
            var c = p.Modules.GetModule<Homestead_RecipeOptionController>();
            return Exp.Key(p.partInfo.name, Recipe(p.partInfo, c?.SelectedRecipeIndex ?? 0));
        }

        static string Key(Source s)
        {
            if (s.Info == null) return null;
            return Exp.Key(s.Info.name, Recipe(s.Info, SnapshotRecipe(s)));
        }
        #endregion

        #region Counting at the liftoff
        // A failure to count a copy (a foreign module's cost throwing) loses its experience, with an error once per part, and
        // never stops the marking: «flown» is money at the recovery (ФН35).
        static void Count(PieceTally t, Part p)
        {
            var m = Finances.Model;
            if (t == null || m == null || p.partInfo == null) return;
            try
            {
                t.Add(Key(p), PieceShare(m, p.partInfo, DryBase(p),
                    p.Modules.GetModule<Homestead_RecipeOptionController>()?.SelectedRecipeIndex ?? 0), 1);
            }
            catch (Exception e)
            {
                CountFailed(p.partInfo.name, e);
            }
        }

        static void Count(PieceTally t, Source s, int quantity)
        {
            var m = Finances.Model;
            if (t == null || m == null || s.Info == null) return;
            try
            {
                t.Add(Key(s), quantity * PieceShare(m, s.Info, OwnDry(s, ItemSources(s)), SnapshotRecipe(s)), quantity);
            }
            catch (Exception e)
            {
                CountFailed(s.Info.name, e);
            }
        }

        static void CountFailed(string part, Exception e)
        {
            if (warnedExperience.Add("count " + part))
                Debug.LogError($"[Homestead] experience: a copy of {part} flew, its experience not counted (it is marked flown and " +
                               $"will not count later): {e}");
        }
        #endregion

        #region Price in the editor
        /// <summary>ФН42: the VAB's price of one copy of the part with the recipe <paramref name="recipe"/>, as its list places it now — the
        /// dry price, the markup of its work by its counter (as <see cref="EditorCost"/>) and its resources. No series of a launcher. The
        /// construction department pays it for what it puts up on Kerbin.</summary>
        public static double VabPrice(AvailablePart info, int recipe, out double pieces, out double mult)
        {
            pieces = 0;
            mult = 1;
            var m = Finances.Model;
            var sc = FinanceScenario.Instance;
            if (info?.partPrefab == null || m == null || sc == null) return double.NaN;
            double dry = RecipeSourceDry(info, recipe);
            if (double.IsNaN(dry)) dry = SourceDry(info);
            pieces = sc.Pieces(ModuleKey(info, recipe));
            mult = Exp.Multiplier(m, pieces);
            double price = dry + Exp.ModuleCost(m.LaborShare(info.name), dry, mult);
            foreach (PartResource r in info.partPrefab.Resources)
                if (r?.info != null) price += r.amount * r.info.unitCost;
            return price;
        }

        static bool inEditorCost;

        /// <summary>Д-fin-12, Ф-17: one kind of the items stored in a container (by its counter), for the container's label in the
        /// editor: how many pieces of it lie there (nested items included, a stack by its quantity), its counter and multiplier
        /// now, the markup of those pieces.</summary>
        public sealed class ItemLine
        {
            public string Title;
            public int Quantity;
            public double Pieces, Mult, Markup;
        }

        public static double EditorCost(Part p, out double pieces, out double mult, out double itemsMarkup) =>
            EditorCost(p, out pieces, out mult, out itemsMarkup, null);

        /// <summary>
        /// What <see cref="Homestead_PartRecord"/> adds to a part's price in the editor (Ф-16, Ф-16а б): the markup of its work
        /// at the counter of now (+ lifting a dry price below zero to zero), and the markup of the items stored in its
        /// containers, each at its own counter. 0 while the finance module is off. <paramref name="pieces"/> and
        /// <paramref name="mult"/> are the part's own counter and multiplier, for its label; <paramref name="lines"/>, when
        /// given, gets the items by kind (Д-fin-12).
        /// </summary>
        public static double EditorCost(Part p, out double pieces, out double mult, out double itemsMarkup, Dictionary<string, ItemLine> lines)
        {
            pieces = 0;
            mult = 1;
            itemsMarkup = 0;
            var m = Finances.Model;
            var sc = FinanceScenario.Instance;
            // A module that sums the part's module costs from its own (none known) would call us again: that inner call adds
            // nothing rather than loop.
            if (inEditorCost || m == null || sc == null || !Finances.Enabled || p.partInfo == null) return 0;
            inEditorCost = true;
            try
            {
                pieces = sc.Pieces(Key(p));
                mult = Exp.Multiplier(m, pieces);
                // круг «serial» (Н-11, СЕР5): a copy of a launcher in the vessel — its work × S(k) of the launcher's series too
                if (Series.SeriesRegistry.SeriesOf(p, out double series)) mult *= series;
                double cost = Exp.ModuleCost(m.LaborShare(p.partInfo.name), DryBase(p), mult);
                foreach (var inv in p.Modules.GetModules<ModuleInventoryPart>())
                    if (inv.storedParts != null)
                        foreach (StoredPart sp in inv.storedParts.Values)
                            if (sp?.snapshot != null)
                                itemsMarkup += StoredMarkup(m, sc, FromSnapshot(sp.snapshot), Math.Min(Math.Max(1, sp.quantity), MaxQuantity), 1, lines);
                return cost + itemsMarkup;
            }
            finally
            {
                inEditorCost = false;
            }
        }

        /// <summary>The markup of a stored item (a stack by its quantity) and of the items stored in it (Ф-16а б); each of them
        /// into <paramref name="lines"/> by its kind, when given.</summary>
        static double StoredMarkup(FinanceModel m, FinanceScenario sc, Source s, int quantity, int depth, Dictionary<string, ItemLine> lines = null)
        {
            if (s.Info == null) return 0;
            var items = depth < MaxDepth ? ItemSources(s) : new List<KeyValuePair<int, Source>>();
            double r = quantity * ItemMarkup(m, sc, s, items);
            if (lines != null) AddItemLine(lines, m, sc, s, quantity, r);
            foreach (var it in items)
                r += StoredMarkup(m, sc, it.Value, (int)Math.Min((long)quantity * it.Key, MaxQuantity), depth + 1, lines);
            return r;
        }

        static void AddItemLine(Dictionary<string, ItemLine> lines, FinanceModel m, FinanceScenario sc, Source s, int quantity, double markup)
        {
            string key = Key(s);
            if (key == null) return;
            if (!lines.TryGetValue(key, out var l))
            {
                double n = sc.Pieces(key);
                lines[key] = l = new ItemLine { Title = s.Info.title, Pieces = n, Mult = Exp.Multiplier(m, n) };
            }
            l.Quantity = (int)Math.Min((long)l.Quantity + quantity, MaxQuantity);
            l.Markup += markup;
        }

        /// <summary>
        /// ФН68 п. 1: the markup of the items in the crew's pockets, charged at the launch from the list as a line of its own
        /// (the game charges their price then; there is no manifest at queueing). Only pieces not paid: items without «paid»
        /// and the pieces of a bought stack marked «unpaid» (Ф-К2: added to it in the editor) — an item is bought once (Ф32 Г);
        /// <paramref name="mark"/> writes «paid» (its dry part with the markup; a stack — the average over its pieces) and
        /// «paidRes» into them and clears «unpaid», after the money is taken. A kerbal's pockets are both a live module (the game makes it whenever it is asked for and loads
        /// it from the roster node) and that node: counted from the module, marked in both.
        /// </summary>
        public static double PocketsMarkup(IEnumerable<ProtoCrewMember> crew, bool mark)
        {
            var m = Finances.Model;
            var sc = FinanceScenario.Instance;
            if (m == null || sc == null || !Finances.Enabled || crew == null) return 0;
            double r = 0;
            foreach (var k in crew)
            {
                if (k == null) continue;
                var live = k.KerbalInventoryModule;
                if (live?.storedParts != null)
                    foreach (StoredPart sp in live.storedParts.Values)
                        if (sp?.snapshot != null)
                            r += PocketItem(m, sc, FromSnapshot(sp.snapshot), Math.Min(Math.Max(1, sp.quantity), MaxQuantity), mark);
                if (mark)
                    foreach (var it in Items(k.InventoryNode))
                        PocketItem(m, sc, FromNode(it.Value), it.Key, true);
            }
            return r;
        }

        /// <summary>Ф32 Г: what the game charges at a rollout for the items in the crew's pockets that are bought now — those
        /// without «paid» and the «unpaid» pieces of a bought stack (Ф-К2) (Σ dry + resources at today's prices, as the game
        /// counts them, a stack by its quantity). The paid pieces are the kerbal's: their charge is given back.</summary>
        public static double PocketsToBuy(IEnumerable<ProtoCrewMember> crew)
        {
            double r = 0;
            if (crew == null) return 0;
            foreach (var k in crew)
            {
                var live = k?.KerbalInventoryModule;
                if (live?.storedParts == null) continue;
                foreach (StoredPart sp in live.storedParts.Values)
                {
                    if (sp?.snapshot == null) continue;
                    var s = FromSnapshot(sp.snapshot);
                    if (s.Info == null) continue;
                    int q = Math.Min(Math.Max(1, sp.quantity), MaxQuantity);
                    r += (BoughtKey(s) == null ? q : Unpaid(s, q)) * s.Total;
                }
            }
            return r;
        }

        /// <summary>Ф32 Г: the bought items (with «paid») in these kerbals' pockets, by «part|paid|flown|refit|paidRes» — one
        /// recovery copy per paid piece (a stack's «unpaid» pieces are not the kerbal's yet, Ф-К2; Ships/PocketsWatch.cs
        /// compares them when the editor is entered and left). From the
        /// roster nodes (<paramref name="fromNodes"/>: what the game saved — on entering the editor the kerbals' own modules
        /// are not loaded yet) or from those modules (what the editor changed).</summary>
        public static Dictionary<string, List<Core.RecoveryCopy>> BoughtPockets(IEnumerable<ProtoCrewMember> crew, bool fromNodes)
        {
            var d = new Dictionary<string, List<Core.RecoveryCopy>>();
            foreach (var k in crew)
            {
                if (k == null) continue;
                if (fromNodes)
                {
                    foreach (var it in Items(k.InventoryNode))
                        AddBought(d, FromNode(it.Value), it.Key);
                    continue;
                }
                var live = k.KerbalInventoryModule;
                if (live?.storedParts == null) continue;
                foreach (StoredPart sp in live.storedParts.Values)
                    if (sp?.snapshot != null)
                        AddBought(d, FromSnapshot(sp.snapshot), Math.Min(Math.Max(1, sp.quantity), MaxQuantity));
            }
            return d;
        }

        static void AddBought(Dictionary<string, List<Core.RecoveryCopy>> d, Source s, int quantity)
        {
            string key = BoughtKey(s);
            if (key == null) return;
            string paid = s.Record.GetValue("paid");
            bool flown = false, refit = false;
            s.Record.TryGetValue("flown", ref flown);
            s.Record.TryGetValue(RefitKey, ref refit);
            string paidRes = s.Record.GetValue("paidRes") ?? "";
            if (!d.TryGetValue(key, out var list)) d[key] = list = new List<Core.RecoveryCopy>();
            double dry = OwnDry(s, ItemSources(s));
            int paidPieces = quantity - Unpaid(s, quantity);
            for (int i = 0; i < paidPieces; i++)
                list.Add(new Core.RecoveryCopy
                {
                    // РЕД19, Н23: an item out of an edit sells from a pocket as flown (at factor 1), not at 100 %
                    Flown = flown || refit, HomeOnly = refit && !flown,
                    Paid = D(paid, double.NaN), PaidResources = D(paidRes, double.NaN),
                    DryToday = dry, Resources = s.ResNow,
                });
        }

        static double PocketItem(FinanceModel m, FinanceScenario sc, Source s, int quantity, bool mark)
        {
            if (s.Info == null) return 0;
            bool bought = BoughtKey(s) != null;
            int toBuy = bought ? Unpaid(s, quantity) : quantity;
            if (toBuy <= 0) return 0;
            double markup = StoredMarkup(m, sc, s, toBuy, 1);
            if (mark && s.Record != null)
            {
                var items = ItemSources(s);
                double piece = OwnDry(s, items) + ItemMarkup(m, sc, s, items), paid = piece, paidRes = s.ResNow;
                if (bought)
                {
                    // Ф-К2: the pieces added to a bought stack are bought now; the stack keeps one «paid» per piece — the average
                    int had = quantity - toBuy;
                    paid = (D(s.Record.GetValue("paid"), piece) * had + piece * toBuy) / quantity;
                    paidRes = (D(s.Record.GetValue("paidRes"), s.ResNow) * had + s.ResNow * toBuy) / quantity;
                }
                s.Record.SetValue("paid", paid.ToString("R", Inv), true);
                s.Record.SetValue("paidRes", paidRes.ToString("R", Inv), true);
                s.Record.RemoveValue(UnpaidKey);
            }
            return markup;
        }

        /// <summary>Ф-К2: a record value — how many pieces of a bought stack in a kerbal's pockets are not paid yet (added to it
        /// in the editor; Ships/PocketsWatch.cs writes it when the editor is left, a rollout with the kerbal pays them).</summary>
        const string UnpaidKey = "unpaid";

        /// <summary>A bought copy's identity in the pockets: «part|paid|flown|refit|paidRes» (with «refit»: an item out of an
        /// edit and a bought one alike must not merge, refit-C4-r2); null — not bought (no «paid»). Built anew on each visit to
        /// the editor, never saved.</summary>
        static string BoughtKey(Source s)
        {
            string paid = s.Record?.GetValue("paid");
            if (s.Info == null || string.IsNullOrEmpty(paid)) return null;
            bool flown = false, refit = false;
            s.Record.TryGetValue("flown", ref flown);
            s.Record.TryGetValue(RefitKey, ref refit);
            return s.Info.name + "|" + paid + "|" + flown + "|" + refit + "|" + (s.Record.GetValue("paidRes") ?? "");
        }

        /// <summary>The «unpaid» pieces of a bought stack of <paramref name="quantity"/>, within [0, quantity]; 0 without the value.</summary>
        static int Unpaid(Source s, int quantity)
        {
            if (s.Record == null || !int.TryParse(s.Record.GetValue(UnpaidKey), NumberStyles.Integer, Inv, out int u)) return 0;
            return Math.Min(Math.Max(0, u), quantity);
        }

        /// <summary>Ф-К2: the pieces of the bought stacks in these kerbals' pockets, paid or not, from the roster nodes: key
        /// (<see cref="BoughtKey"/>) → kerbal → pieces.</summary>
        public static Dictionary<string, Dictionary<string, int>> BoughtTotals(IEnumerable<ProtoCrewMember> crew)
        {
            var d = new Dictionary<string, Dictionary<string, int>>();
            foreach (var k in crew)
            {
                if (k == null) continue;
                foreach (var it in Items(k.InventoryNode))
                {
                    string key = BoughtKey(FromNode(it.Value));
                    if (key == null) continue;
                    if (!d.TryGetValue(key, out var byKerbal)) d[key] = byKerbal = new Dictionary<string, int>();
                    byKerbal.TryGetValue(k.name, out int was);
                    byKerbal[k.name] = was + it.Key;
                }
            }
            return d;
        }

        static FieldInfo liveInventory;
        static bool liveInventoryTried;

        /// <summary>A kerbal's pockets module if the game has made it already (ProtoCrewMember.instanceKerbalModule, private: the
        /// public property makes one) — written along with the roster node, so a module made before keeps up; null otherwise.</summary>
        static ModuleInventoryPart LivePockets(ProtoCrewMember k)
        {
            if (!liveInventoryTried)
            {
                liveInventoryTried = true;
                liveInventory = typeof(ProtoCrewMember).GetField("instanceKerbalModule", BindingFlags.Instance | BindingFlags.NonPublic);
                if (liveInventory == null)
                    Debug.LogWarning("[Homestead] ships: ProtoCrewMember.instanceKerbalModule not found — «unpaid» marks go into the roster only: a pockets module the game made before writes the roster back without them when it saves, and those pieces ride free (Ф-К2)");
            }
            return liveInventory?.GetValue(k) as ModuleInventoryPart;
        }

        /// <summary>
        /// Ф-К2: <paramref name="unpaid"/> pieces of the bought stacks of <paramref name="key"/> in these kerbals' pockets are not
        /// paid yet (added in the editor): written as «unpaid» into the stacks of the kerbals whose pieces of the key grew first
        /// (<paramref name="grown"/>: kerbal → by how much), then of those that carry such marks already (a later visit to the
        /// editor must not move them to a kerbal who paid), then into any; the other stacks of the key get none. Into the roster
        /// nodes and the kerbals' pockets modules the game has made already. Returns the pieces marked.
        /// </summary>
        public static int MarkUnpaid(IEnumerable<ProtoCrewMember> crew, string key, int unpaid, IDictionary<string, int> grown)
        {
            var kerbals = crew.Where(k => k != null).ToList();
            var stacks = kerbals.ToDictionary(k => k.name, k => Items(k.InventoryNode)
                .Select(it => new KeyValuePair<int, Source>(it.Key, FromNode(it.Value)))
                .Where(x => BoughtKey(x.Value) == key).ToList());
            var target = kerbals.ToDictionary(k => k.name, k => 0);
            int left = Math.Max(0, unpaid);
            foreach (var k in kerbals)   // first the kerbals whose stacks grew
            {
                int g = grown != null && grown.TryGetValue(k.name, out int v) ? v : 0;
                int a = Math.Min(left, Math.Min(Math.Max(0, g), stacks[k.name].Sum(x => x.Key)));
                target[k.name] += a;
                left -= a;
            }
            foreach (var k in kerbals)   // then the kerbals whose stacks carry marks already
            {
                int had = stacks[k.name].Sum(x => Unpaid(x.Value, x.Key));
                int a = Math.Min(left, Math.Min(had, stacks[k.name].Sum(x => x.Key) - target[k.name]));
                target[k.name] += a;
                left -= a;
            }
            foreach (var k in kerbals)
            {
                int a = Math.Min(left, stacks[k.name].Sum(x => x.Key) - target[k.name]);
                target[k.name] += a;
                left -= a;
            }
            foreach (var k in kerbals)
            {
                SpreadUnpaid(stacks[k.name], target[k.name]);
                var live = LivePockets(k);
                if (live?.storedParts == null) continue;
                var liveStacks = new List<KeyValuePair<int, Source>>();
                foreach (StoredPart sp in live.storedParts.Values)
                    if (sp?.snapshot != null)
                    {
                        var s = FromSnapshot(sp.snapshot);
                        if (BoughtKey(s) == key) liveStacks.Add(new KeyValuePair<int, Source>(Math.Min(Math.Max(1, sp.quantity), MaxQuantity), s));
                    }
                SpreadUnpaid(liveStacks, target[k.name]);
            }
            return Math.Max(0, unpaid) - left;
        }

        static void SpreadUnpaid(List<KeyValuePair<int, Source>> stacks, int pieces)
        {
            foreach (var st in stacks)
            {
                int a = Math.Min(pieces, st.Key);
                pieces -= a;
                if (st.Value.Record == null) continue;
                if (a > 0) st.Value.Record.SetValue(UnpaidKey, a.ToString(Inv), true);
                else st.Value.Record.RemoveValue(UnpaidKey);
            }
        }

        /// <summary>What the price module adds for one stored item alone, at the counter of now — the same formula as for an
        /// attached part (Ф-16а): the markup of its work and the lift of a dry price below zero to zero (its snapshot was taken
        /// without our module, so a tank variant below zero would otherwise lower its container's price). 0 when the module is
        /// off.</summary>
        static double ItemMarkup(FinanceModel m, FinanceScenario sc, Source s, List<KeyValuePair<int, Source>> items) =>
            m == null || sc == null || s.Info == null || !Finances.Enabled
                ? 0
                : Exp.ModuleCost(m.LaborShare(s.Info.name), OwnDry(s, items), Exp.Multiplier(m, sc.Pieces(Key(s))));
        #endregion
    }
}
