using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Passengers.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// Difficulty setting of passenger routes (П12): where a vessel stands to be «at the terminal» of a ground node — on the pad or
    /// table itself, or within 2.5 km of it (the default; the player's save kerbalizm chose «on the pad», P12).
    /// </summary>
    public class PassengerOptions : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_LandOnPad", toolTip = "#LOC_Homestead_Set_LandOnPad_Tip", autoPersistance = true)]
        public bool LandOnPad = false;

        /// <summary>The settings of the current game (null — no game); MCP tests flip LandOnPad through it.</summary>
        public static PassengerOptions Current => HighLogic.CurrentGame?.Parameters?.CustomParams<PassengerOptions>();

        public static bool OnPadOnly => Current?.LandOnPad ?? false;

        public override string Section => "HomesteadColonies";   // «Homestead: колонии» — the third group (at most three a section)
        public override string DisplaySection => "#LOC_Homestead_Set_Colonies";
        public override string Title => Localizer.Format("#LOC_Homestead_Set_PassengersTitle");
        public override int SectionOrder => 3;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        public override bool HasPresets => false;
    }

    /// <summary>
    /// Passenger terminals, landing pads, guests of the nodes, flights and breakdowns of passengers (Б15, Б13, Б12, Б11): SCENARIO
    /// PassengersScenario { TERMINAL {…} PAD {…} GUEST {…} TRIP {…} BREAKDOWN {…} }. A guest's booking (bed and life support) is in the depot's streams, saved by the depot; the GUEST records say
    /// whose it is, and the check at load (Guests.CheckAll, 2.9) drops a record that no longer holds together with its booking. A terminal is
    /// a WOLF module deployed into its node for good (Homestead_ConverterModule.ConnectToDepot registers it, <see cref="Terminals"/>);
    /// a pad is a kit deployed at a ground node (<see cref="Homestead_PadKitModule"/>). F and Q are the node's numbers; a flight
    /// (TRIP, Trips) holds the bed of each passenger at one node (in the depot's streams too) and its departure node's Q until it
    /// arrives.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION,
        GameScenes.EDITOR)]
    public class PassengersScenario : ScenarioModule
    {
        public static PassengersScenario Instance { get; private set; }

        internal readonly List<NodeTerminal> TerminalList = new List<NodeTerminal>();
        internal readonly List<Pad> PadList = new List<Pad>();
        internal readonly List<Guest> GuestList = new List<Guest>();
        /// <summary>The breakdowns of passengers of samples on their way to B (порция 5-3, Б11; Breakdowns.Postfix).</summary>
        internal readonly BreakdownLog Breakdowns = new BreakdownLog();
        /// <summary>The storms of the passenger samples on their way to B, by vessel (этап 8.4, И7; Radiation/SampleStorms): set
        /// at A, read and dropped at B.</summary>
        internal readonly Dictionary<Guid, Homestead.Radiation.Core.StormTally> Storms = new Dictionary<Guid, Homestead.Radiation.Core.StormTally>();
        /// <summary>The flights of passenger routes under way (порция 5-4, Trips).</summary>
        internal readonly List<Trip> TripList = new List<Trip>();
        /// <summary>The tickets to a final node, and the notes of broken ones (порция 5-6, Tickets).</summary>
        internal readonly List<Ticket> TicketList = new List<Ticket>();
        /// <summary>The records were checked against the roster and the nodes (Start): the flights and tickets may move only
        /// then (Tickets.Tick, Tickets.CatchUp).</summary>
        internal bool Checked;

        /// <summary>TERMINAL / PAD / GUEST / TRIP / TICKET / BREAKDOWN / STORM nodes of the save that did not read: kept as they are and written back, so a fix of the save
        /// (or of this code) finds them — a terminal is money the player paid.</summary>
        readonly List<ConfigNode> _unread = new List<ConfigNode>();

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
            GameEvents.onKerbalStatusChange.Add(OnKerbalStatusChange);
            GameEvents.onKerbalRemoved.Add(OnKerbalRemoved);
            GameEvents.onKerbalTypeChange.Add(OnKerbalTypeChange);
            GameEvents.onPartDeCoupleNewVesselComplete.Add(OnVesselSplit);
            GameEvents.onVesselsUndocking.Add(OnVesselSplit);
        }

        /// <summary>A decoupler or an undocking made a new vessel: a sample's storms go with the part that records it (И7).</summary>
        void OnVesselSplit(Vessel from, Vessel to)
        {
            try
            {
                Homestead.Radiation.SampleStorms.OnSplit(from, to);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the storms of a sample not moved at a split of {from?.vesselName}: {e}");
            }
        }

        void Start()
        {
            // the depots are loaded by now (Homestead_ScenarioModule.OnLoad): the guests' records against the roster and the nodes
            try
            {
                Guests.CheckAll();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the check of the guests failed: {e}");
            }
            try
            {
                Trips.CheckAll();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the check of the flights failed: {e}");
            }
            try
            {
                Tickets.CheckAll();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the check of the tickets failed: {e}");
            }
            Checked = true;
            try
            {
                // a breakdown matters only to a sample on its way: the kerbals gone and a century back are of none
                var roster = HighLogic.CurrentGame?.CrewRoster;
                double century = Planetarium.GetUniversalTime() - 100.0 * KSPUtil.dateTimeFormatter.Year;   // int × 100 overflows an Earth year
                int dropped = roster == null ? 0 : Breakdowns.Prune(century, n => roster[n] != null);
                if (dropped > 0)
                    Debug.Log($"[Homestead] passengers: {dropped} old breakdown(s) of passengers dropped");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the breakdowns of passengers not pruned: {e}");
            }
            try
            {
                // the storms of a sample matter until B: a vessel gone, or not carrying a sample's passengers to B any more, has none.
                // Only in scenes with vessels: the editor has none (every tally would look gone)
                if (!HighLogic.LoadedSceneHasPlanetarium)
                    throw new OperationCanceledException();
                var gone = Storms.Keys.Where(id => !Homestead.Radiation.SampleStorms.OnTheWay(FlightGlobals.FindVessel(id))).ToList();
                foreach (var id in gone)
                    Storms.Remove(id);
                if (gone.Count > 0)
                    Debug.Log($"[Homestead] passengers: the storms of {gone.Count} sample(s) no longer on the way dropped");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the storms of the samples not pruned: {e}");
            }
        }

        float _tripsCheckedAt;

        /// <summary>The flights that have arrived and the tickets' departures that are due (once a second of real time, in every
        /// scene of the scenario: Tickets.Tick).</summary>
        void Update()
        {
            if ((TripList.Count == 0 && TicketList.Count == 0) || Time.realtimeSinceStartup - _tripsCheckedAt < 1f)
                return;
            _tripsCheckedAt = Time.realtimeSinceStartup;
            try
            {
                Tickets.Tick(Finance.FinanceScenario.Now());
            }
            catch (Exception e)
            {
                if (_tickFailed != e.Message)
                {
                    // once a kind in the log, once a game on the screen: the flights wait while it fails
                    if (_tickFailed == null)
                        try
                        {
                            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_TICKS_FAILED"));
                        }
                        catch (Exception)
                        {
                            // the log has it
                        }
                    _tickFailed = e.Message;
                    Debug.LogError($"[Homestead] passengers: the flights and tickets not moved on (logged once a kind): {e}");
                }
            }
        }

        string _tickFailed;

        void OnDestroy()
        {
            GameEvents.onKerbalStatusChange.Remove(OnKerbalStatusChange);
            GameEvents.onKerbalRemoved.Remove(OnKerbalRemoved);
            GameEvents.onKerbalTypeChange.Remove(OnKerbalTypeChange);
            GameEvents.onPartDeCoupleNewVesselComplete.Remove(OnVesselSplit);
            GameEvents.onVesselsUndocking.Remove(OnVesselSplit);
            if (Instance == this) Instance = null;
        }

        /// <summary>A guest who dies or goes missing (retirement — CrewBook.RetireDue makes him Dead — or another mod) leaves the
        /// node's roster with his booking.</summary>
        void OnKerbalStatusChange(ProtoCrewMember k, ProtoCrewMember.RosterStatus from, ProtoCrewMember.RosterStatus to)
        {
            if (to != ProtoCrewMember.RosterStatus.Dead && to != ProtoCrewMember.RosterStatus.Missing)
                return;
            try
            {
                Guests.Gone(k, to.ToString());
                Trips.Gone(k, to.ToString());
                Tickets.Gone(k, to.ToString());
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the guest {k?.name} became {to}, his record not dropped: {e}");
            }
        }

        /// <summary>A guest fired in the Astronaut Complex (KerbalRoster.SackAvailable makes him an applicant) or made a tourist
        /// leaves the node's roster with his booking: only crew are guests.</summary>
        void OnKerbalTypeChange(ProtoCrewMember k, ProtoCrewMember.KerbalType from, ProtoCrewMember.KerbalType to)
        {
            if (to == ProtoCrewMember.KerbalType.Crew)
                return;
            try
            {
                Guests.Gone(k, $"now {to}");
                Trips.Gone(k, $"now {to}");
                Tickets.Gone(k, $"now {to}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the guest {k?.name} became {to}, his record not dropped: {e}");
            }
        }

        /// <summary>A guest removed from the roster (another mod) leaves the node's roster with his booking.</summary>
        void OnKerbalRemoved(ProtoCrewMember k)
        {
            try
            {
                Guests.Gone(k, "removed from the roster");
                Trips.Gone(k, "removed from the roster");
                Tickets.Gone(k, "removed from the roster");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the guest {k?.name} removed from the roster, his record not dropped: {e}");
            }
        }

        static string D(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        static double P(ConfigNode n, string key, List<string> errors)
        {
            if (double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                return v;
            errors.Add(key);
            return double.NaN;
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            TerminalList.Clear();
            PadList.Clear();
            GuestList.Clear();
            Breakdowns.Entries.Clear();
            Storms.Clear();
            TripList.Clear();
            TicketList.Clear();
            _unread.Clear();
            foreach (var n in node.GetNodes("TERMINAL"))
            {
                var errors = new List<string>();
                var t = new NodeTerminal
                {
                    Body = n.GetValue("body"),
                    Biome = n.GetValue("biome"),
                    Key = n.GetValue("key") ?? "",
                    DeployedUT = n.HasValue("deployedUT") ? P(n, "deployedUT", errors) : 0,
                };
                int.TryParse(n.GetValue("seats"), NumberStyles.Integer, CultureInfo.InvariantCulture, out t.Seats);
                int.TryParse(n.GetValue("inFlight"), NumberStyles.Integer, CultureInfo.InvariantCulture, out t.InFlight);
                if (string.IsNullOrEmpty(t.Body) || string.IsNullOrEmpty(t.Biome) || t.Seats <= 0 || t.InFlight <= 0 || errors.Count > 0)
                {
                    // not in the node's numbers, but kept in the save as it is (written back by OnSave)
                    Debug.LogError($"[Homestead] passengers: a TERMINAL in the save is broken (body {t.Body}, biome {t.Biome}, " +
                                   $"key {t.Key}, seats {n.GetValue("seats")}, inFlight {n.GetValue("inFlight")}) — not counted, kept as it is:\n{n}");
                    _unread.Add(n.CreateCopy());
                    continue;
                }
                TerminalList.Add(t);
            }
            foreach (var n in node.GetNodes("GUEST"))
            {
                var errors = new List<string>();
                var g = new Guest
                {
                    Name = n.GetValue("name"),
                    Body = n.GetValue("body"),
                    Biome = n.GetValue("biome"),
                    SinceUT = P(n, "sinceUT", errors),
                    RestSinceUT = P(n, "restSinceUT", errors),
                    Health = n.GetNode("KERBALISM")?.CreateCopy(),
                };
                if (n.HasValue("restHeldUT")) g.RestHeldUT = P(n, "restHeldUT", errors);
                if (string.IsNullOrEmpty(g.Name) || string.IsNullOrEmpty(g.Body) || string.IsNullOrEmpty(g.Biome) || errors.Count > 0)
                {
                    // its booking stays in the depot: kept as it is, so a fix of the save finds whose it is
                    Debug.LogError($"[Homestead] passengers: a GUEST in the save is broken ({string.Join(", ", errors)}) — not a guest, kept as it is:\n{n}");
                    _unread.Add(n.CreateCopy());
                    continue;
                }
                GuestList.Add(g);
            }
            foreach (var n in node.GetNodes("PAD"))
            {
                var errors = new List<string>();
                var p = new Pad
                {
                    Body = n.GetValue("body"),
                    Biome = n.GetValue("biome"),
                    Latitude = P(n, "lat", errors),
                    Longitude = P(n, "lon", errors),
                    DeployedUT = n.HasValue("deployedUT") ? P(n, "deployedUT", errors) : 0,
                };
                if (string.IsNullOrEmpty(p.Body) || string.IsNullOrEmpty(p.Biome) || errors.Count > 0)
                {
                    Debug.LogError($"[Homestead] passengers: a PAD in the save is broken ({string.Join(", ", errors)}) — not counted, kept as it is:\n{n}");
                    _unread.Add(n.CreateCopy());
                    continue;
                }
                PadList.Add(p);
            }
            foreach (var n in node.GetNodes("TRIP"))
            {
                var errors = new List<string>();
                var trip = new Trip
                {
                    Id = n.GetValue("id"),
                    FromBody = n.GetValue("fromBody"), FromBiome = n.GetValue("fromBiome"),
                    ToBody = n.GetValue("toBody"), ToBiome = n.GetValue("toBiome"),
                    HeldBody = n.GetValue("heldBody"), HeldBiome = n.GetValue("heldBiome"),
                    DepartUT = P(n, "departUT", errors), ArriveUT = P(n, "arriveUT", errors),
                };
                foreach (var k in n.GetNodes("KERBAL"))
                {
                    string name = k.GetValue("name");
                    if (string.IsNullOrEmpty(name))
                    {
                        errors.Add("KERBAL name");
                        continue;
                    }
                    trip.Kerbals.Add(name);
                    var health = k.GetNode("KERBALISM");
                    if (health != null)
                        trip.Health[name] = health.CreateCopy();
                }
                if (string.IsNullOrEmpty(trip.Id) || string.IsNullOrEmpty(trip.FromBody) || string.IsNullOrEmpty(trip.FromBiome)
                    || string.IsNullOrEmpty(trip.ToBody) || string.IsNullOrEmpty(trip.ToBiome) || string.IsNullOrEmpty(trip.HeldBody)
                    || string.IsNullOrEmpty(trip.HeldBiome) || trip.Kerbals.Count == 0 || errors.Count > 0)
                {
                    // its kerbals stay on assignment and its beds booked: kept as it is, so a fix of the save finds whose they are
                    Debug.LogError($"[Homestead] passengers: a TRIP in the save is broken ({string.Join(", ", errors)}) — not flying, kept as it is:\n{n}");
                    _unread.Add(n.CreateCopy());
                    continue;
                }
                TripList.Add(trip);
            }
            foreach (var n in node.GetNodes("TICKET"))
            {
                var errors = new List<string>();
                var ticket = new Ticket
                {
                    Id = n.GetValue("id"),
                    Kerbal = n.GetValue("kerbal"),
                    BoughtUT = P(n, "boughtUT", errors),
                };
                if (!bool.TryParse(n.GetValue("broken"), out ticket.Broken))
                    errors.Add("broken");
                if (ticket.Broken)
                {
                    ticket.BrokenBody = n.GetValue("brokenBody");
                    ticket.BrokenBiome = n.GetValue("brokenBiome");
                    ticket.BrokenWhy = n.GetValue("brokenWhy") ?? "";
                    ticket.BrokenUT = n.HasValue("brokenUT") ? P(n, "brokenUT", errors) : 0;
                }
                foreach (var l in n.GetNodes("LEG"))
                {
                    var leg = new TicketLeg
                    {
                        FromBody = l.GetValue("fromBody"), FromBiome = l.GetValue("fromBiome"),
                        ToBody = l.GetValue("toBody"), ToBiome = l.GetValue("toBiome"),
                        SlotUT = P(l, "slotUT", errors), Days = P(l, "days", errors),
                    };
                    // a slot never due would hold its beds for ever without a word
                    if (double.IsInfinity(leg.SlotUT) || double.IsNaN(leg.SlotUT) || double.IsInfinity(leg.Days) || double.IsNaN(leg.Days))
                        errors.Add("LEG slotUT/days not finite");
                    if (!bool.TryParse(l.GetValue("departed"), out leg.Departed) | !bool.TryParse(l.GetValue("held"), out leg.Held))
                        errors.Add("LEG departed/held");
                    if (string.IsNullOrEmpty(leg.FromBody) || string.IsNullOrEmpty(leg.FromBiome) || string.IsNullOrEmpty(leg.ToBody)
                        || string.IsNullOrEmpty(leg.ToBiome))
                        errors.Add("LEG nodes");
                    ticket.Legs.Add(leg);
                }
                if (string.IsNullOrEmpty(ticket.Id) || string.IsNullOrEmpty(ticket.Kerbal) || ticket.Legs.Count == 0 || errors.Count > 0)
                {
                    // its beds stay booked: kept as it is, so a fix of the save finds whose they are
                    Debug.LogError($"[Homestead] passengers: a TICKET in the save is broken ({string.Join(", ", errors)}) — not flying, kept as it is:\n{n}");
                    _unread.Add(n.CreateCopy());
                    continue;
                }
                TicketList.Add(ticket);
            }
            foreach (var n in node.GetNodes("BREAKDOWN"))
            {
                var errors = new List<string>();
                string name = n.GetValue("name");
                double ut = P(n, "ut", errors), stress = n.HasValue("stress") ? P(n, "stress", errors) : 0;
                if (string.IsNullOrEmpty(name) || errors.Count > 0)
                {
                    // kept as it is (written back): a fix of the save finds it; until then it counts for nobody
                    Debug.LogError($"[Homestead] passengers: a BREAKDOWN in the save is broken ({string.Join(", ", errors)}) — not counted, kept as it is:\n{n}");
                    _unread.Add(n.CreateCopy());
                    continue;
                }
                Breakdowns.Add(name, ut, stress);
            }
            foreach (var n in node.GetNodes("STORM"))
            {
                var errors = new List<string>();
                var tally = Homestead.Radiation.Core.StormTally.Load(n.GetValue, errors);
                if (!Guid.TryParse(n.GetValue("vessel") ?? "", out Guid id))
                    errors.Add("vessel " + (n.GetValue("vessel") ?? "(none)"));
                if (errors.Count > 0)
                {
                    // a tally lives only until B: a broken one is dropped (the sample is checked at B by Kerbalism's dose as it is)
                    Debug.LogError($"[Homestead] passengers: a STORM in the save is broken ({string.Join(", ", errors)}) — dropped:\n{n}");
                    continue;
                }
                Storms[id] = tally;
            }
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            foreach (var t in TerminalList)
            {
                var n = node.AddNode("TERMINAL");
                n.AddValue("body", t.Body);
                n.AddValue("biome", t.Biome);
                n.AddValue("key", t.Key);
                n.AddValue("seats", t.Seats.ToString(CultureInfo.InvariantCulture));
                n.AddValue("inFlight", t.InFlight.ToString(CultureInfo.InvariantCulture));
                n.AddValue("deployedUT", D(t.DeployedUT));
            }
            foreach (var p in PadList)
            {
                var n = node.AddNode("PAD");
                n.AddValue("body", p.Body);
                n.AddValue("biome", p.Biome);
                n.AddValue("lat", D(p.Latitude));
                n.AddValue("lon", D(p.Longitude));
                n.AddValue("deployedUT", D(p.DeployedUT));
            }
            foreach (var g in GuestList)
            {
                var n = node.AddNode("GUEST");
                n.AddValue("name", g.Name);
                n.AddValue("body", g.Body);
                n.AddValue("biome", g.Biome);
                n.AddValue("sinceUT", D(g.SinceUT));
                n.AddValue("restSinceUT", D(g.RestSinceUT));
                if (g.RestHeldUT >= 0) n.AddValue("restHeldUT", D(g.RestHeldUT));
                if (g.Health is ConfigNode health)
                    n.AddNode(health.CreateCopy());
            }
            foreach (var trip in TripList)
            {
                var n = node.AddNode("TRIP");
                n.AddValue("id", trip.Id);
                n.AddValue("fromBody", trip.FromBody);
                n.AddValue("fromBiome", trip.FromBiome);
                n.AddValue("toBody", trip.ToBody);
                n.AddValue("toBiome", trip.ToBiome);
                n.AddValue("heldBody", trip.HeldBody);
                n.AddValue("heldBiome", trip.HeldBiome);
                n.AddValue("departUT", D(trip.DepartUT));
                n.AddValue("arriveUT", D(trip.ArriveUT));
                foreach (var name in trip.Kerbals)
                {
                    var k = n.AddNode("KERBAL");
                    k.AddValue("name", name);
                    if (trip.Health.TryGetValue(name, out var health) && health is ConfigNode h)
                        k.AddNode(h.CreateCopy());
                }
            }
            foreach (var ticket in TicketList)
            {
                var n = node.AddNode("TICKET");
                n.AddValue("id", ticket.Id);
                n.AddValue("kerbal", ticket.Kerbal);
                n.AddValue("boughtUT", D(ticket.BoughtUT));
                n.AddValue("broken", ticket.Broken);
                if (ticket.Broken)
                {
                    n.AddValue("brokenBody", ticket.BrokenBody ?? "");
                    n.AddValue("brokenBiome", ticket.BrokenBiome ?? "");
                    n.AddValue("brokenWhy", ticket.BrokenWhy ?? "");
                    n.AddValue("brokenUT", D(ticket.BrokenUT));
                }
                foreach (var leg in ticket.Legs)
                {
                    var l = n.AddNode("LEG");
                    l.AddValue("fromBody", leg.FromBody);
                    l.AddValue("fromBiome", leg.FromBiome);
                    l.AddValue("toBody", leg.ToBody);
                    l.AddValue("toBiome", leg.ToBiome);
                    l.AddValue("slotUT", D(leg.SlotUT));
                    l.AddValue("days", D(leg.Days));
                    l.AddValue("departed", leg.Departed);
                    l.AddValue("held", leg.Held);
                }
            }
            foreach (var b in Breakdowns.Entries)
            {
                var n = node.AddNode("BREAKDOWN");
                n.AddValue("name", b.Name);
                n.AddValue("ut", D(b.UT));
                n.AddValue("stress", D(b.Stress));
            }
            foreach (var kv in Storms)
            {
                var n = node.AddNode("STORM");
                n.AddValue("vessel", kv.Key.ToString("N"));
                kv.Value.Save((k, v) => n.AddValue(k, v));
            }
            foreach (var n in _unread)
                node.AddNode(n.CreateCopy());
        }

        // ------------------------------------------------------------ reading (null scenario — nothing there; the callers that
        // refuse ask IsLoaded first and say so)

        static bool Loaded(string what)
        {
            if (Instance != null)
                return true;
            Debug.LogError($"[Homestead] passengers: PassengersScenario not loaded — {what}");
            return false;
        }

        public static IReadOnlyList<NodeTerminal> AllTerminals => Instance?.TerminalList ?? new List<NodeTerminal>();
        public static IReadOnlyList<Pad> AllPads => Instance?.PadList ?? new List<Pad>();

        /// <summary>F and Q of a node (П15): its terminals added up; 0 — none.</summary>
        public static void Totals(string body, string biome, out int seats, out int inFlight) =>
            TerminalRules.Totals(AllTerminals, body, biome, out seats, out inFlight);

        public static bool HasTerminal(string body, string biome) => TerminalRules.HasTerminal(AllTerminals, body, biome);

        /// <summary>The pad of a ground node, or null.</summary>
        public static Pad PadOf(string body, string biome) => AllPads.FirstOrDefault(p => p.Body == body && p.Biome == biome);

        /// <summary>The pads of a body, nearest to the point first.</summary>
        public static List<Pad> PadsOf(CelestialBody body, double lat, double lon) =>
            AllPads.Where(p => p.Body == body.name)
                .OrderBy(p => Bases.Core.BaseGeometry.SurfaceDistance(p.Latitude, p.Longitude, lat, lon, body.Radius))
                .ToList();

        // ------------------------------------------------------------ writing

        /// <summary>False — the scenario is not loaded (logged): the caller must not let the terminal go.</summary>
        internal static bool AddTerminal(NodeTerminal t)
        {
            if (!Loaded($"terminal {t.Key} of {t.Body}:{t.Biome} not recorded"))
                return false;
            Instance.TerminalList.Add(t);
            return true;
        }

        /// <summary>The debt's valve (Valve/DebtValve) took a terminal of the node apart: the latest of this key and numbers goes.
        /// False — none such.</summary>
        internal static bool RemoveTerminal(string body, string biome, string key, int seats, int inFlight)
        {
            if (!Loaded($"terminal {key} of {body}:{biome} not removed"))
                return false;
            int at = Instance.TerminalList.FindLastIndex(t => t.Body == body && t.Biome == biome && t.Key == key && t.Seats == seats && t.InFlight == inFlight);
            if (at < 0)
                return false;
            Instance.TerminalList.RemoveAt(at);
            return true;
        }

        internal static bool AddPad(Pad p)
        {
            if (!Loaded($"pad of {p.Body}:{p.Biome} not recorded"))
                return false;
            Instance.PadList.Add(p);
            return true;
        }

        public static bool IsLoaded => Instance != null;

        // ------------------------------------------------------------ MCP (tests): what the node has

        /// <summary>«F 4, Q 8, pad 12.3456, 45.678» — for the MCP bridge (reflect_call).</summary>
        public static string McpNode(string body, string biome)
        {
            Totals(body, biome, out var f, out var q);
            var pad = PadOf(body, biome);
            var keys = string.Join(",", AllTerminals.Where(t => t.Body == body && t.Biome == biome).Select(t => t.Key).ToArray());
            return $"terminals [{keys}] F {f}, Q {q}, pad " +
                   (pad == null ? "none" : $"{pad.Latitude.ToString("F6", CultureInfo.InvariantCulture)}, {pad.Longitude.ToString("F6", CultureInfo.InvariantCulture)}");
        }
    }
}
