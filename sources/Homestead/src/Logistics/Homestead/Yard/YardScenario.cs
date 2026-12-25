using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Departments.Core;
using Homestead.Yard.Core;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// An order of the colony's yard (todo/shipyard-roster-tz.md, Y-3, Y-5; rules_roster.txt РС5, РС8, РС13): the ship as placed — its
    /// craft's snapshot (the file is not needed after: its edits do not change the order), its numbers then, what it paid. In the
    /// save: ORDER { id; body; biome; name; placed; dryT; parts; workT; price; shieldAblator; uranium; uraniumName; built; dept;
    /// container; crew = …; MATERIAL { name; t } …; STOCK { name; got; flow; flowAt } …; TANK { name; stream; want; got; flow;
    /// flowAt } …; CRAFT { … } } (portion 7-6в-3: the stocks — what each material has gathered and the reserve of the node's stream
    /// it holds, РС9; built — the UT the ship was built, -1 — not yet; portion 7-6г-1: a container falls on the warehouse when built,
    /// the crew list and the refuelled tanks of a ship in the roster). The work
    /// done is its work's in the node's queue (ConstructionScenario JOB kind «yard», order = the id). An order of 0.8.103 (only
    /// test saves have them: the yard's module is hidden) has no STOCK, no built and no work in the queue: its work is queued again
    /// after the load (YardOrders.Check), its materials have no reserve — «Авто» or SetFlow gives them one.
    /// </summary>
    public sealed class YardOrder : IMaterialOrder, ITankOrder
    {
        public const string NodeName = "ORDER";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // its stocks gather by YardOrders' functions shared with a module's build on the spot (D-4)
        string IMaterialOrder.Key => Id;
        string IMaterialOrder.Body => Body;
        string IMaterialOrder.Biome => Biome;
        string IMaterialOrder.Title => Name;
        string IMaterialOrder.What => "yard «" + Name + "»";
        string IMaterialOrder.UraniumName => UraniumName;
        Dictionary<string, YardStock> IMaterialOrder.Stocks => Stocks;
        // its tanks refuel by TankOrders, shared with the fuel port's (Ф4-2)
        string ITankOrder.Key => Id;
        string ITankOrder.Body => Body;
        string ITankOrder.Biome => Biome;
        string ITankOrder.Title => Name;
        string ITankOrder.What => "yard «" + Name + "»";
        Dictionary<string, YardTank> ITankOrder.Tanks => Tanks;
        double ITankOrder.InTanks(YardTank t) => t.Filled;
        double ITankOrder.TanksHold(YardTank t) => t.Capacity;
        string ITankOrder.Text(string key, params object[] args) => ((IMaterialOrder)this).Text(key, args);
        string IMaterialOrder.Text(string key, params object[] args) => KSP.Localization.Localizer.Format("#LOC_Homestead_Yard_" + key, args);

        public string Id, Body, Biome, Name;
        /// <summary>UT of the placing.</summary>
        public double Placed;
        /// <summary>Dry mass with the items, t (РС36); PART nodes; build work, t (КЛВ2).</summary>
        public double DryT, WorkT;
        public int Parts;
        /// <summary>What the order paid, funds (РС5: work × multiplier + Shielding and Ablator) — the cancel gives it back (РС8).</summary>
        public double Price;
        /// <summary>Of it, Shielding and Ablator (РС22 б).</summary>
        public double ShieldAblator;
        /// <summary>Materials it needs, t by resource (РС5, РС51), and EnrichedUranium, units (РС12).</summary>
        public readonly Dictionary<string, double> Materials = new Dictionary<string, double>();
        public double Uranium;
        /// <summary>The resource of the uranium (Economy/YardParts.cfg «uranium»; РС12).</summary>
        public string UraniumName = DefaultUranium;
        public const string DefaultUranium = "EnrichedUranium";
        /// <summary>The craft's snapshot with what each copy paid in its record (РС13).</summary>
        public ConfigNode Craft;
        /// <summary>UT the ship was built (its work done, all its materials in: РС7); -1 — still in the queue. A built order is the
        /// ship in the roster (YardRoster.cs; a container — one that has not fallen on the warehouse yet); it is cancelled no more
        /// (РС8), it is scrapped (РС25).</summary>
        public double BuiltUT = -1;

        /// <summary>
        /// Y-2, РС9: each material's stock — what the ship needs (<see cref="Materials"/>, <see cref="Uranium"/>), what is gathered,
        /// the reserve it holds. Made with the order (<see cref="MakeStocks"/>); the steps (<see cref="YardStock.PerStep"/>) are the
        /// game's — YardOrders sets them.
        /// </summary>
        public readonly Dictionary<string, YardStock> Stocks = new Dictionary<string, YardStock>(StringComparer.Ordinal);

        public bool Built => BuiltUT >= 0;

        /// <summary>D-7 (ОТ35): the departments the ship needs, as the list said at the placing (every copy, its items too) — its
        /// work in the queue stands while its body lacks one. Saved «dept»; an order placed before D-7 (none: Kerbin's low orbit
        /// only) needs none.</summary>
        public DeptSet Needed;

        /// <summary>Not saved: its last gathering failed (YardOrders.Tick; KSP.log says why) — the queue's line says so.</summary>
        public bool Failed;

        /// <summary>РС30: the ship is a container (one cargo part with slots, no seats, no control) — built, it falls on the node's
        /// warehouse instead of the roster (РС31; portion 7-6г). Set at the placing.</summary>
        public bool Container;

        /// <summary>РС17: who the player wants aboard (the node's guests by name, no more than the craft's seats) — a ship in the
        /// roster. In the save: «crew = name» values.</summary>
        public readonly List<string> Crew = new List<string>();

        /// <summary>
        /// РС22 а, д, РС23: the refuelled resources of a ship in the roster, by resource — what is in its tanks, the target and the
        /// reserve of the node's stream (TANK { name; stream; want; got; flow; flowAt }). The capacities are not saved: they are the
        /// snapshot's (YardRoster.Prepare sets them, and the tanks a save does not have).
        /// </summary>
        public readonly Dictionary<string, YardTank> Tanks = new Dictionary<string, YardTank>(StringComparer.Ordinal);

        /// <summary>Not saved: <see cref="Tanks"/> have their capacities from the snapshot (YardOrders.Prepare), and
        /// <see cref="Facts"/> is the snapshot's.</summary>
        public bool Prepared;

        /// <summary>Not saved: what the roster reads of the snapshot — seats, control, tanks (YardOrders.Prepare).</summary>
        public CraftFacts Facts;

        /// <summary>Not saved: a built container that did not fall on the warehouse is tried again from this time on (real seconds).</summary>
        public float NextDrop;

        /// <summary>The reserves the ship's refuelling holds of the node's streams, steps a day by stream.</summary>
        public Dictionary<string, int> RefuelReserved() => TankOrders.Reserved(this);

        /// <summary>A stock for each material needed (and the uranium), nothing gathered or reserved; the ones there stay.</summary>
        public void MakeStocks()
        {
            foreach (var kv in Materials)
                if (kv.Value > 0 && !Stocks.ContainsKey(kv.Key))
                    Stocks[kv.Key] = new YardStock { Name = kv.Key, Need = kv.Value };
            if (Uranium > 0 && !string.IsNullOrEmpty(UraniumName) && !Stocks.ContainsKey(UraniumName))
                Stocks[UraniumName] = new YardStock { Name = UraniumName, Need = Uranium };
        }

        /// <summary>The reserves the order holds of the node's streams, steps a day by resource (0 — none).</summary>
        public Dictionary<string, int> Reserved()
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var s in Stocks.Values)
                if (s.Flow > 0) d[s.Name] = s.Flow;
            return d;
        }

        public void Save(ConfigNode n)
        {
            n.AddValue("id", Id);
            n.AddValue("body", Body);
            n.AddValue("biome", Biome);
            n.AddValue("name", Name ?? "");
            n.AddValue("placed", Placed.ToString("R", Inv));
            n.AddValue("dryT", DryT.ToString("R", Inv));
            n.AddValue("parts", Parts);
            n.AddValue("workT", WorkT.ToString("R", Inv));
            n.AddValue("price", Price.ToString("R", Inv));
            n.AddValue("shieldAblator", ShieldAblator.ToString("R", Inv));
            n.AddValue("uranium", Uranium.ToString("R", Inv));
            n.AddValue("uraniumName", UraniumName ?? DefaultUranium);
            n.AddValue("built", BuiltUT.ToString("R", Inv));
            n.AddValue("dept", Needed == DeptSet.None ? DepartmentRules.NoneText : DepartmentRules.Letters(Needed));
            foreach (var kv in Materials)
            {
                var m = n.AddNode("MATERIAL");
                m.AddValue("name", kv.Key);
                m.AddValue("t", kv.Value.ToString("R", Inv));
            }
            foreach (var st in Stocks.Values)
            {
                var m = n.AddNode("STOCK");
                m.AddValue("name", st.Name);
                m.AddValue("got", st.Got.ToString("R", Inv));
                m.AddValue("flow", st.Flow);
                m.AddValue("flowAt", st.FlowUT.ToString("R", Inv));
            }
            if (Container) n.AddValue("container", true);
            foreach (var k in Crew)
                n.AddValue("crew", k);
            foreach (var t in Tanks.Values)
            {
                var m = n.AddNode("TANK");
                m.AddValue("name", t.Resource);
                m.AddValue("stream", t.Stream ?? "");
                m.AddValue("want", t.Stock.Need.ToString("R", Inv));
                m.AddValue("got", t.Stock.Got.ToString("R", Inv));
                m.AddValue("flow", t.Stock.Flow);
                m.AddValue("flowAt", t.Stock.FlowUT.ToString("R", Inv));
            }
            if (Craft != null) n.AddNode("CRAFT", Craft.CreateCopy());
        }

        /// <summary>The order of a saved node, or null with <paramref name="why"/> (the caller keeps the node as it is).</summary>
        public static YardOrder Load(ConfigNode n, out string why)
        {
            why = null;
            var o = new YardOrder
            {
                Id = n.GetValue("id"), Body = n.GetValue("body"), Biome = n.GetValue("biome"), Name = n.GetValue("name") ?? "",
                Craft = n.GetNode("CRAFT")?.CreateCopy(),
            };
            if (string.IsNullOrEmpty(o.Id) || string.IsNullOrEmpty(o.Body) || string.IsNullOrEmpty(o.Biome))
                why = "no id, body or biome";
            else if (o.Craft == null || o.Craft.GetNodes("PART").Length == 0)
                why = "no CRAFT with parts";
            else if (!Num(n, "placed", out o.Placed) || !Num(n, "dryT", out o.DryT) || !Num(n, "workT", out o.WorkT) ||
                     !Num(n, "price", out o.Price) || !Num(n, "shieldAblator", out o.ShieldAblator) || !Num(n, "uranium", out o.Uranium) ||
                     !int.TryParse(n.GetValue("parts"), NumberStyles.Integer, Inv, out o.Parts))
                why = "a number not read";
            else
                foreach (var m in n.GetNodes("MATERIAL"))
                {
                    string name = m.GetValue("name");
                    if (string.IsNullOrEmpty(name) || o.Materials.ContainsKey(name) || !Num(m, "t", out double t) || t < 0)
                    {
                        why = $"a bad MATERIAL {name}";
                        break;
                    }
                    o.Materials[name] = t;
                }
            if (why != null) return null;
            o.UraniumName = n.GetValue("uraniumName") ?? DefaultUranium;
            if (n.HasValue("built") && !Num(n, "built", out o.BuiltUT))
            {
                why = $"built «{n.GetValue("built")}»";
                return null;
            }
            if (n.HasValue("dept") && !DepartmentRules.TryParse(n.GetValue("dept"), out o.Needed))
            {
                why = $"dept «{n.GetValue("dept")}»";
                return null;
            }
            o.MakeStocks();
            foreach (var m in n.GetNodes("STOCK"))
            {
                string name = m.GetValue("name");
                int flow = 0;
                if (string.IsNullOrEmpty(name) || !o.Stocks.TryGetValue(name, out var st))
                    why = $"a STOCK {name} the order does not need";
                else if (!Num(m, "got", out double got) || got < 0 || got > st.Need * (1 + 1e-6) + 1e-9)
                    why = $"STOCK {name} got «{m.GetValue("got")}» (need {st.Need})";
                else if (!m.TryGetValue("flow", ref flow) || flow < 0)
                    why = $"STOCK {name} flow «{m.GetValue("flow")}»";
                else if (!Num(m, "flowAt", out double at))
                    why = $"STOCK {name} flowAt «{m.GetValue("flowAt")}»";
                else
                {
                    st.Got = Math.Min(got, st.Need);
                    st.Flow = flow;
                    st.FlowUT = at;
                    continue;
                }
                break;
            }
            if (why != null) return null;
            bool container = false;
            if (n.HasValue("container") && !bool.TryParse(n.GetValue("container"), out container))
            {
                why = $"container «{n.GetValue("container")}»";
                return null;
            }
            o.Container = container;
            foreach (var k in n.GetValues("crew"))
                if (!string.IsNullOrEmpty(k) && !o.Crew.Contains(k)) o.Crew.Add(k);
            foreach (var m in n.GetNodes("TANK"))
            {
                string name = m.GetValue("name"), stream = m.GetValue("stream");
                int flow = 0;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(stream) || o.Tanks.ContainsKey(name))
                    why = $"a TANK «{name}» without its stream or twice";
                else if (!Num(m, "got", out double got) || got < 0 || !Num(m, "want", out double want) || want < 0)
                    why = $"TANK {name} got «{m.GetValue("got")}», want «{m.GetValue("want")}»";
                else if (!m.TryGetValue("flow", ref flow) || flow < 0)
                    why = $"TANK {name} flow «{m.GetValue("flow")}»";
                else if (!Num(m, "flowAt", out double at))
                    why = $"TANK {name} flowAt «{m.GetValue("flowAt")}»";
                else
                {
                    var t = new YardTank { Resource = name, Stream = stream };
                    t.Stock.Name = name;
                    t.Stock.Got = got;
                    t.Stock.Need = Math.Max(want, got);
                    t.Stock.Flow = flow;
                    t.Stock.FlowUT = at;
                    o.Tanks[name] = t;
                    continue;
                }
                break;
            }
            return why == null ? o : null;
        }

        static bool Num(ConfigNode n, string key, out double v) =>
            double.TryParse(n.GetValue(key), NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>
    /// The colony's yard in the save (Y-3): the orders of every node's yard, in the order they were placed. An ORDER that does not
    /// read is kept as it is and written back (KSP.log says), so a fix of the save does not lose it — its money was paid. No
    /// node — no orders: a save from before the yard loads empty (ФИН-25). The scenes of the colonies' windows: the Space Center,
    /// the tracking station, flight; there, once a second, the orders gather their materials and the ships of the roster refuel
    /// (YardOrders.Tick, 7-6в-3, 7-6г-1).
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
    public class YardScenario : ScenarioModule
    {
        public static YardScenario Instance { get; private set; }

        readonly List<YardOrder> _orders = new List<YardOrder>();
        readonly List<ConfigNode> _broken = new List<ConfigNode>();

        public IList<YardOrder> Orders => _orders.AsReadOnly();

        /// <summary>ORDER nodes of the save that did not read (kept as they are): the window says so.</summary>
        public int BrokenCount => _broken.Count;

        public IEnumerable<YardOrder> At(string body, string biome) => _orders.Where(o => o.Body == body && o.Biome == biome);

        public YardOrder Find(string id) => _orders.FirstOrDefault(o => o.Id == id);

        internal void Add(YardOrder o) => _orders.Add(o);

        internal bool Remove(YardOrder o) => _orders.Remove(o);

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        float _next;
        string _tickFailed;

        /// <summary>Once a second: the orders gather their materials, the roster's ships refuel by the clock (YardOrders.Tick; Y-2, Y-8).</summary>
        void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            if (_orders.Count == 0) return;
            try
            {
                YardOrders.Tick(this);
            }
            catch (Exception e)
            {
                // said once a message: it would repeat every second
                if (_tickFailed != e.Message)
                {
                    _tickFailed = e.Message;
                    Debug.LogError($"[Homestead] yard: the orders not gathered: {e}");
                }
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            Homestead.Saves.ConfigSaveNode.Convert(node, "yards", Homestead.Saves.Core.HydrazineSave.Yard);
            _orders.Clear();
            _broken.Clear();
            YardOrders.Loaded();
            foreach (var n in node.GetNodes(YardOrder.NodeName))
            {
                YardOrder o = null;
                string why;
                try
                {
                    o = YardOrder.Load(n, out why);
                }
                catch (Exception e)
                {
                    why = e.ToString();
                }
                if (o == null || _orders.Any(x => x.Id == o.Id))
                {
                    why = why ?? "the id twice";
                    _broken.Add(n.CreateCopy());
                    Debug.LogError($"[Homestead] yard: an order of the save not read ({why}) — kept as it is: {n.GetValue("name")} " +
                                   $"at {n.GetValue("body")}:{n.GetValue("biome")}, paid {n.GetValue("price")}");
                    continue;
                }
                _orders.Add(o);
            }
            if (_orders.Count > 0 || _broken.Count > 0)
                Debug.Log($"[Homestead] yard: {_orders.Count} orders read" + (_broken.Count > 0 ? $", {_broken.Count} not read" : ""));
            if (_broken.Count > 0)   // paid orders the yard does not show: the player must know (the VAB's list does the same)
                ScreenMessages.PostScreenMessage(KSP.Localization.Localizer.Format("#LOC_Homestead_Yard_LoadBroken", _broken.Count), 15f,
                    ScreenMessageStyle.UPPER_CENTER);
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            foreach (var o in _orders)
                try
                {
                    var n = new ConfigNode(YardOrder.NodeName);
                    o.Save(n);
                    node.AddNode(n);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] yard: the order «{o.Name}» at {o.Body}:{o.Biome} (paid {o.Price:F0}) NOT saved: {e}");
                }
            foreach (var b in _broken)
                node.AddNode(b.CreateCopy());
        }
    }
}
