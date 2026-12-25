using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Roads.Core;
using Homestead.Routes;
using Homestead.Routes.Core;

namespace Homestead.Roads
{
    /// <summary>
    /// Cargo that goes between two bases over the roads for good (ТС26–ТС29): one record a pair and a way through the network. Its first depot gives it from the order, the second has it
    /// once it has come (<see cref="OnWay"/>), as a route's cargo. In the save (RoadsScenario): HAUL { id; body; from; to; pieces = 3+;7-;…; km; RESOURCE { name; steps } …; ORDER { … } … }.
    /// The depots are looked for by name when they are asked for: this scenario may load before theirs.
    /// </summary>
    public sealed class RoadHaul : ICargoWay
    {
        public const string NodeName = "HAUL";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public int Id;
        public string Body, From, To;
        public List<NetStep> Way = new List<NetStep>();
        public double Km;
        public readonly Dictionary<string, int> Resources = new Dictionary<string, int>(StringComparer.Ordinal);
        public CargoOrders OnWay { get; } = new CargoOrders();

        internal const string KeyStart = "road|";
        public string Key => KeyStart + Id.ToString(Inv);
        public string Title => RoadHauls.Title(Body, From, To, Km, Way);
        public string OriginBody => Body;
        public string OriginBiome => From;
        public string DestinationBody => Body;
        public string DestinationBiome => To;
        public IDepot OriginDepot => Valve.DebtValve.DepotOf(Body, From);
        public IDepot DestinationDepot => Valve.DebtValve.DepotOf(Body, To);
        public Dictionary<string, int> GetResources() => new Dictionary<string, int>(Resources);
        /// <summary>Kg a day of all it carries — every resource's own mass, no rounding (ТС29).</summary>
        public double Kg => Resources.Sum(r => Colonies.Units.Table.MassKg(r.Key, r.Value) ?? 0);

        public double FreeKg => RoadNets.Of(Body)?.MaxFlow(Way) ?? 0;
        public double WholeKg => FreeKg + Kg;
        public string PlanText(string resource, int steps, double now) => RoadHauls.PlanText(Body, From, To, resource, steps, now);
        /// <summary>The record the last cargo given here went into: this one, or another of the pair by another way (not saved; for the window).</summary>
        internal RoadHaul Made;
        public NegotiationResult AddResource(string resource, int steps) => RoadHauls.Give(Body, From, To, resource, steps, false, out Made);
        public NegotiationResult RemoveResource(string resource, int steps) => RoadHauls.Take(this, resource, steps);

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("id", Id);
            n.AddValue("body", Body);
            n.AddValue("from", From);
            n.AddValue("to", To);
            n.AddValue("pieces", NetStep.Write(Way));
            n.AddValue("km", Km.ToString("R", Inv));
            foreach (var r in Resources)
            {
                var m = n.AddNode("RESOURCE");
                m.AddValue("name", r.Key);
                m.AddValue("steps", r.Value);
            }
            foreach (var o in OnWay.All)
                o.Save(n.AddNode("ORDER").AddValue);
        }

        /// <summary>Null with <paramref name="why"/> — the scenario keeps the node as it is: its first depot goes on giving, its second has what came. An ORDER that does not read, or is
        /// more than what is left of the cargo, comes at the first look at the arrivals (its date is 0): so it waits for its depot and is saved like any other.</summary>
        public static RoadHaul Load(ConfigNode n, out string why)
        {
            why = null;
            var h = new RoadHaul { Body = n.GetValue("body"), From = n.GetValue("from"), To = n.GetValue("to"), Way = NetStep.Read(n.GetValue("pieces")) };
            if (!n.TryGetValue("id", ref h.Id) || h.Id <= 0) why = $"id «{n.GetValue("id")}»";
            else if (string.IsNullOrEmpty(h.Body) || string.IsNullOrEmpty(h.From) || string.IsNullOrEmpty(h.To) || h.From == h.To) why = "no body or two bases";
            else if (h.Way == null) why = $"pieces «{n.GetValue("pieces")}»";
            else if (!double.TryParse(n.GetValue("km"), NumberStyles.Float, Inv, out h.Km) || !(h.Km > 0) || double.IsInfinity(h.Km)) why = $"km «{n.GetValue("km")}»";
            if (why != null) return null;
            foreach (var m in n.GetNodes("RESOURCE"))
            {
                int steps = 0;
                string name = m.GetValue("name");
                if (string.IsNullOrEmpty(name) || h.Resources.ContainsKey(name) || !m.TryGetValue("steps", ref steps) || steps < 1)
                {
                    why = $"RESOURCE «{name}» «{m.GetValue("steps")}»";
                    return null;
                }
                h.Resources[name] = steps;
            }
            if (h.Resources.Count == 0)
            {
                why = "no RESOURCE";
                return null;
            }
            foreach (var r in h.Resources)
                if (CargoRules.Kg(r.Key, r.Value) == null)
                    UnityEngine.Debug.LogWarning($"[Homestead] roads: haul {h.Id} {h.Body}: {h.From} -> {h.To}: {r.Key} has no step in Units.cfg any more — it goes on and takes no t·km");
            foreach (var m in n.GetNodes("ORDER"))
            {
                var o = CargoOrder.Load(m.GetValue, out string resource, out int steps, out string bad);
                int all = resource != null && h.Resources.TryGetValue(resource, out int a) ? a - h.OnWay.Of(resource) : 0;
                if (o != null && steps <= all)
                {
                    h.OnWay.Restore(o);
                    continue;
                }
                int come = Math.Min(steps, all);
                if (come > 0) h.OnWay.Add(resource, come, 0, 0);
                UnityEngine.Debug.LogError($"[Homestead] roads: haul {h.Id} {h.Body}: {h.From} -> {h.To}: an order on the way ({resource ?? "?"} {steps}) not read ({bad ?? $"more than the {all} left of the cargo"}): " +
                                           (come > 0 ? $"{come} of it come now" : "dropped — what the first base gives and the second has may differ by it"));
            }
            return h;
        }
    }

    /// <summary>A pair of joined bases with nothing hauled between them yet, for the window «Перевозки»: the first cargo given makes the <see cref="RoadHaul"/> (<see cref="Made"/>).</summary>
    public sealed class RoadOffer : ICargoWay
    {
        public string Body, From, To;
        /// <summary>The haul the last cargo went into.</summary>
        public RoadHaul Made;
        static readonly CargoOrders None = new CargoOrders();

        internal static string KeyOf(string body, string from, string to) => $"{RoadHaul.KeyStart}{body}|{from}|{to}";
        public string Key => KeyOf(Body, From, To);
        public string Title
        {
            get
            {
                var p = Path;
                return RoadHauls.Title(Body, From, To, p?.Km ?? 0, p?.Way);
            }
        }
        /// <summary>The shortest way as the network is now (of a cargo of nothing).</summary>
        NetPath Path => RoadNets.Of(Body)?.Path(From, To, 0);
        public string OriginBody => Body;
        public string OriginBiome => From;
        public string DestinationBody => Body;
        public string DestinationBiome => To;
        public IDepot OriginDepot => Valve.DebtValve.DepotOf(Body, From);
        public IDepot DestinationDepot => Valve.DebtValve.DepotOf(Body, To);
        public CargoOrders OnWay => None;
        public Dictionary<string, int> GetResources() => new Dictionary<string, int>();
        public double FreeKg
        {
            get
            {
                var net = RoadNets.Of(Body);
                var p = net?.Path(From, To, 0);
                return p == null || p.Way.Count == 0 ? 0 : net.MaxFlow(p.Way);
            }
        }
        public double WholeKg => FreeKg;
        public string PlanText(string resource, int steps, double now) => RoadHauls.PlanText(Body, From, To, resource, steps, now);
        public NegotiationResult AddResource(string resource, int steps) => RoadHauls.Give(Body, From, To, resource, steps, false, out Made);
        public NegotiationResult RemoveResource(string resource, int steps) => new BrokenNegotiationResult(new List<string> { resource });
    }

    /// <summary>The roads do not take a cargo; <see cref="Message"/> — why, for the player.</summary>
    public sealed class RoadRefusedNegotiationResult : NegotiationResult
    {
        public string Message { get; }
        public RoadRefusedNegotiationResult(string message) => Message = message;
    }
}
