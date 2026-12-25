using System;
using System.Collections.Generic;
using System.Linq;
using CommNet;
using Homestead.Milestones.Core;
using UnityEngine;

namespace Homestead.Milestones
{
    /// <summary>What a relay of the player does now, before any count (СЗ3, СВЗ-5): the first that fits.</summary>
    internal enum CommShipState
    {
        /// <summary>It counts.</summary>
        Works,
        /// <summary>Not on a closed orbit over the atmosphere, nor standing on a body other than Kerbin.</summary>
        NotInOrbit,
        /// <summary>The game has shut its comms off: no charge, or no one in control.</summary>
        NoPower,
        /// <summary>Its relay antennas are folded.</summary>
        Folded,
        /// <summary>No whole antenna to pass the data through: control goes, data does not (Ф8).</summary>
        Broken,
        /// <summary>It failed to read (KSP.log says how).</summary>
        Unread,
    }

    /// <summary>A ship with a relay antenna.</summary>
    internal sealed class CommShip
    {
        public string Id, Name;
        /// <summary>Index of its body in the scene.</summary>
        public int Body;
        public CommShipState State;
        /// <summary>Its height over the surface now (the mean one of an orbit), m.</summary>
        public double Height;
        /// <summary>Its index among the scene's relays, −1 — it does not count.</summary>
        public int Relay = -1;
    }

    /// <summary>
    /// The network of the game at this moment (todo/comm-milestones-tz.md СВЗ-2) — read only, once at the start of a count, in Unity's thread. The powers are those the
    /// game itself has counted (the range modifier and the stations' one are in them); the places come from the orbits, so ships not loaded are as good as loaded.
    /// </summary>
    internal sealed class CommSnapshot
    {
        public readonly CommScene Scene = new CommScene();
        public readonly List<CommShip> Ships = new List<CommShip>();
        /// <summary>The game's bodies in the scene's order.</summary>
        public readonly List<CelestialBody> Bodies = new List<CelestialBody>();
        /// <summary>Power of the relay the hint of a height is for while a body has none, the range modifier in it; 0 — there is no such part.</summary>
        public double HintPower;

        /// <summary>Ships that failed to read: said once a session.</summary>
        static readonly HashSet<Guid> _failed = new HashSet<Guid>();
        /// <summary>What else was said once a session.</summary>
        static readonly HashSet<string> _said = new HashSet<string>();
        static readonly Dictionary<Guid, (int parts, bool relay)> _hasRelay = new Dictionary<Guid, (int, bool)>();

        /// <summary>Has the game counted its network: after a scene loads or the settings change every ship's power is 0 until it does.</summary>
        public static bool Ready
        {
            get
            {
                if (!CommNetNetwork.Initialized || CommNetNetwork.Instance?.CommNet == null || CommNetNetwork.Instance.CommNet.IsDirty) return false;
                return Homes().Any(h => h.antennaRelay.power > 0);
            }
        }

        static IEnumerable<CommNode> Homes()
        {
            var net = CommNetNetwork.Instance.CommNet;
            for (int i = 0; i < net.Count; i++)
                if (net[i] != null && net[i].isHome) yield return net[i];
        }

        /// <summary>Are the ground stations on (СЗ10): is there a second home to speak of beside the Space Center? The launch sites of Making History stay in the network with
        /// the stations off — with a power of 40 000 of their own, heard from a few tens of km.</summary>
        public bool GroundStations
        {
            get
            {
                double most = Scene.Homes.Max(h => h.Power);
                return Scene.Homes.Count(h => h.Power > most / 100) > 1;
            }
        }

        public CommSnapshot(CommNumbers n)
        {
            var settings = HighLogic.CurrentGame.Parameters.CustomParams<CommNetParams>();
            Scene.Ut = Planetarium.GetUniversalTime();
            ReadBodies(settings);
            Scene.PointPower = AntennaPower(n.PointAntenna) * settings.rangeModifier;
            try
            {
                HintPower = AntennaPower(n.HintAntenna) * settings.rangeModifier;
            }
            catch (InvalidOperationException e)
            {
                Say($"the hint of a height goes without its upper end: {e.Message}");
            }
            var home = Bodies[Scene.HomeBody];
            foreach (var node in Homes())
            {
                if (!(node.antennaRelay.power > 0)) continue;   // a station that hears nothing (the stations' modifier at 0)
                PlaceOf(node, home, out double lat, out double lon, out double alt);
                Scene.Homes.Add(new CommHome { Lat = lat, Lon = lon, Alt = alt, Power = node.antennaRelay.power });
            }
            foreach (var v in FlightGlobals.Vessels)
                try
                {
                    ReadShip(v);
                }
                catch (Exception e)
                {
                    if (v == null) continue;
                    if (_failed.Add(v.id)) Debug.LogWarning($"[Homestead] comms: «{v.vesselName}» not read — left out of the network (logged once): {e}");
                    int body = Bodies.IndexOf(v.mainBody);
                    if (body >= 0) Ships.Add(new CommShip { Id = v.id.ToString("N"), Name = v.vesselName ?? "?", Body = body, State = CommShipState.Unread });
                }
        }

        static void Say(string what)
        {
            if (_said.Add(what)) Debug.LogWarning("[Homestead] comms: " + what);
        }

        /// <summary>
        /// Where a station stands on its body. The game itself reads the place once a scene from the station's position in the world, in single precision (CommNetHome.CreateNode): a ship
        /// at Moho moves the stations by kilometres, one at Nara by a hundred, one at Polaris anywhere at all. The count must not depend on where the player flies: the place is taken
        /// along the objects from the station up to the body, each relative to the next. Not a child of the body (another mod's) — as the game has it now, set anew by the node: the network's
        /// last update is old, and the world's origin moves with the ship.
        /// </summary>
        static void PlaceOf(CommNode node, CelestialBody home, out double lat, out double lon, out double alt)
        {
            var t = node.transform;
            if (t != null && t.IsChildOf(home.transform) && t != home.transform)
            {
                Vector3d at = t.localPosition;
                for (t = t.parent; t != home.transform; t = t.parent)
                {
                    Vector3 scale = t.localScale;
                    at = (QuaternionD)t.localRotation * new Vector3d(at.x * scale.x, at.y * scale.y, at.z * scale.z) + (Vector3d)t.localPosition;
                }
                alt = at.magnitude - home.Radius;
                if (Math.Abs(alt) < 0.02 * home.Radius)
                {
                    lat = Math.Asin(at.y / at.magnitude) * 180 / Math.PI;
                    lon = Math.Atan2(at.z, at.x) * 180 / Math.PI;
                    return;
                }
            }
            Say($"no place of the station «{node.name}» along the objects of {home.name}: the game's own is taken, wrong while the player is far from there");
            node.NetworkPreUpdate();   // not for ships: Kerbalism works in the same call
            home.GetLatLonAlt(node.precisePosition, out lat, out lon, out alt);
        }

        /// <summary>Power of an antenna by its part's name, as the part has it.</summary>
        static double AntennaPower(string part)
        {
            var t = PartLoader.getPartInfoByName(part)?.partPrefab?.FindModuleImplementing<ModuleDataTransmitter>();
            return t != null ? t.antennaPower : throw new InvalidOperationException($"no antenna «{part}» in the game");
        }

        void ReadBodies(CommNetParams settings)
        {
            var all = FlightGlobals.Bodies.Where(b => b != null).ToList();
            int Depth(CelestialBody b)
            {
                int d = 0;
                for (; b.orbit != null && b.referenceBody != null && b.referenceBody != b && d < 20; b = b.referenceBody) d++;
                return d;
            }
            Bodies.AddRange(all.OrderBy(Depth));
            foreach (var b in Bodies)
            {
                bool root = b.orbit == null || b.referenceBody == null || b.referenceBody == b;
                Scene.Bodies.Add(new CommBody
                {
                    Name = b.name, Parent = root ? -1 : Bodies.IndexOf(b.referenceBody), Star = b.isStar, Radius = b.Radius, Mu = b.gravParameter,
                    Occluder = b.Radius * (b.atmosphere ? settings.occlusionMultiplierAtm : settings.occlusionMultiplierVac),
                    // as CelestialBody.CBUpdate: a body that does not turn has the angle 0
                    Period = b.rotates && b.rotationPeriod != 0 ? b.rotationPeriod : 0,
                    Angle0 = b.rotates && b.rotationPeriod != 0 ? b.initialRotation * Math.PI / 180 : 0,
                    Soi = root || b.sphereOfInfluence <= 0 ? double.PositiveInfinity : b.sphereOfInfluence, AtmosphereTop = b.atmosphere ? b.atmosphereDepth : 0,
                    Orbit = root ? null : ElementsOf(b.orbit),
                });
            }
            Scene.HomeBody = Bodies.FindIndex(b => b.isHomeWorld);
        }

        static CommOrbit ElementsOf(Orbit o) =>
            new CommOrbit(o.semiMajorAxis, o.eccentricity, o.inclination * Math.PI / 180, o.LAN * Math.PI / 180, o.argumentOfPeriapsis * Math.PI / 180, o.meanAnomalyAtEpoch, o.epoch);

        void ReadShip(Vessel v)
        {
            // debris, asteroids and flags have no connection in the stock game
            var comm = v == null ? null : v.connection?.Comm;
            if (comm == null || v.vesselType == VesselType.EVA || v.vesselType == VesselType.DeployedScienceController || v.vesselType == VesselType.DroppedPart
                || v.vesselType == VesselType.DeployedGroundPart) return;
            double power = comm.antennaRelay.power;
            if (!(power > 0) && !HasRelay(v)) return;
            int body = Bodies.IndexOf(v.mainBody);
            if (body < 0) return;
            var ship = new CommShip { Id = v.id.ToString("N"), Name = v.GetDisplayName(), Body = body };
            var b = Scene.Bodies[body];
            var relay = new CommRelay { Id = ship.Id, Name = ship.Name, Body = body, Power = power };
            bool placed = false;
            if (v.situation == Vessel.Situations.ORBITING && v.orbit != null && v.orbit.eccentricity < 1 && v.orbit.semiMajorAxis > 0)
            {
                relay.Orbit = ElementsOf(v.orbit);
                placed = relay.Orbit.Periapsis > b.Radius + b.AtmosphereTop;
                ship.Height = relay.Orbit.A - b.Radius;
            }
            else if ((v.situation == Vessel.Situations.LANDED || v.situation == Vessel.Situations.SPLASHED) && body != Scene.HomeBody)
            {
                relay.Lat = v.latitude;
                relay.Lon = v.longitude;
                relay.Alt = v.altitude;
                ship.Height = v.altitude;
                placed = true;
            }
            else ship.Height = v.altitude;
            ship.State = !placed ? CommShipState.NotInOrbit : !v.connection.CanComm ? CommShipState.NoPower : !(power > 0) ? CommShipState.Folded
                : !PassesData(v) ? CommShipState.Broken : CommShipState.Works;
            if (ship.State == CommShipState.Works)
            {
                Scene.Check(relay);
                ship.Relay = Scene.Relays.Count;
                Scene.Relays.Add(relay);
            }
            Ships.Add(ship);
        }

        static bool HasRelay(Vessel v)
        {
            int parts = v.loaded ? v.parts.Count : v.protoVessel?.protoPartSnapshots?.Count ?? 0;
            if (_hasRelay.TryGetValue(v.id, out var c) && c.parts == parts) return c.relay;
            bool relay = v.loaded
                ? v.parts.Any(p => p != null && p.Modules.OfType<ModuleDataTransmitter>().Any(m => m.antennaType == AntennaType.RELAY))
                : v.protoVessel?.protoPartSnapshots?.Any(p => p.partInfo?.partPrefab != null
                    && p.partInfo.partPrefab.Modules.OfType<ModuleDataTransmitter>().Any(m => m.antennaType == AntennaType.RELAY)) == true;
            _hasRelay[v.id] = (parts, relay);
            return relay;
        }

        /// <summary>СЗ3 а: an antenna that is not a built-in one, whole (Kerbalism's failure switches the module off) and unfolded — this one or another.</summary>
        static bool PassesData(Vessel v)
        {
            if (v.loaded)
                return v.parts.Any(p => p != null && p.Modules.OfType<ModuleDataTransmitter>().Any(m => m.antennaType != AntennaType.INTERNAL && m.isEnabled && m.CanComm()));
            foreach (var part in v.protoVessel.protoPartSnapshots)
            {
                var prefab = part.partInfo?.partPrefab;
                if (prefab == null) continue;
                for (int i = 0; i < prefab.Modules.Count; i++)
                {
                    if (!(prefab.Modules[i] is ModuleDataTransmitter t) || t.antennaType == AntennaType.INTERNAL) continue;
                    // the pair «prefab — save» as Kerbalism makes it: by the number, else the first transmitter of the part
                    var saved = i < part.modules.Count && part.modules[i].moduleValues.HasValue("canComm") ? part.modules[i] : part.FindModule("ModuleDataTransmitter");
                    if (saved != null && On(saved, "isEnabled") && On(saved, "canComm")) return true;
                }
            }
            return false;
        }

        static bool On(ProtoPartModuleSnapshot m, string key) =>
            !bool.TryParse(m.moduleValues.GetValue(key), out bool on) || on;

        /// <summary>The snapshot in lines, for the check in the game (T-СЗ4).</summary>
        public IEnumerable<string> Lines()
        {
            string N(double v, string f) => v.ToString(f, System.Globalization.CultureInfo.InvariantCulture);
            yield return $"UT {N(Scene.Ut, "F1")}, simple antenna {N(Scene.PointPower, "G6")}, hint's relay {N(HintPower, "G6")}, home {Scene.Bodies[Scene.HomeBody].Name}, {Scene.Homes.Count} stations";
            foreach (var h in Scene.Homes) yield return $"home {N(h.Lat, "F3")} {N(h.Lon, "F3")} {N(h.Alt, "F0")} m, power {N(h.Power, "G6")}";
            foreach (string l in ShipLines()) yield return l;
            foreach (var b in Scene.Bodies)
                yield return $"body {b.Name} of {(b.Parent < 0 ? "-" : Scene.Bodies[b.Parent].Name)}{(b.Star ? " star" : "")}: R {N(b.Radius, "F0")} mu {N(b.Mu, "G8")} occluder {N(b.Occluder, "F0")} "
                             + $"period {N(b.Period, "F2")} angle {N(b.Angle0 * 180 / Math.PI, "F2")} soi {N(b.Soi, "G6")} air {N(b.AtmosphereTop, "F0")}"
                             + (b.Orbit == null ? "" : $" a {N(b.Orbit.A, "R")} e {N(b.Orbit.E, "F5")} i {N(b.Orbit.I * 180 / Math.PI, "F3")}");
        }

        IEnumerable<string> ShipLines()
        {
            string N(double v, string f) => v.ToString(f, System.Globalization.CultureInfo.InvariantCulture);
            foreach (var s in Ships)
            {
                var r = s.Relay >= 0 ? Scene.Relays[s.Relay] : null;
                yield return $"ship «{s.Name}» at {Scene.Bodies[s.Body].Name}, {N(s.Height / 1000, "F1")} km: {s.State}"
                             + (r == null ? "" : $", power {N(r.Power, "G6")}" + (r.Orbit == null ? $", stands at {N(r.Lat, "F3")} {N(r.Lon, "F3")}"
                                 : $", a {N(r.Orbit.A, "F0")} e {N(r.Orbit.E, "F5")} i {N(r.Orbit.I * 180 / Math.PI, "F3")} lan {N(r.Orbit.Lan * 180 / Math.PI, "F3")} w {N(r.Orbit.Argp * 180 / Math.PI, "F3")} m0 {N(r.Orbit.M0, "F5")} epoch {N(r.Orbit.Epoch, "F1")}"));
            }
        }
    }
}
