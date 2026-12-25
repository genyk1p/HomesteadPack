using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Acceptance.Core
{
    /// <summary>A recipe of the model a ship is taken by (ПМ13; Economy/Acceptance.cfg RECIPE): steps a day, Power in kW.</summary>
    public sealed class AnalogRecipe
    {
        public const string Power = "Power";

        public string Key;
        /// <summary>The module's mass, t, and price, funds.</summary>
        public double MassT, Cost;
        /// <summary>Without <see cref="Power"/>.</summary>
        public Dictionary<string, int> In = new Dictionary<string, int>(StringComparer.Ordinal), Out = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>t a day of everything it takes, its vein too.</summary>
        public double MassInT;
        /// <summary>chem 4.1: on a body its outputs are so many times the recipe's (He-3 of the regolith); none — as they are.</summary>
        public Dictionary<string, double> Factors = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>kW the recipe gives, and takes.</summary>
        public int GivesKW, TakesKW;
        public List<string> Bodies = new List<string>();
        public bool NotOnHomeSurface;

        /// <summary>ПМ12: kg of a ship a kW of its own power station needs.</summary>
        public double KgPerKW => GivesKW > 0 ? MassT * 1000 / GivesKW : double.PositiveInfinity;

        public bool WorksOn(string body) => Bodies.Count == 0 || Bodies.Contains(body);

        /// <summary>The recipe as it works on a body: its outputs by the body's factor, rounded down, as a module there gives, and the mass it
        /// digs for them (the steps of the vein stay).</summary>
        public AnalogRecipe On(string body)
        {
            if (!Factors.TryGetValue(body ?? "", out double factor)) return this;
            return new AnalogRecipe
            {
                Key = Key, MassT = MassT, Cost = Cost, MassInT = MassInT * factor, In = In, GivesKW = GivesKW, TakesKW = TakesKW, Bodies = Bodies, NotOnHomeSurface = NotOnHomeSurface,
                Out = Out.Select(o => new KeyValuePair<string, int>(o.Key, (int)Math.Floor(o.Value * factor + 1e-9))).Where(o => o.Value > 0).ToDictionary(o => o.Key, o => o.Value),
            };
        }
    }

    /// <summary>A reactor's kind of reaction (ПМ13): the recipe, the fuel modes and the parts of it.</summary>
    public sealed class PowerAnalog
    {
        public AnalogRecipe Recipe;
        public HashSet<string> Modes = new HashSet<string>(StringComparer.Ordinal), Parts = new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>A raw material the model has no vein of (Alumina, Borate, Spodumene; В-acc-6, balance.toml [acceptance_raw]): the vein
    /// <see cref="Vein"/> pays for it, so many t a t of it, by the product the plant makes of it.</summary>
    public sealed class RawVein
    {
        public const string Vein = "Minerals";

        public string Name, Product;
        public double MineralsT;
    }

    /// <summary>What a ship brings to the node and what it costs: the recipe of its joining (ПМ11, ПМ12, ПМ15).</summary>
    public sealed class JoinPlan
    {
        /// <summary>The declared power, kW, and its recipe (null — no power station declared).</summary>
        public int PowerKW;
        public AnalogRecipe Power;
        /// <summary>The processes' recipes, each with the share of its module the ship does.</summary>
        public List<KeyValuePair<AnalogRecipe, double>> Processes = new List<KeyValuePair<AnalogRecipe, double>>();
        /// <summary>Steps a day the node gives and gets, Power in kW.</summary>
        public Dictionary<string, int> In = new Dictionary<string, int>(StringComparer.Ordinal), Out = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>kg a day the ship digs (the mass of its recipes' veins).</summary>
        public double DugKg;
        /// <summary>t of modules the ship stands for; the share of its flows that its mass allows (1 — all).</summary>
        public double MassT, Share = 1;
        /// <summary>kW its processes take of the station or the node, and what of it is the recipes' sum: the measured power, when it is more
        /// (В-acc-7).</summary>
        public double ProcessKW, RecipeKW;
        /// <summary>The price of those modules, and what the player pays over the ship's own dry price.</summary>
        public double ModulesPrice, Pay;
        /// <summary>Resources the ship gives that no recipe of its processes gives: not counted.</summary>
        public List<string> NotCounted = new List<string>();

        public bool Empty => In.Count == 0 && Out.Count == 0;
    }

    /// <summary>The joining of a real ship, without the game: which recipe, how much of it, for how much (ПМ11–ПМ13, ПМ15).</summary>
    public static class JoinRules
    {
        const double Tiny = 1e-9;
        static bool IsPeople(string s) => s == "Maintenance" || s == "Lab" || s.EndsWith("CrewPoint", StringComparison.Ordinal);
        static bool IsVein(string s) => s.EndsWith("Vein", StringComparison.Ordinal);

        /// <summary>
        /// ПМ13: the recipe of a reactor of the part <paramref name="part"/> running on <paramref name="mode"/>. The fuel decides; one
        /// fuel of several kinds (uranium tetrafluoride: molten salt and gas core) — the part does. Null — no recipe of its kind.
        /// </summary>
        public static PowerAnalog KindOf(IEnumerable<PowerAnalog> table, string part, string mode)
        {
            var all = table.ToList();
            if (!all.Any(a => a.Parts.Contains(part))) return null;
            var byMode = all.Where(a => a.Modes.Contains(mode)).ToList();
            return byMode.Count == 1 ? byMode[0] : byMode.FirstOrDefault(a => a.Parts.Contains(part));
        }

        /// <summary>ПМ12: the most power, kW, a ship of <paramref name="dryT"/> may declare: its mass over the recipe's kg a kW.</summary>
        public static int MaxPower(AnalogRecipe power, double dryT) =>
            power == null || power.GivesKW <= 0 || !(dryT > 0) ? 0 : (int)Math.Floor(dryT * 1000 / power.KgPerKW + Tiny);

        /// <summary>
        /// СГ12 (rules_scoop.txt): the power, kW, a ship with a gas scoop is to declare: as little as the node leaves it to give — <paramref name="freeKW"/> is what the node has
        /// free. The mass goes to the ship's own station first, the rest to the scoop, so each kW of its own costs gas. One formula for all: enough free —
        /// nothing; none free — all its own. Rounded up: a kW less and the node lacks it. A ship held by its gas and not by its mass declares
        /// no more than that gas needs.
        /// </summary>
        public static int ScoopPower(double dryT, AnalogRecipe power, AnalogRecipe scoop, double gasT, double freeKW)
        {
            if (power == null || power.GivesKW <= 0 || scoop == null || !(scoop.MassInT > 0)) return 0;
            double free = Math.Max(0, freeKW), own = power.KgPerKW / 1000;
            double byMass = (dryT * scoop.TakesKW - free * scoop.MassT) / (scoop.MassT + scoop.TakesKW * own);
            double byGas = gasT / scoop.MassInT * scoop.TakesKW - free;
            return Math.Min(MaxPower(power, dryT), Math.Max(0, Up(Math.Min(byMass, byGas))));
        }

        /// <summary>СГ12: what the node would take a ship with a gas scoop for, before it is measured: the plan of a ship that collects
        /// <paramref name="gasT"/> t a day of the measure's own mixture and declares <paramref name="powerKW"/>. The same rules as after the measurement: a gas it has no
        /// tank for (<paramref name="holds"/>; null — it has them all) it does not give.</summary>
        public static JoinPlan ScoopOption(double dryT, double dryCost, PowerAnalog power, int powerKW, AnalogRecipe scoop, double gasT, Func<string, bool> isWaste,
            Func<string, bool> holds = null) =>
            Plan(dryT, dryCost, power, powerKW, new[] { ScoopOf(scoop, gasT, null) }, null,
                 scoop.Out.Where(o => holds == null || holds(o.Key)).ToDictionary(o => o.Key, o => o.Value * gasT / scoop.MassInT), isWaste);

        /// <summary>The keeping of a low orbit with a dish as a process: it takes the gas of the body, its power is the measure's, and it stands for no more modules than
        /// the gas it collects is.</summary>
        public static Running ScoopOf(AnalogRecipe scoop, double gasT, IEnumerable<string> eats) =>
            new Running { Recipe = scoop, Digs = true, Unmetered = true, Most = Math.Max(Tiny, gasT / scoop.MassInT), Eats = eats?.ToList() };

        /// <summary>СГ13: steps of a resource of the node for units of the game's resource that is the same thing under another name (LqdCO2 — CarbonDioxide): by mass.</summary>
        public static double StepsByMass(double units, double tonnesPerUnit, double stepKg) => stepKg > 0 ? units * tonnesPerUnit * 1000 / stepKg : 0;

        static int Up(double v) => (int)Math.Ceiling(v - 1e-6);
        static int Down(double v) => (int)Math.Floor(v + 1e-6);

        static void Add(Dictionary<string, int> to, string name, int n)
        {
            if (n <= 0) return;
            to.TryGetValue(name, out int was);
            to[name] = was + n;
        }

        /// <summary>
        /// The recipe of a power station of <paramref name="kW"/> (ПМ4, ПМ12): the fuel, the upkeep and the people of the recipe in the
        /// share of its power, rounded up; its waste too (<paramref name="isWaste"/> — the node must have room for all of it), never
        /// more than the fuel in steps; another product — down.
        /// </summary>
        static void AddPower(JoinPlan p, Func<string, bool> isWaste)
        {
            if (p.Power == null || p.PowerKW <= 0) return;
            double share = (double)p.PowerKW / p.Power.GivesKW;
            foreach (var i in p.Power.In) Add(p.In, i.Key, Up(i.Value * share));
            foreach (var o in p.Power.Out) Add(p.Out, o.Key, isWaste(o.Key) ? Up(o.Value * share) : Down(o.Value * share));
            p.MassT += p.Power.MassT * share;
            p.ModulesPrice += p.Power.Cost * share;
        }

        /// <summary>
        /// The plan of a ship (ПМ11, ПМ12, ПМ15). <paramref name="flows"/> — steps a day measured by its processes, net (over zero —
        /// given, under — taken; not rounded), none — a power station alone, or before the measurement.
        /// <paramref name="processes"/> — the recipes of the processes it ran (<see cref="Choose"/>), <paramref name="mines"/> — of what
        /// it dug and how much of each (<see cref="Mine"/>): a drill whose water the electrolyser aboard drank gives no water, and
        /// digs all the same. The share of every recipe — <see cref="Parts"/>. The ship's mass holds its power station and its processes: too much of them — the flows are cut
        /// to what it holds; a process left with less than a step of everything is not taken. The energy of the plants is the
        /// recipes' or the measured one, <paramref name="drawnKW"/>, the larger (ПМ11, В-acc-7: a plant whose product another one aboard
        /// ate is in no recipe, its power is in the measured), the drills' and of these whose power is not measured (<see cref="Unmetered"/>) — by
        /// their recipes; from the ship's own declared power
        /// first, the rest from the node; power left over goes to the node.
        /// A gas scoop (<see cref="Running.Most"/>; СГ13): of each gas the least of what came and of what the measure of its mass gives — the ship may have tanks for
        /// one gas and none for another, and the thin traces do not pass for more scoop; what its engine takes of the tanks — by the share of the gas that counts.
        /// </summary>
        public static JoinPlan Plan(double dryT, double dryCost, PowerAnalog power, int powerKW, IEnumerable<Running> processes,
                                    IEnumerable<KeyValuePair<AnalogRecipe, double>> mines, IDictionary<string, double> flows, Func<string, bool> isWaste, double drawnKW = 0)
        {
            var p = new JoinPlan { Power = powerKW > 0 ? power?.Recipe : null, PowerKW = powerKW > 0 && power != null ? powerKW : 0 };
            AddPower(p, isWaste);
            flows = flows ?? new Dictionary<string, double>();
            var given = flows.Where(f => f.Value > Tiny).ToDictionary(f => f.Key, f => f.Value);
            var of = Parts(processes, mines, given);
            double mass = of.Sum(x => x.K * x.Recipe.MassT), holds = Math.Max(0, dryT - p.MassT);
            if (mass > holds) p.Share = holds / mass;
            // less than a step of everything it gives: its people and its vein would be taken for nothing
            of.RemoveAll(x => !x.Mine && x.Gives.All(g => Down(given[g] * p.Share) <= 0));
            var taken = new HashSet<string>(of.SelectMany(x => x.Gives), StringComparer.Ordinal);
            p.NotCounted = given.Keys.Where(g => !taken.Contains(g)).OrderBy(g => g, StringComparer.Ordinal).ToList();
            if (of.Count > 0)
                foreach (var f in flows)
                {
                    var scoops = of.Where(x => x.Most > 0).ToList();
                    if (f.Value < 0)
                    {
                        var eater = scoops.FirstOrDefault(x => x.Eats != null && x.Eats.Contains(f.Key));
                        Add(p.In, f.Key, Up(-f.Value * p.Share * (eater != null ? eater.K / eater.Most : 1)));
                    }
                    else if (!taken.Contains(f.Key)) continue;
                    else if (scoops.Any(x => x.Gives.Contains(f.Key)))
                        Add(p.Out, f.Key, Down(Math.Min(f.Value, of.Sum(x => x.Recipe.Out.TryGetValue(f.Key, out int q) ? x.K * p.Share * q : 0))));
                    else Add(p.Out, f.Key, Down(f.Value * p.Share));
                }
            double plants = 0, unmetered = 0;
            foreach (var x in of)
            {
                double k = x.K * p.Share;
                p.Processes.Add(new KeyValuePair<AnalogRecipe, double>(x.Recipe, x.K));
                if (x.Mine || x.Unmetered) unmetered += k * x.Recipe.TakesKW;
                else plants += k * x.Recipe.TakesKW;
                p.MassT += k * x.Recipe.MassT;
                p.ModulesPrice += k * x.Recipe.Cost;
                if (x.Digs) p.DugKg += k * x.Recipe.MassInT * 1000;
                // the people and the upkeep the measurement does not see, and the vein of what is dug (ПМ11)
                foreach (var i in x.Recipe.In)
                    if (IsPeople(i.Key) || x.Digs && IsVein(i.Key)) Add(p.In, i.Key, Up(i.Value * k));
            }
            p.RecipeKW = plants + unmetered;
            p.ProcessKW = of.Count > 0 ? unmetered + Math.Max(plants, drawnKW * p.Share) : 0;
            double net = p.PowerKW - p.ProcessKW;
            if (net > 0) Add(p.Out, AnalogRecipe.Power, Down(net));
            else Add(p.In, AnalogRecipe.Power, Up(-net));
            p.Pay = Math.Max(0, p.ModulesPrice - Math.Max(0, dryCost));
            return p;
        }

        /// <summary>
        /// The recipes aboard and the share of each. The drills are told by what they dug. A process is told by what only it gives; an
        /// output of several processes goes to these first, what is left of it — to the others, the lightest for it first (one whose
        /// outputs the others cover is left out). Nothing given stays without modules behind it. A gas scoop comes before the plants, with no more than the gas it
        /// collects makes (СГ13): what is over that of a gas they share — the oxygen of an electrolyser — is the plants'.
        /// </summary>
        static List<Part> Parts(IEnumerable<Running> processes, IEnumerable<KeyValuePair<AnalogRecipe, double>> mines, Dictionary<string, double> given)
        {
            var mined = (mines ?? new KeyValuePair<AnalogRecipe, double>[0]).Where(m => m.Value > Tiny)
                .Select(m => new Part { Recipe = m.Key, K = m.Value, Digs = true, Mine = true, Gives = m.Key.Out.Keys.ToList() }).ToList();
            var all = (processes ?? new Running[0])
                .Select(r => new Part { Recipe = r.Recipe, Digs = r.Digs, Unmetered = r.Unmetered, Most = r.Most, Eats = r.Eats, Gives = r.Recipe.Out.Where(o => o.Value > 0 && given.ContainsKey(o.Key)).Select(o => o.Key).ToList() })
                .Where(x => x.Gives.Count > 0).ToList();
            var plants = all.Where(x => !(x.Most > 0)).ToList();
            var left = new Dictionary<string, double>(given);
            void Take(Part x, double k)
            {
                x.K += k;
                foreach (var o in x.Recipe.Out)
                    if (left.ContainsKey(o.Key)) left[o.Key] -= k * o.Value;
            }
            double Most(Part x, IEnumerable<string> of) => of.Select(g => left[g] / x.Recipe.Out[g]).DefaultIfEmpty(0).Max();

            foreach (var m in mined)
                foreach (var o in m.Recipe.Out)
                    if (left.ContainsKey(o.Key)) left[o.Key] -= m.K * o.Value;
            // the steps of the traces are rounded down in the measure — their ratio alone would make more scoop than there is gas
            foreach (var x in all.Where(x => x.Most > 0)) Take(x, Math.Min(x.Most, Math.Max(0, Most(x, x.Gives))));
            var alone = plants.ToDictionary(x => x, x => x.Gives.Where(g => !mined.Any(m => m.Gives.Contains(g)) && all.Count(y => y.Gives.Contains(g)) == 1).ToList());
            foreach (var x in plants.Where(x => alone[x].Count > 0)) Take(x, alone[x].Max(g => given[g] / x.Recipe.Out[g]));
            foreach (var x in plants.Where(x => alone[x].Count == 0).OrderBy(x => Load(x.Recipe, given)))
            {
                double k = Most(x, x.Gives);
                if (k > Tiny) Take(x, k);
            }
            foreach (var g in given.Keys.OrderBy(g => g, StringComparer.Ordinal))
            {
                if (left[g] <= 1e-6 * given[g]) continue;
                var light = plants.Where(x => x.Gives.Contains(g)).OrderBy(x => x.Recipe.MassT / x.Recipe.Out[g]).FirstOrDefault();
                if (light != null) Take(light, left[g] / light.Recipe.Out[g]);
            }
            return mined.Concat(all.Where(x => x.K > Tiny)).ToList();
        }

        sealed class Part
        {
            public AnalogRecipe Recipe;
            public double K, Most;
            public bool Digs, Mine, Unmetered;
            public List<string> Gives, Eats;
        }

        /// <summary>
        /// ПМ11: the station may not give more mass than it takes and digs: the kg a day over; null — it does not.
        /// </summary>
        public static double? MassFromNothing(JoinPlan p, Func<string, double> stepKg)
        {
            double kgIn = p.DugKg + p.In.Where(i => !IsVein(i.Key)).Sum(i => i.Value * Math.Max(0, stepKg(i.Key)));
            double kgOut = p.Out.Sum(o => o.Value * Math.Max(0, stepKg(o.Key)));
            // the waste of a power station is of its fuel, rounded apart: a step of it is no mass from nothing
            double round = p.In.Keys.Concat(p.Out.Keys).Where(r => !IsVein(r)).Sum(r => Math.Max(0, stepKg(r)));
            return kgOut > kgIn * 1.001 + round ? kgOut - kgIn : (double?)null;
        }

        /// <summary>A process of the ship by its recipe; it digs — its recipe's vein is taken (ПМ11).</summary>
        public struct Running
        {
            public AnalogRecipe Recipe;
            public bool Digs;
            /// <summary>The measurement does not see its power (<see cref="JoinRules.Unmetered"/>).</summary>
            public bool Unmetered;
            /// <summary>A gas scoop: the most modules of the measure it stands for, by the gas it collects (<see cref="ScoopOf"/>); 0 — not a scoop.</summary>
            public double Most;
            /// <summary>A gas scoop: the propellant of its engines, by the names of the node.</summary>
            public List<string> Eats;
        }

        /// <summary>The keeping of a low orbit while a dish collects gas (KSPIE's ScoopOrbitKeeping): its power is by the measure, not by what the ship's engine takes (СГ14).</summary>
        public const string Scoop = "kspie:OrbitScoop";

        /// <summary>The processes whose power the measurement does not see (KSPIE's factories keep no number of it): by the recipe.</summary>
        public static readonly string[] Unmetered = { "kspie:AntimatterFactory", "kspie:MetallicHydrogenFactory", "kspie:RegolithCollector", Scoop };

        /// <summary>The processes that take of the body itself. A drill's are counted by what they dug (<see cref="Mine"/>).</summary>
        static readonly string[] Digging = { "kspie:AtmosphereProcessor", "kspie:RegolithProcessor", "kspie:RegolithCollector", Scoop };
        public static readonly string[] Drills = { "harvest:drill", "kspie:UniversalCrustExtractor" };

        /// <summary>
        /// The recipes of the processes a ship ran, one a process: of the recipes a process may be (<paramref name="table"/>) the
        /// one that gives the most of what the ship gave, of these the open one, of these the lightest for it. A process without a
        /// recipe goes to <paramref name="without"/>, one that gave nothing is left out.
        /// </summary>
        public static List<Running> Choose(IEnumerable<string> processes, IDictionary<string, List<AnalogRecipe>> table, string body,
                                           IDictionary<string, double> flows, Func<string, bool> isOpen, List<string> without)
        {
            var chosen = new List<Running>();
            var given = new HashSet<string>(flows.Where(f => f.Value > Tiny).Select(f => f.Key), StringComparer.Ordinal);
            foreach (var p in processes)
            {
                if (Drills.Contains(p)) continue;
                if (!table.TryGetValue(p, out var recipes) || recipes.Count == 0)
                {
                    without?.Add(p);
                    continue;
                }
                var best = recipes.Where(r => r.WorksOn(body)).Select(r => r.On(body)).Select(r => new { r, n = r.Out.Keys.Count(given.Contains) }).Where(x => x.n > 0)
                    .OrderByDescending(x => x.n).ThenByDescending(x => isOpen(x.r.Key)).ThenBy(x => Load(x.r, flows)).FirstOrDefault();
                if (best == null) continue;
                int at = chosen.FindIndex(c => c.Recipe.Key == best.r.Key);
                if (at < 0) chosen.Add(new Running { Recipe = best.r, Digs = Digging.Contains(p), Unmetered = Unmetered.Contains(p) });
                else chosen[at] = new Running { Recipe = best.r, Digs = chosen[at].Digs || Digging.Contains(p), Unmetered = chosen[at].Unmetered || Unmetered.Contains(p) };
            }
            return chosen;
        }

        /// <summary>
        /// ПМ11: what the ship dug, whole — with what its own processes drank of it — by the recipes of drilling: one recipe a
        /// resource, the share of it. <paramref name="mined"/> — steps a day. No recipe of drilling it here — <paramref name="without"/>,
        /// when the plants aboard eat it (<paramref name="eaten"/>): else it is only not counted (KSPIE's drill digs all there is, and
        /// fills every tank that fits).
        /// </summary>
        public static List<KeyValuePair<AnalogRecipe, double>> Mine(IDictionary<string, double> mined, ICollection<string> eaten, IEnumerable<AnalogRecipe> drills, string body,
                                                                    Func<string, bool> isOpen, List<string> without)
        {
            var all = drills.Where(r => r.WorksOn(body)).Select(r => r.On(body)).ToList();
            var of = new List<KeyValuePair<AnalogRecipe, double>>();
            foreach (var m in mined.Where(m => m.Value > Tiny).OrderBy(m => m.Key, StringComparer.Ordinal))
            {
                var best = all.Where(r => r.Out.TryGetValue(m.Key, out int q) && q > 0).OrderByDescending(r => isOpen(r.Key)).ThenBy(r => r.MassT / r.Out[m.Key]).FirstOrDefault();
                if (best == null)
                {
                    if (eaten.Contains(m.Key)) without?.Add(m.Key);
                }
                else of.Add(new KeyValuePair<AnalogRecipe, double>(best, m.Value / best.Out[m.Key]));
            }
            return of;
        }

        /// <summary>
        /// В-acc-6: t of Minerals for what the plants aboard ate of the raw material <paramref name="name"/>: dug, but what is left of it in the
        /// tanks (a KSPIE drill digs all there is, and fills every tank that fits). The row — of the product one of the chosen
        /// <paramref name="recipes"/> gives; none of them gives it (another process aboard ate it) or more than one row fits — the dearest. Null — the raw
        /// has no row: the node has no vein to charge for it.
        /// </summary>
        public static double? MineralsFor(IEnumerable<RawVein> raws, string name, double dugT, double leftT, IEnumerable<Running> recipes)
        {
            var rows = raws.Where(r => r.Name == name).ToList();
            if (rows.Count == 0) return null;
            var made = rows.Where(r => recipes.Any(x => x.Recipe.Out.TryGetValue(r.Product, out int q) && q > 0)).ToList();
            return Math.Max(0, dugT - leftT) * (made.Count > 0 ? made : rows).Max(r => r.MineralsT);
        }

        static double Load(AnalogRecipe r, IDictionary<string, double> flows) =>
            r.Out.Where(o => o.Value > 0 && flows.TryGetValue(o.Key, out double g) && g > 0).Select(o => flows[o.Key] / o.Value).DefaultIfEmpty(0).Max() * r.MassT;
    }
}
