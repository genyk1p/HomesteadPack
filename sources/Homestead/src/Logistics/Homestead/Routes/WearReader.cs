using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Routes.Core;
using Homestead.Service;
using Homestead.Service.Core;
using Homestead.Ships;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// Reads the wear of a loaded ship's nodes for its sample (SampleWear; todo/freight-tz.md Ф3-1) — the nodes the table of maintenance knows, their wear by the
    /// same code as the maintenance window (ShipCopies.Shares) — and, at the scoring, the nodes and copies its service is counted from (RouteService).
    /// </summary>
    internal sealed class WearReader
    {
        /// <summary>Between two looks: seconds of the game's time, and of the clock's.</summary>
        const double EveryUT = 10, EveryS = 1;

        sealed class Item
        {
            public Part Part;
            public PartModule Module;
            public ServiceNode Info;
            public FlightRepair.Nodes Fields;
            public bool Measured, Beam;
        }

        readonly List<Item> _items = new List<Item>();
        Vessel _vessel;
        int _parts = -1;
        bool _anyMeasured;
        double _lookUT = double.NaN;
        float _lookAt = float.MinValue;

        void Cache(Vessel v)
        {
            if (_vessel == v && _parts == v.parts.Count)
                return;
            _vessel = v;
            _parts = v.parts.Count;
            _items.Clear();
            foreach (var p in v.parts)
                foreach (var m in LiveNode.Modules(p))
                    _items.Add(new Item { Part = p, Module = m.Module, Info = m.Info, Fields = m.Fields, Beam = ShipCopies.IsBeam(m.Module.moduleName), Measured = Measured(p, m) });
            _anyMeasured = _items.Any(i => i.Measured);
        }

        /// <summary>Its wear is measured; else it goes by the calendar: a failure node of Kerbalism without rated ignitions or burn time.</summary>
        static bool Measured(Part p, LiveNode.NodeModule m) =>
            m.Info.Battery || m.Module.moduleName != ShipCopies.ReliabilityModule || ShipCopies.HasLife(p.partInfo, m.Info.Type);

        /// <summary>A look, when it is time — on rails only if the ship has a node to wear out; <paramref name="must"/> — now: at a connection, the scoring,
        /// before a maintenance, the first after a load.</summary>
        public void Feed(Vessel v, SampleFlight s, bool must)
        {
            if (!s.Recording || v == null || !v.loaded)
                return;
            double now = Planetarium.GetUniversalTime();
            if (!must && _parts >= 0)
            {
                if (Math.Abs(now - _lookUT) < EveryUT || Time.unscaledTime - _lookAt < EveryS)
                    return;
                if (v.packed && !_anyMeasured)
                    return;
            }
            // just loaded: a module not started yet may show no wear at all (BatteryAging's), and the next look would count all it has
            foreach (var p in v.parts)
                if (!p.started)
                    return;
            Cache(v);
            _lookUT = now;
            _lookAt = Time.unscaledTime;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var n = _items[i];
                if (n.Module == null || n.Part == null)
                    continue;
                try
                {
                    Look(n, s);
                }
                catch (Exception e)
                {
                    ServiceData.SayOnce("sample wear " + n.Part.partInfo?.name + n.Info.Type, $"{n.Part.partInfo?.name}: its {n.Info.Type} did not read for a route's sample — " +
                                        $"its wear is not counted (said once a part and node): {e}", true);
                    _items.RemoveAt(i);
                }
            }
            s.Wear.Started = true;
        }

        static void Look(Item n, SampleFlight s)
        {
            uint id = n.Part.persistentId;
            if (n.Info.Battery)
            {
                if (n.Module.isEnabled)   // off: no charge to hold
                    s.Wear.Look(id, n.Info.Type, s.Leg, 0, 0, ServiceData.BatteryWear(n.Module), false);
                return;
            }
            bool critical = n.Fields != null && n.Fields.Bool(n.Module, n.Fields.Broken) && n.Fields.Bool(n.Module, n.Fields.Critical);
            if (!n.Measured)
            {
                // all that a sample can tell of a node of the calendar: that it failed; once seen failed — that it was mended, too
                if (critical || s.Wear.Of(id, n.Info.Type) != null)
                    s.Wear.Look(id, n.Info.Type, s.Leg, 0, 0, 0, critical);
                return;
            }
            // the other modules' values only for a beam generator: the «quality» of its failure node counts in its life (as LiveNode)
            var others = n.Beam ? n.Part.Modules.Cast<PartModule>().Where(x => x != null).Select(ShipCopies.LiveValues).ToArray() : new ConfigNode[0];
            var w = ShipCopies.Shares(n.Part.partInfo, ShipCopies.LiveValues(n.Module), others);
            s.Wear.Look(id, n.Info.Type, s.Leg, w.Ignitions, w.Time, w.Other, critical);
        }

        // ------------------------------------------------------------ the scoring

        /// <summary>The nodes of the ship for the service of its flights. A node that does not read is left out, said in KSP.log.</summary>
        public static List<RouteNode> Nodes(Vessel v, SampleFlight s)
        {
            var list = new List<RouteNode>();
            foreach (var p in v.parts)
                foreach (var m in LiveNode.Modules(p))
                    try
                    {
                        if (m.Info.Battery && !m.Module.isEnabled)
                            continue;
                        bool measured = Measured(p, m);
                        list.Add(new RouteNode
                        {
                            Part = p.persistentId, Engine = m.Module.moduleName == ShipCopies.EngineFailuresModule, Measured = measured, Battery = m.Info.Battery,
                            MassT = ServiceData.Need(p, m.Info, 1).WorkT, Wear = s.Wear.Of(p.persistentId, m.Info.Type),
                            MtbfDays = measured || m.Fields?.Mtbf == null ? 0 : m.Fields.Double(m.Module, m.Fields.Mtbf) / Fleets.DaySeconds,
                        });
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] routes: {v.vesselName}: the {m.Info.Type} of {p.partInfo?.name} is left out of the service of its flights: {e}");
                    }
            return list;
        }
    }
}
