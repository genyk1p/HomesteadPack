using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Finance;
using Homestead.Service.Core;
using Homestead.Ships;
using Homestead.UI.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Service
{
    /// <summary>What the window of a ship's maintenance shows of the marked nodes: its place counts it.</summary>
    internal sealed class ServiceTotals
    {
        public sealed class Line
        {
            public double Need;
            public string Have;
            public bool Short;
        }

        public string Main, Note;
        /// <summary>Why «go» is grey; null — it may go.</summary>
        public string Why;
        public int Kits, KitsHave;
        /// <summary>By material, units of the game: what is needed, what there is (or where it comes from).</summary>
        public readonly Dictionary<string, Line> Materials = new Dictionary<string, Line>(StringComparer.Ordinal);
    }

    /// <summary>
    /// A place where a ship is serviced, for the one window of all (Service/ServiceWindow): which nodes, what stops each, what the marked
    /// ones take, the work. The places: a kerbal outside (Э9е), a node's workshops and its yard (Э9д, Э9г), the workshop on board (Э9д).
    /// </summary>
    internal abstract class ServiceMode
    {
        public Vessel Ship;
        public abstract string Title { get; }
        public abstract string GoText { get; }
        public abstract string GoTip { get; }
        /// <summary>The ship has nothing to service here.</summary>
        public abstract string None { get; }
        /// <summary>What the column «Есть» counts here.</summary>
        public abstract string HaveTip { get; }
        /// <summary>Who does the work of a node, for its line's hint.</summary>
        public abstract string Who(LiveNode n);
        /// <summary>The window closes: the ship or its place is not there any more.</summary>
        public abstract bool Over { get; }
        public abstract List<LiveNode> Nodes();
        public abstract string Blocked(LiveNode n);
        public abstract ServiceTotals Sum(List<LiveNode> marked);
        /// <summary>The work, every check again; what to tell the player.</summary>
        public abstract string Do(ICollection<string> keys, out bool done);

        protected static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Service_" + key, args);
        protected static string U(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Upkeep_" + key, args);
        protected static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        protected static string Num(double v, int d) => NumberFormat.Number(v, d, Ru) ?? "0";
        protected static string Kg(double t) => FlightService.Number(t * 1000);

        /// <summary>The nodes of the ship of these places that this version can renew.</summary>
        protected static List<LiveNode> NodesOf(Vessel ship, params ServicePlace[] places)
        {
            var list = new List<LiveNode>();
            if (ship == null || !ship.loaded) return list;
            foreach (var p in ship.parts)
                list.AddRange(LiveNode.Of(p).Where(n => n.CanReset && places.Contains(n.Place)));
            return list;
        }

        /// <summary>Tonnes of a material in the ship's tanks.</summary>
        protected static double TankT(Vessel ship, string material)
        {
            ship.GetConnectedResourceTotals(ServiceData.Id(material), out double amount, out double _);
            return amount * ServiceData.Density(material);
        }

        /// <summary>A stream of a depot: free steps a day, t a step.</summary>
        protected static void Stream(IDepot depot, string material, out int free, out double perStep)
        {
            free = Math.Max(0, NodeUpkeep.Stream(depot, material)?.Available ?? 0);
            perStep = Colonies.Units.Table.TryGet(material, out var info) && info.StepKg > 0 ? info.StepKg / 1000 : 0;
        }

        /// <summary>The work placed into the node's queue; null — its scenario is not there.</summary>
        protected static JobRecord Queue(ServiceOrder o, double workT)
        {
            double now = Planetarium.GetUniversalTime();
            var job = new JobRecord
            {
                Kind = JobRecord.Service, Body = o.Body, Biome = o.Biome, Work = workT, Started = true, QueuedUT = now, StartedUT = now, Upkeep = o,
            };
            o.WorkedUT = now;
            if (!ConstructionScenario.AddJob(job)) return null;
            o.JobId = job.Id;
            Jobs.Poke();
            Debug.Log($"[Homestead] service: {o.Vessel} at {job.Node}: work {job.Id} by the {o.Place}: {workT:0.####} t, nodes " +
                      string.Join(", ", o.Nodes.Select(n => n.Part + "/" + n.Type).ToArray()) + $"; paid {o.Paid:F2}, kits {o.Kits}, Maintenance {o.Maint} ({o.Rate:0.###} t a day); " +
                      string.Join(", ", o.Stocks.Values.Select(s => $"{s.Name} {s.Need:0.######} t (tanks {s.Got:0.######}, flow {s.Flow})").ToArray()));
            return job;
        }
    }

    /// <summary>In flight, a kerbal outside (Э9е).</summary>
    internal sealed class FlightMode : ServiceMode
    {
        public Part At;

        public override string Title => L("WindowTitle");
        public override string GoText => L("Do");
        public override string GoTip => L("DoTip");
        public override string None => L("None");
        public override string HaveTip => L("ColHaveTip");
        public override string Who(LiveNode n) => ServiceData.Who(n.Info.Step);
        // docked off or destroyed, the part the kerbal works at no longer leads to this ship
        public override bool Over => Ship == null || !Ship.loaded || At == null || At.vessel != Ship || FlightService.Eva == null;
        public override List<LiveNode> Nodes() => FlightService.Nodes(Ship);
        public override string Blocked(LiveNode n) => FlightService.Blocked(n, FlightService.Eva, FlightService.Board(Ship));

        public override ServiceTotals Sum(List<LiveNode> marked)
        {
            var eva = FlightService.Eva;
            var c = FlightService.Sum(Ship, eva, marked);
            var t = new ServiceTotals
            {
                Main = L("Main", c.Need.Kits, Kg(c.Need.WorkT)), Note = L("NoteFlight"), Kits = c.Need.Kits, KitsHave = c.Kits, Why = FlightService.Away(eva, At) ?? FlightService.LackText(c),
            };
            foreach (var kv in c.Units)
                t.Materials[kv.Key] = new ServiceTotals.Line { Need = kv.Value, Have = Num(c.Have[kv.Key], c.Have[kv.Key] < 10 ? 2 : 1), Short = c.Lack.ContainsKey(kv.Key) };
            return t;
        }

        public override string Do(ICollection<string> keys, out bool done) => FlightService.Do(Ship, At, keys, out done);
    }

    /// <summary>A node's workshops (Э9д; ДП21, ДП22 kits r3, ДВ9 A): the nodes of the places «kit» and «shop» but the critical ones, no money;
    /// the free Maintenance of the node booked sets the rate; the materials of its streams, what they do not give in the time of the
    /// work — of the ship's tanks; the repair kits of the ship's inventories. All the tanks and kits give is taken at the placing.</summary>
    internal sealed class ShopMode : ServiceMode
    {
        readonly string body, biome;
        readonly IDepot depot;

        ShopMode(string body, string biome, IDepot depot)
        {
            this.body = body;
            this.biome = biome;
            this.depot = depot;
        }

        public static ShopMode At(Vessel ship)
        {
            var depot = NodeUpkeep.DepotAt(ship, out string body, out string biome);
            return depot == null || !NodeUpkeep.HasShop(depot) ? null : new ShopMode(body, biome, depot) { Ship = ship };
        }

        public override string Title => U("ShopTitle");
        public override string GoText => U("Place");
        public override string GoTip => U("ShopTip");
        public override string None => U("ShopNone");
        public override string HaveTip => U("ShopHaveTip");
        public override string Who(LiveNode n) => U("ByNode");
        public override bool Over => Ship == null || !Ship.loaded || Brigades.AtNode(Ship, body, biome, out _) == false;
        public override List<LiveNode> Nodes() => NodesOf(Ship, ServicePlace.Kit, ServicePlace.Shop);
        public override string Blocked(LiveNode n) => NodeUpkeep.Busy(Ship, n.Part.flightID, n.Info.Type) ?? (n.Critical ? L("Critical") : null);

        sealed class Plan
        {
            public ServiceNeed Need = new ServiceNeed();
            public int Free, Gives, Kits;
            public double Rate, Days;
            public List<ShopMaterial> Materials = new List<ShopMaterial>();
            public string Why;
        }

        Plan Count(List<LiveNode> marked)
        {
            var p = new Plan();
            foreach (var n in marked) p.Need.Add(n.Need);
            var stream = NodeUpkeep.Stream(depot, ServiceOrder.Maintenance);
            p.Free = Math.Max(0, stream?.Available ?? 0);
            p.Gives = stream?.Incoming ?? 0;
            var table = ServiceData.Table;
            p.Rate = ShopRules.Rate(table.WorkshopTPerDay, p.Free, table.WorkshopOutput);
            // nothing free: the plan as with all the node's workshops, so that the player sees what it would take
            double rate = p.Rate > 0 ? p.Rate : ShopRules.Rate(table.WorkshopTPerDay, p.Gives, table.WorkshopOutput);
            double days = rate > 0 ? p.Need.WorkT / rate : 0;
            foreach (var kv in p.Need.Tonnes.Where(x => x.Value > 0))
            {
                Stream(depot, kv.Key, out int free, out double perStep);
                p.Materials.Add(ShopRules.Split(kv.Key, kv.Value, perStep, free, TankT(Ship, kv.Key), days));
            }
            p.Days = ShopRules.Days(p.Need.WorkT, rate, p.Materials);
            p.Kits = FlightRepair.Kits.Inventories(null, Ship).Sum(FlightRepair.Kits.In);
            var lack = p.Materials.Where(m => m.ShortT > 0).ToList();
            if (p.Free <= 0) p.Why = U("ShopBusy");
            else if (lack.Count > 0)
                p.Why = U("ShopNoMaterial", string.Join(", ", lack.Select(m => ServiceData.Title(m.Name) + " " + Kg(m.ShortT)).ToArray()));
            else if (p.Kits < p.Need.Kits) p.Why = U("ShopKits", p.Need.Kits, p.Kits);
            return p;
        }

        public override ServiceTotals Sum(List<LiveNode> marked)
        {
            var p = Count(marked);
            var t = new ServiceTotals
            {
                Main = U("ShopMain", p.Need.Kits, Kg(p.Need.WorkT), Jobs.Days(p.Days)), Note = U("ShopNote", body + ":" + biome, p.Free, p.Gives),
                Kits = p.Need.Kits, KitsHave = p.Kits, Why = p.Why,
            };
            foreach (var m in p.Materials)
                t.Materials[m.Name] = new ServiceTotals.Line
                {
                    Need = m.NeedT / ServiceData.Density(m.Name), Short = m.ShortT > 0,
                    Have = U(m.ShortT > 0 ? "FromNone" : m.Flow > 0 ? m.TankT > 0 ? "FromBoth" : "FromStream" : "FromTanks"),
                };
            return t;
        }

        public override string Do(ICollection<string> keys, out bool done)
        {
            done = false;
            if (!ServiceData.On) return L("Off");
            if (Over) return U("NotThere");
            if (Ship.packed && !Ship.LandedOrSplashed) return L("Warping");
            var marked = Nodes().Where(n => keys.Contains(n.Key) && Blocked(n) == null).ToList();
            if (marked.Count == 0) return L("NoneMarked");
            var p = Count(marked);
            if (p.Why != null) return p.Why;
            var o = new ServiceOrder
            {
                Body = body, Biome = biome, Place = ServiceOrder.Shop, VesselId = Ship.id, Vessel = Ship.vesselName, DryT = Ship.GetTotalMass(), Maint = p.Free, Rate = p.Rate,
            };
            foreach (var n in marked) o.Nodes.Add(new ServiceOrder.Node { Part = n.Part.flightID, Type = n.Info.Type, Title = FlightService.Node(n) });
            var book = p.Materials.Where(m => m.Flow > 0).ToDictionary(m => m.Name, m => m.Flow, StringComparer.Ordinal);
            book[ServiceOrder.Maintenance] = p.Free;
            string what = $"maintenance of «{o.Vessel}» (not placed)";
            if (depot.NegotiateConsumer(new Dictionary<string, int>(book, StringComparer.Ordinal)) is FailedNegotiationResult)
                return Localizer.Format("#LOC_Homestead_Yard_ReserveFailed");
            var units = p.Materials.Where(m => m.TankT > 0).ToDictionary(m => m.Name, m => m.TankT / ServiceData.Density(m.Name), StringComparer.Ordinal);
            string lacking = FlightService.TakeMaterials(Ship, units, out bool back);
            if (lacking != null)
            {
                Brigades.Release(book, body + ":" + biome, what, depot);
                return back ? L("TankFailed", ServiceData.Title(lacking)) : L("TankFailedLost", ServiceData.Title(lacking));
            }
            try
            {
                double now = Planetarium.GetUniversalTime();
                foreach (var m in p.Materials)
                {
                    o.Stocks[m.Name] = new YardStock { Name = m.Name, Need = m.NeedT, Got = m.TankT, Flow = m.Flow, FlowUT = now };
                    if (m.TankT > 0) o.Tanks[m.Name] = m.TankT;
                }
                o.Kits = FlightRepair.Kits.Take(FlightRepair.Kits.Inventories(null, Ship), p.Need.Kits);
                if (o.Kits < p.Need.Kits)
                    Debug.LogError($"[Homestead] service: {Ship.vesselName}: {o.Kits} of {p.Need.Kits} kits taken (counted {p.Kits}) — placed anyway");
                if (Queue(o, p.Need.WorkT) == null) throw new InvalidOperationException("the queue's scenario is not loaded");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] service: the maintenance of «{o.Vessel}» at {body}:{biome} not placed, what it took is given back: {e}");
                Brigades.Release(book, body + ":" + biome, what, depot);
                NodeUpkeep.GiveBack(Ship, p.Materials.ToDictionary(m => m.Name, m => m.TankT), out _);
                if (o.Kits > 0) NodeUpkeep.KitsToStore(body, biome, o.Kits, o.Vessel);
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            done = true;
            return U("ShopPlaced", o.Vessel, body + ":" + biome, marked.Count, Jobs.Days(p.Days));
        }
    }

    /// <summary>
    /// A node's yard (Э9г): whole parts with a node that needs maintenance, all of them marked at first, critical failures too; the share
    /// of a part — the largest of its nodes; money — the share × the work in the part's price × the experience, materials — the share of
    /// what it is built of, of the node's streams; the brigades' CP. The ship within the yard's limit.
    /// </summary>
    internal sealed class YardMode : ServiceMode
    {
        readonly string body, biome;
        readonly IDepot depot;
        Dictionary<uint, double> funds;
        double dryT;

        YardMode(string body, string biome, IDepot depot)
        {
            this.body = body;
            this.biome = biome;
            this.depot = depot;
        }

        public static YardMode At(Vessel ship)
        {
            var depot = NodeUpkeep.DepotAt(ship, out string body, out string biome);
            return depot == null || !NodeUpkeep.HasYard(depot) ? null : new YardMode(body, biome, depot) { Ship = ship };
        }

        public override string Title => U("YardTitle");
        public override string GoText => U("Place");
        public override string GoTip => U("YardTip");
        public override string None => U("YardNone");
        public override string HaveTip => U("YardHaveTip");
        public override string Who(LiveNode n) => U("ByCrews");
        public override bool Over => Ship == null || !Ship.loaded || Brigades.AtNode(Ship, body, biome, out _) == false;

        /// <summary>The work of the parts in money, from a snapshot of the ship as the game saves it: once a window and again at the placing.</summary>
        void Look() =>
            funds = ShipCopies.WorkOf(Ship.BackupVessel(), Finances.Model ?? throw new InvalidOperationException("no finance model"), FinanceScenario.Instance, out dryT);

        /// <summary>A part — one line: its node with the largest share, the need of the whole part. Its battery is renewed with it and adds nothing (БТ15
        /// (7): an old battery of 5 kg would cost a new pod); a part whose battery is the only node — a line of the battery: its own materials, and
        /// of the part's price its share of the part's mass.</summary>
        public override List<LiveNode> Nodes()
        {
            var list = new List<LiveNode>();
            if (Ship == null || !Ship.loaded) return list;
            double least = ServiceData.Table.LeastShare;
            foreach (var p in Ship.parts)
            {
                var own = LiveNode.Of(p);
                var battery = own.FirstOrDefault(n => n.Info.Battery);
                own.Remove(battery);
                if (own.Count == 0)
                {
                    if (battery == null) continue;
                    double partT = double.IsNaN(battery.Info.BatteryT) ? 0 : ServiceData.MassT(p);
                    battery.Share = ServiceCost.Share(false, battery.Wear, least) * (partT > 0 ? Math.Min(1, ServiceData.BatteryT(p, battery.Info) / partT) : 1);
                    battery.Need.Kits = 0;   // a yard has its own tools
                    list.Add(battery);
                    continue;
                }
                double share = ServiceCost.Share(own.Any(n => n.Critical), own.Max(n => n.Wear), least);
                var worst = own.OrderByDescending(n => n.Broken).ThenByDescending(n => n.Wear).ThenByDescending(n => n.Info.Step.N).First();
                var need = new ServiceNeed { Nodes = own.Count };
                foreach (var kv in YardMaterials.Sum(YardParts.Table, new[] { new YardPiece(p.partInfo.name, ServiceData.MassT(p)) }).Tonnes)
                    need.Tonnes[kv.Key] = kv.Value * share;
                list.Add(new LiveNode
                {
                    Part = p, Info = worst.Info, Title = string.Join(", ", own.Select(n => n.Title).Distinct().ToArray()), Wear = own.Max(n => n.Wear),
                    Age = own.Select(n => n.Age).Where(a => !double.IsNaN(a)).DefaultIfEmpty(double.NaN).Max(), Broken = own.Any(n => n.Broken),
                    Critical = own.Any(n => n.Critical), Due = own.Any(n => n.Due), Need = need, CanReset = true, Share = share,
                    Place = ServicePlace.Yard, BatteryWear = battery?.Wear ?? double.NaN,
                });
            }
            return list;
        }

        public override string Blocked(LiveNode n) => NodeUpkeep.Busy(Ship, n.Part.flightID, ServiceOrder.Whole);

        ServiceOrder Order(List<LiveNode> marked, out double workT, out double price)
        {
            var o = new ServiceOrder { Body = body, Biome = biome, Place = ServiceOrder.Yard, VesselId = Ship.id, Vessel = Ship.vesselName, DryT = dryT };
            var need = new ServiceNeed();
            price = 0;
            foreach (var n in marked)
            {
                need.Add(n.Need);
                if (funds.TryGetValue(n.Part.flightID, out double f)) price += n.Share * f;
                o.Nodes.Add(new ServiceOrder.Node { Part = n.Part.flightID, Type = ServiceOrder.Whole, Title = n.Part.partInfo.title });
            }
            foreach (var kv in need.Tonnes.Where(x => x.Value > 0)) o.Stocks[kv.Key] = new YardStock { Name = kv.Key, Need = kv.Value };
            workT = need.WorkT;
            return o;
        }

        /// <summary>Why it may not be placed, or null; <paramref name="reserve"/> — the streams it would book («Авто»).</summary>
        string Refusal(ServiceOrder o, double workT, double price, out Dictionary<string, int> reserve)
        {
            reserve = null;
            var fin = FinanceScenario.Instance;
            if (fin == null || Finances.Model == null) return Localizer.Format("#LOC_Homestead_Dept_NotReady");
            double limit = Shipyard.LimitT(depot);
            if (!YardRules.Fits(o.DryT, limit, YardCraft.PerModuleT, out _, out int more)) return U("YardLimit", Jobs.Tonnes(o.DryT), Jobs.Tonnes(limit), more);
            reserve = YardOrders.Reserve(o, depot, null, workT, out string why);
            return reserve == null ? why : fin.YardRefusal(price);
        }

        public override ServiceTotals Sum(List<LiveNode> marked)
        {
            if (funds == null) Look();
            var o = Order(marked, out double workT, out double price);
            Dictionary<string, int> reserve = null;
            string why = marked.Count == 0 ? null : Refusal(o, workT, price, out reserve);
            double cp = Brigades.CpHere(body, biome), days = double.PositiveInfinity;
            if (reserve != null && cp > 0)
            {
                foreach (var kv in reserve) o.Stocks[kv.Key].Flow = kv.Value;
                days = Math.Max(workT / cp, YardOrders.MaterialsDays(o));
            }
            var t = new ServiceTotals
            {
                Main = double.IsInfinity(days) ? U("YardMainNoTerm", Num(price, 0), Kg(workT)) : U("YardMain", Num(price, 0), Kg(workT), Jobs.Days(days)), Why = why,
                Note = U(cp > 0 ? "YardNote" : "YardNoteNoBrigade", body + ":" + biome, Jobs.Tonnes(Shipyard.LimitT(depot)), Jobs.Tonnes(dryT), Num(cp, 0)),
            };
            foreach (var s in o.Stocks.Values)
            {
                Stream(depot, s.Name, out int free, out double perStep);
                t.Materials[s.Name] = new ServiceTotals.Line
                {
                    Need = s.Need / ServiceData.Density(s.Name), Short = free <= 0, Have = free > 0 ? U("PerDay", Num(free * perStep / ServiceData.Density(s.Name), 0)) : U("FromNone"),
                };
            }
            return t;
        }

        public override string Do(ICollection<string> keys, out bool done)
        {
            done = false;
            if (!ServiceData.On) return L("Off");
            if (Over) return U("NotThere");
            Look();
            var marked = Nodes().Where(n => keys.Contains(n.Key) && Blocked(n) == null).ToList();
            if (marked.Count == 0) return L("NoneMarked");
            var o = Order(marked, out double workT, out double price);
            string why = Refusal(o, workT, price, out var reserve);
            if (why != null) return why;
            string what = $"maintenance of «{o.Vessel}» (not placed)";
            if (reserve.Count > 0 && depot.NegotiateConsumer(new Dictionary<string, int>(reserve, StringComparer.Ordinal)) is FailedNegotiationResult)
                return Localizer.Format("#LOC_Homestead_Yard_ReserveFailed");
            why = FinanceScenario.Instance.YardPay(price, o.Vessel, FinanceScenario.ServiceArticle);
            if (why != null)
            {
                Brigades.Release(reserve, body + ":" + biome, what, depot);
                return why;
            }
            try
            {
                o.Paid = price;
                foreach (var kv in reserve)
                {
                    o.Stocks[kv.Key].Flow = kv.Value;
                    o.Stocks[kv.Key].FlowUT = Planetarium.GetUniversalTime();
                }
                if (Queue(o, workT) == null) throw new InvalidOperationException("the queue's scenario is not loaded");
            }
            catch (Exception e)
            {
                bool back = FinanceScenario.Instance.YardRefund(price, o.Vessel, FinanceScenario.ServiceArticle);
                Debug.LogError($"[Homestead] service: the maintenance of «{o.Vessel}» at {body}:{biome} paid {price:F0} but not placed — " +
                               $"{(back ? "given back" : "NOT given back")}: {e}");
                Brigades.Release(reserve, body + ":" + biome, what, depot);
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            done = true;
            return U("YardPlaced", o.Vessel, body + ":" + biome, marked.Count, Num(price, 0))
                + (Brigades.CpHere(body, biome) > 0 ? "" : " " + Localizer.Format("#LOC_Homestead_Job_QueuedNoBrigade"));
        }
    }
}
