using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Passengers.Core;
using Homestead.Routes;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// One node's passengers in an IMGUI window (ECONOMY.md Б20, passenger_proposals_r4.txt 1.13 RB-14; порция 5-5б): its terminal
    /// (F, in flight of Q), its beds and life support (all, residents, guests, the flights' bookings), its guests (since when, the
    /// health kept and when it resets, «Выйти в корабль» in flight), the crew of the active vessel standing at it («Оставить
    /// гостем»), the passenger routes from it (whether a flight can leave; picked — who waits, by name, and «Пуск») and the flights
    /// on the way to and from it, and the tickets to another node (порция 5-6б, П46–П50): those waiting here with «Отменить», the
    /// notes of broken ones with «Новый путь» and «Убрать», «Купить билет» — who, where to, the paths found and «Купить». The
    /// «Пассажиры» tab of the Homestead window shows any node with it, the space center's flights window — the Space Center (no
    /// beds and guests there: its kerbals wait in the Astronaut Complex).
    /// Everything shown is worked out in <see cref="Tick"/> at most twice a second; a button only queues its action, and the next
    /// <see cref="Tick"/> runs it — IMGUI draws a frame in several passes that must all see the same controls, and an action
    /// would change them in the middle.
    /// </summary>
    public sealed class NodeView
    {
        const float Every = 0.5f;

        public string Body { get; private set; }
        public string Biome { get; private set; }

        bool AtSpaceCenter => Body == FlightGlobals.GetHomeBodyName() && Biome == "KSC";

        sealed class GuestRow
        {
            public string Name, Line, Health, ExitRefusal, Ticket;
        }

        sealed class TicketRow
        {
            public string Name, Line;
        }

        sealed class NoteRow
        {
            public string Name, Line, Goal;
        }

        sealed class OfferRow
        {
            public string Line;
            public Tickets.Offer Offer;
        }

        sealed class AboardRow
        {
            public ProtoCrewMember Kerbal;
            public string Line, Refusal;
        }

        sealed class DepartureRow
        {
            public string Key, Line, State;
            public Route Route;
            public bool Ready;
            public int Max;
            public List<ProtoCrewMember> Waiting = new List<ProtoCrewMember>();
        }

        // worked out by Refresh
        string _state, _terminal, _beds, _lifeSupport, _vesselName, _aboardCommon;
        readonly List<GuestRow> _guests = new List<GuestRow>();
        readonly List<AboardRow> _aboard = new List<AboardRow>();
        readonly List<DepartureRow> _departures = new List<DepartureRow>();
        readonly List<string> _enroute = new List<string>();
        readonly List<TicketRow> _tickets = new List<TicketRow>();
        readonly List<NoteRow> _notes = new List<NoteRow>();
        readonly List<OfferRow> _offers = new List<OfferRow>();
        readonly List<ProtoCrewMember> _buyWaiting = new List<ProtoCrewMember>();
        readonly List<string> _destinations = new List<string>();
        string _buyNote;
        readonly HashSet<string> _broken = new HashSet<string>();
        readonly Dictionary<string, string> _logged = new Dictionary<string, string>();
        float _at = -1f;
        bool _inFlight;

        // the player's choice and the result of the last action
        string _route, _routeWanted;
        bool _routeChange;
        readonly HashSet<string> _picked = new HashSet<string>();
        // «Купить билет»: open or not (changed at the next Tick: its rows come and go), who and where to
        bool _buyOpen, _buyWanted, _buyChange;
        readonly HashSet<string> _buyWho = new HashSet<string>();
        string _buyGoal, _prefillWho, _prefillGoal;
        Action _pending;
        string _message;
        float _messageAt;

        /// <summary>How long the refusal of the last action stays at the top of the view, s (it is on the screen too).</summary>
        const float MessageSeconds = 15f;

        GUIStyle _text, _note;

        /// <summary>Show this node (a new one drops the pick and the last message).</summary>
        public void Show(string body, string biome)
        {
            if (body == Body && biome == Biome)
                return;
            Body = body;
            Biome = biome;
            _route = null;
            _routeChange = false;
            _pending = null;   // a click of the node shown before is not run against this one
            _picked.Clear();
            _buyOpen = _buyChange = false;
            _buyWho.Clear();
            _buyGoal = _prefillWho = _prefillGoal = null;
            _message = null;
            _at = -1f;
        }

        /// <summary>The view is worked out again at the next <see cref="Tick"/> (a launch or an arrival elsewhere).</summary>
        public void Invalidate() => _at = -1f;

        /// <summary>Runs a queued action, then works the view out again (at most twice a second, at once after an action). Call it
        /// once a frame before drawing: from Update, or in OnGUI at the layout event.</summary>
        public void Tick()
        {
            // a route picked or unpicked: its rows of waiting kerbals come and go — not in the middle of a frame's passes
            if (_routeChange)
            {
                _routeChange = false;
                _route = _routeWanted;
                _picked.Clear();
                _at = -1f;
            }
            // «Купить билет» opened or closed (with «Новый путь»: who and where to filled in)
            if (_buyChange)
            {
                _buyChange = false;
                _buyOpen = _buyWanted;
                _buyWho.Clear();
                _buyGoal = null;
                if (_buyOpen && _prefillWho != null)
                {
                    _buyWho.Add(_prefillWho);
                    _buyGoal = _prefillGoal;
                }
                _prefillWho = _prefillGoal = null;
                _at = -1f;
            }
            if (_pending != null)
            {
                var action = _pending;
                _pending = null;
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] passengers: an action in the window for {Node(Body, Biome)} failed: {e}");
                    Say(Loc.T("#LOC_Homestead_UI_ActionFailedPlain"));
                }
                _at = -1f;
            }
            if (_message != null && Time.realtimeSinceStartup - _messageAt > MessageSeconds)
                _message = null;
            if (_at >= 0f && Time.realtimeSinceStartup - _at < Every)
                return;
            _at = Time.realtimeSinceStartup;
            Refresh();
        }

        /// <summary>The result of an action: null — done (the action told the player itself); else why not, in the window and on
        /// the screen.</summary>
        void Say(string why)
        {
            _message = why;
            _messageAt = Time.realtimeSinceStartup;
            if (why != null)
                ScreenMessages.PostScreenMessage(why, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        // ------------------------------------------------------------ working the view out

        void Refresh()
        {
            _guests.Clear();
            _aboard.Clear();
            _departures.Clear();
            _enroute.Clear();
            _tickets.Clear();
            _notes.Clear();
            _offers.Clear();
            _buyWaiting.Clear();
            _destinations.Clear();
            _buyNote = null;
            _broken.Clear();
            _terminal = _beds = _lifeSupport = _vesselName = _aboardCommon = null;
            _inFlight = HighLogic.LoadedSceneIsFlight;
            var reg = Fleets.Registry;
            if (Body == null)
            {
                _state = Loc.T("#LOC_Homestead_PAX_TAB_NO_NODES");
                return;
            }
            if (reg == null || !reg.IsLoaded || !PassengersScenario.IsLoaded)
            {
                _state = Loc.T("#LOC_Homestead_PAX_NOT_LOADED");
                return;
            }
            _state = null;
            double now = Planetarium.GetUniversalTime(), day = Fleets.DaySeconds;
            Safe("terminal", RefreshTerminal);
            if (!AtSpaceCenter)
            {
                Safe("beds", () => RefreshShares(reg));
                Safe("guests", () => RefreshGuests(now, day));
            }
            if (!AtSpaceCenter)   // no guests at the Space Center: nobody to leave as one
                Safe("aboard", RefreshAboard);
            Safe("departures", () => RefreshDepartures(reg));
            Safe("tickets", () => RefreshTickets(now, day));
            if (_buyOpen)
                Safe("buy", () => RefreshBuy(now, day));
            Safe("enroute", () => RefreshEnroute(now, day));
        }

        /// <summary>A section that fails shows «не вышло» and leaves the others; logged once a kind (the view is worked out twice a
        /// second).</summary>
        void Safe(string section, Action refresh)
        {
            try
            {
                refresh();
            }
            catch (Exception e)
            {
                _broken.Add(section);
                if (!_logged.TryGetValue(section, out var last) || last != e.Message)
                {
                    _logged[section] = e.Message;
                    Debug.LogError($"[Homestead] passengers: the window's «{section}» of {Node(Body, Biome)} not worked out: {e}");
                }
            }
        }

        void RefreshTerminal()
        {
            if (!PassengersScenario.HasTerminal(Body, Biome))
            {
                _terminal = Loc.T(AtSpaceCenter ? "#LOC_Homestead_KscWindow_TerminalMissing" : "#LOC_Homestead_PAX_VIEW_NO_TERMINAL");
                return;
            }
            PassengersScenario.Totals(Body, Biome, out int f, out int q);
            _terminal = Loc.T("#LOC_Homestead_PAX_VIEW_TERMINAL", f, TripRules.InFlightFrom(Trips.All, Body, Biome), q);
        }

        /// <summary>The node's beds and life support (1.13: «всего / жители / гости / брони»).</summary>
        void RefreshShares(ScenarioPersister reg)
        {
            if (!reg.TryGetDepot(Body, Biome, out var depot) || depot == null)
            {
                _beds = Loc.T("#LOC_Homestead_PAX_VIEW_NO_DEPOT");
                return;
            }
            var streams = depot.GetResources();
            int residents = depot.Residents?.Count ?? 0;
            int guests = Guests.At(Body, Biome).Count;
            // a flight holds the bed of the node it lands at — of the one it left, for a flight to the Space Center (П40); a
            // ticket — of every transfer and end not reached yet (П47)
            int booked = Trips.All.Where(t => t.HeldBody == Body && t.HeldBiome == Biome).Sum(t => t.Kerbals.Count) + Tickets.HeldAt(Body, Biome);
            _beds = ShareLine("#LOC_Homestead_PAX_VIEW_BEDS", streams, "Habitation", residents, guests, booked);
            _lifeSupport = ShareLine("#LOC_Homestead_PAX_VIEW_LS", streams, "LifeSupport", residents, guests, booked);
        }

        static string ShareLine(string key, List<IResourceStream> streams, string resource, int residents, int guests, int booked)
        {
            var stream = streams?.FirstOrDefault(s => s.ResourceName == resource);
            var share = GuestRules.Share(stream?.Incoming ?? 0, stream?.Outgoing ?? 0, residents, guests, booked);
            string free = share.Free < 0 ? Warn(share.Free.ToString()) : share.Free.ToString();
            string line = Loc.T(key, free, share.Total, share.Residents, share.Guests, share.Booked);
            if (share.Other > 0)
                line += Loc.T("#LOC_Homestead_PAX_VIEW_OTHER", share.Other);
            return line;
        }

        void RefreshGuests(double now, double day)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            var profile = KerbalismHealth.Profile();
            var vessel = _inFlight ? FlightGlobals.ActiveVessel : null;
            foreach (var g in Guests.At(Body, Biome).OrderBy(g => g.SinceUT))
            {
                var k = roster?[g.Name];
                var row = new GuestRow
                {
                    Name = g.Name,
                    Line = Loc.T("#LOC_Homestead_PAX_VIEW_GUEST", k?.displayName ?? g.Name, Trait(k), KSPUtil.PrintDate(g.SinceUT, false)),
                    Health = Health(g, profile, now, day),
                };
                var ticket = Tickets.Of(g.Name);
                if (ticket != null && Tickets.WaitsAt(g.Name, Body, Biome))
                    row.Ticket = Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_GUEST", Node(ticket.FinalBody, ticket.FinalBiome),
                        Days(Math.Max(0, (ticket.NextLeg.SlotUT - now) / day)));
                // the check drops a guest seated by another way since he came (2.9): that is the load's and the button's to do,
                // not the view's twice a second — such a one is only shown as not here
                if (vessel != null)
                    row.ExitRefusal = k == null || k.rosterStatus != ProtoCrewMember.RosterStatus.Available
                        ? Loc.T("#LOC_Homestead_PAX_GUEST_NONE", k?.displayName ?? g.Name)
                        : Guests.ExitRefusal(g.Name, vessel, out _, out _);
                _guests.Add(row);
            }
        }

        static string Trait(ProtoCrewMember k) =>
            k == null ? "?" : $"{k.experienceTrait?.Title ?? k.trait} {new string('*', Math.Max(0, k.experienceLevel))}".TrimEnd();

        /// <summary>П43 in the window: «здоровье восстановится через N сут», the dose and stress kept (against the thresholds of
        /// danger, as the recorder's menu shows them).</summary>
        static string Health(Guest g, List<RuleReading> profile, double now, double day)
        {
            if (GuestRules.Rested(g, now, day))
                return Loc.T("#LOC_Homestead_PAX_VIEW_RESTED");
            // РД14 (8.5): the camp stands without its berms — the 30 days do not count till it is done
            string rest = Loc.T(g.RestHeldUT >= 0 ? "#LOC_Homestead_PAX_VIEW_REST_HELD" : "#LOC_Homestead_PAX_VIEW_REST", Days(GuestRules.RestLeftDays(g, now, day)));
            var kept = g.Health as ConfigNode;
            if (kept == null)
                return rest + "; " + Loc.T("#LOC_Homestead_PAX_VIEW_NO_HEALTH");
            // kept, but Kerbalism's rules not readable, or the copy of another shape (none of the profile's rules in it while it
            // has some): no numbers rather than zeros
            if (profile == null || !KerbalismHealth.KeptMatches(kept, profile))
                return rest + "; " + Loc.T("#LOC_Homestead_PAX_VIEW_HEALTH_UNREAD");
            var parts = new List<string>();
            var dose = profile.FirstOrDefault(r => r.Rule == "radiation");
            double doseNow = dose.Rule == null ? double.NaN : KerbalismHealth.KeptProblem(kept, dose.Rule);
            if (!double.IsNaN(doseNow))
                parts.Add(Loc.T("#LOC_Homestead_PAX_PAW_DOSE", Number(doseNow, 1), Number(dose.Danger, 1)));
            // the worst of the rules that make breakdowns, against its own threshold
            RuleReading? stress = null;
            double stressNow = double.NaN;
            foreach (var r in profile.Where(r => r.Breakdown))
            {
                double v = KerbalismHealth.KeptProblem(kept, r.Rule);
                if (double.IsNaN(v))
                    continue;
                if (stress == null || v / Math.Max(1e-9, r.Danger) > stressNow / Math.Max(1e-9, stress.Value.Danger))
                {
                    stress = r;
                    stressNow = v;
                }
            }
            if (stress != null)
                parts.Add(Loc.T("#LOC_Homestead_PAX_PAW_STRESS", Number(stressNow, 2), Number(stress.Value.Danger, 2)));
            return rest + "; " + (parts.Count == 0 ? Loc.T("#LOC_Homestead_PAX_VIEW_HEALTH_UNREAD") : string.Join(", ", parts.ToArray()));
        }

        /// <summary>The active vessel's crew, when it stands in this node (on the ground or in the band of an orbital one).</summary>
        void RefreshAboard()
        {
            var v = _inFlight ? FlightGlobals.ActiveVessel : null;
            if (v == null || v.mainBody?.name != Body || Homestead_AbstractPartModule.GetVesselBiome(v) != Biome)
                return;
            var crew = v.GetVesselCrew();
            if (crew.Count == 0)
                return;
            _vesselName = v.vesselName;
            foreach (var k in crew)
                _aboard.Add(new AboardRow
                {
                    Kerbal = k,
                    Line = $"{k.displayName}, {Trait(k)}",
                    Refusal = Guests.EnterRefusal(v, k, out _, out _),
                });
            // one reason for all (no terminal, not at it): said once, under the vessel's name
            var first = _aboard[0].Refusal;
            if (first != null && _aboard.All(a => a.Refusal == first))
            {
                _aboardCommon = first;
                foreach (var a in _aboard)
                    a.Refusal = null;
            }
        }

        void RefreshDepartures(ScenarioPersister reg)
        {
            var routes = (reg.SeatRoutes ?? new List<Route>())
                .Where(r => (r.Fleet != null || r.HasUnreadShips) && (At(r.OriginBody, r.OriginBiome) || At(r.DestinationBody, r.DestinationBiome)))
                .OrderBy(r => At(r.OriginBody, r.OriginBiome) ? Node(r.DestinationBody, r.DestinationBiome) : Node(r.OriginBody, r.OriginBiome))
                .ToList();
            List<ProtoCrewMember> waiting = null;
            foreach (var r in routes)
            {
                var row = new DepartureRow { Key = Key(r), Route = r };
                string other = At(r.OriginBody, r.OriginBiome) ? Node(r.DestinationBody, r.DestinationBiome) : Node(r.OriginBody, r.OriginBiome);
                if (r.Fleet == null)
                {
                    // its ships did not load from the save (kept as they were): not «no routes», and no new sample needed
                    row.Line = Loc.T("#LOC_Homestead_PAX_VIEW_DEPARTURE", Node(Body, Biome), other, "?", "?");
                    row.State = Loc.T("#LOC_Homestead_ROUTE_FLEET_UNREAD");
                    _departures.Add(row);
                    continue;
                }
                try
                {
                    var plan = Trips.Prepare(r, Body, Biome, null);
                    string days = plan.Ship == null ? "?" : Days(plan.Days);
                    row.Line = Loc.T("#LOC_Homestead_PAX_VIEW_DEPARTURE", Node(Body, Biome), other,
                        plan.Ship?.Seats.ToString() ?? "?", days);
                    // the window's note, unless the refusal is the window's own; after a refusal (a sentence) — a sentence too
                    string window = plan.WindowClosed ? null : Trips.WindowNote(r, Body, Biome);
                    row.Ready = plan.Refusal == null;
                    row.Max = plan.Max;
                    row.State = plan.Refusal == null
                        ? Loc.T("#LOC_Homestead_PAX_VIEW_READY", plan.Max) + (window != null ? "; " + window : "")
                        : plan.Refusal + (window != null ? " " + Sentence(window) : "");
                    if (row.Ready && _route == row.Key)
                        row.Waiting = waiting ?? (waiting = Trips.Waiting(Body, Biome));
                }
                catch (Exception e)
                {
                    row.Line = row.Line ?? Key(r);
                    row.State = Loc.T("#LOC_Homestead_UI_ActionFailedPlain");
                    row.Ready = false;
                    if (!_logged.TryGetValue(row.Key, out var last) || last != e.Message)
                    {
                        _logged[row.Key] = e.Message;
                        Debug.LogError($"[Homestead] passengers: the flight of {row.Key} from {Node(Body, Biome)} not worked out: {e}");
                    }
                }
                _departures.Add(row);
            }
            // a pick of kerbals who no longer wait goes
            if (_route != null)
            {
                var sel = _departures.FirstOrDefault(d => d.Key == _route);
                if (sel == null)
                    _route = null;
                else
                    _picked.RemoveWhere(n => sel.Waiting.All(k => k.name != n));
            }
        }

        /// <summary>The tickets of the node (порция 5-6б): those waiting here on one and the notes of broken ones of kerbals here.</summary>
        void RefreshTickets(double now, double day)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            foreach (var t in Tickets.All.Where(x => x.Active && Tickets.WaitsAt(x.Kerbal, Body, Biome)).OrderBy(x => x.NextLeg.SlotUT))
            {
                var leg = t.NextLeg;
                var last = t.Legs[t.Legs.Count - 1];
                _tickets.Add(new TicketRow
                {
                    Name = t.Kerbal,
                    Line = Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_ROW", roster?[t.Kerbal]?.displayName ?? t.Kerbal, Node(t.FinalBody, t.FinalBiome),
                        Days(Math.Max(0, (leg.SlotUT - now) / day)), leg.From, leg.To,
                        Days(Math.Max(0, (last.SlotUT + last.Days * day - now) / day))),
                });
            }
            foreach (var t in Tickets.All.Where(x => x.Broken && x.BrokenBody == Body && x.BrokenBiome == Biome && Here(x.Kerbal)))
                _notes.Add(new NoteRow
                {
                    Name = t.Kerbal,
                    Goal = Node(t.FinalBody, t.FinalBiome),
                    Line = Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_NOTE", roster?[t.Kerbal]?.displayName ?? t.Kerbal, Node(t.FinalBody, t.FinalBiome),
                        t.BrokenWhy ?? ""),
                });
        }

        /// <summary>«Купить билет» open: who may buy, where to, the paths found for them (П46). Its own section: a failure here
        /// leaves the tickets and the notes drawn, and drops the node chosen (else the same search fails every refresh).</summary>
        void RefreshBuy(double now, double day)
        {
            _buyWaiting.AddRange(Trips.Waiting(Body, Biome));
            _buyWho.RemoveWhere(n => _buyWaiting.All(k => k.name != n));
            _destinations.AddRange(Tickets.Destinations(Body, Biome));
            if (_buyGoal != null && !_destinations.Contains(_buyGoal))
            {
                // «Новый путь» to a node the network no longer reaches (its route cancelled, intensity 0): said, not dropped silently
                _buyNote = Loc.T("#LOC_Homestead_PAX_TICKET_NO_PATH", _buyGoal, Math.Max(1, _buyWho.Count));
                _buyGoal = null;
                return;
            }
            if (_buyWho.Count == 0 || _buyGoal == null)
            {
                _buyNote = Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_PICK");
                return;
            }
            int colon = _buyGoal.IndexOf(':');
            List<Tickets.Offer> offers;
            try
            {
                offers = Tickets.Offers(Body, Biome, _buyGoal.Substring(0, colon), _buyGoal.Substring(colon + 1), _buyWho.Count, out string found);
                _buyNote = found;
            }
            catch (Exception)
            {
                _buyGoal = null;   // the next refresh does not search the same again
                throw;
            }
            string why = _buyNote;
            _buyNote = offers.Count == 0 ? why : null;
            foreach (var o in offers)
            {
                string path = string.Join(" -> ", new[] { Node(Body, Biome) }.Concat(o.Path.Legs.Select(l => l.Edge.To)).ToArray());
                _offers.Add(new OfferRow
                {
                    Offer = o,
                    Line = Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_OFFER", path, Days(Math.Max(0, (o.Path.DepartUT - now) / day)),
                        Days(Math.Max(0, (o.Path.ArriveUT - now) / day)), o.Path.Legs.Count - 1, UI.Core.NumberFormat.Whole(o.Price, Ru)),
                });
            }
        }

        /// <summary>The kerbal is here now, out of a ticket: a guest of the node, or at the Space Center free in the Complex.</summary>
        bool Here(string name)
        {
            if (!AtSpaceCenter)
                return Guests.Of(name) is Guest g && g.Body == Body && g.Biome == Biome;
            var k = HighLogic.CurrentGame?.CrewRoster?[name];
            return k != null && k.type == ProtoCrewMember.KerbalType.Crew && k.rosterStatus == ProtoCrewMember.RosterStatus.Available
                   && !k.inactive && Guests.Of(name) == null && Trips.Of(name) == null;
        }

        void RefreshEnroute(double now, double day)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            foreach (var t in Trips.All.Where(t => t.From(Body, Biome) || (t.ToBody == Body && t.ToBiome == Biome)).OrderBy(t => t.ArriveUT))
            {
                string names = string.Join(", ", t.Kerbals.Select(n => roster?[n]?.displayName ?? n).ToArray());
                string line = Loc.T("#LOC_Homestead_PAX_VIEW_ENROUTE_ROW", Node(t.FromBody, t.FromBiome), Node(t.ToBody, t.ToBiome), names,
                    Days(Math.Max(0, (t.ArriveUT - now) / day)));
                // those going on by ticket from the node it lands at, by their final node
                foreach (var on in t.Kerbals.Select(Tickets.Of).Where(x => x != null).GroupBy(x => Node(x.FinalBody, x.FinalBiome)))
                    line += Loc.T("#LOC_Homestead_PAX_VIEW_ENROUTE_TICKET", on.Key,
                        string.Join(", ", on.Select(x => roster?[x.Kerbal]?.displayName ?? x.Kerbal).ToArray()));
                _enroute.Add(line);
            }
        }

        // ------------------------------------------------------------ drawing (reads only what Refresh worked out)

        void Styles()
        {
            if (_text != null)
                return;
            _text = new GUIStyle(UIHelper.whiteLabelStyle) { wordWrap = true, richText = true, stretchWidth = true };
            _note = new GUIStyle(UIHelper.labelStyle) { wordWrap = true, richText = true, stretchWidth = true };
        }

        /// <summary>Draws the view as <see cref="Tick"/> worked it out.</summary>
        public void Draw()
        {
            _drawn = this;
            Styles();
            if (_message != null)
                GUILayout.Label(Warn(_message), _text);
            if (_state != null)
            {
                GUILayout.Label(_state, _text);
                return;
            }
            GUILayout.Label(Broken("terminal") ?? _terminal, _text);
            if (!AtSpaceCenter)
            {
                Header(Loc.T("#LOC_Homestead_PAX_VIEW_SHARES"), "Pax_Beds");
                GUILayout.Label(Broken("beds") ?? _beds, _text);
                if (_lifeSupport != null && !_broken.Contains("beds"))
                    GUILayout.Label(_lifeSupport, _text);
                DrawGuests();
            }
            DrawAboard();
            DrawDepartures();
            DrawTickets();
            DrawEnroute();
        }

        string Broken(string section) => _broken.Contains(section) ? Loc.T("#LOC_Homestead_UI_ActionFailedPlain") : null;

        void DrawGuests()
        {
            Header(Loc.T("#LOC_Homestead_PAX_VIEW_GUESTS", _guests.Count), "Pax_Guests");
            if (Broken("guests") is string failed)
            {
                GUILayout.Label(failed, _text);
                return;
            }
            if (_guests.Count == 0)
            {
                GUILayout.Label(Loc.T("#LOC_Homestead_PAX_VIEW_NO_GUESTS"), _text);
                return;
            }
            foreach (var g in _guests)
            {
                GUILayout.BeginHorizontal();
                try
                {
                    GUILayout.Label(g.Line, _text);
                    if (_inFlight)
                    {
                        GUI.enabled = g.ExitRefusal == null;
                        if (GUILayout.Button(new GUIContent(Loc.T("#LOC_Homestead_PAX_VIEW_EXIT"), g.ExitRefusal ?? ""), UIHelper.buttonStyle, GUILayout.Width(150f)))
                            PressExit(g);
                    }
                }
                finally
                {
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                }
                GUILayout.Label("   " + g.Health, _note);
                if (g.Ticket != null)
                    GUILayout.Label("   " + g.Ticket, _note);
                if (_inFlight && g.ExitRefusal != null)
                    GUILayout.Label("   " + g.ExitRefusal, _note);
            }
        }

        void DrawAboard()
        {
            if (Broken("aboard") is string failed)
            {
                GUILayout.Label(failed, _text);
                return;
            }
            if (_vesselName == null)
                return;
            Header(Loc.T("#LOC_Homestead_PAX_VIEW_ABOARD", _vesselName), "Pax_Aboard");
            if (_aboardCommon != null)
                GUILayout.Label(_aboardCommon, _note);
            foreach (var a in _aboard)
            {
                GUILayout.BeginHorizontal();
                try
                {
                    GUILayout.Label(a.Line, _text);
                    GUI.enabled = a.Refusal == null && _aboardCommon == null;
                    if (GUILayout.Button(new GUIContent(Loc.T("#LOC_Homestead_PAX_VIEW_ENTER"), a.Refusal ?? _aboardCommon ?? ""), UIHelper.buttonStyle, GUILayout.Width(150f)))
                        PressEnter(a);
                }
                finally
                {
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                }
                if (a.Refusal != null)
                    GUILayout.Label("   " + a.Refusal, _note);
            }
        }

        void DrawDepartures()
        {
            Header(Loc.T("#LOC_Homestead_PAX_VIEW_DEPARTURES"), "Pax_Departures");
            if (Broken("departures") is string failed)
            {
                GUILayout.Label(failed, _text);
                return;
            }
            if (_departures.Count == 0)
            {
                GUILayout.Label(Loc.T("#LOC_Homestead_PAX_VIEW_NO_DEPARTURES"), _text);
                return;
            }
            foreach (var d in _departures)
            {
                bool selected = _route == d.Key;
                if (GUILayout.Toggle(selected, d.Line) != selected)
                    PressRoute(d);
                GUILayout.Label("   " + d.State, _note);
                if (!selected || !d.Ready)
                    continue;
                if (d.Waiting.Count == 0)
                {
                    GUILayout.Label("   " + Loc.T(AtSpaceCenter ? "#LOC_Homestead_KscWindow_NoFreeKerbals" : "#LOC_Homestead_PAX_VIEW_NO_WAITING"), _note);
                    continue;
                }
                foreach (var k in d.Waiting)
                {
                    bool picked = _picked.Contains(k.name);
                    if (GUILayout.Toggle(picked, $"   {k.displayName}, {Trait(k)}") != picked)
                        PressPick(k.name);
                }
                int count = _picked.Count;
                GUILayout.BeginHorizontal();
                try
                {
                    GUILayout.Label(Loc.T("#LOC_Homestead_PAX_VIEW_SELECTED", count, d.Max), _text);
                    GUI.enabled = count > 0 && count <= d.Max;
                    string why = count == 0 ? Loc.T("#LOC_Homestead_PAX_VIEW_PICK_NONE")
                        : count > d.Max ? Loc.T("#LOC_Homestead_PAX_VIEW_PICK_TOO_MANY", d.Max) : "";
                    if (GUILayout.Button(new GUIContent(Loc.T("#LOC_Homestead_PAX_VIEW_LAUNCH"), why), UIHelper.buttonStyle, GUILayout.Width(120f)))
                        PressLaunch(d);
                }
                finally
                {
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                }
            }
        }

        void DrawTickets()
        {
            Header(Loc.T("#LOC_Homestead_PAX_VIEW_TICKETS"), "Pax_Tickets");
            if (Broken("tickets") is string failed)
                GUILayout.Label(failed, _text);
            else if (_tickets.Count == 0 && _notes.Count == 0)
                GUILayout.Label(Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_NONE"), _note);
            foreach (var row in _tickets)
            {
                GUILayout.BeginHorizontal();
                try
                {
                    GUILayout.Label(row.Line, _text);
                    if (GUILayout.Button(Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_CANCEL"), UIHelper.buttonStyle, GUILayout.Width(120f)))
                        PressCancel(row.Name);
                }
                finally
                {
                    GUILayout.EndHorizontal();
                }
            }
            foreach (var note in _notes)
            {
                GUILayout.Label(Warn(note.Line), _text);
                GUILayout.BeginHorizontal();
                try
                {
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_NEW"), UIHelper.buttonStyle, GUILayout.Width(140f)))
                        PressNewPath(note);
                    if (GUILayout.Button(Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_DISMISS"), UIHelper.buttonStyle, GUILayout.Width(120f)))
                        PressDismiss(note.Name);
                }
                finally
                {
                    GUILayout.EndHorizontal();
                }
            }
            if (GUILayout.Toggle(_buyOpen, Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_BUY_OPEN")) != _buyOpen)
                PressBuyOpen();
            if (!_buyOpen)
                return;
            if (Broken("buy") is string buyFailed)
            {
                GUILayout.Label("   " + buyFailed, _note);
                return;
            }
            GUILayout.Label("   " + Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_WHO"), _text);
            if (_buyWaiting.Count == 0)
                GUILayout.Label("   " + Loc.T(AtSpaceCenter ? "#LOC_Homestead_KscWindow_NoFreeKerbals" : "#LOC_Homestead_PAX_VIEW_TICKET_NO_WAITING"), _note);
            foreach (var k in _buyWaiting)
            {
                bool picked = _buyWho.Contains(k.name);
                if (GUILayout.Toggle(picked, $"   {k.displayName}, {Trait(k)}") != picked)
                    PressBuyPick(k.name);
            }
            GUILayout.Label("   " + Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_WHERE"), _text);
            if (_destinations.Count == 0)
                GUILayout.Label("   " + Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_NO_DEST"), _note);
            foreach (var d in _destinations)
            {
                bool chosen = _buyGoal == d;
                if (GUILayout.Toggle(chosen, "   " + d) != chosen)
                    PressBuyGoal(d);
            }
            if (_buyNote != null)
                GUILayout.Label("   " + _buyNote, _note);
            foreach (var o in _offers)
            {
                GUILayout.BeginHorizontal();
                try
                {
                    GUILayout.Label("   " + o.Line, _text);
                    if (GUILayout.Button(Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_BUY"), UIHelper.buttonStyle, GUILayout.Width(120f)))
                        PressBuy(o);
                }
                finally
                {
                    GUILayout.EndHorizontal();
                }
            }
        }

        // ------------------------------------------------------------ the buttons (a click, or McpPress: the same way)

        void PressExit(GuestRow g)
        {
            var name = g.Name;
            _pending = () => Say(Guests.Exit(name, FlightGlobals.ActiveVessel));
        }

        void PressEnter(AboardRow a)
        {
            var kerbal = a.Kerbal;
            _pending = () => Say(Guests.Enter(FlightGlobals.ActiveVessel, kerbal));
        }

        /// <summary>A route picked or unpicked: taken at the next Tick, with the waiting kerbals of the route picked.</summary>
        void PressRoute(DepartureRow d)
        {
            _routeWanted = _route == d.Key ? null : d.Key;
            _routeChange = true;
        }

        void PressPick(string name)
        {
            if (!_picked.Remove(name))
                _picked.Add(name);
        }

        void PressCancel(string name) => _pending = () => Say(Tickets.Cancel(name));

        void PressDismiss(string name) => _pending = () => Tickets.Dismiss(name);

        /// <summary>«Новый путь» (П50): «Купить билет» opens with the kerbal ticked and his final node chosen.</summary>
        void PressNewPath(NoteRow note)
        {
            _buyWanted = true;
            _buyChange = true;
            _prefillWho = note.Name;
            _prefillGoal = note.Goal;
        }

        void PressBuyOpen()
        {
            _buyWanted = !_buyOpen;
            _buyChange = true;
        }

        /// <summary>A kerbal ticked or unticked for the ticket: the paths are found again at the next Tick.</summary>
        void PressBuyPick(string name)
        {
            if (!_buyWho.Remove(name))
                _buyWho.Add(name);
            _at = -1f;
        }

        void PressBuyGoal(string node)
        {
            _buyGoal = _buyGoal == node ? null : node;
            _at = -1f;
        }

        /// <summary>«Купить» (П47) of a path for the kerbals ticked, from <see cref="Tick"/>: the legs are timed again then.</summary>
        void PressBuy(OfferRow o)
        {
            var offer = o.Offer;
            var names = _buyWaiting.Select(k => k.name).Where(_buyWho.Contains).ToList();
            _pending = () =>
            {
                string why = Tickets.Buy(names, offer);
                Say(why);
                if (why == null)
                {
                    _buyOpen = false;
                    _buyWho.Clear();
                    _buyGoal = null;
                }
            };
        }

        void PressLaunch(DepartureRow d)
        {
            var route = d.Route;
            var names = d.Waiting.Select(k => k.name).Where(_picked.Contains).ToList();
            string body = Body, biome = Biome;
            _pending = () => Launch(route, names, body, biome);
        }

        /// <summary>«Пуск» (П34) of the kerbals picked, from <see cref="Tick"/>: the flight is checked again.</summary>
        void Launch(Route route, List<string> names, string body, string biome)
        {
            string why = Trips.Launch(Trips.Prepare(route, body, biome, names));
            Say(why);
            if (why == null)
            {
                _picked.Clear();
                _route = null;
            }
        }

        void DrawEnroute()
        {
            Header(Loc.T("#LOC_Homestead_PAX_VIEW_ENROUTE"));
            if (Broken("enroute") is string failed)
            {
                GUILayout.Label(failed, _text);
                return;
            }
            if (_enroute.Count == 0)
            {
                GUILayout.Label(Loc.T("#LOC_Homestead_PAX_VIEW_NO_ENROUTE"), _text);
                return;
            }
            foreach (var line in _enroute)
                GUILayout.Label(line, _text);
        }

        /// <summary>A section's caption; with <paramref name="hint"/> — a «?» and the hint over it (HsImguiHint: the host window
        /// draws the hints last).</summary>
        void Header(string text, string hint = null)
        {
            GUILayout.Space(8f);
            var caption = $"<b><color=#E3B04B>{text}</color></b>";
            if (hint == null)
                GUILayout.Label(caption, _text);
            else
                GUILayout.Label(UI.HsImguiHint.Label(caption, hint), _text);
        }

        // ------------------------------------------------------------ tests (MCP)

        /// <summary>The view drawn last (the tab's or the space center window's).</summary>
        static NodeView _drawn;

        /// <summary>
        /// Tests: presses a button of the view drawn last as a click does — the same method, queued, run by the next Tick (the
        /// bridge cannot click an IMGUI window). <paramref name="what"/>: exit (a guest's name), enter (a kerbal aboard), route (a
        /// departure's key «A|B»), pick (a waiting kerbal's name), launch; the tickets: cancel (a kerbal's name), dismiss and newpath
        /// (a note's kerbal), buy-open, buy-pick (a kerbal), buy-goal (a node «Body:Biome»), buy (an offer's number). «ok» or why
        /// not (a grey button says its reason).
        /// </summary>
        public static string McpPress(string what, string arg)
        {
            var v = _drawn;
            if (v == null)
                return "no view drawn: open the tab or the window";
            switch (what)
            {
                case "exit":
                    var g = v._guests.FirstOrDefault(x => x.Name == arg);
                    if (g == null || !v._inFlight)
                        return g == null ? "no such guest" : "not in flight: no button";
                    if (g.ExitRefusal != null)
                        return "grey: " + g.ExitRefusal;
                    v.PressExit(g);
                    return "ok";
                case "enter":
                    var a = v._aboard.FirstOrDefault(x => x.Kerbal.name == arg);
                    if (a == null)
                        return "no such kerbal aboard";
                    if (a.Refusal != null || v._aboardCommon != null)
                        return "grey: " + (a.Refusal ?? v._aboardCommon);
                    v.PressEnter(a);
                    return "ok";
                case "route":
                    var d = v._departures.FirstOrDefault(x => x.Key == arg);
                    if (d == null)
                        return "no such departure";
                    v.PressRoute(d);
                    return "ok";
                case "pick":
                    var sel = v._departures.FirstOrDefault(x => x.Key == v._route);
                    if (sel == null || !sel.Ready || sel.Waiting.All(k => k.name != arg))
                        return "not shown to pick";
                    v.PressPick(arg);
                    return "ok";
                case "launch":
                    var chosen = v._departures.FirstOrDefault(x => x.Key == v._route);
                    if (chosen == null || !chosen.Ready)
                        return "no route picked that can leave";
                    if (v._picked.Count == 0 || v._picked.Count > chosen.Max)
                        return $"grey: picked {v._picked.Count} of {chosen.Max}";
                    v.PressLaunch(chosen);
                    return "ok";
                case "cancel":
                    if (v._tickets.All(x => x.Name != arg))
                        return "no ticket of that kerbal shown";
                    v.PressCancel(arg);
                    return "ok";
                case "dismiss":
                case "newpath":
                    var note = v._notes.FirstOrDefault(x => x.Name == arg);
                    if (note == null)
                        return "no note of that kerbal shown";
                    if (what == "dismiss")
                        v.PressDismiss(arg);
                    else
                        v.PressNewPath(note);
                    return "ok";
                case "buy-open":
                    v.PressBuyOpen();
                    return "ok";
                case "buy-pick":
                    if (!v._buyOpen || v._buyWaiting.All(k => k.name != arg))
                        return "not shown to pick";
                    v.PressBuyPick(arg);
                    return "ok";
                case "buy-goal":
                    if (!v._buyOpen || !v._destinations.Contains(arg))
                        return "no such node shown";
                    v.PressBuyGoal(arg);
                    return "ok";
                case "buy":
                    if (!int.TryParse(arg, out int i) || i < 0 || i >= v._offers.Count)
                        return $"no offer {arg}: {v._offers.Count} shown";
                    v.PressBuy(v._offers[i]);
                    return "ok";
            }
            return "unknown button: exit, enter, route, pick, launch, cancel, dismiss, newpath, buy-open, buy-pick, buy-goal, buy";
        }

        /// <summary>Tests: what the view drawn last shows, as text.</summary>
        public static string McpState()
        {
            var v = _drawn;
            if (v == null)
                return "no view drawn";
            var lines = new List<string> { $"node {Node(v.Body, v.Biome)}; state {v._state ?? "-"}; message {v._message ?? "-"}; broken [{string.Join(",", v._broken.ToArray())}]",
                $"terminal: {v._terminal}", $"beds: {v._beds}", $"ls: {v._lifeSupport}" };
            lines.AddRange(v._guests.Select(g => $"guest {g.Name}: {g.Line} | {g.Health} | exit: {g.ExitRefusal ?? "ok"}"));
            if (v._vesselName != null)
                lines.Add($"aboard {v._vesselName}: common {v._aboardCommon ?? "-"}; " + string.Join("; ", v._aboard.Select(a => $"{a.Kerbal.name} {a.Refusal ?? "ok"}").ToArray()));
            lines.AddRange(v._departures.Select(d => $"departure {d.Key}{(d.Key == v._route ? " [picked]" : "")}: {d.Line} | {d.State} | ready {d.Ready}, max {d.Max}, waiting [{string.Join(",", d.Waiting.Select(k => k.name + (v._picked.Contains(k.name) ? "*" : "")).ToArray())}]"));
            lines.AddRange(v._tickets.Select(x => $"ticket {x.Name}: {x.Line}"));
            lines.AddRange(v._notes.Select(x => $"note {x.Name} -> {x.Goal}: {x.Line}"));
            if (v._buyOpen)
            {
                lines.Add($"buy: who [{string.Join(",", v._buyWaiting.Select(k => k.name + (v._buyWho.Contains(k.name) ? "*" : "")).ToArray())}], " +
                          $"where [{string.Join(",", v._destinations.Select(d => d + (d == v._buyGoal ? "*" : "")).ToArray())}]; note {v._buyNote ?? "-"}");
                lines.AddRange(v._offers.Select((o, i) => $"offer {i}: {o.Line}"));
            }
            lines.AddRange(v._enroute.Select(e => "enroute " + e));
            return string.Join("\n", lines.ToArray());
        }

        // ------------------------------------------------------------ small things

        bool At(string body, string biome) => body == Body && biome == Biome;

        static string Node(string body, string biome) => $"{body}:{biome}";

        static string Key(Route r) => $"{r.OriginBody}:{r.OriginBiome}|{r.DestinationBody}:{r.DestinationBiome}";

        static string Warn(string text) => $"<color=#F0806E>{text}</color>";

        /// <summary>A note («окно через 3 сут») as a sentence of its own: a capital letter, a full stop.</summary>
        static string Sentence(string note) =>
            string.IsNullOrEmpty(note) ? note : char.ToUpper(note[0]) + note.Substring(1) + (note.EndsWith(".") ? "" : ".");

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static string Number(double v, int digits) => UI.Core.NumberFormat.Number(v, digits, Ru);

        static string Days(double days) => Loc.T("#LOC_Homestead_ROUTE_SAMPLE_DAYS", Number(days, 1));
    }
}
