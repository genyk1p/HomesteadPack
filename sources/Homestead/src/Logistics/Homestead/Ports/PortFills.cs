using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Acceptance;
using Homestead.Colonies;
using Homestead.Colonies.Core;
using Homestead.Construction;
using Homestead.Ports.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Ports
{
    /// <summary>
    /// The refuelling at fuel ports (ГМ22–ГМ26; todo/freight-tz.md Ф4-3, Ф4-4): where a port works, a ship's order, its clock, how it ends. A port pours once,
    /// what is asked for, from the free stream of the node: a reserve of a guest (the exception 3 of the axiom) that always comes back. It runs by the clock
    /// wherever the player is; what is poured gets into the tanks when the ship is loaded.
    /// </summary>
    internal static class PortFills
    {
        internal static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Port_" + key, args);

        static void Say(string s) => ScreenMessages.PostScreenMessage(s, 10f, ScreenMessageStyle.UPPER_CENTER);

        // ------------------------------------------------------------------ the place and the order

        /// <summary>The node whose stream a port of the ship takes from now (the place a hopper connects at); null — why it does not work here.</summary>
        internal static string Refusal(Vessel v, out string body, out string biome)
        {
            body = v.mainBody.name;
            biome = Homestead_AbstractPartModule.GetVesselBiome(v) ?? "";
            if (Places.IsHomeSurface(v))
                return L("HomeSurface");
            if (biome.StartsWith("Orbit") && biome != "Orbit")
                return L("NotHere") + Messenger.OrbitRefusal(v, biome);
            if (biome.Length == 0 || Routes.Fleets.Registry?.HasEstablishedDepot(body, biome) != true)
                return L("NotHere");
            if (AcceptanceRun.Measuring && AcceptanceRun.Ship == v)
                return L("Measuring");
            return null;
        }

        /// <summary>The refuelling of the ship: the port's own, else any going on aboard (one at a time; two — docked with theirs). Null — none.</summary>
        internal static PortFill Of(Vessel v, uint port = 0)
        {
            var fills = PortScenario.Instance?.Fills;
            if (fills == null || fills.Count == 0 || v == null) return null;
            PortFill any = null;
            foreach (var f in fills)
            {
                if (port != 0 && f.Part == port) return f;
                if (any == null && Has(v, f.Part)) any = f;
            }
            return any;
        }

        static bool Has(Vessel v, uint part)
        {
            if (v == null) return false;
            if (v.loaded)
            {
                foreach (var p in v.parts)
                    if (p != null && p.flightID == part) return true;
            }
            else if (v.protoVessel?.protoPartSnapshots != null)
                foreach (var p in v.protoVessel.protoPartSnapshots)
                    if (p.flightID == part) return true;
            return false;
        }

        static readonly Dictionary<string, Vessel> _ships = new Dictionary<string, Vessel>(StringComparer.Ordinal);

        static Vessel Find(PortFill f)
        {
            if (_ships.TryGetValue(f.Id, out var was) && was != null && Has(was, f.Part)) return was;
            var v = FlightGlobals.Vessels?.FirstOrDefault(x => x != null && Has(x, f.Part));
            if (v != null) _ships[f.Id] = v;
            else _ships.Remove(f.Id);
            return v;
        }

        /// <summary>The order the port's window shows: the ship's own, or a new one of this port, its tanks as they are now (kept by the scenario once something
        /// is poured: <see cref="Refuel"/>).</summary>
        internal static PortFill Order(Part port, PortFill draft)
        {
            var f = Of(port.vessel, port.flightID);
            if (f == null)
            {
                f = draft != null && !draft.Over && draft.Part == port.flightID ? draft : new PortFill { Part = port.flightID };
                Refusal(port.vessel, out f.Body, out f.Biome);
            }
            f.Ship = Localizer.Format("<<1>>", port.vessel.vesselName);
            Look(f, port.vessel);
            return f;
        }

        /// <summary>The ship's open tanks into the order: the resources a hopper carries, no waste (ГМ26); solid fuel and the cabin's nitrogen are the yard's.</summary>
        static void Look(PortFill f, Vessel v)
        {
            var now = new Dictionary<string, KeyValuePair<double, double>>(StringComparer.Ordinal);
            foreach (var p in v.parts)
                foreach (var r in p.Resources)
                {
                    if (!r.flowState || !(r.maxAmount > 0) || r.resourceName.StartsWith("Waste", StringComparison.Ordinal) || YardTanks.ClassOf(r.resourceName) != TankClass.Hopper)
                        continue;
                    now.TryGetValue(r.resourceName, out var was);
                    now[r.resourceName] = new KeyValuePair<double, double>(was.Key + r.amount, was.Value + r.maxAmount);
                }
            foreach (var kv in now)
            {
                if (!f.Ports.TryGetValue(kv.Key, out var t))
                {
                    f.Ports[kv.Key] = t = new PortTank(kv.Key, ResourceClass.RefuelStream(kv.Key, TankClass.Hopper), YardTanks.Density(kv.Key));
                    TankOrders.SetStep(f, t.Tank);
                }
                t.Look(kv.Value.Key, kv.Value.Value);
            }
            foreach (string gone in f.Ports.Keys.Where(k => !now.ContainsKey(k)).ToList())
                if (f.Ports[gone].Done)
                    f.Ports.Remove(gone);
                else
                    f.Ports[gone].Look(0, 0);
        }

        /// <summary>«Заправить» one resource; null — it goes on, else why not.</summary>
        internal static string Refuel(PortFill f, Part port, string resource, double units, int steps)
        {
            if (PortScenario.Instance == null || port?.vessel == null) return L("NotHere");
            string why = Refusal(port.vessel, out string body, out string biome);
            if (why != null) return why;
            if (f.Body != body || f.Biome != biome) return L("NotHere");
            why = TankOrders.Refuel(f, resource, units, steps);
            if (why == null && !PortScenario.Instance.Fills.Contains(f))
            {
                f.Checked = true;
                PortScenario.Instance.Add(f);
            }
            return why;
        }

        // ------------------------------------------------------------------ the clock

        /// <summary>The refuellings last seen with their ship loaded: the player leaves one — he is told it goes on.</summary>
        static readonly HashSet<string> _near = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Since when (unscaled) such a ship is not loaded.</summary>
        static readonly Dictionary<string, float> _leftAt = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>Once, some seconds after the ship is unloaded and the scene has come: a ship switched from is unloaded in the last moments of the old
        /// scene, whose messages go with it.</summary>
        static void SayAway(PortFill f)
        {
            if (!_near.Contains(f.Id)) return;
            if (f.Going)
            {
                if (!_leftAt.TryGetValue(f.Id, out float at))
                {
                    _leftAt[f.Id] = Time.unscaledTime;
                    return;
                }
                if (Time.unscaledTime - at < 3f || Time.timeSinceLevelLoad < 5f) return;
                Say(L("Away"));
            }
            _near.Remove(f.Id);
            _leftAt.Remove(f.Id);
        }

        internal static void Tick(PortScenario sc)
        {
            if (Routes.Fleets.Registry == null) return;   // no depots to tell from a depot gone
            foreach (var f in sc.Fills.ToList())
                try
                {
                    Tick(sc, f);
                }
                catch (Exception e)
                {
                    YardOrders.SayOnce("port " + f.Id + e.Message, $"[Homestead] ports: the refuelling of «{f.Ship}» at {f.Node} not counted (said once): {e}");
                }
        }

        static void Tick(PortScenario sc, PortFill f)
        {
            var depot = TankOrders.DepotOf(f);
            if (depot != null && !f.Checked)
            {
                f.Checked = true;
                TankOrders.Check(f, depot);
            }
            string key = "port " + f.Part;
            var v = Find(f);
            if (v == null)
            {
                // wrecked, recovered, in a route, joined the colony — or for a moment neither loaded nor a snapshot (Brigades.Gone)
                if (Brigades.Ready() && Brigades.GoneKey(key))
                {
                    TankOrders.EndReserves(f);
                    sc.Remove(f);
                    _near.Remove(f.Id);
                    Debug.Log($"[Homestead] ports: «{f.Ship}» is gone from {f.Node} — its refuelling ended");
                }
                else if (depot != null) TankOrders.Gather(f, depot);
                return;
            }
            Brigades.SeenKey(key);
            if (depot == null)
            {
                if (f.Tanks.Values.Any(t => t.Stock.Flow > 0))
                    Debug.LogError($"[Homestead] ports: no depot {f.Node} now — the refuelling of «{f.Ship}» ended");
                Stop(f);
            }
            else TankOrders.Gather(f, depot);
            if (!v.loaded)
            {
                SayAway(f);
                return;
            }
            _near.Add(f.Id);
            _leftAt.Remove(f.Id);
            f.Ship = Localizer.Format("<<1>>", v.vesselName);
            Look(f, v);
            Apply(f, v);
            if (depot != null) TankOrders.Gather(f, depot);   // full before its time: the reserve comes back now
            if (!v.packed && f.Going)
            {
                string biome = Homestead_AbstractPartModule.GetVesselBiome(v);
                bool onGround = v.situation == Vessel.Situations.LANDED || v.situation == Vessel.Situations.SPLASHED || v.situation == Vessel.Situations.PRELAUNCH;
                f.Away = HopperPlace.Left(f.Biome, v.mainBody.name != f.Body, biome, onGround, v.radarAltitude) ? f.Away + 1 : 0;
                if (f.Away >= 2)
                {
                    Stop(f);
                    Say(L("Left"));
                    Debug.Log($"[Homestead] ports: «{f.Ship}» left {f.Node} (now {v.mainBody.name}:{biome}, {v.situation}, {v.radarAltitude:F0} m over the ground) — its refuelling ended");
                }
            }
            if (f.Done)
            {
                sc.Remove(f);
                _near.Remove(f.Id);
                Debug.Log($"[Homestead] ports: the refuelling of «{f.Ship}» at {f.Node} is over: " + string.Join(", ", f.Ports.Values.Where(t => t.Applied > 0)
                    .Select(t => $"{t.Tank.Resource} {t.Applied:0.###}").ToArray()));
            }
        }

        /// <summary>The refuelling stops: what is poured by now stays (in the tanks once the ship is loaded), the reserves go back.</summary>
        internal static void Stop(PortFill f)
        {
            var depot = TankOrders.DepotOf(f);
            if (depot != null)
                foreach (var t in f.Tanks.Values.Where(t => t.Stock.Flow > 0))
                {
                    if (!t.Refuelling) continue;
                    double days = t.Stock.FlowUT >= 0 ? Math.Max(0, YardOrders.Now - t.Stock.FlowUT) / YardOrders.DaySeconds : 0;
                    t.Stock.Got = YardStockRules.Gather(t.Stock.Got, t.Stock.Need, t.Stock.Flow, t.Stock.PerStep, days);
                    t.Stock.FlowUT = YardOrders.Now;
                }
            TankOrders.EndReserves(f);
            foreach (var t in f.Tanks.Values)
                t.Stock.Need = t.Stock.Got;
        }

        /// <summary>The warp above which Kerbalism takes what comes into a loaded ship's tanks past its own books for an error and stops the warp
        /// (ResourceInfo.Sync, «incoherent behavior at high warp speed»).</summary>
        const float CoherentWarp = 1000f;

        /// <summary>What is poured and waits, into the open tanks of the ship (its docked neighbours' too). Not on a warp above <see cref="CoherentWarp"/>, nor on
        /// the way to one: it waits as for a ship away, the clock and the window go on.</summary>
        static void Apply(PortFill f, Vessel v)
        {
            var warp = TimeWarp.fetch;
            if (TimeWarp.CurrentRate > CoherentWarp || warp != null && TimeWarp.WarpMode == TimeWarp.Modes.HIGH && warp.warpRates[TimeWarp.CurrentRateIndex] > CoherentWarp)
                return;
            foreach (var t in f.Ports.Values)
            {
                double pending = t.Pending;
                if (!(pending > PortTank.Small)) continue;
                AcceptanceRun.Touched(v);
                double took = -v.rootPart.RequestResource(PartResourceLibrary.Instance.GetDefinition(t.Tank.Resource).id, -pending, ResourceFlowMode.ALL_VESSEL);
                if (t.Took(took))
                    Debug.Log($"[Homestead] ports: «{f.Ship}»: the tanks of {t.Tank.Resource} are full — {t.Applied:0.###} poured");
            }
        }

        /// <summary>The ship leaves the game for its route (Routes/Fleets.Leave): its refuelling ends, what waits is lost with it.</summary>
        internal static void End(Vessel v)
        {
            for (var f = Of(v); f != null; f = Of(v))
            {
                Stop(f);
                PortScenario.Instance.Remove(f);
                Debug.Log($"[Homestead] ports: «{f.Ship}» leaves {f.Node} for its route — its refuelling ended");
            }
        }

        /// <summary>Steps a day of the stream the ships filling at the node hold (Valve/DebtValve: who takes it).</summary>
        internal static int HeldAt(string body, string biome, string stream) =>
            PortScenario.Instance?.Fills.Where(f => f.Body == body && f.Biome == biome).Sum(f => TankOrders.Reserved(f).TryGetValue(stream, out int n) ? n : 0) ?? 0;

        // ------------------------------------------------------------------ texts

        /// <summary>«4,2 т из 12 т, ещё 2,4 сут» of what goes on; "" — nothing.</summary>
        internal static string StatusText(PortFill f)
        {
            if (f == null || !f.Going) return "";
            double got = 0, want = 0, days = 0;
            foreach (var t in f.Ports.Values.Where(t => t.Tank.Stock.Need > 0))
            {
                got += t.Tank.Stock.Got * t.Tank.DensityT;
                want += t.Tank.Stock.Need * t.Tank.DensityT;
                double d = YardStockRules.DaysLeft(t.Tank.Stock);
                if (!double.IsInfinity(d)) days = Math.Max(days, d);
            }
            return L("Status", Units.Tonnes(got * 1000), Units.Tonnes(want * 1000), Jobs.Days(days));
        }

        static string Stream(PortFill f, string stream)
        {
            var s = TankOrders.DepotOf(f)?.GetResources()?.FirstOrDefault(x => x.ResourceName == stream);
            return s == null ? "none" : $"{s.Available} free of {s.Incoming}";
        }

        /// <summary>Test (MCP): every refuelling as it is.</summary>
        public static string McpState() => string.Join("\n", (PortScenario.Instance?.Fills ?? new List<PortFill>()).Select(f =>
            $"«{f.Ship}» part {f.Part} at {f.Node}, away {f.Away}: " + string.Join("; ", f.Ports.Values.Select(t =>
                $"{t.Tank.Resource} got {t.Tank.Stock.Got:0.####} of {t.Tank.Stock.Need:0.####}, applied {t.Applied:0.####}, flow {t.Tank.Stock.Flow} (the stream has {Stream(f, t.Tank.Stream)}), tanks {t.Amount:0.###}/{t.Max:0.###}").ToArray())).ToArray());
    }
}
