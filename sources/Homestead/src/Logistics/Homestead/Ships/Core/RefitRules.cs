using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Ships.Core
{
    /// <summary>
    /// One copy of a ship for an edit of a ship of the store (todo/refit-tz.md Р4; rules
    /// tools/wolf_economy/economy/rules_refit.txt): a part, or an item in a container at any depth. A stack of items is one
    /// copy per piece, all with the stack's number. The game fills it: the old ship from the craft of the store and the parts
    /// the editor loaded from it (Р6), the new ship from the editor at «Строить правку» (Р7).
    /// </summary>
    public sealed class RefitCopy
    {
        /// <summary>The game's number of the copy: persistentId of a part, of an item's snapshot (0 — none). The same number
        /// in both ships is the same copy (РЕД3 п. 1).</summary>
        public uint Id;
        /// <summary>The copy's type (<see cref="CopyType"/>): the part's name, its size (TweakScale) and a battery's cells; another size
        /// or other cells are another type (РЕД3, БТ-К1).</summary>
        public string Type = "";
        /// <summary>An item in a container (any depth); else a part of the ship.</summary>
        public bool Item;
        /// <summary>Today's dry price without the markup of experience, funds (ShipCopies.DryBase / OwnDry; may be below zero).</summary>
        public double DryToday;
        /// <summary>Dry mass without its items, t.</summary>
        public double DryMass;
        /// <summary>What building this copy would cost now: today's dry price + the markup at the counter of now, funds (РЕД5,
        /// РЕД7). For an old copy — the same configuration as it is in the old ship.</summary>
        public double BuildPrice;
        /// <summary>Its resources: amount by name. An old copy — as they are in the craft of the store, before any top-up
        /// (refit-B3); a new copy — as the editor holds them.</summary>
        public Dictionary<string, double> Resources = new Dictionary<string, double>();

        // Old copies only (the record of the store, РЕД4):
        /// <summary>Wear of its nodes, 0–1, and a critical failure (ShipCopies.Wear; an item — of its snapshot).</summary>
        public double Wear;
        public bool Critical;
        /// <summary>Its marks «flown» and «refit» (Homestead_PartRecord).</summary>
        public bool Flown, Refit;
        /// <summary>«paid» and «paidRes» of its record, funds; NaN — the field is empty (a ship from before 0.7.1).</summary>
        public double Paid = double.NaN, PaidResources = double.NaN;
        /// <summary>The recovery factor of the craft of the store (where a flown ship came back from); used for a copy with
        /// «flown» only (РЕД6).</summary>
        public double Factor = 1;
        /// <summary>The player's switch «Заменить новой» (РЕД17): the copy is scrapped and a new one takes its place.</summary>
        public bool Replace;

        /// <summary>S(k) of the launcher this copy is a copy of (круг «serial», СЕР6, СР19): the work of a new copy × it, as its
        /// price (СЕР5); 1 — not a launcher's copy. Read for new copies only.</summary>
        public double Series = 1;
    }

    public enum RefitKind
    {
        /// <summary>No pair in the old ship: bought at the build price (РЕД5).</summary>
        New,
        /// <summary>Paired with an old copy of the same configuration: its record stays (РЕД4).</summary>
        Kept,
        /// <summary>Paired with an old copy of the same type in another configuration: kept, plus the surcharge (РЕД7).</summary>
        Variant,
    }

    /// <summary>What an edit makes of one copy of the new ship.</summary>
    public sealed class RefitNew
    {
        public RefitKind Kind;
        /// <summary>Index of its old copy, -1 for a new one.</summary>
        public int Old = -1;
        /// <summary>Paired across the level: a part of the old ship became an item, or the other way (РК-К8).</summary>
        public bool AcrossLevel;
        /// <summary>The surcharge of a changed variant, funds (РЕД7).</summary>
        public double Surcharge;
        /// <summary>Its record after the edit: «paid», «paidRes» (NaN — stays empty), «flown», «refit».</summary>
        public double Paid = double.NaN, PaidResources = double.NaN;
        public bool Flown, Refit;
        /// <summary>The share of its maintenance paid in this edit (РЕД14 а, б; РК-К8, РК-К9), 0 — none. Above 0 its nodes are reset
        /// as by the maintenance.</summary>
        public double ServiceShare;
        /// <summary>Its resources bought in the edit and drained (what the drained bring), funds (РЕД8).</summary>
        public double ResourcesAdded, ResourcesBack;
        /// <summary>Wear and critical failure after the edit (old values; none for a new copy or one serviced in the edit).</summary>
        public double Wear;
        public bool Critical;
        /// <summary>A new copy of a launcher: the work its series takes off the edit, t (СР19); 0 — none.</summary>
        public double SeriesCut;
    }

    /// <summary>What an edit makes of one copy of the old ship.</summary>
    public sealed class RefitOld
    {
        /// <summary>No pair in the new ship, or replaced by the switch: scrapped (РЕД6).</summary>
        public bool Removed;
        public bool Replaced;
        /// <summary>Its scrap and its resources, funds (removed copies only).</summary>
        public double Scrap, ResourcesBack;
    }

    /// <summary>An edit of a ship of the store, counted (РЕД2–РЕД14).</summary>
    public sealed class RefitResult
    {
        public RefitNew[] New;
        public RefitOld[] Old;
        /// <summary>РЕД2 б: every copy of the new ship kept, none removed, no variant changed — the ship stays as it was.</summary>
        public bool SameSet;
        /// <summary>The ship after the edit: flown (РЕД13) and serviced (РЕД14).</summary>
        public bool Flown, Serviced;
        /// <summary>New copies: their price with resources, their dry mass (РЕД5).</summary>
        public double NewCost, NewMass;
        /// <summary>КЛ6, КЛВ4: new hull parts of the edit — new copies that are parts (not items) and kept copies that were items
        /// and are parts now (moved onto the hull, <see cref="ToHull"/> of them); each adds ShipWorkPerPart to the work.</summary>
        public int NewParts, ToHull;
        /// <summary>Changed variants: surcharges and the dry mass they add (РЕД7, РЕД11).</summary>
        public double Surcharge, VariantMass;
        /// <summary>Resources of kept copies: bought, and what the drained bring (РЕД8).</summary>
        public double ResourcesAdded, ResourcesBack;
        /// <summary>Removed copies: scrap of their dry part and their resources (РЕД6).</summary>
        public double Scrap, RemovedResources;
        /// <summary>Maintenance in the edit: copies moved between a container and the ship (РК-К8), and the copies of a ship that
        /// awaits maintenance after a launch cancelled on the pad (РК-К9) — money and work, t (РЕД14).</summary>
        public double MovedService, MovedWork, PadService, PadWork;
        /// <summary>А and Б (РЕД9) and the work, t (РЕД11), the launchers' series taken off it (СР19).</summary>
        public double A, B, Work;
        /// <summary>The work the series of the launchers' new copies takes off the edit, t (СР19): their part of the edit's work
        /// (refit_work_mult × (dry mass + ShipWorkPerPart)) × (1 − S(k)).</summary>
        public double SeriesCut;
        /// <summary>The maintenance the ship will need after the edit, money and work (an estimate for the window; 0 when it
        /// needs none).</summary>
        public double ServiceAfter, ServiceAfterWork;

        /// <summary>Taken when the edit is queued (РЕД9).</summary>
        public double PayNow => Math.Max(0, A - B);
        /// <summary>Given when the edit is done — at once for an edit without work (РЕД9).</summary>
        public double Credit => Math.Max(0, B - A);
        public bool NeedsService => Flown && !Serviced;
    }

    /// <summary>
    /// The edit of a ship of the store (todo/refit-tz.md Р4): pairs of copies of the old and the new ship, the money, the
    /// work, the maintenance in the edit and after it. No KSP here: tests in src/Homestead.Tests/Ships/RefitRulesTests.cs
    /// check it against economy/refit_out.csv.
    /// </summary>
    public static class RefitRules
    {
        /// <summary>The same configuration (РЕД3): today's dry price and dry mass equal within a tolerance — the price of a live
        /// part and of an item's snapshot (saved as float) differ in the last digits.</summary>
        public static bool SameConfig(RefitCopy a, RefitCopy b) =>
            Math.Abs(a.DryToday - b.DryToday) <= Math.Max(0.01, 1e-5 * Math.Max(Math.Abs(a.DryToday), Math.Abs(b.DryToday)))
            && Math.Abs(a.DryMass - b.DryMass) <= 1e-6;

        /// <summary>Σ amount × unit cost (a resource without a known cost — 0).</summary>
        public static double Value(IDictionary<string, double> amounts, IDictionary<string, double> unitCosts)
        {
            double v = 0;
            if (amounts == null) return 0;
            foreach (var kv in amounts)
                if (unitCosts != null && unitCosts.TryGetValue(kv.Key, out double uc))
                    v += Math.Max(0, kv.Value) * uc;
            return v;
        }

        /// <summary>
        /// Count an edit. <paramref name="flown"/>, <paramref name="serviced"/> — the record of the ship of the store
        /// (ShipEntry). <paramref name="unitCosts"/> — today's price of a unit of each resource.
        /// </summary>
        public static RefitResult Compare(ShipRules r, IList<RefitCopy> oldCopies, IList<RefitCopy> newCopies,
            IDictionary<string, double> unitCosts, bool flown, bool serviced)
        {
            int nOld = oldCopies.Count, nNew = newCopies.Count;
            var res = new RefitResult { New = new RefitNew[nNew], Old = new RefitOld[nOld] };
            for (int i = 0; i < nOld; i++) res.Old[i] = new RefitOld();
            var oldOf = Pair(oldCopies, newCopies);

            // РЕД17: the switch «Заменить новой» breaks the pair: the old copy is scrapped, the new one is new.
            for (int j = 0; j < nNew; j++)
                if (oldOf[j] >= 0 && oldCopies[oldOf[j]].Replace)
                {
                    res.Old[oldOf[j]].Replaced = true;
                    oldOf[j] = -1;
                }

            var paired = new bool[nOld];
            bool variants = false, itemToHull = false;
            for (int j = 0; j < nNew; j++)
                if (oldOf[j] >= 0)
                {
                    paired[oldOf[j]] = true;
                    variants |= !SameConfig(oldCopies[oldOf[j]], newCopies[j]);
                    itemToHull |= oldCopies[oldOf[j]].Item && !newCopies[j].Item;   // КЛВ4: an item put onto the hull is an added part
                }
            res.SameSet = oldOf.All(i => i >= 0) && paired.All(p => p) && !variants && !itemToHull;
            bool needsBefore = flown && !serviced;

            // Removed copies: scrap (РЕД6).
            for (int i = 0; i < nOld; i++)
            {
                if (paired[i]) continue;
                var o = oldCopies[i];
                var ro = res.Old[i];
                ro.Removed = true;
                double scrap = r.FlownRefundShare * Math.Max(0, o.DryToday) * (o.Flown ? Math.Min(1, Math.Max(0, o.Factor)) : 1);
                if (!double.IsNaN(o.Paid)) scrap = Math.Min(scrap, Math.Max(0, o.Paid));
                double left = Value(o.Resources, unitCosts);
                ro.Scrap = scrap;
                ro.ResourcesBack = Math.Min(left, double.IsNaN(o.PaidResources) ? left : Math.Max(0, o.PaidResources));
                res.Scrap += ro.Scrap;
                res.RemovedResources += ro.ResourcesBack;
            }

            // New and kept copies: their records, money and work.
            for (int j = 0; j < nNew; j++)
            {
                var n = newCopies[j];
                var rn = res.New[j] = new RefitNew { Old = oldOf[j] };
                double resValue = Value(n.Resources, unitCosts);
                if (oldOf[j] < 0)
                {
                    rn.Kind = RefitKind.New;
                    rn.Paid = n.BuildPrice;
                    rn.PaidResources = resValue;
                    rn.Refit = true;   // a new copy means a changed set: the ship is flown after, the copy only «refit» (РЕД13)
                    res.NewCost += n.BuildPrice + resValue;
                    res.NewMass += Math.Max(0, n.DryMass);
                    if (!n.Item) res.NewParts++;   // КЛ6: a new hull part; a new item — only its mass
                    // СР19: a new copy of a launcher — its work × S(k), as its price (a launcher is hull parts, never items)
                    double series = n.Series > 0 && n.Series < 1 ? n.Series : 1;
                    if (series < 1)
                    {
                        rn.SeriesCut = r.RefitWorkMult * (Math.Max(0, n.DryMass) + (n.Item ? 0 : r.ShipWorkPerPart)) * (1 - series);
                        res.SeriesCut += rn.SeriesCut;
                    }
                    continue;
                }
                var o = oldCopies[oldOf[j]];
                rn.AcrossLevel = o.Item != n.Item;
                if (o.Item && !n.Item)
                {
                    // КЛВ4: out of a container onto the hull — an added part (its mass was in the build's work already)
                    res.NewParts++;
                    res.ToHull++;
                }
                rn.Kind = SameConfig(o, n) ? RefitKind.Kept : RefitKind.Variant;
                if (rn.Kind == RefitKind.Variant)
                {
                    rn.Surcharge = Math.Max(0, n.BuildPrice - o.BuildPrice);
                    res.Surcharge += rn.Surcharge;
                    res.VariantMass += Math.Max(0, n.DryMass - o.DryMass);
                }
                rn.Flown = o.Flown;
                rn.Refit = res.SameSet ? o.Refit : o.Refit || !o.Flown;   // РЕД13; the same set changes no mark (РК-К6)
                rn.Paid = double.IsNaN(o.Paid) ? double.NaN : o.Paid + rn.Surcharge;
                rn.Wear = o.Wear;
                rn.Critical = o.Critical;
                Resources(o, n, unitCosts, rn);
                res.ResourcesAdded += rn.ResourcesAdded;
                res.ResourcesBack += rn.ResourcesBack;
            }

            // Maintenance in the edit (РЕД14 а, б): which kept copies, before the shares (they depend on the ship after it).
            var inEdit = new bool[nNew];
            var pad = new bool[nNew];
            for (int j = 0; j < nNew; j++)
            {
                var rn = res.New[j];
                if (rn.Old < 0) continue;
                var o = oldCopies[rn.Old];
                bool moved = rn.AcrossLevel && ShipMoney.ServiceShare(r, o.Wear, o.Critical) > r.ServiceShare;
                pad[j] = !moved && needsBefore && !res.SameSet && !o.Flown && !o.Refit;
                inEdit[j] = moved || pad[j];
            }

            // The ship after the edit (РЕД13, РЕД14): its maintenance counted on the copies as they will be — those serviced in
            // the edit as new; an item's wear is not read (ShipCopies.ServiceCopies).
            var records = Records(res, newCopies);
            double raw = ShipMoney.KerbinService(r, AfterCopies(res, newCopies, inEdit, records), out double rawWork);
            res.Flown = res.SameSet ? flown : true;
            res.Serviced = res.SameSet ? serviced : !needsBefore || (raw <= 0 && rawWork <= 0);
            if (res.NeedsService)
            {
                res.ServiceAfter = raw;
                res.ServiceAfterWork = rawWork;
            }

            for (int j = 0; j < nNew; j++)
            {
                if (!inEdit[j]) continue;
                var rn = res.New[j];
                var o = oldCopies[rn.Old];
                var n = newCopies[j];
                double s = ShipMoney.ServiceShare(r, o.Wear, o.Critical);
                // refit-B2-r2: a copy that will pay the least share in the ship's maintenance anyway pays the rest here — each
                // copy pays its share once.
                bool paysLeastLater = res.NeedsService && !(records[j].Refit && !records[j].Flown);
                rn.ServiceShare = paysLeastLater ? s - r.ServiceShare : s;
                rn.Wear = 0;
                rn.Critical = false;
                double money = rn.ServiceShare * Math.Max(0, n.DryToday), work = rn.ServiceShare * Math.Max(0, n.DryMass);
                if (pad[j])
                {
                    res.PadService += money;
                    res.PadWork += work;
                }
                else
                {
                    res.MovedService += money;
                    res.MovedWork += work;
                }
            }

            res.A = res.NewCost + res.Surcharge + res.ResourcesAdded + res.MovedService + res.PadService;
            res.B = res.Scrap + res.RemovedResources + res.ResourcesBack;
            res.Work = r.RefitWorkMult * (res.NewMass + res.VariantMass + r.ShipWorkPerPart * res.NewParts) - res.SeriesCut
                       + res.MovedWork + res.PadWork;
            return res;
        }

        /// <summary>
        /// Pairs (РЕД3), in order: 1) the same number and type, any level; 2) the same type and configuration — first on the
        /// same level, then across it; 3) the same type, another configuration — in the same order of levels. Each pass over all
        /// the new copies before the next, so a copy finds a partner on its own level before another takes it across. Among
        /// candidates: without a critical failure first, then the less worn, then the earlier. Returns the old index of each new
        /// copy, -1 — none.
        /// </summary>
        static int[] Pair(IList<RefitCopy> oldCopies, IList<RefitCopy> newCopies)
        {
            int nOld = oldCopies.Count, nNew = newCopies.Count;
            var oldOf = Enumerable.Repeat(-1, nNew).ToArray();
            var taken = new bool[nOld];
            for (int j = 0; j < nNew; j++)
            {
                var n = newCopies[j];
                if (n.Id == 0) continue;
                for (int i = 0; i < nOld; i++)
                    if (!taken[i] && oldCopies[i].Id == n.Id && oldCopies[i].Type == n.Type)
                    {
                        oldOf[j] = i;
                        taken[i] = true;
                        break;
                    }
            }
            foreach (bool sameConfig in new[] { true, false })
                foreach (bool sameLevel in new[] { true, false })
                    for (int j = 0; j < nNew; j++)
                    {
                        if (oldOf[j] >= 0) continue;
                        var n = newCopies[j];
                        int best = -1;
                        for (int i = 0; i < nOld; i++)
                        {
                            var o = oldCopies[i];
                            if (taken[i] || o.Type != n.Type || (o.Item == n.Item) != sameLevel) continue;
                            if (sameConfig && !SameConfig(o, n)) continue;
                            if (best < 0 || Better(o, oldCopies[best])) best = i;
                        }
                        if (best < 0) continue;
                        oldOf[j] = best;
                        taken[best] = true;
                    }
            return oldOf;
        }

        /// <summary>The better copy to keep (ДП21): without a critical failure, then less worn; the earlier one on a tie (the
        /// caller keeps the first found).</summary>
        static bool Better(RefitCopy a, RefitCopy b)
        {
            if (a.Critical != b.Critical) return !a.Critical;
            return a.Wear < b.Wear - 1e-12;
        }

        /// <summary>
        /// РЕД8: a kept copy's resources against its own in the old ship, by resource. Added — at today's price; the drained —
        /// what they bring: not above their share of the copy's ceiling, the share by price (refit-A7: units of two resources do
        /// not add up). Its ceiling after: − what the drained brought + what was added; an empty ceiling (a ship from before
        /// 0.7.1) stays empty, its drained bring what is left in them (as RecoveryValue counts such a copy).
        /// </summary>
        static void Resources(RefitCopy o, RefitCopy n, IDictionary<string, double> unitCosts, RefitNew rn)
        {
            double was = Value(o.Resources, unitCosts), added = 0, drained = 0;
            foreach (var name in o.Resources.Keys.Union(n.Resources.Keys))
            {
                if (unitCosts == null || !unitCosts.TryGetValue(name, out double uc)) continue;
                o.Resources.TryGetValue(name, out double before);
                n.Resources.TryGetValue(name, out double after);
                double d = Math.Max(0, after) - Math.Max(0, before);
                if (d > 0) added += d * uc;
                else drained += -d * uc;
            }
            double ceiling = double.IsNaN(o.PaidResources) ? was : Math.Max(0, o.PaidResources);
            double back = drained > 0 && was > 0 ? Math.Min(drained, drained / was * ceiling) : 0;
            rn.ResourcesAdded = added;
            rn.ResourcesBack = back;
            rn.PaidResources = double.IsNaN(o.PaidResources) ? double.NaN : ceiling - back + added;
        }

        /// <summary>The record each copy of the new ship will have: its own, or — a piece of a stack of items (one number, one
        /// record in the game) — the stack's (<see cref="Stack"/>): the new pieces of a stack with kept flown ones are «flown».</summary>
        static RefitNew[] Records(RefitResult res, IList<RefitCopy> newCopies)
        {
            var records = (RefitNew[])res.New.Clone();
            var stacks = new Dictionary<(uint, string), List<int>>();
            for (int j = 0; j < newCopies.Count; j++)
            {
                var n = newCopies[j];
                if (!n.Item || n.Id == 0) continue;
                if (!stacks.TryGetValue((n.Id, n.Type), out var list)) stacks[(n.Id, n.Type)] = list = new List<int>();
                list.Add(j);
            }
            foreach (var list in stacks.Values.Where(l => l.Count > 1))
            {
                Stack(list.Select(j => res.New[j]), out bool flown, out bool refit, out double paid, out double paidRes);
                foreach (int j in list)
                    records[j] = new RefitNew { Kind = res.New[j].Kind, Flown = flown, Refit = refit, Paid = paid, PaidResources = paidRes };
            }
            return records;
        }

        /// <summary>The new ship's copies as its maintenance will see them (ShipCopies.ServiceCopies): an item's wear is not read,
        /// a copy serviced in the edit is as new, the marks are the record's (a stack's for its pieces).</summary>
        static IEnumerable<ServiceCopy> AfterCopies(RefitResult res, IList<RefitCopy> newCopies, bool[] inEdit, RefitNew[] records)
        {
            for (int j = 0; j < newCopies.Count; j++)
            {
                var n = newCopies[j];
                var rn = res.New[j];
                bool worn = rn.Old >= 0 && !n.Item && !inEdit[j];
                yield return new ServiceCopy
                {
                    Cost = Math.Max(0, n.DryToday), Mass = Math.Max(0, n.DryMass),
                    Wear = worn ? rn.Wear : 0, Critical = worn && rn.Critical, AfterRefit = records[j].Refit && !records[j].Flown,
                };
            }
        }

        /// <summary>
        /// What scrapping the ship would bring right after the edit (РЕД22: «Разобрать» после), as the scrap of a ship of the
        /// store counts it (FinanceScenario.ScrapValue), a piece of a stack by the stack's record: a copy «flown» — 25 % of today's dry price × the craft's factor, one only
        /// «refit» — at factor 1, both not above what was paid; one without marks (the same set of a ship that has not flown) —
        /// what was paid; resources not above their ceilings.
        /// </summary>
        public static double ScrapAfter(ShipRules r, RefitResult res, IList<RefitCopy> newCopies, IDictionary<string, double> unitCosts,
            double factor)
        {
            var copies = new List<RecoveryCopy>();
            var records = Records(res, newCopies);
            for (int j = 0; j < newCopies.Count; j++)
            {
                var rn = records[j];
                copies.Add(new RecoveryCopy
                {
                    Flown = rn.Flown || rn.Refit, HomeOnly = rn.Refit && !rn.Flown, Paid = rn.Paid, PaidResources = rn.PaidResources,
                    DryToday = newCopies[j].DryToday, Resources = Value(newCopies[j].Resources, unitCosts),
                });
            }
            return ShipMoney.RecoveryValue(r, copies, factor, 1, out _, out _);
        }

        /// <summary>
        /// The record of a stack after the edit (РЕД3 «Стопка», refit-C6-r2): one record for its pieces — «flown» if a kept flown
        /// piece is in it (its new pieces then give no experience at the liftoff), else «refit» if any piece has it; «paid» and
        /// «paidRes» per piece, the average (NaN when a piece has none: the fields stay empty).
        /// </summary>
        public static void Stack(IEnumerable<RefitNew> pieces, out bool flown, out bool refit, out double paid, out double paidResources)
        {
            var list = pieces.ToList();
            flown = list.Any(p => p.Kind != RefitKind.New && p.Flown);
            refit = !flown && list.Any(p => p.Refit);
            paid = list.Count == 0 || list.Any(p => double.IsNaN(p.Paid)) ? double.NaN : list.Average(p => p.Paid);
            paidResources = list.Count == 0 || list.Any(p => double.IsNaN(p.PaidResources)) ? double.NaN : list.Average(p => p.PaidResources);
        }
    }
}
