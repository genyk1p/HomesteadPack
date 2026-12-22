using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Acceptance.Core;

namespace Homestead.Acceptance
{
    /// <summary>
    /// ПМ9: the way back of a measurement, as levels: what every tank of the ship must hold once it is over. Taken at any moment of
    /// it, kept in the save (MEASURE of AcceptanceScenario) — a game saved in the middle of a measurement is put right when it is
    /// loaded, whatever the switch says. Written twice it is the same.
    /// </summary>
    internal sealed class RollbackRecord
    {
        internal sealed class Item
        {
            public string Resource;
            /// <summary>A swapped resource holds <see cref="Total"/> after; a watched one no more than it.</summary>
            public bool Exact;
            public double Total;
            public readonly List<TankRecord> Tanks = new List<TankRecord>();
        }

        public Guid Vessel;
        public string Name = "";
        public readonly List<Item> Items = new List<Item>();

        /// <summary>The levels of one resource's tanks, given what they hold now; null — leave them.</summary>
        static double[] Levels(Item item, double now) =>
            item.Exact || now > item.Total + 1e-9 * Math.Max(1, item.Total) ? ResourceLedger.Spread(item.Tanks, item.Total) : null;

        struct Slot
        {
            public double Now;
            public Action<double> Write;
        }

        /// <summary>Writes the levels into the live parts of <paramref name="parts"/> (the ship's, and what came off it); the
        /// number of tanks found.</summary>
        internal int ApplyLive(IEnumerable<Part> parts)
        {
            var byId = new Dictionary<uint, Part>();
            foreach (var p in parts)
                if (p != null) byId[p.persistentId] = p;
            return Apply((id, resource) =>
            {
                var r = byId.TryGetValue(id, out var p) ? p.Resources.Get(resource) : null;
                return r == null ? default(Slot) : new Slot { Now = r.amount, Write = v => r.amount = Math.Min(v, r.maxAmount) };
            });
        }

        /// <summary>The same into the snapshots of unloaded vessels.</summary>
        internal int ApplyProto(IEnumerable<ProtoVessel> vessels)
        {
            var byId = new Dictionary<uint, ProtoPartSnapshot>();
            foreach (var pv in vessels)
                if (pv != null)
                    foreach (var p in pv.protoPartSnapshots) byId[p.persistentId] = p;
            return Apply((id, resource) =>
            {
                var r = byId.TryGetValue(id, out var p) ? p.resources.FirstOrDefault(x => x.resourceName == resource) : null;
                return r == null ? default(Slot) : new Slot { Now = r.amount, Write = v => r.amount = Math.Min(v, r.maxAmount) };
            });
        }

        int Apply(Func<uint, string, Slot> find)
        {
            int found = 0;
            foreach (var item in Items)
            {
                var slots = item.Tanks.Select(t => find(t.Part, item.Resource)).ToList();
                double now = 0;
                for (int i = 0; i < slots.Count; i++)
                    if (slots[i].Write != null && !item.Tanks[i].Closed) now += slots[i].Now;
                found += slots.Count(s => s.Write != null);
                // a closed tank: nothing aboard may move it, so a pumping begun before the measurement did — its own level again
                for (int i = 0; i < slots.Count; i++)
                    if (item.Tanks[i].Closed) slots[i].Write?.Invoke(item.Tanks[i].Level);
                var levels = Levels(item, now);
                if (levels == null) continue;
                for (int i = 0; i < slots.Count; i++)
                    if (!item.Tanks[i].Closed) slots[i].Write?.Invoke(levels[i]);
            }
            return found;
        }

        // ------------------------------------------------------------------ the save

        internal void Save(ConfigNode node)
        {
            node.AddValue("vessel", Vessel.ToString());
            node.AddValue("name", Name);
            foreach (var item in Items)
            {
                var n = node.AddNode("RESOURCE");
                n.AddValue("name", item.Resource);
                n.AddValue("exact", item.Exact);
                n.AddValue("total", Text(item.Total));
                foreach (var t in item.Tanks)
                    n.AddValue("tank", $"{t.Part} {Text(t.Level)} {Text(t.Room)} {(t.Closed ? 1 : 0)}");
            }
        }

        static string Text(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        static double Number(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        internal static RollbackRecord Load(ConfigNode node)
        {
            var r = new RollbackRecord { Vessel = new Guid(node.GetValue("vessel")), Name = node.GetValue("name") ?? "" };
            foreach (var n in node.GetNodes("RESOURCE"))
            {
                var item = new Item { Resource = n.GetValue("name"), Exact = bool.Parse(n.GetValue("exact")), Total = Number(n.GetValue("total")) };
                foreach (var line in n.GetValues("tank"))
                {
                    var f = line.Split(' ');
                    item.Tanks.Add(new TankRecord
                    {
                        Part = uint.Parse(f[0], CultureInfo.InvariantCulture), Level = Number(f[1]), Room = Number(f[2]), Closed = f[3] == "1",
                    });
                }
                r.Items.Add(item);
            }
            return r;
        }
    }
}
