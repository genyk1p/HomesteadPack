using System;
using System.Collections.Generic;
using System.Globalization;

// Д1–Д5 (ECONOMY.md section 18 Д; ECONOMY_draft.txt section 6 «СОЛНЕЧНЫЕ»): the power of a solar station by its place. No KSP or
// Unity types here: these files are also compiled into Homestead.Tests.
namespace Homestead.Solar.Core
{
    /// <summary>A store of the station's energy for the dark (the model's SOL_STORE): kW·h a kg, round-trip efficiency, kg a kW of
    /// stacks (the hydrogen one's electrolyser and fuel cells); the lithium-ion one is limited by its depth of discharge (R6A-5б).</summary>
    public sealed class SolarStore
    {
        public string Name;
        public double KwhPerKg, Efficiency, StackKgPerKw;
        public bool DepthLimited;
    }

    /// <summary>The model's numbers of the solar stations: Economy/Solar.cfg, written by tools/gen_economy.py from the model's
    /// balance.toml ([solar], [solar_store], [solar_cap], [solar_pole]). The air is the game's own (Д5, ВЭ6): no numbers of it here.</summary>
    public sealed class SolarSettings
    {
        /// <summary>kg a kW of peak of the whole station at k = 1, and the container's mass, t: fixed panels / tracking (R5A-1).</summary>
        public double FixedKgPerKwPeak, FixedMassT, TrackingKgPerKwPeak, TrackingMassT;
        public readonly List<SolarStore> Stores = new List<SolarStore>();
        /// <summary>The ceiling of k for panels (r6-Q3 A).</summary>
        public double KCap;
        /// <summary>The mast: the point of view of the horizon is the ground under the base + this, m (R6B-10).</summary>
        public double MastM;
        /// <summary>Lithium-ion's depth of discharge on low orbits (R6A-5б: thousands of cycles a year).</summary>
        public double DodLowOrbit;
        /// <summary>From how many dark cycles a home year the depth <see cref="DodLowOrbit"/> applies — «тысячи циклов в год»
        /// (the model: low Kerbin orbit ~5 700 a year 0.3, geostationary 365 a year full; developer's threshold).</summary>
        public double LowOrbitCyclesPerYear;
        /// <summary>The unit of k (balance [solar].k_unit, 0.8): the share of the vacuum's flux at Kerbin's distance the kg a kW of
        /// peak are given at (rules_solaratm СА4) — a vacuum is 1 ÷ this.</summary>
        public double KUnit;

        /// <summary>What is wrong with the numbers (null — fine): the stations and the stores must be positive, the shares in (0, 1].</summary>
        public string Check()
        {
            var bad = new List<string>();
            void Positive(string what, double v)
            {
                if (!(v > 0) || double.IsInfinity(v))
                    bad.Add(what + " " + v.ToString(CultureInfo.InvariantCulture));
            }
            void Share(string what, double v)
            {
                if (!(v > 0 && v <= 1))
                    bad.Add(what + " " + v.ToString(CultureInfo.InvariantCulture));
            }
            Positive("fixed kg/kW", FixedKgPerKwPeak);
            Positive("fixed t", FixedMassT);
            Positive("tracking kg/kW", TrackingKgPerKwPeak);
            Positive("tracking t", TrackingMassT);
            Positive("k cap", KCap);
            if (!(MastM >= 0) || double.IsInfinity(MastM))
                bad.Add("mast " + MastM.ToString(CultureInfo.InvariantCulture));
            Share("depth of discharge", DodLowOrbit);
            Positive("cycles a year", LowOrbitCyclesPerYear);
            Share("k unit", KUnit);
            if (Stores.Count == 0)
                bad.Add("no store");
            foreach (var s in Stores)
            {
                Positive("store " + s.Name + " kWh/kg", s.KwhPerKg);
                Share("store " + s.Name + " efficiency", s.Efficiency);
                if (!(s.StackKgPerKw >= 0) || double.IsInfinity(s.StackKgPerKw))
                    bad.Add("store " + s.Name + " stack " + s.StackKgPerKw.ToString(CultureInfo.InvariantCulture));
            }
            return bad.Count == 0 ? null : string.Join(", ", bad.ToArray());
        }
    }

    /// <summary>
    /// The light of a place for solar stations (Д2, Д3, Д4, Д5), counted once when the base is founded or the orbital node gets its
    /// anchor, and kept (BASE / DEPOT, keys sol_*). From it the power of each station (<see cref="SolarStation"/>).
    /// </summary>
    public sealed class SiteSolar
    {
        /// <summary>The formula of the air the light was counted by (key sol_air): <see cref="GameAir"/> — the game's own (Д5, ВЭ6);
        /// null — an older version's (τ0 fitted to the model's day transmission: a place under air is counted again,
        /// SolarSites.CatchUp; an airless place or an orbit has the same numbers, only marked).</summary>
        public string Air;
        /// <summary>The value of <see cref="Air"/> for the game's formula (GetSolarAtmosphericEffects).</summary>
        public const string GameAir = "game1";

        /// <summary>What the catch-up does with a kept light (Д5, ТЗ 6.7 а): counted by the game's air — keep; by an older one but
        /// with no air in it (an orbit, a body the older version took as airless) — the same numbers now, only mark; an older light
        /// of a surface place under air — drop (counted again). <paramref name="olderAir"/> — the body is one the older version
        /// counted the air of (atmosphere, pressure at sea level above 0).</summary>
        public static OldLight Judge(SiteSolar light, bool olderAir) =>
            light == null || light.Air == GameAir ? OldLight.Keep : !light.Orbit && olderAir ? OldLight.Drop : OldLight.Mark;
        /// <summary>An orbital node: the station keeps its panels to the Sun with the whole hull (f = 1, R5A-1).</summary>
        public bool Orbit;
        /// <summary>The light at the place in units of <see cref="SolarSettings.KUnit"/> of the vacuum's at Kerbin's distance: the
        /// star's flux there to the home's × the air's mean transmission over the light (airless — 1) ÷ the unit; before the ceiling
        /// (Д5).</summary>
        public double K;
        /// <summary>The share of the full cycle in the dark (the year of the body × its solar days with the real declination; the
        /// horizon of the relief; the planet's shadow) — the energy balance (Д2). An orbit — its shadow.</summary>
        public double Dark;
        /// <summary>The longest unbroken dark strip, h (+ the planet's shadow that may join it): the store is for it (Д2, Д4).</summary>
        public double StoreHours;
        /// <summary>Fixed panels tilted by the latitude: the mean cosine of the Sun on them over the light, weighted by the air's
        /// transmission (Д5) — 2/π on a flat airless equator (Kerbin's ×1.094: the low Sun is weak twice), 1/π at a point of
        /// eternal light (the Sun walks the horizon, vertical panels take half); 1 on an orbit.</summary>
        public double FixedIncidence;
        /// <summary>Lithium-ion's depth of discharge: 1, or the low orbits' (thousands of cycles a year, Д4).</summary>
        public double Dod;
        /// <summary>When it was counted (UT).</summary>
        public double Ut;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The keys of the save: sol_orbit, sol_k, sol_dark, sol_store_h, sol_fixed_f, sol_dod, sol_ut, sol_air (an older
        /// light — none).</summary>
        public void Save(Action<string, string> set)
        {
            if (!string.IsNullOrEmpty(Air))
                set("sol_air", Air);
            set("sol_orbit", Orbit ? "True" : "False");
            set("sol_k", K.ToString("R", Inv));
            set("sol_dark", Dark.ToString("R", Inv));
            set("sol_store_h", StoreHours.ToString("R", Inv));
            set("sol_fixed_f", FixedIncidence.ToString("R", Inv));
            set("sol_dod", Dod.ToString("R", Inv));
            set("sol_ut", Ut.ToString("R", Inv));
        }

        /// <summary>Null — the node has no light of the place (no sol_k: a place of an older version, counted again);
        /// <paramref name="bad"/> — keys there but not read (then null too: counted again). No sol_air is no error: the light of an
        /// older version (<see cref="Air"/> null).</summary>
        public static SiteSolar Load(Func<string, string> get, List<string> bad)
        {
            if (get("sol_k") == null)
            {
                foreach (var key in new[] { "sol_dark", "sol_store_h", "sol_fixed_f", "sol_dod" })
                    if (get(key) != null)
                    {
                        bad.Add("sol_k (none)");
                        break;
                    }
                return null;
            }
            var r = new SiteSolar { Air = get("sol_air") };
            int before = bad.Count;
            string orbit = get("sol_orbit");
            if (orbit == null || !bool.TryParse(orbit, out r.Orbit))
                bad.Add("sol_orbit " + (orbit ?? "(none)"));
            r.K = Number(get, "sol_k", bad, double.MaxValue);
            r.Dark = Number(get, "sol_dark", bad, 1);
            r.StoreHours = Number(get, "sol_store_h", bad, double.MaxValue);
            r.FixedIncidence = Number(get, "sol_fixed_f", bad, 1);
            r.Dod = Number(get, "sol_dod", bad, 1);
            r.Ut = Number(get, "sol_ut", bad, double.MaxValue);
            if (bad.Count == before && r.Dod <= 0)
                bad.Add("sol_dod " + get("sol_dod"));
            return bad.Count > before ? null : r;
        }

        static double Number(Func<string, string> get, string key, List<string> bad, double max)
        {
            string s = get(key);
            if (s != null && double.TryParse(s, NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)
                && v >= 0 && v <= max)
                return v;
            bad.Add(key + " " + (s ?? "(none)"));
            return 0;
        }

        /// <summary>The numbers are a light the save can keep (finite, in their ranges).</summary>
        public bool Valid =>
            Finite(K) && K >= 0 && Finite(Dark) && Dark >= 0 && Dark <= 1 && Finite(StoreHours) && StoreHours >= 0
            && Finite(FixedIncidence) && FixedIncidence >= 0 && FixedIncidence <= 1 && Finite(Dod) && Dod > 0 && Dod <= 1;

        static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        public override string ToString() => string.Format(Inv,
            "{0}k {1:F3}, dark {2:F4} of the cycle, store {3:F2} h, fixed f {4:F3}, dod {5:G3}{6}",
            Orbit ? "orbit: " : "", K, Dark, StoreHours, FixedIncidence, Dod, Air == GameAir ? "" : ", air " + (Air ?? "older"));
    }

    /// <summary>The catch-up's answer for a kept light (<see cref="SiteSolar.Judge"/>).</summary>
    public enum OldLight { Keep, Mark, Drop }

    /// <summary>
    /// The power of the stations an old light joined (Д5, rules_solaratm СА8, ТЗ 6.7 в): when a place's light counted by an older
    /// air is dropped, the kW each station got by it (Units by that light and the numbers of Solar.cfg now — the stations' masses
    /// and kg a kW did not change) are kept in the depot (keys sol_prev_*): a station that joined without its own record
    /// (<see cref="SolarStationRecord"/>) since 0.8.74 joined by them. Kept once — the first drop is the old light's. A station
    /// that joined before 0.8.74 (no light of places yet) got its recipe's nominal Power wherever it stood — not these kW.
    /// </summary>
    public sealed class SolarPrev
    {
        /// <summary>kW (Power steps) of the fixed and the tracking station by the old light.</summary>
        public int Fixed, Tracking;
        /// <summary>When the old light was dropped (UT): the stations without a record joined before it.</summary>
        public double Ut;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The keys of the save.</summary>
        public static readonly string[] Keys = { "sol_prev_fixed", "sol_prev_tracking", "sol_prev_ut" };

        public void Save(Action<string, string> set)
        {
            set("sol_prev_fixed", Fixed.ToString(Inv));
            set("sol_prev_tracking", Tracking.ToString(Inv));
            set("sol_prev_ut", Ut.ToString("R", Inv));
        }

        /// <summary>Null — none (no sol_prev_fixed); <paramref name="bad"/> — the keys there but not read (then null too).</summary>
        public static SolarPrev Load(Func<string, string> get, List<string> bad)
        {
            string f = get("sol_prev_fixed"), t = get("sol_prev_tracking"), u = get("sol_prev_ut");
            if (f == null && t == null && u == null)
                return null;
            var r = new SolarPrev();
            int before = bad.Count;
            if (f == null || !int.TryParse(f, NumberStyles.Integer, Inv, out r.Fixed) || r.Fixed < 0)
                bad.Add("sol_prev_fixed " + (f ?? "(none)"));
            if (t == null || !int.TryParse(t, NumberStyles.Integer, Inv, out r.Tracking) || r.Tracking < 0)
                bad.Add("sol_prev_tracking " + (t ?? "(none)"));
            if (u == null || !double.TryParse(u, NumberStyles.Float, Inv, out r.Ut) || double.IsNaN(r.Ut) || double.IsInfinity(r.Ut))
                bad.Add("sol_prev_ut " + (u ?? "(none)"));
            return bad.Count > before ? null : r;
        }

        public override string ToString() => string.Format(Inv, "fixed {0} kW, tracking {1} kW (dropped at UT {2:F0})", Fixed, Tracking, Ut);
    }

    /// <summary>
    /// A solar station that joined a depot (Д5, ТЗ 6.7 б): its recipe and the Power it gave, written after the depot took it
    /// («Подключить», «Развернуть» / a brigade's work). The depot keeps only the sum of Power; a later «Упаковать» takes off what
    /// the station gave, not the place's light now. Node SOLAR_STATION { recipe; power; ut } in DEPOT.
    /// </summary>
    public sealed class SolarStationRecord
    {
        public const string NodeName = "SOLAR_STATION";
        public string Recipe;
        /// <summary>Power steps (kW) it gave — the recipe's Power at the place.</summary>
        public int Power;
        /// <summary>When it joined (UT).</summary>
        public double Ut;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public void Save(Action<string, string> set)
        {
            set("recipe", Recipe);
            set("power", Power.ToString(Inv));
            set("ut", Ut.ToString("R", Inv));
        }

        /// <summary>Null with <paramref name="bad"/> — not read (the depot keeps the node as it was).</summary>
        public static SolarStationRecord Load(Func<string, string> get, List<string> bad)
        {
            string recipe = get("recipe"), p = get("power"), u = get("ut");
            var r = new SolarStationRecord { Recipe = recipe };
            int before = bad.Count;
            if (string.IsNullOrEmpty(recipe))
                bad.Add("recipe (none)");
            if (p == null || !int.TryParse(p, NumberStyles.Integer, Inv, out r.Power) || r.Power < 0)
                bad.Add("power " + (p ?? "(none)"));
            if (u == null || !double.TryParse(u, NumberStyles.Float, Inv, out r.Ut) || double.IsNaN(r.Ut) || double.IsInfinity(r.Ut))
                bad.Add("ut " + (u ?? "(none)"));
            return bad.Count > before ? null : r;
        }

        public override string ToString() => string.Format(Inv, "{0} {1} kW (UT {2:F0})", Recipe, Power, Ut);
    }

    /// <summary>
    /// The power of a solar container at a place (R5A-1, the model's solar_kw): mass ÷ m, kg a kW of mean power
    ///   m = p ÷ (k × f) × (1 + t_night ÷ (η × t_day)) + t_store ÷ e (+ stacks),
    /// the store the lighter of the two; k with the ceiling, only on the panels. t_night ÷ t_day is the balance of the full cycle
    /// (Dark ÷ (1 − Dark)), t_store the longest dark strip (Д2, Д4).
    /// </summary>
    public static class SolarStation
    {
        /// <summary>kW of mean power of the fixed (<paramref name="tracking"/> false) or tracking station at <paramref name="site"/>;
        /// <paramref name="store"/> — the store the station takes (null — none needed). 0 — no light there.</summary>
        public static double Power(bool tracking, SiteSolar site, SolarSettings s, out string store)
        {
            store = null;
            if (site == null || s == null)
                return 0;
            double f = tracking || site.Orbit ? 1 : site.FixedIncidence;
            return Power(tracking ? s.TrackingKgPerKwPeak : s.FixedKgPerKwPeak, tracking ? s.TrackingMassT : s.FixedMassT, f,
                         site.K, site.Dark, site.StoreHours, site.Dod, s, out store);
        }

        /// <summary>The formula itself: p kg a kW of peak, the container's mass, t, f the panels' mean share of the peak over the
        /// light, k (the ceiling applied here), the dark share of the cycle, the store's hours, lithium-ion's depth of discharge.</summary>
        public static double Power(double kgPerKwPeak, double massT, double f, double k, double dark, double storeHours, double dod,
                                   SolarSettings s, out string store)
        {
            store = null;
            if (!(k > 0) || !(f > 0) || !(dark < 1) || !(kgPerKwPeak > 0) || !(massT > 0) || double.IsNaN(storeHours))
                return 0;
            double keff = Math.Min(k, s.KCap);
            double ratio = dark > 0 ? dark / (1 - dark) : 0;   // t_night ÷ t_day of the cycle
            double best = double.PositiveInfinity;
            foreach (var st in s.Stores)
            {
                double e = st.KwhPerKg * (st.DepthLimited ? dod : 1);
                double m = kgPerKwPeak / (keff * f) * (1 + (ratio > 0 ? ratio / st.Efficiency : 0))
                    + (storeHours > 0 ? storeHours / e + st.StackKgPerKw : 0);
                if (m < best)
                {
                    best = m;
                    store = storeHours > 0 ? st.Name : null;
                }
            }
            return double.IsInfinity(best) || !(best > 0) ? 0 : massT * 1000 / best;
        }

        /// <summary>The Power steps of the recipe (1 = 1 kW): rounded down, as every output of the model (R3A-9).</summary>
        public static int Units(double kw)
        {
            if (!(kw > 0))
                return 0;
            double u = Math.Floor(kw + 1e-9);
            return u >= int.MaxValue ? int.MaxValue : (int)u;
        }
    }
}
