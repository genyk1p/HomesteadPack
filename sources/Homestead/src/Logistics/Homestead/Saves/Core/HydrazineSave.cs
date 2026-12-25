using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Homestead.Saves.Core
{
    /// <summary>A node of the save as <see cref="HydrazineSave"/> reads and writes it; over ConfigNode — ConfigSaveNode, the tests have their own.</summary>
    public abstract class SaveNode
    {
        public abstract string Name { get; }
        /// <summary>The values in their order (a copy).</summary>
        public abstract List<KeyValuePair<string, string>> Values { get; }
        public abstract void SetValues(IEnumerable<KeyValuePair<string, string>> values);
        public abstract List<SaveNode> Nodes { get; }
        public abstract void Remove(SaveNode child);

        public IEnumerable<SaveNode> Of(params string[] names) => Nodes.Where(n => names.Contains(n.Name));
        public string Get(string key) => Values.Where(v => v.Key == key).Select(v => v.Value).FirstOrDefault();
        /// <summary>A value that is there is changed, one that is not is added.</summary>
        public void Set(string key, string value)
        {
            var all = Values;
            int at = all.FindIndex(v => v.Key == key);
            if (at >= 0) all[at] = new KeyValuePair<string, string>(key, value);
            else all.Add(new KeyValuePair<string, string>(key, value));
            SetValues(all);
        }
    }

    /// <summary>
    /// The colonies of an older save: everything a node, a hopper, a route, a supply keeps by the name Hydrazine becomes MonoPropellant, once, before any of it is read
    /// (todo/hydrazine-tz.md, Г5 п. 2); so do the hauls by road, the tanks a yard or a port is filling and what a work has booked, each in the scenario of its own. Steps by <see cref="ReplacedResource.Steps"/>; a record of nothing goes, one beside a record of MonoPropellant is added to it.
    /// The fuel of the ships of routes is in kilograms: only renamed — without that no depot would reserve it and they would fly for nothing.
    /// Ships themselves (VESSEL nodes, the ships of the store) are not touched: their tanks turn over when they load. Only a ship of a colony's yard is — its tanks are filled there. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class HydrazineSave
    {
        const string From = ReplacedResource.From, To = ReplacedResource.To;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>What was turned over, for the log; null — nothing had the old name.</summary>
        public static string Convert(SaveNode scenario)
        {
            int streams = 0, modules = 0, hoppers = 0, cargo = 0, ships = 0, reserves = 0, supplies = 0;

            foreach (var depot in scenario.Of("DEPOTS").SelectMany(d => d.Nodes).ToList())
            {
                streams += Records(depot, "RESOURCE", "ResourceName", new[] { "Incoming", "Outgoing" }, new string[0]);
                foreach (var module in depot.Of("NODE_MODULE").ToList())
                {
                    int n = module.Of("IN", "OUT", "HELD").Sum(ByName) + module.Of("FLOW").SelectMany(f => f.Of("IN", "OUT")).Sum(ByName)
                            + Records(module, "CARGO", "resource", new[] { "steps" }, null);
                    if (n == 0) continue;
                    modules++;
                    if (module.Get("title") is string title) module.Set("title", title.Replace(From, To));
                }
            }

            foreach (var list in scenario.Of("HOPPERS").ToList())
                foreach (var hopper in list.Nodes)
                {
                    string old = hopper.Get("Recipe"), now = ReplacedResource.Recipe(old);
                    if (now == old) continue;
                    hoppers++;
                    if (now.Length == 0) list.Remove(hopper);
                    else hopper.Set("Recipe", now);
                }

            foreach (var route in scenario.Of("ROUTES", "SEAT_ROUTES", "ONE_WAY_ROUTES").SelectMany(r => r.Nodes).ToList())
            {
                cargo += Cargo(route, "ResourceName", "Quantity");
                foreach (var ship in route.Of("FLEET").SelectMany(f => f.Of("SHIP")).ToList())
                {
                    bool any = false;
                    foreach (string key in new[] { "fuelKg0", "fuelKg1" })
                    {
                        string old = ship.Get(key), now = ReplacedResource.Amounts(old, ',', 1);
                        if (now == old) continue;
                        ship.Set(key, now);
                        any = true;
                    }
                    if (any) ships++;
                }
            }

            reserves = scenario.Of("ROUTE_RESERVES").SelectMany(r => r.Of("DEPOT")).Sum(ByName);
            foreach (var supply in scenario.Of("KERBIN_SUPPLY"))
                supplies += Records(supply, "LINE", "resource", new[] { "steps" }, new[] { "body", "biome" });

            if (streams + modules + hoppers + cargo + ships + reserves + supplies == 0) return null;
            return $"depot streams {streams}, modules {modules}, hoppers {hoppers}, " +
                   $"cargo of routes {cargo}, ships of routes {ships}, their reserves {reserves}, supplies {supplies}";
        }

        /// <summary>The hauls by road (RoadsScenario). Null — nothing to turn over.</summary>
        public static string Roads(SaveNode scenario)
        {
            int cargo = 0;
            foreach (var haul in scenario.Of("HAUL").ToList())
            {
                int n = Cargo(haul, "name", "steps");
                cargo += n;
                if (n > 0 && !haul.Of("RESOURCE").Any()) scenario.Remove(haul);   // less than a step, and nothing else
            }
            return cargo == 0 ? null : $"cargo of hauls by road {cargo}";
        }

        /// <summary>The ships of a yard (YardScenario): the tanks of the craft, and what is being filled into them.</summary>
        public static string Yard(SaveNode scenario)
        {
            int ships = 0, tanks = 0;
            foreach (var order in scenario.Of("ORDER"))
            {
                double room = 0;
                if (order.Of("CRAFT").ToList().Sum(c => Craft(c, ref room)) > 0) ships++;
                tanks += Tanks(order, room, false);
            }
            return ships + tanks == 0 ? null : $"ships of yards {ships}, tanks being filled {tanks}";
        }

        /// <summary>The refuelling at a port (PortScenario): the ship is a vessel, its tanks turn over by themselves.</summary>
        public static string Ports(SaveNode scenario)
        {
            int tanks = scenario.Of("FILL").Sum(f => Tanks(f, double.PositiveInfinity, true));
            return tanks == 0 ? null : $"tanks filled at ports {tanks}";
        }

        /// <summary>What works and measurements hold of the streams of a node (BOOKED anywhere in ConstructionScenario, AcceptanceScenario).</summary>
        public static string Booked(SaveNode scenario)
        {
            int booked = BookedIn(scenario);
            return booked == 0 ? null : $"bookings {booked}";
        }

        static int BookedIn(SaveNode node)
        {
            int n = 0;
            foreach (var child in node.Nodes)
                n += child.Name != "BOOKED" ? BookedIn(child) : ByName(child) + ByLine(child);
            return n;
        }

        /// <summary>The same as «steps = Hydrazine 5».</summary>
        static int ByLine(SaveNode node)
        {
            int Of(string line, string resource) =>
                line.StartsWith(resource + " ", StringComparison.Ordinal) && int.TryParse(line.Substring(resource.Length + 1), NumberStyles.Integer, Inv, out int v) ? v : -1;
            var values = node.Values;
            int at = values.FindIndex(v => v.Key == "steps" && Of(v.Value, From) >= 0);
            if (at < 0) return 0;
            int steps = ReplacedResource.Steps(Of(values[at].Value, From)), there = values.FindIndex(v => v.Key == "steps" && Of(v.Value, To) >= 0);
            if (there >= 0) values[there] = new KeyValuePair<string, string>("steps", To + " " + (Of(values[there].Value, To) + steps).ToString(Inv));
            else if (steps > 0) values[at] = new KeyValuePair<string, string>("steps", To + " " + steps.ToString(Inv));
            if (there >= 0 || steps == 0) values.RemoveAt(at);
            node.SetValues(values);
            return 1;
        }

        /// <summary>The cargo of a route or a haul: the whole of it (RESOURCE) and what is on its way (ORDER). What has come and every order go down to a step each by itself, the
        /// whole is their sum: else a step of the rounding would count as come where the second depot never got it.</summary>
        static int Cargo(SaveNode way, string key, string stepsKey)
        {
            var whole = way.Of("RESOURCE").FirstOrDefault(n => n.Get(key) == From);
            if (whole == null || !int.TryParse(whole.Get(stepsKey), NumberStyles.Integer, Inv, out int all)) return 0;
            int onWay = 0, now = 0, done = 1;
            foreach (var order in way.Of("ORDER").Where(n => n.Get("resource") == From).ToList())
            {
                done++;
                if (!int.TryParse(order.Get("steps"), NumberStyles.Integer, Inv, out int steps) || steps <= 0)
                {
                    order.Set("resource", To);
                    continue;
                }
                onWay += steps;
                steps = ReplacedResource.Steps(steps);
                now += steps;
                order.Set("resource", To);
                order.Set("steps", steps.ToString(Inv));
                if (steps == 0) way.Remove(order);
            }
            now += ReplacedResource.Steps(all - onWay);
            var there = way.Of("RESOURCE").FirstOrDefault(n => n.Get(key) == To);
            if (there != null && int.TryParse(there.Get(stepsKey), NumberStyles.Integer, Inv, out int had))
            {
                there.Set(stepsKey, (had + now).ToString(Inv));
                way.Remove(whole);
            }
            else if (now == 0) way.Remove(whole);
            else
            {
                whole.Set(key, To);
                whole.Set(stepsKey, now.ToString(Inv));
            }
            return done;
        }

        /// <summary>The tanks of a craft, those of the parts in its containers too. <paramref name="room"/> — what they hold when full.</summary>
        static int Craft(SaveNode node, ref double room)
        {
            int n = 0;
            foreach (var child in node.Nodes)
            {
                if (child.Name != "RESOURCE" || child.Get("name") != From)
                {
                    n += Craft(child, ref room);
                    continue;
                }
                if (!Number(child, "amount", out double amount) || !Number(child, "maxAmount", out double max)) continue;
                max *= ReplacedResource.RoomShare;
                amount = Math.Min(amount * ReplacedResource.Share, max);
                n++;
                room += max;
                var there = node.Of("RESOURCE").FirstOrDefault(r => r.Get("name") == To);
                if (there != null && Number(there, "amount", out double had) && Number(there, "maxAmount", out double hadMax))
                {
                    max = Math.Max(max, hadMax);
                    amount = Math.Min(max, amount + had);
                    node.Remove(child);
                }
                else there = child;
                there.Set("name", To);
                there.Set("amount", Text(amount));
                there.Set("maxAmount", Text(max));
            }
            return n;
        }

        /// <summary>TANK { name; stream; want; got; [applied]; flow; flowAt }: a tank being filled of a stream of the node. <paramref name="noFlow"/> — a tank with no flow has no
        /// key of it.</summary>
        static int Tanks(SaveNode filled, double room, bool noFlow)
        {
            var tank = filled.Of("TANK").FirstOrDefault(n => n.Get("name") == From);
            if (tank == null) return 0;
            var there = filled.Of("TANK").FirstOrDefault(n => n.Get("name") == To);
            var into = there ?? tank;
            foreach (string key in new[] { "want", "got", "applied" })
            {
                if (!Number(tank, key, out double v)) continue;
                Number(into, key, out double had);
                into.Set(key, Text(Math.Min(v * ReplacedResource.Share, room) + (there == null ? 0 : had)));
            }
            int.TryParse(tank.Get("flow"), NumberStyles.Integer, Inv, out int flow);
            int.TryParse(there?.Get("flow"), NumberStyles.Integer, Inv, out int flowThere);
            Number(tank, "flowAt", out double at);
            Number(into, "flowAt", out double atThere);
            flow = ReplacedResource.Steps(flow) + flowThere;
            into.Set("flow", flow.ToString(Inv));
            into.Set("flowAt", Text(Math.Max(at, atThere)));
            if (noFlow && flow == 0) into.SetValues(into.Values.Where(v => v.Key != "flow" && v.Key != "flowAt").ToList());
            into.Set("name", To);
            if (there != null) filled.Remove(tank);
            else if (tank.Get("stream") == From) tank.Set("stream", To);
            return 1;
        }

        static bool Number(SaveNode node, string key, out double v)
        {
            if (double.TryParse(node.Get(key), NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v)) return true;
            v = 0;
            return false;
        }

        static string Text(double v) => v.ToString("R", Inv);

        /// <summary>The child nodes «<paramref name="node"/>» whose <paramref name="key"/> is the old resource. <paramref name="same"/>: what else must be equal for a
        /// record of the new resource to take the steps; null — records are not added together. One whose steps do not read stays: its loader says so.</summary>
        static int Records(SaveNode parent, string node, string key, string[] steps, string[] same)
        {
            int done = 0;
            foreach (var record in parent.Of(node).Where(n => n.Get(key) == From).ToList())
            {
                var now = new int[steps.Length];
                if (!steps.Select((s, i) => int.TryParse(record.Get(s), NumberStyles.Integer, Inv, out now[i])).ToList().All(ok => ok)) continue;
                for (int i = 0; i < now.Length; i++) now[i] = ReplacedResource.Steps(now[i]);
                done++;

                var had = new int[steps.Length];
                var there = same == null ? null : parent.Of(node).FirstOrDefault(n => n.Get(key) == To && same.All(s => n.Get(s) == record.Get(s))
                    && steps.Select((s, i) => int.TryParse(n.Get(s), NumberStyles.Integer, Inv, out had[i])).ToList().All(ok => ok));
                if (there != null || now.All(s => s == 0)) parent.Remove(record);
                else record.Set(key, To);
                for (int i = 0; i < steps.Length; i++) (there ?? record).Set(steps[i], ((there != null ? had[i] : 0) + now[i]).ToString(Inv));
            }
            return done;
        }

        /// <summary>A node of «resource = steps» values.</summary>
        static int ByName(SaveNode node)
        {
            var values = node.Values;
            int at = values.FindIndex(v => v.Key == From);
            if (at < 0 || !int.TryParse(values[at].Value, NumberStyles.Integer, Inv, out int old)) return 0;
            int steps = ReplacedResource.Steps(old), there = values.FindIndex(v => v.Key == To);
            if (there >= 0)
            {
                if (!int.TryParse(values[there].Value, NumberStyles.Integer, Inv, out int had)) return 0;
                values[there] = new KeyValuePair<string, string>(To, (had + steps).ToString(Inv));
            }
            else if (steps > 0)
                values[at] = new KeyValuePair<string, string>(To, steps.ToString(Inv));
            if (there >= 0 || steps == 0) values.RemoveAt(at);
            node.SetValues(values);
            return 1;
        }
    }
}
