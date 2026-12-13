using System;
using System.Collections.Generic;
using Homestead.Finance.Core;

namespace Homestead.Ships.Core
{
    /// <summary>A copy of a part (or of an item in a container) on a ship that is being recovered on Kerbin (ФН35).</summary>
    public sealed class RecoveryCopy
    {
        /// <summary>Was on the ship at a confirmed liftoff (mark E1), or came out of an edit of a ship of the store (mark
        /// «refit», РЕД13: recovered as flown).</summary>
        public bool Flown;
        /// <summary>Flown only by the mark «refit» (РЕД13, РЕД6): it never left the Space Center, so its distance factor is 1.</summary>
        public bool HomeOnly;
        /// <summary>What was paid for the copy's dry part when its ship was queued, funds; NaN — the copy has no such
        /// field (a ship not from the list, a part that came without it).</summary>
        public double Paid = double.NaN;
        /// <summary>The ceiling of its resources (Ф26 = А, Ф29 А): what they cost when its ship was queued, for a flown copy
        /// carried over a «to the list» (not above what they would have brought) and raised by the top-up of its rollout (Ф28 А),
        /// funds; NaN — no field.</summary>
        public double PaidResources = double.NaN;
        /// <summary>The copy's dry price today, funds (may be below zero: a tank variant whose resources cost more than
        /// the part — ФН40).</summary>
        public double DryToday;
        /// <summary>Its resources now: Σ amount × unitCost, funds.</summary>
        public double Resources;
        /// <summary>An item in a kerbal's inventory (the crew's pockets): the kerbal keeps it, it brings nothing (Ф32 Г: bought once,
        /// at the rollout that first took it).</summary>
        public bool Pocket;
        /// <summary>Out: what its dry part brings (set by <see cref="ShipMoney.RecoveryValue"/>), funds; below zero for a
        /// copy that has not flown whose paid dry part was below zero.</summary>
        public double DryBack;
        /// <summary>Out: what its resources bring (the ceiling of copies that have not flown shared in proportion to what is
        /// left in them), funds.</summary>
        public double ResourcesBack;
    }

    /// <summary>A copy of a part on a flown ship, for its maintenance on Kerbin (Э9б «Кербин», Э9в).</summary>
    public sealed class ServiceCopy
    {
        /// <summary>The copy's price: part cost + its modules' costs, dry, funds.</summary>
        public double Cost;
        /// <summary>Its dry mass, t.</summary>
        public double Mass;
        /// <summary>Wear of its nodes with a resource, the largest, 0–1 (an engine: max of ignitions and burn time over
        /// their limits; a KSPIE beam generator: worn hours over its lifetime; calendar nodes — 0).</summary>
        public double Wear;
        /// <summary>A node of the copy has a critical failure.</summary>
        public bool Critical;
        /// <summary>The copy has the mark «refit» and not «flown» (РЕД14, РК-К9): it pays its whole share only when the share is
        /// above the least one — wear above it or a critical failure (a launch cancelled on the pad wears and breaks engines
        /// too); at the least share it pays nothing, it has not flown.</summary>
        public bool AfterRefit;
    }

    /// <summary>The ship department's money: maintenance on Kerbin and refunds on recovery.</summary>
    public static class ShipMoney
    {
        /// <summary>The share of a copy its maintenance costs (Э9б): critical — the critical share (1), else the larger
        /// of the least share (10 %, Q9 B) and its wear.</summary>
        public static double ServiceShare(ShipRules r, double wear, bool critical) =>
            critical ? r.CriticalShare : Math.Max(r.ServiceShare, Clamp01(wear));

        /// <summary>Maintenance of a flown ship before it flies again from the list (Э9в; ДВ3 Б): money = Σ s × copy price
        /// over the whole ship, taken when it is queued; work = Σ s × mass, t, in the ship department's points. A copy
        /// <see cref="ServiceCopy.AfterRefit"/> pays its share only when it is above the least one (РЕД14, РК-К9).</summary>
        public static double KerbinService(ShipRules r, IEnumerable<ServiceCopy> copies, out double work)
        {
            double money = 0;
            work = 0;
            foreach (var c in copies)
            {
                double s = ServiceShare(r, c.Wear, c.Critical);
                if (c.AfterRefit && !(s > r.ServiceShare)) continue;
                money += s * Math.Max(0, c.Cost);
                work += s * Math.Max(0, c.Mass);
            }
            return money;
        }

        /// <summary>
        /// What a recovered ship should bring on Kerbin (ФН35), funds:
        /// <list type="bullet">
        /// <item>a copy that has not flown — what was paid for its dry part, as it is (a tank variant bought below zero, ФН40,
        /// takes its negative part back off the ship); without the field — today's dry price, not below zero;</item>
        /// <item>a flown copy — the flown share of today's dry price (not below zero) × the game's distance factor, not above
        /// what was paid for it when it has the field; a copy flown only by an edit of the store (<see cref="RecoveryCopy.HomeOnly"/>)
        /// at factor 1, its resources too (РЕД13, РЕД6);</item>
        /// <item>resources of copies that have not flown — what is left in them, all together not above what they cost at the
        /// rollout (Ф26 = А; a copy without the field adds its own resources to the ceiling, never lifting the others');
        /// resources of flown copies — what is left × the distance factor, all together not above their ceilings (Ф29 А: no
        /// ship sells resources dearer than what was paid for them; what was made in flight brings nothing above it);</item>
        /// <item>an item in a kerbal's pocket — nothing: the kerbal keeps it (Ф32 Г).</item>
        /// </list>
        /// The ship brings no less than zero. <paramref name="dry"/> and <paramref name="resources"/> are the two parts (their
        /// sum before that floor); each copy gets its own share in <see cref="RecoveryCopy.DryBack"/> and
        /// <see cref="RecoveryCopy.ResourcesBack"/> (the recovery window lists them).
        /// </summary>
        public static double RecoveryValue(ShipRules r, IEnumerable<RecoveryCopy> copies, double distanceFactor,
            out double dry, out double resources) =>
            RecoveryValue(r, copies, distanceFactor, distanceFactor, out dry, out resources);

        /// <summary>The same with the resources of flown copies at a factor of their own: scrapping a flown ship of the list
        /// counts them at 1 — the ceiling carried into the list already holds the distance of its return, and a top-up was
        /// bought at the Space Center (Ф28 А, Ф29 А).</summary>
        public static double RecoveryValue(ShipRules r, IEnumerable<RecoveryCopy> copies, double distanceFactor,
            double resourceFactor, out double dry, out double resources)
        {
            dry = 0;
            double resNotFlown = 0, ceiling = 0, resFlown = 0, ceilingFlown = 0;
            var list = copies as IList<RecoveryCopy> ?? new List<RecoveryCopy>(copies);
            foreach (var c in list)
            {
                if (c.Pocket)
                {
                    c.DryBack = 0;
                    c.ResourcesBack = 0;
                }
                else if (c.Flown)
                {
                    double d = r.FlownRefundShare * Math.Max(0, c.DryToday) * (c.HomeOnly ? 1 : distanceFactor);
                    if (!double.IsNaN(c.Paid)) d = Math.Min(d, Math.Max(0, c.Paid));
                    c.DryBack = d;
                    double left = Math.Max(0, c.Resources) * (c.HomeOnly ? 1 : resourceFactor);
                    resFlown += left;
                    ceilingFlown += double.IsNaN(c.PaidResources) ? left : Math.Max(0, c.PaidResources);
                }
                else
                {
                    c.DryBack = double.IsNaN(c.Paid) ? Math.Max(0, c.DryToday) : c.Paid;
                    resNotFlown += Math.Max(0, c.Resources);
                    ceiling += double.IsNaN(c.PaidResources) ? Math.Max(0, c.Resources) : Math.Max(0, c.PaidResources);
                }
                dry += c.DryBack;
            }
            double kept = resNotFlown > ceiling ? ceiling / resNotFlown : 1;
            double keptFlown = resFlown > ceilingFlown ? ceilingFlown / resFlown : 1;
            foreach (var c in list)
                if (c.Pocket) { }
                else if (c.Flown)
                    c.ResourcesBack = Math.Max(0, c.Resources) * (c.HomeOnly ? 1 : resourceFactor) * keptFlown;
                else
                    c.ResourcesBack = Math.Max(0, c.Resources) * kept;
            resources = Math.Min(resFlown, ceilingFlown) + Math.Min(resNotFlown, ceiling);
            return Math.Max(0, dry + resources);
        }

        /// <summary>The money the player can spend now: funds + the colonies' debt part of a negative account (ФН16:
        /// a ship's price must not take funds + WOLF debt below zero).</summary>
        public static double Room(double funds, double wolfDebt) => funds + Payday.Debt(funds, wolfDebt);

        /// <summary>How much is missing to pay <paramref name="price"/> now, 0 when it can be paid.</summary>
        public static double Shortfall(double funds, double wolfDebt, double price) =>
            Math.Max(0, price - Room(funds, wolfDebt));

        static double Clamp01(double v) => double.IsNaN(v) ? 0 : Math.Max(0, Math.Min(1, v));
    }
}
