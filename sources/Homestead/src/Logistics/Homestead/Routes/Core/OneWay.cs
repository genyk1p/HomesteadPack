using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Homestead.Routes.Core
{
    /// <summary>Copies of a one-way route's rocket of one experience counter (and one side: the launcher's copies or the rest):
    /// what their work adds to the price at a multiplier (Experience.ModuleCost without the lift) and the pieces a trip flies.</summary>
    public sealed class TripGroup
    {
        public string Key;
        /// <summary>Copies of the launcher: their work × S(k) of its series too (СЕР5).</summary>
        public bool Launcher;
        /// <summary>Σ labour share × max(0, dry price) of the copies, funds: the price adds Work × (multiplier − 1).</summary>
        public double Work;
        /// <summary>Σ the copies' shares of a piece (ФН34): what a trip adds to the counter (СЕР20).</summary>
        public double Pieces;
    }

    /// <summary>
    /// The trip of a one-way route (todo/serial-tz.md, stage 4; rules_serial.txt СЕР18–СЕР21): the numbers of its rocket as the VAB
    /// queued it, kept with the ship of the fleet (Cr2-9) — the price and the work of a trip are counted again on every payday from
    /// the launcher's k and the counters of now. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public sealed class OneWayTrip
    {
        /// <summary>The launcher's key in the series (FinanceScenario.SeriesLauncher): its k gives S of the launcher's copies.</summary>
        public string LauncherKey = "";
        /// <summary>The launcher's build work without the series (dry mass + a tonne a copy, КЛВ1), t.</summary>
        public double LauncherWork;
        /// <summary>The rest of the rocket's build work (dry mass + a tonne a part; a container — its tonne only, its mass is cargo,
        /// СЕР21), t.</summary>
        public double RestWork;
        /// <summary>Rollout and reconditioning of the pad, t (ФН37: 0.1 × min(full mass, 200)).</summary>
        public double PadWork;
        public int Containers;
        /// <summary>The rocket's stock price as the VAB counts it (parts, their modules and the fuel, СЕР18 «топливо по цене VAB»).</summary>
        public double StockCost;
        /// <summary>The lift of dry prices below zero (Experience.ModuleCost: max(0, −dry)), funds: a constant of the price.</summary>
        public double Lift;
        /// <summary>The rocket's full mass on the pad, t (СЕР18: the launch fee of a trip, Cr2-21).</summary>
        public double FullMass;
        /// <summary>The launch fee of a trip, funds (5 000 + 200 ф/т × <see cref="FullMass"/>).</summary>
        public double LaunchFee;
        public readonly List<TripGroup> Groups = new List<TripGroup>();
        public readonly List<string> LoadErrors = new List<string>();

        /// <summary>
        /// The price of a trip (СЕР18): the stock price + the lift + every group's work × (its multiplier × S for the launcher's
        /// copies − 1) + the launch fee. <paramref name="multiplierOf"/> — the experience multiplier of a counter now;
        /// <paramref name="series"/> — S(k) of the launcher now.
        /// </summary>
        public double Cost(Func<string, double> multiplierOf, double series)
        {
            double markup = 0;
            foreach (var g in Groups)
            {
                double mult = multiplierOf(g.Key) * (g.Launcher ? series : 1);
                markup += Math.Max(0, g.Work) * (mult - 1);
            }
            return Math.Max(0, StockCost) + Math.Max(0, Lift) + markup + Math.Max(0, LaunchFee);
        }

        /// <summary>The ship department's work of a trip, t (СЕР21): the launcher's × S + the rest + the pad.</summary>
        public double Work(double series) => Math.Max(0, LauncherWork) * series + Math.Max(0, RestWork) + Math.Max(0, PadWork);

        /// <summary>The pieces a trip flies, by counter (СЕР20).</summary>
        public Dictionary<string, double> Pieces()
        {
            var d = new Dictionary<string, double>();
            foreach (var g in Groups)
            {
                if (string.IsNullOrEmpty(g.Key) || !(g.Pieces > 0)) continue;
                d.TryGetValue(g.Key, out double was);
                d[g.Key] = was + g.Pieces;
            }
            return d;
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static string N(double v) => v.ToString("R", Inv);

        public void Save(Action<string, string> set)
        {
            set("tripLauncher", LauncherKey ?? "");
            set("tripWork", string.Join("|", N(LauncherWork), N(RestWork), N(PadWork)));
            set("tripMoney", string.Join("|", N(StockCost), N(Lift), N(FullMass), N(LaunchFee)));
            set("tripContainers", Containers.ToString(Inv));
            // a counter key is a part name (letters, digits, '.', '-') and a recipe after '@': neither '|' nor ';'
            set("tripGroups", string.Join(";", Groups.Select(g => string.Join("|", g.Key, g.Launcher ? "L" : "-", N(g.Work), N(g.Pieces)))));
        }

        /// <summary>False — a trip without its numbers (<see cref="LoadErrors"/>): the ship cannot fly it. The launcher's key may
        /// be empty (a draft of the VAB: the key comes at the scoring); a ship of a fleet checks it itself.</summary>
        public bool Load(Func<string, string> get)
        {
            LoadErrors.Clear();
            Groups.Clear();
            LauncherKey = get("tripLauncher") ?? "";
            var w = Numbers(get("tripWork"), 3, "tripWork");
            LauncherWork = w[0];
            RestWork = w[1];
            PadWork = w[2];
            var m = Numbers(get("tripMoney"), 4, "tripMoney");
            StockCost = m[0];
            Lift = m[1];
            FullMass = m[2];
            LaunchFee = m[3];
            if (!int.TryParse(get("tripContainers"), NumberStyles.Integer, Inv, out Containers) || Containers < 0)
            {
                Containers = 0;
                LoadErrors.Add("tripContainers");
            }
            foreach (var item in (get("tripGroups") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var f = item.Split('|');
                if (f.Length == 4 && f[0].Length > 0 && double.TryParse(f[2], NumberStyles.Float, Inv, out double work)
                    && double.TryParse(f[3], NumberStyles.Float, Inv, out double pieces) && Finite(work) && Finite(pieces))
                    Groups.Add(new TripGroup { Key = f[0], Launcher = f[1] == "L", Work = work, Pieces = pieces });
                else if (!LoadErrors.Contains("tripGroups"))
                    LoadErrors.Add("tripGroups");
            }
            return LoadErrors.Count == 0;
        }

        private double[] Numbers(string s, int count, string key)
        {
            var v = new double[count];
            var f = (s ?? "").Split('|');
            bool ok = f.Length == count;
            for (int i = 0; ok && i < count; i++)
                ok = double.TryParse(f[i], NumberStyles.Float, Inv, out v[i]) && Finite(v[i]) && v[i] >= 0;
            if (!ok)
            {
                LoadErrors.Add(key);
                for (int i = 0; i < count; i++) v[i] = 0;
            }
            return v;
        }

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>A part of a rocket for <see cref="RocketCut"/>: its parent (index in the list, −1 — the root) and what it is.</summary>
    public sealed class CutPart
    {
        public int Parent = -1;
        /// <summary>A cargo container of the routes (Homestead_CargoModule).</summary>
        public bool Container;
        /// <summary>A cargo bay (ModuleCargoBay).</summary>
        public bool CargoBay;
        /// <summary>An engine (ModuleEngines): the side of the launcher.</summary>
        public bool Engine;
    }

    public enum CutWhy
    {
        None,
        /// <summary>No container: not a cargo rocket (СЕР16 «нет контейнера — это не грузовая ракета»).</summary>
        NoContainers,
        /// <summary>Nothing with an engine is left.</summary>
        NoEngines,
        /// <summary>The rest is in more than one piece with engines (containers between stages).</summary>
        NotOnePiece,
    }

    /// <summary>
    /// СЕР16: the launcher of a one-way route's rocket — all its copies but the cargo containers, what holds on them away from the
    /// engines (a nose, a probe, a docking port above them) and the cargo bay they stand in (one next to a container). The
    /// containers and such bays are taken out; of the pieces left, those with an engine are the launcher (one piece, or the rocket
    /// does not fit), those without — what holds on the containers away from the engines, cut too. A fairing or a decoupler under
    /// the containers holds on to the launcher: it is the launcher. Pure.
    /// </summary>
    public static class RocketCut
    {
        public static CutWhy Cut(IList<CutPart> parts, out List<int> cut, out List<int> launcher)
        {
            cut = new List<int>();
            launcher = new List<int>();
            int n = parts?.Count ?? 0;
            if (n == 0 || !parts.Any(p => p.Container))
                return CutWhy.NoContainers;
            var links = new List<int>[n];
            for (int i = 0; i < n; i++) links[i] = new List<int>();
            for (int i = 0; i < n; i++)
            {
                int p = parts[i].Parent;
                if (p < 0 || p >= n || p == i) continue;
                links[i].Add(p);
                links[p].Add(i);
            }
            var taken = new bool[n];
            for (int i = 0; i < n; i++)
                if (parts[i].Container) taken[i] = true;
            for (int i = 0; i < n; i++)
                if (parts[i].CargoBay && links[i].Any(j => parts[j].Container)) taken[i] = true;
            var component = new int[n];
            for (int i = 0; i < n; i++) component[i] = -1;
            var engineComponents = new List<List<int>>();
            var other = new List<int>();
            int count = 0;
            for (int i = 0; i < n; i++)
            {
                if (taken[i] || component[i] >= 0) continue;
                var members = new List<int>();
                var stack = new Stack<int>();
                stack.Push(i);
                component[i] = count;
                while (stack.Count > 0)
                {
                    int a = stack.Pop();
                    members.Add(a);
                    foreach (int b in links[a])
                        if (!taken[b] && component[b] < 0)
                        {
                            component[b] = count;
                            stack.Push(b);
                        }
                }
                count++;
                if (members.Any(m => parts[m].Engine)) engineComponents.Add(members);
                else other.AddRange(members);
            }
            for (int i = 0; i < n; i++)
                if (taken[i]) cut.Add(i);
            if (engineComponents.Count == 0)
                return CutWhy.NoEngines;
            if (engineComponents.Count > 1)
                return CutWhy.NotOnePiece;
            cut.AddRange(other);
            cut.Sort();
            launcher.AddRange(engineComponents[0]);
            launcher.Sort();
            return CutWhy.None;
        }
    }

    /// <summary>The trips of one-way routes (СЕР19–СЕР21): flights a day of a fleet and what they cost and take. Pure.</summary>
    public static class OneWayMath
    {
        /// <summary>The share of a one-way fleet for <paramref name="tripsPerDay"/> (СЕР21, Cr2-4): Σ flights a day of its ships is
        /// share × Σ 1 ÷ cycle — so share = trips ÷ Σ (1 ÷ cycle), not above 1 (one trip a sample's time of every ship).</summary>
        public static double ShareFor(RouteFleet f, double tripsPerDay)
        {
            double perShare = f?.Ships.Where(s => s.CycleDays > 0).Sum(s => 1 / s.CycleDays) ?? 0;
            if (!(perShare > 0) || !(tripsPerDay > 0)) return 0;
            return Math.Min(FleetMath.MaxShare, tripsPerDay / perShare);
        }

        /// <summary>The most trips a day the fleet can fly (share 1).</summary>
        public static double MaxTripsPerDay(RouteFleet f) =>
            f?.Ships.Where(s => s.CycleDays > 0).Sum(s => 1 / s.CycleDays) ?? 0;

        /// <summary>
        /// The routes' reserve of the fleet, points (t of work a day, СЕР21): Σ over its ships flights a day × the work of a trip
        /// at the S of its launcher now (<paramref name="seriesOf"/> by the launcher's key).
        /// </summary>
        public static double Reserve(RouteFleet f, Func<string, double> seriesOf)
        {
            if (f == null) return 0;
            double r = 0;
            foreach (var s in f.Ships)
                if (s.Disposable && s.Trip != null)
                    r += FleetMath.FlightsPerDay(s, f.Share) * s.Trip.Work(seriesOf(s.Trip.LauncherKey));
            return r;
        }

        /// <summary>Funds a day the fleet's trips cost (СЕР19): Σ flights a day × the price of a trip now.</summary>
        public static double CostPerDay(RouteFleet f, Func<string, double> multiplierOf, Func<string, double> seriesOf)
        {
            if (f == null) return 0;
            double c = 0;
            foreach (var s in f.Ships)
                if (s.Disposable && s.Trip != null)
                    c += FleetMath.FlightsPerDay(s, f.Share) * s.Trip.Cost(multiplierOf, seriesOf(s.Trip.LauncherKey));
            return c;
        }
    }
}
