using System;
using System.Collections.Generic;

// Pure logic of a thick wall round a cabin (этапы 8.6–8.7, И20, И25, И29; rules_radiation.txt РД31, РД32, РД39, РД40, В4-1 A, X20 A). No
// KSP or Unity types: compiled into Homestead.Tests too and checked there against the model's tables (radiation_r3/r4/r5_out.csv).
// In the game: HomesteadWall (the module of a part), WallShips (the walls of a vessel), WallPatch (Kerbalism's radiation).
namespace Homestead.Radiation.Core
{
    /// <summary>What a wall is made of (Economy/Construction.cfg wallMaterial; Bethe's formula in the model).</summary>
    public sealed class WallMaterial
    {
        public string Key;
        /// <summary>t/m³.</summary>
        public double Density;
        /// <summary>The g/cm² that take the belts (and a planet's emission) and the storms down e times.</summary>
        public double LambdaBelt, LambdaStorm;

        /// <summary>«key, t/m³, λ of belts, λ of storms»; null — does not read.</summary>
        public static WallMaterial Parse(string line)
        {
            var f = (line ?? "").Split(',');
            if (f.Length != 4 || f[0].Trim().Length == 0) return null;
            var n = new double[3];
            for (int i = 0; i < 3; i++)
                if (!double.TryParse(f[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out n[i])
                    || !(n[i] > 0) || double.IsInfinity(n[i]))
                    return null;
            return new WallMaterial { Key = f[0].Trim(), Density = n[0], LambdaBelt = n[1], LambdaStorm = n[2] };
        }
    }

    /// <summary>
    /// The wall's arithmetic. Its thickness is told as the game shows it — «like N g/cm² of polyethylene» (РД39), the protection: what
    /// passes depends on N alone, the material decides how much of it stands for the same protection (its g/cm², cm and tonnes).
    /// </summary>
    public sealed class WallMath
    {
        /// <summary>The thickest wall of the choice, g/cm² of polyethylene (РД39).</summary>
        public const double MaxSigma = 60;
        /// <summary>The model's standard for belts (РД31).</summary>
        public const double StandardSigma = 40;

        /// <summary>The materials of the choice, the first — polyethylene, the one the protection is told in.</summary>
        public readonly List<WallMaterial> Materials;
        /// <summary>The price of a tonne of a wall, of any material (РД40: as Kerbalism's Shielding).</summary>
        public readonly double PricePerT;

        public WallMath(List<WallMaterial> materials, double pricePerT)
        {
            if (materials == null || materials.Count == 0) throw new ArgumentException("no materials of a wall");
            if (!(pricePerT > 0)) throw new ArgumentException("the price of a tonne of a wall is not above 0");
            Materials = materials;
            PricePerT = pricePerT;
        }

        WallMaterial Reference => Materials[0];

        /// <summary>The material of this key; the reference — an unknown one (a save of another version).</summary>
        public WallMaterial Material(string key) => Materials.Find(m => m.Key == key) ?? Reference;

        /// <summary>A thickness as the choice allows it: 0…<see cref="MaxSigma"/>; not a number — 0.</summary>
        public static double Clean(double sigma) => sigma > 0 ? Math.Min(sigma, MaxSigma) : 0;

        /// <summary>What passes of the belts and a planet's emission (РД31).</summary>
        public double PassBelt(double sigma) => Math.Exp(-Clean(sigma) / Reference.LambdaBelt);

        /// <summary>What passes of the storms.</summary>
        public double PassStorm(double sigma) => Math.Exp(-Clean(sigma) / Reference.LambdaStorm);

        /// <summary>The material's own g/cm² for the protection of <paramref name="sigma"/> of polyethylene.</summary>
        public double OwnSigma(double sigma, WallMaterial m) => Clean(sigma) * m.LambdaBelt / Reference.LambdaBelt;

        /// <summary>The wall's thickness, m.</summary>
        public double ThicknessM(double sigma, WallMaterial m) => OwnSigma(sigma, m) / (m.Density * 100);

        /// <summary>The mass of a wall round a cabin's side, t (РД40, X19 A): density × S × t × (1 + t ÷ D), D = 4V ÷ S — the shell round
        /// a cylinder of the cabin's volume and surface; its ends are not covered. 0 — no wall, or no size of the cabin.</summary>
        public double OpenShellT(double sigma, WallMaterial m, double volumeM3, double surfaceM2)
        {
            double t = ThicknessM(sigma, m);
            if (!(t > 0) || !(volumeM3 > 0) || !(surfaceM2 > 0)) return 0;
            return m.Density * surfaceM2 * t * (1 + t * surfaceM2 / (4 * volumeM3));
        }

        /// <summary>The mass of a closed wall round a cylinder, its ends too, t (РД31: the drones' module and the crane operator's cab).</summary>
        public double ClosedCylinderT(double sigma, WallMaterial m, double diameterM, double lengthM)
        {
            double t = ThicknessM(sigma, m);
            if (!(t > 0) || !(diameterM > 0) || !(lengthM > 0)) return 0;
            double r = diameterM / 2;
            return m.Density * Math.PI * ((r + t) * (r + t) * (lengthM + 2 * t) - r * r * lengthM);
        }

        /// <summary>How much wider the cabin looks (РД43): (D + 2t) ÷ D, D — the model's own width.</summary>
        public double LookFactor(double sigma, WallMaterial m, double modelWidthM) =>
            modelWidthM > 0 ? 1 + 2 * ThicknessM(sigma, m) / modelWidthM : 1;

        /// <summary>The least thickness, g/cm² of polyethylene, that brings the dose of <paramref name="dose"/> (by thickness, falling)
        /// to <paramref name="budget"/>, to a tenth; null — not even the thickest does.</summary>
        public static double? LeastSigma(Func<double, double> dose, double budget)
        {
            for (int tenths = 0; tenths <= (int)(MaxSigma * 10); tenths++)
                if (dose(tenths / 10d) <= budget) return tenths / 10d;
            return null;
        }
    }

    /// <summary>A cabin of a vessel as the walls count it.</summary>
    public struct WallCabin
    {
        /// <summary>The capacity of its Shielding, if the cabin is on (Kerbalism's Habitat enabled); 0 — folded, off, a kerbal outside.</summary>
        public double Weight;
        /// <summary>Its wall, g/cm² of polyethylene; 0 — none.</summary>
        public double Sigma;
    }

    /// <summary>What the walls of a vessel let through to its people (РД32).</summary>
    public struct WallShare
    {
        /// <summary>The vessel's multiplier of the belts (with a planet's emission) and of the storms; 1 — no walls.</summary>
        public double Belt, Storm;
        /// <summary>The share of the vessel's cabins with a wall, by their Shielding.</summary>
        public double Covered;

        public static WallShare None => new WallShare { Belt = 1, Storm = 1, Covered = 0 };

        /// <summary>
        /// РД32: 1 − Σ (the cabin's weight ÷ all the weights) × (1 − what its wall passes) × (the kerbals in cabins ÷ all aboard), not
        /// below what the thickest wall aboard passes, not above 1. Kerbalism counts one radiation for a vessel: a cabin without a
        /// wall shares the wall of another. No cabins on — 1. No kerbals aboard — as if all were inside.
        /// </summary>
        public static WallShare Of(IEnumerable<WallCabin> cabins, int crewInCabins, int crew, WallMath math)
        {
            double sum = 0, walled = 0, belt = 0, storm = 0, minBelt = 1, minStorm = 1;
            foreach (var c in cabins)
            {
                if (!(c.Weight > 0) || double.IsInfinity(c.Weight)) continue;
                sum += c.Weight;
                double sigma = WallMath.Clean(c.Sigma);
                if (!(sigma > 0)) continue;
                double pb = math.PassBelt(sigma), ps = math.PassStorm(sigma);
                walled += c.Weight;
                belt += c.Weight * (1 - pb);
                storm += c.Weight * (1 - ps);
                minBelt = Math.Min(minBelt, pb);
                minStorm = Math.Min(minStorm, ps);
            }
            if (!(sum > 0) || !(walled > 0)) return None;
            double inside = crew > 0 ? Math.Max(0, Math.Min(1, crewInCabins / (double)crew)) : 1;
            return new WallShare
            {
                Belt = Math.Max(minBelt, Math.Min(1, 1 - belt / sum * inside)),
                Storm = Math.Max(minStorm, Math.Min(1, 1 - storm / sum * inside)),
                Covered = walled / sum,
            };
        }
    }

    /// <summary>The radiation of a vessel by parts, at one moment, as Kerbalism's Radiation.Compute has it (rad/s or rad/h — one unit).</summary>
    public struct HabitatRadiation
    {
        /// <summary>Everything outside but the belts, a planet's emission, storms and emitters (it may be below 0: inside a
        /// magnetosphere Kerbalism takes more away than space gives).</summary>
        public double Background;
        /// <summary>The belts and the emission of planets — what a wall takes down.</summary>
        public double Belt;
        /// <summary>The storm inside the cabins (after the tanks towards the Sun).</summary>
        public double Storm;
        /// <summary>The vessel's own emitters: reactors (above 0: no wall takes them, they stand on the axis, РАД4-A4) and the active
        /// shield (below 0: it stands outside the wall).</summary>
        public double Emitters, Shield;
        /// <summary>Kerbalism's PassiveShield (sandbags): taken off at the end, above 0.</summary>
        public double Passive;
        /// <summary>Kerbalism's floor.</summary>
        public double Floor;

        /// <summary>The habitat's radiation with the vessel's walls (И20): the active shield takes the background first, then the belts;
        /// the rest of the belts and the storm pass the walls; the reactors do not. With <see cref="WallShare.None"/> — Kerbalism's own.</summary>
        public double With(WallShare w)
        {
            double outside = Background + Shield;
            return Math.Max(Floor, Math.Max(outside, 0) + Math.Max(Belt + Math.Min(outside, 0), 0) * w.Belt + Emitters + Storm * w.Storm - Passive);
        }
    }

    /// <summary>
    /// В4-1 A, X20 A: while an ordinary brigade works (its kerbals are outside), no wall of its vessel acts. Its state is a journal of
    /// changes with their UT (Construction/BrigadeRecord); Kerbalism counts a vessel by steps, at a warp hours long — the share of the
    /// step worked is the crossing of the two.
    /// </summary>
    public static class WorkShare
    {
        /// <summary>One brigade's journal: the changes (UT, works from then), oldest first; what was before the first of them.</summary>
        public sealed class Journal
        {
            public List<KeyValuePair<double, bool>> Changes = new List<KeyValuePair<double, bool>>();
            public bool Before;
            /// <summary>The state now.</summary>
            public bool Now;

            public bool At(double ut)
            {
                bool state = Before;
                foreach (var c in Changes)
                {
                    if (c.Key > ut) break;
                    state = c.Value;
                }
                return state;
            }
        }

        /// <summary>The share of [<paramref name="from"/>; <paramref name="to"/>] in which any of the brigades worked; no length (the first
        /// step after a load, time gone back) — 1 or 0 by the state now.</summary>
        public static double Of(IList<Journal> brigades, double from, double to)
        {
            if (brigades == null || brigades.Count == 0) return 0;
            if (double.IsNaN(from) || !(to > from))
            {
                foreach (var b in brigades)
                    if (b.Now) return 1;
                return 0;
            }
            var marks = new SortedSet<double> { from, to };
            foreach (var b in brigades)
                foreach (var c in b.Changes)
                    if (c.Key > from && c.Key < to) marks.Add(c.Key);
            double worked = 0, last = double.NaN;
            foreach (double m in marks)
            {
                if (!double.IsNaN(last))
                    foreach (var b in brigades)
                        if (b.At(last))
                        {
                            worked += m - last;
                            break;
                        }
                last = m;
            }
            return Math.Max(0, Math.Min(1, worked / (to - from)));
        }

        /// <summary>The habitat's radiation of a step: <paramref name="share"/> of it without the walls (Kerbalism's own number, untouched
        /// at 1), the rest with them.</summary>
        public static double Mix(double share, double without, double with) =>
            share >= 1 ? without : !(share > 0) ? with : share * without + (1 - share) * with;
    }
}
