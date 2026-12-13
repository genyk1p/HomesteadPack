using System;
using System.Collections.Generic;
using System.Linq;

namespace UniAdapterMod.Core
{
    /// <summary>What the player sets (the module's persistent fields). Diameters and length in metres.</summary>
    public struct Shape
    {
        public double DTop, DBottom, Length;
        /// <summary>Strength multiplier k set by hand (ТЗ А2 п. 4, 6).</summary>
        public double K;
        /// <summary>Node size offsets from the rule, −1…+1 (ТЗ А2 п. 3).</summary>
        public int OffsetTop, OffsetBottom;
        public string Heat, Material;
        /// <summary>A heat-resistant material is never lighter than the ordinary one (ТЗ А5 п. 2): the best open
        /// material of the first (ordinary) heat step when the choice was made; km = max(k Material, k Floor). Empty —
        /// no floor (the ordinary step, or a setting made before А5). Saved: the tree moves on, the built part does not
        /// get lighter.</summary>
        public string Floor;
    }

    /// <summary>The tech tree's choice for a heat step (ТЗ А5 п. 1–3).</summary>
    public struct MaterialChoice
    {
        public string Heat, Material, Floor;
        /// <summary>The heat step asked for had no open material: the ordinary step was taken (the window says so).</summary>
        public bool HeatReset;
    }

    /// <summary>Which term sets the mass (shown in the window, ТЗ А6 п. 3).</summary>
    public enum MassBy { Base, Strength, Nodes, Floor }

    public struct Result
    {
        public double MassKg, MassT, Cost;
        public int NodeTop, NodeBottom;
        /// <summary>part.breakingForce and part.breakingTorque, kN (equal without the link checkbox).</summary>
        public double BreakingForceKN, BreakingTorqueKN;
        /// <summary>maxTemp = skinMaxTemp, K.</summary>
        public double MaxTemp;
        public double Km;
        /// <summary>Strength multiplier k the mass is taken with: by hand, or from the neighbours (link checkbox).</summary>
        public double K;
        /// <summary>The mass multiplier over the base shape: max(√k, f nodes).</summary>
        public double Factor;
        /// <summary>Link checkbox: the multiplier from what it took alone — √k of the neighbours' strength and f of the
        /// ends with a neighbour, at least 1 (a hand offset on a free end does not count); 1 without the checkbox.</summary>
        public double LinkFactor;
        public MassBy MassBy;
        /// <summary>Link checkbox: a neighbour is stronger than the cap — twice the ordinary is taken (ТЗ А4 п. 4).</summary>
        public bool StrengthCapped;
        /// <summary>Link checkbox: it makes the adapter more than √2 times heavier, by strength or by a neighbour's node
        /// — the window says "neighbour unusually strong" (ТЗ А4 п. 4).</summary>
        public bool NeighbourUnusual;
    }

    /// <summary>One neighbour on an end, as the link checkbox reads it (ТЗ А4 п. 2–3).</summary>
    public struct Neighbour
    {
        /// <summary>The neighbour's breakingForce and breakingTorque, kN. A neighbouring adapter gives its own values
        /// without its checkbox (rule, its offsets and k), not what it copied.</summary>
        public double BreakingForce, BreakingTorque;
        /// <summary>Size of the neighbour's node on this end; −1 — unknown (the end then keeps the rule).</summary>
        public int NodeSize;
    }

    /// <summary>
    /// What the link checkbox copied from the neighbours (the module's persistent link* fields): the greatest
    /// breakingForce and breakingTorque of the two (each on its own), before the cap; 0 — no neighbour to copy the
    /// strength from (then k by hand). Node size of each end; −1 — no neighbour there (then the rule, А2 п. 3).
    /// </summary>
    public struct Link
    {
        public double BreakingForce, BreakingTorque;
        public int NodeTop, NodeBottom;

        public static Link From(Neighbour? top, Neighbour? bottom)
        {
            var l = new Link { NodeTop = -1, NodeBottom = -1 };
            foreach (Neighbour? n in new[] { top, bottom })
            {
                if (n == null) continue;
                l.BreakingForce = Math.Max(l.BreakingForce, Positive(n.Value.BreakingForce));
                l.BreakingTorque = Math.Max(l.BreakingTorque, Positive(n.Value.BreakingTorque));
            }
            if (top != null) l.NodeTop = Math.Max(-1, top.Value.NodeSize);
            if (bottom != null) l.NodeBottom = Math.Max(-1, bottom.Value.NodeSize);
            return l;
        }

        public bool HasStrength => Positive(BreakingForce) > 0 || Positive(BreakingTorque) > 0;

        /// <summary>A finite positive value, else 0 (a broken craft file or another mod's odd part).</summary>
        internal static double Positive(double v) => AdapterMath.IsFinite(v) && v > 0 ? v : 0;
    }

    /// <summary>
    /// The adapter's rules as pure functions (todo/adapter-tz.md, А2 п. 2–4, 6; rules ПП2, ПП4, ПП5, ПП7, ПП8, ПП10 of
    /// tools/wolf_economy/economy/rules_adapter.txt). Numbers come from <see cref="AdapterModel"/>. Tests: ../Tests,
    /// answers from economy/adapter_r2_out.csv. tools/gen_config.py has a Python copy of the mass formula for the
    /// prefab and ref_cost; both are checked against the same CSV.
    /// </summary>
    public static class AdapterMath
    {
        const double Eps = 1e-9;

        /// <summary>Node size by rule s(D): 0 below s_zero_below_m, else D / d_per_size_m rounded half up.</summary>
        public static int NodeSizeByRule(AdapterModel m, double d) =>
            d < m.SZeroBelow ? 0 : (int)Math.Floor(d / m.DPerSize + 0.5 + Eps);

        /// <summary>Node size with the hand offset: s(D) + offset, offset within its limits, never below node_size_min.</summary>
        public static int NodeSize(AdapterModel m, double d, int offset) =>
            Math.Max(m.NodeSizeMin, NodeSizeByRule(m, d) + Clamp(offset, m.OffsetMin, m.OffsetMax));

        /// <summary>"Ordinary" strength for a diameter, kN: bf_base × max(1, (D / bf_d_ref)²).</summary>
        public static double OrdinaryStrengthKN(AdapterModel m, double dBig) =>
            m.BfBaseKN * Math.Max(1.0, (dBig / m.BfDRef) * (dBig / m.BfDRef));

        /// <summary>Shell area of the frustum, m².</summary>
        public static double Area(double d1, double d2, double length)
        {
            double r1 = d1 / 2, r2 = d2 / 2;
            return Math.PI * (r1 + r2) * Math.Sqrt(length * length + (r1 - r2) * (r1 - r2));
        }

        /// <summary>Joint rings at both ends, kg.</summary>
        public static double Rings(AdapterModel m, double d1, double d2) => m.RingKgPerM * Math.PI * (d1 + d2);

        /// <summary>Surface density, kg/m²: max(sigma_min, c × √(mean diameter)).</summary>
        public static double Sigma(AdapterModel m, double d1, double d2) =>
            Math.Max(m.SigmaMin, m.CSqrt * Math.Sqrt((d1 + d2) / 2));

        /// <summary>Shortest length the slope limit allows, m (no step): |D1 − D2| / 2 / tan(half_angle_max).</summary>
        public static double MinLengthBySlope(AdapterModel m, double d1, double d2) =>
            Math.Abs(d1 - d2) / 2 / Math.Tan(m.HalfAngleMaxDeg * Math.PI / 180);

        /// <summary>Half angle of the shell to the axis, degrees.</summary>
        public static double HalfAngleDeg(double d1, double d2, double length) =>
            Math.Atan2(Math.Abs(d1 - d2) / 2, length) * 180 / Math.PI;

        /// <summary>
        /// Everything that follows from a shape (ТЗ А2 п. 3, 4, 6). The shape is taken as is — limits are
        /// <see cref="Normalize"/>'s job. With <paramref name="link"/> (the checkbox is on, ТЗ А4 п. 2, 4): strength
        /// from the neighbours — breakingForce and breakingTorque each the neighbours' greatest, at most k_max ordinary
        /// when link_strength_capped; k for the mass = the larger of the two ÷ ordinary (no lower limit and no step: a
        /// weak neighbour lowers it, the mass floor holds); no neighbour with strength — k by hand. Node sizes of the
        /// ends with a neighbour — the neighbour's, without limit; the others by rule plus offsets. Unknown material or
        /// heat step: km = NaN / MaxTemp = NaN — the caller checks the shape against the model first.
        /// </summary>
        public static Result Evaluate(AdapterModel m, Shape s, Link? link = null)
        {
            double d1 = s.DTop, d2 = s.DBottom, length = s.Length;
            double area = Area(d1, d2, length);
            double rings = Rings(m, d1, d2);
            double m0 = Sigma(m, d1, d2) * area + rings;

            int sTop = NodeSizeByRule(m, d1), sBottom = NodeSizeByRule(m, d2);
            int nTop = link != null && link.Value.NodeTop >= 0 ? link.Value.NodeTop : NodeSize(m, d1, s.OffsetTop);
            int nBottom = link != null && link.Value.NodeBottom >= 0
                ? link.Value.NodeBottom
                : NodeSize(m, d2, s.OffsetBottom);
            double fNodes = Math.Max((nTop + 1.0) / (sTop + 1.0), (nBottom + 1.0) / (sBottom + 1.0));

            double ordinary = OrdinaryStrengthKN(m, Math.Max(d1, d2));
            double k = s.K, bf = ordinary * s.K, bt = bf;
            bool capped = false;
            if (link != null && link.Value.HasStrength)
            {
                double cap = m.LinkStrengthCapped ? m.KMax * ordinary : double.PositiveInfinity;
                double rawF = Link.Positive(link.Value.BreakingForce), rawT = Link.Positive(link.Value.BreakingTorque);
                // one of the two missing (an odd part): the other stands for it, a part with strength 0 breaks at once
                if (rawF == 0) rawF = rawT;
                if (rawT == 0) rawT = rawF;
                capped = Math.Max(rawF, rawT) > cap + Eps;
                bf = Math.Min(rawF, cap);
                bt = Math.Min(rawT, cap);
                k = Math.Max(bf, bt) / ordinary;
            }

            double linkFactor = 1;
            if (link != null)
            {
                if (link.Value.HasStrength) linkFactor = Math.Max(linkFactor, Math.Sqrt(k));
                if (link.Value.NodeTop >= 0) linkFactor = Math.Max(linkFactor, (nTop + 1.0) / (sTop + 1.0));
                if (link.Value.NodeBottom >= 0) linkFactor = Math.Max(linkFactor, (nBottom + 1.0) / (sBottom + 1.0));
            }

            Material mat = m.MaterialById(s.Material);
            double km = mat?.K ?? double.NaN;
            Material floorMat = string.IsNullOrEmpty(s.Floor) ? null : m.MaterialById(s.Floor);
            if (floorMat != null) km = Math.Max(km, floorMat.K);
            double sqrtK = Math.Sqrt(k);
            double factor = Math.Max(sqrtK, fNodes);
            double main = km * m0 * factor;
            double floor = km * (m.SigmaMin * area + rings);
            double kg = Math.Max(main, floor);

            MassBy by;
            if (floor > main) by = MassBy.Floor;
            else if (sqrtK > 1 + Eps && sqrtK >= fNodes) by = MassBy.Strength;
            else if (fNodes > 1 + Eps) by = MassBy.Nodes;
            else by = MassBy.Base;

            return new Result
            {
                MassKg = kg,
                MassT = kg / 1000,
                Cost = kg / 1000 * m.PricePerT,
                NodeTop = nTop,
                NodeBottom = nBottom,
                BreakingForceKN = bf,
                BreakingTorqueKN = bt,
                MaxTemp = m.HeatTemp(s.Heat),
                Km = km,
                K = k,
                Factor = factor,
                LinkFactor = linkFactor,
                MassBy = by,
                StrengthCapped = capped,
                // ТЗ А4 п. 4: "more than √2 times". At the cap strength alone gives exactly √k_max = √2 — not
                // "unusual"; more is a neighbour's node (or strength, when the cap is off).
                NeighbourUnusual = linkFactor > Math.Sqrt(2) + 1e-6,
            };
        }

        /// <summary>
        /// Puts a shape into the limits (ТЗ А2 п. 2): diameters to the nominal range on the d_step grid, k and node
        /// offsets to their ranges, length to the l_step grid within [max(l_min, slope limit), l_max_per_d × larger D].
        /// Returns true in <paramref name="lengthPulled"/> when the length had to move beyond rounding to its step —
        /// the window says so (ПП8: a change of one size that takes another out of its limits pulls the length).
        /// Unknown heat step goes to the model's first; the material must belong to the heat step, the floor to the
        /// ordinary step (see the body). Does not ask the tree: that is <see cref="ChooseMaterial"/>, before this.
        /// </summary>
        public static Shape Normalize(AdapterModel m, Shape s, out bool lengthPulled)
        {
            // NaN / infinity (a hand-edited craft, a typed value) would pass every comparison below and reach
            // part.mass; they go to a definite value first: diameters the smallest, k 1, length then the shortest.
            if (!IsFinite(s.DTop)) s.DTop = m.DMin;
            if (!IsFinite(s.DBottom)) s.DBottom = m.DMin;
            if (!IsFinite(s.K)) s.K = 1;
            if (!IsFinite(s.Length)) s.Length = 0;
            s.DTop = Clamp(Snap(s.DTop, m.DStep), m.DMin, m.DMax);
            s.DBottom = Clamp(Snap(s.DBottom, m.DStep), m.DMin, m.DMax);
            s.K = Clamp(Snap(s.K, m.KStep), m.KMin, m.KMax);
            // An offset that would take the node below node_size_min is not offered (ТЗ А2 п. 3: −1 at an end with
            // s = 0) — kept, it would act unseen once the diameter grows.
            s.OffsetTop = Clamp(s.OffsetTop, Math.Max(m.OffsetMin, m.NodeSizeMin - NodeSizeByRule(m, s.DTop)),
                m.OffsetMax);
            s.OffsetBottom = Clamp(s.OffsetBottom, Math.Max(m.OffsetMin, m.NodeSizeMin - NodeSizeByRule(m, s.DBottom)),
                m.OffsetMax);
            if (double.IsNaN(m.HeatTemp(s.Heat))) s.Heat = m.HeatSteps[0].Key;
            // The material belongs to the heat step the player chose (ПП7, ПП9): a material of another step (or an
            // unknown one) is replaced by the step's first in model order — h0 aluminium, h1 nickel alloy. This is the
            // fallback when the tree is not asked (prefab, a flying part, the tree not known yet); in the editor and
            // when built from a craft file the module chooses by the tree first (ChooseMaterial).
            Material mat = m.MaterialById(s.Material);
            if (mat == null || mat.Heat != s.Heat)
                s.Material = m.Materials.First(x => x.Heat == s.Heat).Id;
            // The floor is an ordinary-step material and only for the other steps; anything else is dropped.
            string first = m.HeatSteps[0].Key;
            Material floor = string.IsNullOrEmpty(s.Floor) ? null : m.MaterialById(s.Floor);
            if (s.Heat == first || floor == null || floor.Heat != first) s.Floor = "";

            double lo, hi;
            LengthRange(m, s.DTop, s.DBottom, out lo, out hi);
            double snapped = Snap(s.Length, m.LStep);
            double length = Clamp(snapped, lo, hi);
            lengthPulled = Math.Abs(length - snapped) > Eps;
            s.Length = length;
            return s;
        }

        /// <summary>
        /// Material by the tech tree (ТЗ А5 п. 1–3): the lightest material of the heat step whose tech node is open
        /// (equal k — model order). A step other than the first is open when any of its materials is; not open — the
        /// first (ordinary) step is taken and <see cref="MaterialChoice.HeatReset"/> is set. Nothing of the ordinary
        /// step open (cannot happen in a career where the part is available) — its first material in model order
        /// (aluminium). For the other steps the floor is the ordinary step's choice: "a heat-resistant material is never
        /// lighter than the ordinary one". Unknown heat step — the first one, not a reset.
        /// </summary>
        public static MaterialChoice ChooseMaterial(AdapterModel m, string heat, Func<string, bool> isOpen)
        {
            string first = m.HeatSteps[0].Key;
            if (double.IsNaN(m.HeatTemp(heat))) heat = first;
            Material ordinary = Lightest(m, first, isOpen) ?? m.Materials.First(x => x.Heat == first);
            var c = new MaterialChoice { Heat = heat, Floor = "" };
            if (heat == first)
            {
                c.Material = ordinary.Id;
                return c;
            }
            Material best = Lightest(m, heat, isOpen);
            if (best == null)
            {
                c.Heat = first;
                c.Material = ordinary.Id;
                c.HeatReset = true;
                return c;
            }
            c.Material = best.Id;
            c.Floor = ordinary.Id;
            return c;
        }

        static Material Lightest(AdapterModel m, string heat, Func<string, bool> isOpen) =>
            m.Materials.Where(x => x.Heat == heat && isOpen(x.TechNode)).OrderBy(x => x.K).FirstOrDefault();

        /// <summary>
        /// The button "diameters by the neighbours" (ТЗ А6 п. 2): the diameter one end takes from the part on it, m.
        /// <paramref name="profiles"/> — the neighbour's profile nominals, m (its bulkheadProfiles that the model knows;
        /// the caller leaves out the others: "srf", mod sizes); <paramref name="gabarit"/> — its drag cube's size
        /// across our axis, m, or null. No profile — the gabarit on the diameter step. Profiles — the one nearest to
        /// the gabarit, unless the gabarit is farther from it than half the step between that nominal and the next one
        /// towards the gabarit: then the gabarit (the profiles of KSPIE ports are docking types, not the size — the
        /// 7.5 m port lists 1.25…6.25 m). Within the diameter limits. Null — nothing to take, the end stays: neither
        /// profile nor gabarit, or several profiles and no gabarit to choose by.
        /// Developer's addition to the rule: <paramref name="facingNode"/> — size of the neighbour's node on our end
        /// (−1 unknown). Profiles whose rule node size s(D) equals it are this end of the neighbour: the nearest of them
        /// to the gabarit is taken outright. Without it a tapered neighbour (a stock 2.5 -> 1.25 adapter on its small
        /// end, an engine with a bell wider than its mount) would give the size of its wide end.
        /// Second addition (todo/adapter-neighbours-fairing-tz.md, 2026-12-05): a part with exactly one profile, all
        /// known (<paramref name="otherProfiles"/> false: no mk2/mk3/mod-size profile beside it; "srf" does not
        /// count), keeps that profile against a wider gabarit — a drag cube often spans what is wider than the mount
        /// (a fairing's shell, an engine bell, a tank sphere, a phased array) — unless our end's node agrees with the
        /// gabarit: s(gabarit on the diameter step) equals <paramref name="facingNode"/> (the profile's s does not, or
        /// the facing rule above would have taken it). Then the profile is too small for the part and the rule as
        /// written decides: the 1.25 m tank TPtankCube125 lists size0, its nodes are size 1. A narrower gabarit also
        /// goes by the rule as written (a part whose one profile is too large: the 1.25 m battery EC2501-125 lists
        /// size2). With profiles the model does not know the known one is not the whole part (an Mk3 adapter: size2
        /// and mk3) — the rule as written. Over the build's parts (ConfigCache, prefab cubes of PartDatabase.cfg) this
        /// addition only ever moves an answer onto the part's own profile.
        /// </summary>
        public static double? DiameterByNeighbour(AdapterModel m, IList<double> profiles, double? gabarit,
            int facingNode = -1, bool otherProfiles = false)
        {
            bool hasGabarit = gabarit != null && IsFinite(gabarit.Value) && gabarit.Value > 0;
            var known = (profiles ?? new double[0]).Where(p => IsFinite(p) && p > 0).Distinct().ToList();
            var facing = facingNode >= 0 ? known.Where(p => NodeSizeByRule(m, p) == facingNode).ToList() : new List<double>();
            if (facing.Count > 0)
            {
                double pick = hasGabarit
                    ? facing.OrderBy(p => Math.Abs(p - gabarit.Value)).ThenByDescending(p => p).First()
                    : facing.Max();
                return Clamp(pick, m.DMin, m.DMax);
            }
            if (known.Count == 0) return hasGabarit ? OnDiameterStep(m, gabarit.Value) : (double?)null;
            if (!hasGabarit) return known.Count == 1 ? Clamp(known[0], m.DMin, m.DMax) : (double?)null;
            double g = gabarit.Value;
            // equally near — the larger one (the answer must not depend on the order of the part's profile list)
            double nearest = known.OrderBy(p => Math.Abs(p - g)).ThenByDescending(p => p).First();
            if (known.Count == 1 && !otherProfiles && g >= nearest &&
                !(facingNode >= 0 && NodeSizeByRule(m, OnDiameterStep(m, g)) == facingNode))
                return Clamp(nearest, m.DMin, m.DMax);
            double gap = NominalGap(m, nearest, up: g >= nearest);
            return Math.Abs(g - nearest) > gap / 2 + Eps ? OnDiameterStep(m, g) : Clamp(nearest, m.DMin, m.DMax);
        }

        /// <summary>A part's bulkheadProfiles line (comma-separated names) as <see cref="DiameterByNeighbour"/> takes it:
        /// the nominals of the names the model's table [bulkhead_m] knows, in the line's order; <paramref
        /// name="otherProfiles"/> — the line also has a name the table does not know (mk2, mk3, a mod's size), "srf"
        /// (surface attachment, not a size) apart.</summary>
        public static List<double> Profiles(AdapterModel m, string bulkheadProfiles, out bool otherProfiles)
        {
            var known = new List<double>();
            otherProfiles = false;
            foreach (string raw in (bulkheadProfiles ?? "").Split(','))
            {
                string name = raw.Trim();
                if (name.Length == 0) continue;
                bool found = false;
                foreach (var b in m.Bulkheads)
                    if (b.Key == name)
                    {
                        known.Add(b.Value);
                        found = true;
                    }
                if (!found && name != "srf") otherProfiles = true;
            }
            return known;
        }

        /// <summary>Step between the nominal <paramref name="d"/> and the next one up (or down) the profile table; at
        /// the end of the table — the step on the other side.</summary>
        static double NominalGap(AdapterModel m, double d, bool up)
        {
            double above = m.Bulkheads.Select(b => b.Value).Where(x => x > d + Eps).DefaultIfEmpty(double.NaN).Min();
            double below = m.Bulkheads.Select(b => b.Value).Where(x => x < d - Eps).DefaultIfEmpty(double.NaN).Max();
            if (up) return !double.IsNaN(above) ? above - d : d - below;
            return !double.IsNaN(below) ? d - below : above - d;
        }

        static double OnDiameterStep(AdapterModel m, double d) => Clamp(Snap(d, m.DStep), m.DMin, m.DMax);

        /// <summary>Allowed length range on the l_step grid for these diameters, m.</summary>
        public static void LengthRange(AdapterModel m, double d1, double d2, out double lo, out double hi)
        {
            lo = CeilStep(Math.Max(m.LMin, MinLengthBySlope(m, d1, d2)), m.LStep);
            hi = FloorStep(m.LMaxPerD * Math.Max(d1, d2), m.LStep);
        }

        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public static double Snap(double v, double step) => Math.Round(v / step, MidpointRounding.AwayFromZero) * step;
        static double CeilStep(double v, double step) => Math.Ceiling(v / step - Eps) * step;
        static double FloorStep(double v, double step) => Math.Floor(v / step + Eps) * step;
        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
        static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
