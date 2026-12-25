using Homestead.Routes;
using Homestead.Routes.Core;
using KSP.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// The cargo route's flight recorder (ТЗ этап 4, ECONOMY.md section 8). A route opens by a sample round trip A -> B -> A
    /// (порция 4-1): «Connect to origin depot» at A starts it, «Connect to destination depot» at B starts the way back,
    /// «Score the round trip» at A again checks it (<see cref="SampleFlight.Check"/>) and opens the route. On the way the
    /// module feeds <see cref="Sample"/> every physics frame while the vessel is loaded: what leaves the tanks, the engines,
    /// the situation, the body; docking, a part attached by EVA construction (its own events) and a transfer (Samples) break
    /// it, so does a failed frame. A scored ship joins the fleet of its pair of depots (порция 4-2б, ScenarioPersister.AddShip)
    /// and its vessel leaves the game for the route (Routes.Fleets.Leave); a ship with crew waits for 4-3. Passengers ride
    /// the same sample (порция 5-3): the old passenger transporter, a subclass that recorded no sample, is gone since 0.8.66.
    /// </summary>
    public partial class Homestead_TransporterModule : Homestead_ConverterModule
    {
        protected static string CANCEL_ROUTE_GUI_NAME = "#LOC_Homestead_TRANSPORTER_CANCEL_ROUTE_GUI_NAME"; // "Cancel route";
        protected static string CONNECT_TO_ORIGIN_GUI_NAME = "#LOC_Homestead_TRANSPORTER_CONNECT_TO_ORIGIN_GUI_NAME"; // "Connect to origin depot";
        protected static string CONNECT_TO_DESTINATION_GUI_NAME = "#LOC_Homestead_TRANSPORTER_CONNECT_TO_DESTINATION_GUI_NAME"; // "Connect to destination depot";
        protected static string INSUFFICIENT_PAYLOAD_MESSAGE = "#LOC_Homestead_TRANSPORTER_INSUFFICIENT_PAYLOAD_MESSAGE"; // "This vessel is too small to establish a transport route.";
        protected static string INVALID_CONNECTION_MESSAGE = "#LOC_Homestead_TRANSPORTER_INVALID_CONNECTION_MESSAGE"; // "Destination must be in a different biome.";
        protected static string ORIGIN_DEPOT_GUI_NAME = "#LOC_Homestead_TRANSPORTER_ORIGIN_DEPOT_GUI_NAME";  // "Origin depot";
        protected static string ROUTE_COST_GUI_NAME = "#LOC_Homestead_TRANSPORTER_ROUTE_COST_GUI_NAME";  // "Route cost";
        protected static string ROUTE_IN_PROGRESS_MESSAGE = "#LOC_Homestead_TRANSPORTER_ROUTE_IN_PROGRESS_MESSAGE"; // "You must complete or cancel the current route before starting a new route!";
        protected static string ROUTE_PAYLOAD_GUI_NAME = "#LOC_Homestead_TRANSPORTER_ROUTE_PAYLOAD_GUI_NAME";  // "Route payload";
        protected static string ROUTE_PAYLOADCOST_GUI_NAME = "#LOC_Homestead_TRANSPORTER_ROUTE_PAYLOADCOST_GUI_NAME";  // "Credits / Payload";
        protected static string ROUTE_STARTED_MESSAGE = "#LOC_Homestead_TRANSPORTER_ROUTE_STARTED_MESSAGE";  // "A new transport route has been initiated. Fly safe!";
        protected static string ROUTE_CANCELLED_MESSAGE = "#LOC_Homestead_TRANSPORTER_ROUTE_CANCELLED_MESSAGE";  // "Transport route has been cancelled.";

        // Homestead (7д, ВЭ-К2): a route carries kg (the containers' Payload, Economy/Containers.cfg); at least 1 kg.
        protected const int MINIMUM_PAYLOAD = 1;
        protected const string PAW_GROUP_NAME = "homestead-transporter";
        protected const string PAW_GROUP_DISPLAY_NAME = "#LOC_Homestead_PAW_TransporterModule_GroupDisplayName";

        protected List<ICargo> _cargoModules;

        #region KSP fields
        [KSPField(
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME,
            guiActive = false,
            guiActiveEditor = false,
            guiName = "Origin depot")]
        public string OriginDepotDisplay = string.Empty;

        /// <summary>Always 0 until Б2 (ВЭ-К2): TransportCredits are gone (Q2 B), the fuel a route burns is not counted yet.
        /// Kept because OnStart and the crew transporter set its PAW name and group (Fields[nameof(RouteCost)]); not shown,
        /// not saved.</summary>
        [KSPField(
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME,
            guiActive = false,
            guiActiveEditor = false,
            guiName = "Route cost")]
        public int RouteCost;

        [KSPField(isPersistant = true)]
        public string RouteId = string.Empty;

        [KSPField(
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME,
            guiName = "Route payload",
            guiActive = true,
            guiActiveEditor = true,
            isPersistant = false)]
        public string RoutePayload;

        [KSPField(
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME,
            guiName = "Credits / Payload",
            guiActive = false,
            guiActiveEditor = false,
            isPersistant = false)]
        public double RoutePayloadCost;

        [KSPField(isPersistant = true)]
        public bool IsConnectedToOrigin = false;

        [KSPField(isPersistant = true)]
        public double StartingVesselMass;

        [KSPField(isPersistant = true)]
        public string OriginBody;

        [KSPField(isPersistant = true)]
        public string OriginBiome;

        /// <summary>Depot B of the sample, set when it connected there (порция 4-1).</summary>
        [KSPField(isPersistant = true)]
        public string DestinationBody = string.Empty;

        [KSPField(isPersistant = true)]
        public string DestinationBiome = string.Empty;

        /// <summary>The launch id of this part when its sample started (Part.launchID; every launch gives new ids): a copy of
        /// the vessel launched again from the store or a craft file carries the sample of the vessel it was made from — a
        /// different id, so it is dropped (OnStart).</summary>
        [KSPField(isPersistant = true)]
        public uint SampleLaunchId;

        /// <summary>The sample so far, one line: the leg, its time, what it burned (or why it broke).</summary>
        [KSPField(
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME,
            guiName = "Sample round trip",
            guiActive = false,
            guiActiveEditor = false,
            isPersistant = false)]
        public string SampleText = string.Empty;
        #endregion

        /// <summary>The sample round trip being recorded (saved in the SAMPLE node of the module).</summary>
        public SampleFlight Sample { get; } = new SampleFlight();

        /// <summary>The passengers of the sample (порция 5-3, Б11): the route's crew and the passengers marked at A, their check at
        /// B; empty — a cargo sample. Saved with the sample (SAMPLE node, keys «pax…»).</summary>
        public Passengers.Core.PassengerSample Pax { get; } = new Passengers.Core.PassengerSample();

        /// <summary>The passengers of the sample, one line (П28): dose and stress against their danger thresholds, breakdowns
        /// counted; at B — the seats or why there are none.</summary>
        [KSPField(
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME,
            guiName = "Passengers",
            guiActive = false,
            guiActiveEditor = false,
            isPersistant = false)]
        public string PaxText = string.Empty;

        /// <summary>1.13 RB-14 «стыковка прервёт образец» (8.1, П23): what breaks the sample, shown while it records — docking
        /// (a claw too), a resource transfer from another vessel, a part from another vessel (BreakSample); a crew transfer only
        /// takes a passenger out (PassengerLeft).</summary>
        [KSPField(
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME,
            guiName = "Breaks the sample",
            guiActive = false,
            guiActiveEditor = false,
            isPersistant = false)]
        public string SampleBreaksText = string.Empty;

        /// <summary>Always true now: the old passenger transporter (a subclass that recorded no sample) is gone since 0.8.66 (Б19);
        /// the branches for false are left from it.</summary>
        public virtual bool RecordsSample => true;

        private const string SAMPLE_NODE_NAME = "SAMPLE";
        private readonly Dictionary<string, double> _tanks = new Dictionary<string, double>();
        private readonly Dictionary<uint, double> _dry = new Dictionary<uint, double>();
        private readonly List<ModuleEngines> _engines = new List<ModuleEngines>();
        private readonly List<ModuleWheelBase> _wheels = new List<ModuleWheelBase>();
        private int _partsCached = -1;
        private bool _eventsSubscribed;

        #region KSP actions and events
        [KSPAction("Connect to origin depot")]
        public void ConnectToOriginAction(KSPActionParam param)
        {
            ConnectToOriginEvent();
        }

        [KSPEvent(
            guiActive = true,
            guiActiveEditor = false,
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME)]
        public void ConnectToOriginEvent()
        {
            ConnectToOrigin();
        }

        [KSPAction("Cancel route")]
        public void CancelRouteAction(KSPActionParam param)
        {
            CancelRouteEvent();
        }

        [KSPEvent(
            guiActive = true,
            guiActiveEditor = false,
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME)]
        public void CancelRouteEvent()
        {
            // a short question: the stock dialog (until Homestead 0.9.18 an IMGUI window of this module)
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadCancelRoute", Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_CONFIRM_CANCEL_ROUTE_MESSAGE"),
                    Localizer.Format("#LOC_Homestead_TRASNPORTER_UI_CONFIRMATION_DIALOG_WINDOW_TITLE"), HighLogic.UISkin,
                    new DialogGUIButton(Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_YES_MESSAGE"), () =>
                    {
                        // the part went while the question was open (staged off, vessel gone): nothing to cancel
                        if (this == null) return;
                        // called by the dialog's button: nothing above it would catch or say a failure
                        try
                        {
                            ConfirmCancelRoute();
                        }
                        catch (Exception e)
                        {
                            Debug.LogError($"[Homestead] routes: cancelling the route of {part?.partInfo?.name} failed: {e}");
                            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                        }
                    }),
                    new DialogGUIButton(Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_NO_MESSAGE"), () => { })),
                false, HighLogic.UISkin);
        }

        [KSPAction("Score the round trip")]
        public void ScoreSampleAction(KSPActionParam param)
        {
            ScoreSampleEvent();
        }

        [KSPEvent(
            guiActive = true,
            guiActiveEditor = false,
            guiName = "Score the round trip",
            groupName = PAW_GROUP_NAME,
            groupDisplayName = PAW_GROUP_DISPLAY_NAME)]
        public void ScoreSampleEvent()
        {
            if (RecordsSample)
                ScoreSample();
        }
        #endregion

        protected virtual void CacheCargoModules()
        {
            var modules = vessel?.FindPartModulesImplementing<Homestead_CargoModule>();
            if (modules != null)
            {
                _cargoModules = new List<ICargo>();
                foreach (var module in modules)
                {
                    _cargoModules.Add(module);
                }
            }
            else
            {
                _cargoModules = null;
            }
        }

        protected virtual bool CanConnectToOrigin()
        {
            var deployCheckResult = CanConnectToDepot(idleHopperRides: true);
            if (!string.IsNullOrEmpty(deployCheckResult))
            {
                DisplayMessage(deployCheckResult);
                return false;
            }
            return true;
        }

        /// <summary>ВЭ-К2: a route costs nothing until Б2 (the counter of what it burns from the tanks) — upstream charged
        /// TransportCredits, 1 a tonne the vessel lost, and the model removed them (Q2 B).</summary>
        protected virtual int CalculateRouteCost()
        {
            return 0;
        }

        protected virtual IRoutePayload CalculateRoutePayload(bool verifyRoute = true)
        {
            if (_cargoModules == null || _cargoModules.Count < 1)
            {
                return CargoRoutePayload.Zero;
            }

            return new CargoRoutePayload(_cargoModules
                .Where(m => !verifyRoute || m.VerifyRoute(RouteId))
                .Sum(m => ((CargoPayload)m.GetPayload()).Payload));
        }

        public void ConfirmCancelRoute()
        {
            ResetRoute();
            Messenger.DisplayMessage(ROUTE_CANCELLED_MESSAGE);
        }

        // The base class's ConnectToDepotEvent is «Connect to destination depot»: the sample reaches B and starts back
        // (порция 4-1); the route opens at A (ScoreSample).
        protected override void ConnectToDepot()
        {
            // Check for issues that would prevent deployment
            var deployCheckResult = CanConnectToDepot(idleHopperRides: true);
            if (!string.IsNullOrEmpty(deployCheckResult))
            {
                DisplayMessage(deployCheckResult);
                return;
            }

            var destinationBody = vessel.mainBody.name;
            var destinationBiome = GetVesselBiome();
            if (destinationBody == OriginBody && destinationBiome == OriginBiome)
            {
                DisplayMessage(INVALID_CONNECTION_MESSAGE);
                return;
            }
            // СЕР14: a one-way sample goes to a node on a low orbit of the home world
            if (Sample.OneWay && Sample.Phase == SamplePhase.Out && !LowHomeOrbit())
            {
                DisplayMessage(Localizer.Format("#LOC_Homestead_OneWay_NotLowOrbit", Depot(destinationBody, destinationBiome)));
                return;
            }

            var routePayload = CalculateRoutePayload();
            if (!Pax.Any && !routePayload.HasMinimumPayload(MINIMUM_PAYLOAD))
            {
                DisplayMessage(INSUFFICIENT_PAYLOAD_MESSAGE);
                return;
            }

            switch (Sample.Phase)
            {
                case SamplePhase.None:
                    // connected at A before samples existed: nothing was recorded
                    DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_NOT_STARTED"));
                    return;
                case SamplePhase.Broken:
                    DisplayMessage(BrokenText());
                    return;
                case SamplePhase.Back:
                    DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_ALREADY_AT_B", Depot(DestinationBody, DestinationBiome)));
                    return;
            }

            // a passenger sample (порция 5-3): B must pair with A for seats (П2, П5) and have a terminal the vessel stands at (П3, П25)
            if (Pax.Any)
            {
                string refusal = SeatsRefusal(OriginBody, OriginBiome, destinationBody, destinationBiome);
                if (refusal != null)
                {
                    DisplayMessage(refusal);
                    return;
                }
            }

            double now = Planetarium.GetUniversalTime();
            Feed();   // what this frame burned still belongs to the way out
            FeedWear(true);
            Sample.ArriveAtDestination(now, Depot(destinationBody, destinationBiome), WindowChain(OriginBody, destinationBody));
            if (Pax.Any)
            {
                try
                {
                    CheckPassengersAtB(now);
                }
                catch (Exception e)
                {
                    // the leg is recorded; the seats cannot be judged — none (the trip can still be flown back)
                    Pax.FailCheck(Pax.Passengers.FirstOrDefault());
                    Debug.LogError($"[Homestead] routes: {vessel.vesselName}: checking the passengers at B failed — no seats: {e}");
                }
            }
            AnchorOnConnect(vessel);   // Б16
            DestinationBody = destinationBody;
            DestinationBiome = destinationBiome;
            Debug.Log($"[Homestead] routes: {vessel.vesselName}: sample at B {destinationBody}:{destinationBiome} after " +
                      $"{(now - Sample.StartUT) / DaySeconds:F2} days, burned {Burned(0)}; {Way(0)}");
            string atB = UI.HsText.Format("#LOC_Homestead_ROUTE_SAMPLE_AT_B",
                Depot(destinationBody, destinationBiome), Span(Sample.ArriveUT - Sample.LegFrom(0)),
                Colonies.Units.Tonnes(Samples.Tonnes(Sample.Burned[0]) * 1000), Depot(OriginBody, OriginBiome));
            if (Pax.Any)
            {
                atB += "\n" + PaxVerdictText();
                // П14, П26: what the pair pays for its plane change a leg (the sample pays it itself: only said)
                string plane = Passengers.PlaneNote.Of(OriginBody, OriginBiome, destinationBody, destinationBiome, out string noPlane);
                if (plane != null)
                    atB += "\n" + plane;
                else if (noPlane != null)
                    Debug.Log($"[Homestead] routes: {vessel.vesselName}: no plane change said at B: {noPlane}");
            }
            ScreenMessages.PostScreenMessage(atB, Pax.Any ? 15f : 10f, ScreenMessageStyle.UPPER_CENTER);
            UpdatePawItems();
            TogglePawItems();
        }

        // ------------------------------------------------------------ the passengers of a sample (порция 5-3)

        /// <summary>Why the pair cannot carry seats or the vessel cannot connect here as a passenger ship, or null: the topology
        /// (П2, П5), a terminal at this end (<paramref name="bBody"/>:<paramref name="bBiome"/> — where the vessel is), the vessel at
        /// it (П25: the setting П12 on the ground, the band in orbit).</summary>
        private string SeatsRefusal(string aBody, string aBiome, string bBody, string bBiome)
        {
            var topology = Passengers.Core.SeatRules.Topology(aBody, aBiome, bBody, bBiome);
            if (topology != Passengers.Core.SeatTopology.Ok)
                return TopologyText(topology, aBody, aBiome, bBody, bBiome);
            if (!Passengers.PassengersScenario.IsLoaded)
                return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            if (!Passengers.PassengersScenario.HasTerminal(bBody, bBiome))
                return Localizer.Format("#LOC_Homestead_PAX_SAMPLE_NO_TERMINAL", Depot(bBody, bBiome));
            if (Passengers.TerminalLanding.Check(vessel, bBody, bBiome, out string why) != Passengers.Core.Landing.Ok)
                return why;
            return null;
        }

        /// <summary>П5: «поверхность Муны <-> НОО — нельзя: только через орбиту Муны».</summary>
        private static string TopologyText(Passengers.Core.SeatTopology t, string aBody, string aBiome, string bBody, string bBiome)
        {
            string pair = $"{Depot(aBody, aBiome)} <-> {Depot(bBody, bBiome)}";
            switch (t)
            {
                case Passengers.Core.SeatTopology.SurfaceToOtherOrbit:
                    string surface = aBiome == Passengers.Core.SeatRules.OrbitBiome ? bBody : aBody;
                    return Localizer.Format("#LOC_Homestead_PAX_TOPOLOGY_OTHER_ORBIT", pair, BodyTitle(surface));
                case Passengers.Core.SeatTopology.SurfaceToSurface:
                    return Localizer.Format("#LOC_Homestead_PAX_TOPOLOGY_SURFACES", pair);
                default:
                    return INVALID_CONNECTION_MESSAGE;
            }
        }

        /// <summary>П22 at B: every passenger aboard and alive, his Kerbalism rules below their danger thresholds, no breakdown
        /// counted since A.</summary>
        private void CheckPassengersAtB(double now)
        {
            var aboard = vessel.GetVesselCrew();
            var log = Passengers.PassengersScenario.Instance?.Breakdowns;
            // И7 (РД10): the storms the way met are replaced by the mean of the solar cycle in the dose «in order»
            Radiation.Core.StormTally storms = null;
            Passengers.PassengersScenario.Instance?.Storms.TryGetValue(vessel.id, out storms);
            if (storms != null)
                Debug.Log($"[Homestead] routes: {vessel.vesselName}: {storms}");
            else
                Debug.Log($"[Homestead] routes: {vessel.vesselName}: the storms of the way not counted (no Kerbalism or its step not patched, " +
                          "the sample began before 0.8.72, or its tally was lost) — the dose is checked as Kerbalism has it");
            if (storms != null && storms.Failed)
                storms = null;   // not complete: the dose as Kerbalism has it
            var checks = new List<Passengers.Core.PassengerCheck>();
            foreach (var name in Pax.Passengers)
            {
                var k = aboard.FirstOrDefault(x => x.name == name);
                var c = new Passengers.Core.PassengerCheck
                {
                    Name = name,
                    Aboard = k != null && k.rosterStatus == ProtoCrewMember.RosterStatus.Assigned,
                    Breakdowns = log?.Count(name, Sample.StartUT, now) ?? 0,
                };
                if (c.Aboard)
                {
                    var rules = Passengers.KerbalismHealth.Rules(name, false, out bool failed);
                    c.Unread = failed;
                    if (rules != null)
                    {
                        for (int i = 0; storms != null && i < rules.Count; i++)
                        {
                            if (rules[i].Rule != "radiation")
                                continue;
                            var r = rules[i];
                            double variance = Passengers.KerbalismHealth.RadiationVariance(name, storms.Expected > storms.Got);
                            double dose = r.Problem;
                            r.Problem = storms.Corrected(dose, variance);
                            rules[i] = r;
                            Pax.StormsCorrected = true;
                            Debug.Log($"[Homestead] routes: {vessel.vesselName}: passenger {name}: dose {dose:F3} -> {r.Problem:F3} " +
                                      $"(storms × his {variance:F3}: got {storms.Got * variance:F3}, mean {storms.Expected * variance:F3})");
                        }
                        c.Rules.AddRange(rules);
                    }
                }
                checks.Add(c);
                Debug.Log($"[Homestead] routes: {vessel.vesselName}: passenger {name} at B — aboard {c.Aboard}, breakdowns {c.Breakdowns}" +
                          (c.Unread ? ", health NOT read" : "") + (c.Rules.Count > 0 ? ", " + string.Join(", ", c.Rules.Select(r =>
                              $"{r.Rule} {r.Problem:F3}/{r.Danger:F2}").ToArray()) : ""));
            }
            if (log == null)
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: PassengersScenario not loaded — breakdowns of passengers not counted at B");
            Pax.CheckAtB(checks);
            Passengers.PassengersScenario.Instance?.Storms.Remove(vessel.id);
            Debug.Log($"[Homestead] routes: {vessel.vesselName}: passengers at B — {(Pax.Seats > 0 ? $"in order, {Pax.Seats} seats" : $"{Pax.Fault} ({Pax.FaultName} {Pax.FaultRule} {Pax.FaultValue:F3}/{Pax.FaultLimit:F2})")}");
        }

        /// <summary>The passengers' verdict for the player: the seats, or who and what failed.</summary>
        private string PaxVerdictText()
        {
            if (Pax.Seats > 0)
                return Localizer.Format("#LOC_Homestead_PAX_SAMPLE_IN_ORDER", Pax.Seats);
            string who = Names(new[] { Pax.FaultName ?? "?" });
            switch (Pax.Fault)
            {
                case Passengers.Core.PassengerFault.Left:
                    return Localizer.Format("#LOC_Homestead_PAX_FAULT_LEFT", who);
                case Passengers.Core.PassengerFault.NotAboard:
                    return Localizer.Format("#LOC_Homestead_PAX_FAULT_NOT_ABOARD", who);
                case Passengers.Core.PassengerFault.Rule:
                    return Localizer.Format("#LOC_Homestead_PAX_FAULT_RULE", who, RuleTitle(Pax.FaultRule),
                        UI.Core.NumberFormat.Number(Pax.FaultValue, 2, Ru), UI.Core.NumberFormat.Number(Pax.FaultLimit, 2, Ru))
                        + (Pax.FaultRule == "radiation" && Pax.StormsCorrected ? " " + Localizer.Format("#LOC_Homestead_PAX_STORM_HINT") : "");
                case Passengers.Core.PassengerFault.Breakdown:
                    return Localizer.Format("#LOC_Homestead_PAX_FAULT_BREAKDOWN", who);
                case Passengers.Core.PassengerFault.Unread:
                    return Localizer.Format("#LOC_Homestead_PAX_FAULT_UNREAD", who);
            }
            return Localizer.Format("#LOC_Homestead_PAX_FAULT_NOT_CHECKED");
        }

        /// <summary>A Kerbalism rule for the player: its own title key if we have one, else its name.</summary>
        private static string RuleTitle(string rule) =>
            Localizer.TryGetStringByTag("#LOC_Homestead_PAX_RULE_" + (rule ?? "").Replace(' ', '_'), out string s) ? s : rule ?? "?";

        /// <summary>П28 in the menu: on the way to B the worst dose and stress of the passengers against their danger thresholds
        /// and the breakdowns counted; after B — the verdict.</summary>
        private void RefreshPaxText()
        {
            if (!Pax.Any || Sample.Phase == SamplePhase.None)
            {
                PaxText = string.Empty;
                return;
            }
            if (Pax.CheckedAtB || Pax.Fault != Passengers.Core.PassengerFault.None)
            {
                PaxText = PaxVerdictText();
                return;
            }
            double now = Planetarium.GetUniversalTime();
            var log = Passengers.PassengersScenario.Instance?.Breakdowns;
            int breakdowns = 0;
            Passengers.Core.RuleReading? dose = null, stress = null;
            foreach (var name in Pax.Passengers)
            {
                breakdowns += log?.Count(name, Sample.StartUT, now) ?? 0;
                var rules = Passengers.KerbalismHealth.Rules(name, false, out _);
                if (rules == null)
                    continue;
                foreach (var r in rules)
                {
                    if (r.Rule == "radiation" && (dose == null || r.Problem > dose.Value.Problem))
                        dose = r;
                    if (r.Breakdown && (stress == null || r.Problem > stress.Value.Problem))
                        stress = r;
                }
            }
            string text = Localizer.Format("#LOC_Homestead_PAX_PAW", Pax.Passengers.Count, breakdowns);
            if (dose != null)
                text += "; " + Localizer.Format("#LOC_Homestead_PAX_PAW_DOSE", UI.Core.NumberFormat.Number(dose.Value.Problem, 1, Ru),
                    UI.Core.NumberFormat.Number(dose.Value.Danger, 1, Ru));
            if (stress != null)
                text += "; " + Localizer.Format("#LOC_Homestead_PAX_PAW_STRESS", UI.Core.NumberFormat.Number(stress.Value.Problem, 2, Ru),
                    UI.Core.NumberFormat.Number(stress.Value.Danger, 2, Ru));
            // И7: what storms the way met and what the mean of the cycle gives instead (the dose at B is counted with the mean)
            Radiation.Core.StormTally storms = null;
            if (vessel != null && Passengers.PassengersScenario.Instance?.Storms.TryGetValue(vessel.id, out storms) == true && !storms.Empty
                && !storms.Failed)
                text += "; " + Localizer.Format("#LOC_Homestead_PAX_PAW_STORMS", UI.Core.NumberFormat.Number(storms.Got, 2, Ru),
                    UI.Core.NumberFormat.Number(storms.Expected, 2, Ru));
            PaxText = text;
        }

        /// <summary>«Connect to origin depot». A vessel without cargo containers but with crew may be a passenger ship (порция 5-3,
        /// П21): the player marks the route's crew first (<see cref="AskRouteCrew"/>), the other crew kerbals are the sample's
        /// passengers. With containers everyone aboard is the route's crew (a cargo ship carries no seats, П1).</summary>
        protected virtual void ConnectToOrigin()
        {
            if (IsConnectedToOrigin && Sample.Recording)
            {
                DisplayMessage(ROUTE_IN_PROGRESS_MESSAGE);
                return;
            }
            CacheCargoModules();
            bool containers = _cargoModules != null && _cargoModules.Count > 0;
            if (RecordsSample && !containers && vessel != null && vessel.GetVesselCrew().Any(k => k.type == ProtoCrewMember.KerbalType.Crew))
            {
                AskRouteCrew();
                return;
            }
            // stage 4 of the serial launcher (Cr2-5): a rocket of the list with a fitting draft at the Space Center — the player
            // picks the kind of the sample (the dialog starts it)
            if (RecordsSample && containers && !(IsConnectedToOrigin && Sample.Recording) && OfferOneWay())
                return;
            string why = StartAtOrigin(null);
            if (why != null)
                DisplayMessage(why);
        }

        /// <summary>
        /// The sample starts here at A (null — started, else why not, nothing changed). <paramref name="routeCrew"/>: the kerbals
        /// the player marked as the route's crew (П21) — every other crew kerbal aboard is a passenger; null — no marking (a cargo
        /// ship: everyone aboard is the route's crew). Passengers need no containers but a terminal at A, the vessel at it (П25),
        /// and no containers aboard (П1).
        /// </summary>
        protected string StartAtOrigin(ICollection<string> routeCrew)
        {
            if (IsConnectedToOrigin && Sample.Recording)
                return ROUTE_IN_PROGRESS_MESSAGE;
            var check = CanConnectToDepot(idleHopperRides: true);
            if (!string.IsNullOrEmpty(check))
                return check;

            CacheCargoModules();
            bool containers = _cargoModules != null && _cargoModules.Count > 0;
            var aboard = vessel.GetVesselCrew();
            var passengers = routeCrew == null || !RecordsSample ? new List<string>()
                : aboard.Where(k => k.type == ProtoCrewMember.KerbalType.Crew && !routeCrew.Contains(k.name)).Select(k => k.name).ToList();
            string body = vessel.mainBody.name, biome = GetVesselBiome();
            if (passengers.Count > 0)
            {
                if (containers)
                    return Localizer.Format("#LOC_Homestead_PAX_SAMPLE_MIXED");
                if (!Passengers.PassengersScenario.IsLoaded)
                    return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
                if (!Passengers.PassengersScenario.HasTerminal(body, biome))
                    return Localizer.Format("#LOC_Homestead_PAX_SAMPLE_NO_TERMINAL", Depot(body, biome));
                if (Passengers.TerminalLanding.Check(vessel, body, biome, out string why) != Passengers.Core.Landing.Ok)
                    return why;
            }
            else if (!containers)
                return routeCrew != null ? Localizer.Format("#LOC_Homestead_PAX_SAMPLE_NOBODY") : INSUFFICIENT_PAYLOAD_MESSAGE;

            if (IsConnectedToOrigin)
                ResetRoute();   // a broken sample, or one connected before samples existed: start again from here
            RouteId = Guid.NewGuid().ToString("N");
            if (_cargoModules != null)
                foreach (var module in _cargoModules)
                    module.StartRoute(RouteId);

            OriginBody = body;
            OriginBiome = biome;
            StartingVesselMass = vessel.totalMass;
            IsConnectedToOrigin = true;
            AnchorOnConnect(vessel);   // Б16: an old save's orbital node takes its band from the first connection
            if (RecordsSample)
            {
                StartSample();
                if (passengers.Count > 0)
                {
                    Pax.Start(aboard.Where(k => routeCrew.Contains(k.name)).Select(k => k.name), passengers);
                    var paxScenario = Passengers.PassengersScenario.Instance;
                    if (paxScenario != null && Radiation.SampleStorms.Patched)
                        paxScenario.Storms[vessel.id] = new Radiation.Core.StormTally();   // И7: the storms of the way to B, from now
                    Debug.Log($"[Homestead] routes: {vessel.vesselName}: a passenger sample — route crew [{string.Join(", ", Pax.Crew)}], " +
                              $"passengers [{string.Join(", ", Pax.Passengers)}]");
                }
            }

            ShowOriginDepot();
            UpdatePawItems();
            TogglePawItems();

            if (!_oneWayStarting)   // a one-way sample says its own (StartOneWay)
                Messenger.DisplayMessage(!RecordsSample ? ROUTE_STARTED_MESSAGE
                : Pax.Any ? UI.HsText.Format("#LOC_Homestead_PAX_SAMPLE_STARTED", Depot(OriginBody, OriginBiome), Pax.Passengers.Count,
                    Names(Pax.Passengers), Pax.Crew.Count == 0 ? Localizer.Format("#LOC_Homestead_PAX_SAMPLE_NO_CREW") : Names(Pax.Crew))
                : UI.HsText.Format("#LOC_Homestead_ROUTE_SAMPLE_STARTED", Depot(OriginBody, OriginBiome)));
            return null;
        }

        /// <summary>The kerbals by their names for the player.</summary>
        private static string Names(IEnumerable<string> names)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            return string.Join(", ", names.Select(n => roster?[n]?.displayName ?? n).ToArray());
        }

        private static PopupDialog _crewDialog;

        /// <summary>
        /// П21: who of the crew aboard is the route's crew (they go into the route with the ship and stay its crew); the others are
        /// the passengers of the sample, its seats S. Pilots are marked at first. A stock dialog (decided by the developer: the
        /// recorder's window comes with the windows of the passenger routes, порция 5-5).
        /// </summary>
        private void AskRouteCrew()
        {
            var crew = vessel.GetVesselCrew().Where(k => k.type == ProtoCrewMember.KerbalType.Crew).ToList();
            var marked = new HashSet<string>(crew.Where(k => k.trait == KerbalRoster.pilotTrait).Select(k => k.name));
            var options = new List<DialogGUIBase>();
            foreach (var k in crew)
            {
                string name = k.name;
                // no «★»: the dialog's font has none
                options.Add(new DialogGUIToggle(marked.Contains(name),
                    Localizer.Format("#LOC_Homestead_PAX_CREW_ITEM", k.displayName, k.experienceTrait?.Title ?? k.trait, k.experienceLevel),
                    on =>
                    {
                        if (on) marked.Add(name);
                        else marked.Remove(name);
                    }));
            }
            options.Add(new DialogGUIButton(Localizer.Format("#LOC_Homestead_PAX_CREW_CONNECT"), () =>
            {
                try
                {
                    string why = StartAtOrigin(marked);
                    if (why != null)
                        DisplayMessage(why);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: connecting at A failed: {e}");
                    DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                }
            }, true));
            options.Add(new DialogGUIButton(Localizer.Format("#LOC_Homestead_PAX_CREW_CANCEL"), () => { }, true));
            try
            {
                // Unity's own null: a dialog that closed itself is destroyed, not null to «?.»
                if (_crewDialog != null)
                    _crewDialog.Dismiss();
                _crewDialog = null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] routes: the old crew dialog not closed: {e.Message}");
            }
            _crewDialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadRouteCrew", Localizer.Format("#LOC_Homestead_PAX_CREW_ASK", Depot(vessel.mainBody.name, GetVesselBiome())),
                    Localizer.Format("#LOC_Homestead_PAX_CREW_TITLE"), HighLogic.UISkin, 420, options.ToArray()), false, HighLogic.UISkin);
        }

        /// <summary>Tests (MCP): «Connect to origin depot» with the route's crew given by name ('|' between; "" — nobody, all
        /// passengers); «ok» or the refusal.</summary>
        public string McpConnectWithCrew(string crew)
        {
            var names = (crew ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            return StartAtOrigin(names) ?? "ok";
        }

        // ------------------------------------------------------------ the sample round trip (порция 4-1)

        private void StartSample()
        {
            Samples.ReadTanks(vessel, _tanks);
            Samples.ReadDry(vessel, _dry);
            string planet = Samples.PlanetOf(vessel.mainBody, out _);
            Sample.Start(Planetarium.GetUniversalTime(), planet, vessel.GetCrewCount(), _dry, _tanks);
            var names = new Dictionary<uint, string>();
            foreach (var c in Homestead.Ships.ShipCopies.RouteCopies(vessel.BackupVessel(), names))
                if (c.Part != 0)
                    Sample.StartParts[c.Part] = new StartPart { Cost = c.Cost, Name = names[c.Part] };
            FeedWear(true);
            if (!Finance.LaunchFees.Enabled)
                Sample.FeesUntracked = true;
            SampleLaunchId = part.launchID;
            DestinationBody = DestinationBiome = string.Empty;
            Debug.Log($"[Homestead] routes: {vessel.vesselName}: sample starts at {OriginBody}:{OriginBiome} (planet {planet}), " +
                      $"crew {Sample.Crew}, dry {_dry.Values.Sum():F3} t, tanks: " +
                      string.Join(", ", _tanks.Select(t => $"{t.Key} {t.Value:F2}")));
        }

        /// <summary>Docking, a transfer or a part from another vessel (8.1), or a failed recording ("error"): the sample no longer
        /// counts. The sample is broken first; a failure of the message after it is only logged.</summary>
        public void BreakSample(string by)
        {
            if (!Sample.Recording)
                return;
            Sample.Break(by);
            Debug.Log($"[Homestead] routes: {vessel?.vesselName}: sample broken by {by}");
            try
            {
                DisplayMessage(BrokenText());
                UpdatePawItems();
                TogglePawItems();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: the sample is broken ({by}), but its message or menu failed: {e}");
            }
        }

        private static readonly Dictionary<string, string> BrokenKeys = new Dictionary<string, string>
        {
            { "docking", "DOCKING" }, { "transfer", "TRANSFER" }, { "part", "PART" }, { "error", "ERROR" }, { "fuel", "FUEL" },
        };

        private string BrokenKey(string prefix) =>
            prefix + (BrokenKeys.TryGetValue(Sample.BrokenBy ?? "", out string k) ? k : "ERROR");

        private string BrokenText() =>
            Localizer.Format(BrokenKey("#LOC_Homestead_ROUTE_SAMPLE_BROKEN_"), Depot(OriginBody, OriginBiome));

        PopupDialog _payerDialog;

        /// <summary>The fuel on the way back is A's as well: what the sample took into its tanks away from depot A (8.6); none — it may be.</summary>
        private List<string> RefuelledOnWay() => Sample.RefuelledOnWay(r => PartResourceLibrary.Instance?.GetDefinition(r)?.density ?? 0);

        /// <summary>8.6 (Q3 B): the sample was flown on A's fuel alone — the player chooses who pays the route's fuel; the answer scores it.</summary>
        private void AskPayer(CycleNumbers byLegs, CycleNumbers homePays)
        {
            string a = Depot(OriginBody, OriginBiome), b = Depot(DestinationBody, DestinationBiome);
            // what the depots will really give a flight: without a window — the fuel of the mean day, which the two types may differ in
            double there = PaidKg(0, byLegs).Sum(p => p.Value), back = PaidKg(1, byLegs).Sum(p => p.Value);
            double whole = PaidKg(0, homePays).Concat(PaidKg(1, homePays)).Sum(p => p.Value);
            string text = UI.HsText.Format("#LOC_Homestead_ROUTE_PAYER_TEXT", a, b, Colonies.Units.Tonnes(there), Colonies.Units.Tonnes(back),
                Colonies.Units.Tonnes(whole), Span(byLegs.CycleDays * DaySeconds), Span(homePays.CycleDays * DaySeconds));
            if (homePays.CycleDays > byLegs.CycleDays + 1e-6)
                text += "\n\n" + Localizer.Format("#LOC_Homestead_ROUTE_PAYER_WINDOW");
            if (_payerDialog != null)
                _payerDialog.Dismiss();
            DialogGUIButton Choice(string label, bool all) => new DialogGUIButton(label, () =>
            {
                _payerDialog = null;
                try
                {
                    ScoreSample(all);
                }
                catch (Exception e)
                {
                    // the dialog's button: nothing above it would catch or say a failure
                    Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: scoring the sample failed: {e}");
                    DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_FAILED"));
                }
            });
            _payerDialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadRoutePayer", text, Localizer.Format("#LOC_Homestead_ROUTE_PAYER_TITLE"), HighLogic.UISkin, 460,
                    Choice(Localizer.Format("#LOC_Homestead_ROUTE_PAYER_LEGS"), false), Choice(Localizer.Format("#LOC_Homestead_ROUTE_PAYER_HOME", a), true),
                    new DialogGUIButton(Localizer.Format("#LOC_Homestead_ROUTE_PAYER_CANCEL"), () => _payerDialog = null)), false, HighLogic.UISkin);
        }

        /// <summary>At A again: check the sample (8.1) and open the route. <paramref name="homePaysAll"/> — the player's answer who pays the
        /// fuel (<see cref="AskPayer"/>); null — not asked yet: asked when there is a choice, else by legs.</summary>
        private void ScoreSample(bool? homePaysAll = null)
        {
            // The ship leaves for its route through a save and the Space Center (Routes.Fleets.Leave): only the vessel the player
            // flies, and only when the game lets him leave for the Space Center (not moving over the ground, not in an atmosphere…).
            if (vessel != FlightGlobals.ActiveVessel || FlightGlobals.ClearToSave() != ClearToSaveStatus.CLEAR
                || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter)
            {
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_NOT_NOW"));
                return;
            }
            var check = CanConnectToDepot(idleHopperRides: true);
            if (string.IsNullOrEmpty(check))
                check = SurveyFileRefusal();   // п. 8.8: the ship leaves the game for its fleet
            if (!string.IsNullOrEmpty(check))
            {
                DisplayMessage(check);
                return;
            }
            // stage 4 of the serial launcher (СЕР15): a one-way sample is scored at B
            if (Sample.OneWay)
            {
                ScoreOneWay();
                return;
            }
            string body = vessel.mainBody.name, biome = GetVesselBiome();
            if (Sample.Phase == SamplePhase.Back && (body != OriginBody || biome != OriginBiome))
            {
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_NOT_AT_A", Depot(OriginBody, OriginBiome), Depot(body, biome)));
                return;
            }
            Feed();
            FeedWear(true);
            Samples.ReadDry(vessel, _dry);
            var payload = CalculateRoutePayload();
            var notInModel = Samples.PropellantsNotInModel(Sample);
            // a passenger ship has no containers (П1, Н8): its seats stand for them
            var refusal = Sample.Check(_dry, Pax.Any || payload.HasMinimumPayload(MINIMUM_PAYLOAD), notInModel);
            if (refusal != SampleRefusal.None)
            {
                Debug.Log($"[Homestead] routes: {vessel.vesselName}: sample not scored: {refusal} (dry share {Sample.DryShare(_dry):P1})");
                DisplayMessage(RefusalText(refusal, notInModel));
                return;
            }
            if (Pax.Any)
            {
                // the pair (П2), the terminal at A and the vessel at it (П25); the seats — the passengers in order at B (П22)
                string seatsRefusal = SeatsRefusal(DestinationBody, DestinationBiome, OriginBody, OriginBiome);
                if (seatsRefusal != null)
                {
                    DisplayMessage(seatsRefusal);
                    return;
                }
                if (Pax.Seats <= 0)
                {
                    Debug.Log($"[Homestead] routes: {vessel.vesselName}: sample not scored: no seats ({Pax.Fault} {Pax.FaultName})");
                    DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_SAMPLE_NO_SEATS", PaxVerdictText()));
                    return;
                }
            }

            // The crew goes with the ship, on assignment (4-3б, Routes/RouteCrew): its life support is the fleet's reserve at A.
            // Only crew: a tourist on assignment fails his tourism contract (KerbalTourParameter, FailOnInactive), a rescued kerbal
            // is not ours yet.
            var notCrew = vessel.GetVesselCrew().Where(k => k.type != ProtoCrewMember.KerbalType.Crew).Select(k => k.displayName).ToList();
            if (notCrew.Count > 0)
            {
                Debug.Log($"[Homestead] routes: {vessel.vesselName}: sample not scored: not crew aboard ({string.Join(", ", notCrew)})");
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_NOT_CREW", string.Join(", ", notCrew)));
                return;
            }
            double now = Planetarium.GetUniversalTime();
            Sample.Finish(now, Depot(OriginBody, OriginBiome), WindowChain(DestinationBody, OriginBody));
            var refuelled = RefuelledOnWay();
            if (homePaysAll == true && refuelled.Count > 0)
            {
                // the tanks were filled while the question stood (it cannot be at A: that is not «on the way»)
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_PAYER_REFUELLED", string.Join(", ", refuelled.Select(Fleets.Title))));
                return;
            }
            bool ask = homePaysAll == null && refuelled.Count == 0;
            CycleNumbers homePays = default(CycleNumbers);
            if (!Cycle(now, payload, homePaysAll == true, out var cycle) || ask && !Cycle(now, payload, true, out homePays))
            {
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_NO_NUMBERS"));
                return;
            }
            if (ask)
            {
                AskPayer(cycle, homePays);
                return;
            }
            var registry = _registry as ScenarioPersister;
            if (registry == null)
            {
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: no registry of routes, the sample stays");
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_FAILED"));
                return;
            }
            var ship = MakeShip(now, payload, cycle);
            ship.HomePaysAll = homePaysAll == true;
            string scored = $"{OriginBody}:{OriginBiome} -> {DestinationBody}:{DestinationBiome}: " +
                      $"{Way(0)}, {Way(1)}, " +
                      $"burned out [{Burned(0)}], back [{Burned(1)}], filled out [{Units(Sample.Filled[0])}], back [{Units(Sample.Filled[1])}]" +
                      $"{(refuelled.Count > 0 ? ", on the way " + string.Join(" ", refuelled) : "")}, paid {(ship.HomePaysAll ? "all by A" : "by legs")}, " +
                      $"Δv {Sample.DeltaV[0]:F0} + {Sample.DeltaV[1]:F0} m/s, class {Sample.Class}, dry share {Sample.DryShare(_dry):P1}, " +
                      $"crew {Sample.Crew}, bodies {string.Join(", ", Sample.Bodies)}, takeoffs {Sample.Takeoffs}, launch fee {Sample.LaunchFee:F0}" +
                      (Sample.FeesUntracked ? " (not tracked all the way: finance module off)" : "") +
                      (ship.HasSeats ? $", {ship.Seats} seats, route crew [{string.Join(", ", ship.CrewNames)}]"
                          : $", payload {((CargoRoutePayload)payload).Payload} kg") + $"; ship {ship.Id}";
            // A check first: a fleet flying above 0 needs the depots to reserve this ship's share too; refused — the sample stays and
            // nobody has moved (a refusal is common: the passengers would go out and back with their flights closed for nothing).
            string failure;
            try
            {
                if (!registry.AddShip(ship, null, true, out failure))
                {
                    // a refuelling of this ship holds the same streams (Ф4-4)
                    DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_REFUSED", failure)
                                   + (Homestead.Ports.PortFills.Of(vessel) != null ? "\n" + Localizer.Format("#LOC_Homestead_Port_StopIt") : ""));
                    return;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: checking the fleet failed, the sample stays: {scored}: {ex}");
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_FAILED"));
                return;
            }
            // read before the sample is spent (ResetRoute clears the origin)
            bool ksc = AtSpaceCenter;
            string depotA = Depot(OriginBody, OriginBiome);
            // Н6: everyone aboard but the route's crew leaves the vessel at A (П43; at the Space Center — for its Astronaut Complex,
            // home after the ship has joined): the ship's snapshot and its crew are the route's crew alone. No bed for one — the
            // scoring waits (those gone come back aboard). Their beds may take what the check counted on (life support of the
            // route's crew at A): then the commit below refuses and they come back.
            var off = new List<ProtoCrewMember>();
            if (Pax.Any)
            {
                string waits = PassengersOff(off, ksc);
                if (waits != null)
                {
                    Debug.Log($"[Homestead] routes: {vessel.vesselName}: sample not scored: the passengers cannot leave at A — {waits}");
                    DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_SAMPLE_WAITS", waits));
                    return;
                }
            }
            // The sample is spent: reset before the snapshot, so the ship carries no sample, route or origin into its copy (a copy
            // with its sample could be scored again when it comes back, 4-2в). Kept aside first: if the summary, the snapshot (every
            // module's OnSave) or the commit fails, the sample is put back and can be scored again, the passengers come back aboard.
            KeptSample kept = null;
            string summary;
            try
            {
                summary = Summary(now, payload, cycle) + "\n\n" + PayerText(ship.HomePaysAll, refuelled);
                kept = KeepSample();
                ResetRoute();
                var snapshot = Fleets.Snapshot(vessel, ship.Crew > 0);
                if (!registry.AddShip(ship, snapshot, false, out failure))
                    throw new InvalidOperationException(failure);
            }
            catch (Exception ex)
            {
                bool back = kept == null || RestoreSample(kept);
                string stuck = PassengersBack(off);
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: the ship did not join the fleet after its check passed — " +
                               $"{(back ? "the sample is put back" : "the sample could not be put back, it is spent")}, the vessel stays: {scored}: {ex}");
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_FAILED") + (stuck != null ? "\n" + stuck : ""));
                return;
            }
            if (ksc)
                foreach (var k in off)
                    HomeAtSpaceCenter(k);
            Debug.Log($"[Homestead] routes: {vessel.vesselName}: sample scored, {scored}" +
                      (off.Count > 0 ? $"; left at A: {string.Join(", ", off.Select(k => k.name))}" : ""));
            string text = summary;
            try
            {
                text += "\n\n" + FleetText(registry.FleetRoute(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome, ship.HasSeats));
                if (off.Count > 0)
                    text += "\n\n" + (ksc
                        ? UI.HsText.Format("#LOC_Homestead_PAX_SAMPLE_OFF_KSC", Names(off.Select(k => k.name)))
                        : UI.HsText.Format("#LOC_Homestead_PAX_SAMPLE_OFF", depotA, Names(off.Select(k => k.name))));
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: the fleet's part of the summary failed, shown without it: {ex}");
            }
            // The ship is in the fleet: its vessel must go, whatever the text did.
            Fleets.Leave(vessel, text, Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SCORED_TITLE", vessel.vesselName));
        }

        /// <summary>The persistent state of a sample in flight (this module's fields, the sample, its containers' route), to put
        /// back with <see cref="RestoreSample"/>.</summary>
        private sealed class KeptSample
        {
            public string RouteId, OriginBody, OriginBiome, DestinationBody, DestinationBiome;
            public double StartingVesselMass;
            public uint SampleLaunchId;
            public bool IsConnectedToOrigin;
            public readonly Dictionary<string, string> Sample = new Dictionary<string, string>();
        }

        private KeptSample KeepSample()
        {
            var k = new KeptSample
            {
                RouteId = RouteId, OriginBody = OriginBody, OriginBiome = OriginBiome, DestinationBody = DestinationBody,
                DestinationBiome = DestinationBiome, StartingVesselMass = StartingVesselMass, SampleLaunchId = SampleLaunchId,
                IsConnectedToOrigin = IsConnectedToOrigin,
            };
            Sample.Save((key, v) => k.Sample[key] = v);
            Pax.Save((key, v) => k.Sample[key] = v);
            return k;
        }

        private bool RestoreSample(KeptSample k)
        {
            try
            {
                RouteId = k.RouteId;
                OriginBody = k.OriginBody;
                OriginBiome = k.OriginBiome;
                DestinationBody = k.DestinationBody;
                DestinationBiome = k.DestinationBiome;
                StartingVesselMass = k.StartingVesselMass;
                SampleLaunchId = k.SampleLaunchId;
                IsConnectedToOrigin = k.IsConnectedToOrigin;
                bool loaded = Sample.Load(key => k.Sample.TryGetValue(key, out var v) ? v : null);
                Pax.Load(key => k.Sample.TryGetValue(key, out var v) ? v : null);
                if (_cargoModules != null)
                    foreach (var m in _cargoModules)
                        m.StartRoute(RouteId);
                ShowOriginDepot();
                UpdatePawItems();
                TogglePawItems();
                return loaded && Sample.LoadErrors.Count == 0;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: putting the sample back failed: {e}");
                return false;
            }
        }

        /// <summary>Depot A is the Space Center's (Kerbin, the KSC mini biomes as one).</summary>
        private bool AtSpaceCenter => OriginBody == FlightGlobals.GetHomeBodyName() && OriginBiome == "KSC";

        /// <summary>
        /// Н6: everyone aboard but the route's crew leaves the vessel at A — a guest of the node (Passengers.Guests.Enter: a bed and
        /// life support booked, health kept, the flight closed), at the Space Center (<paramref name="ksc"/>) only out of the vessel
        /// (<see cref="HomeAtSpaceCenter"/> after the ship has joined). <paramref name="moved"/> — who left; one who cannot (no
        /// bed …) — those who left come back aboard and the refusal is returned.
        /// </summary>
        private string PassengersOff(List<ProtoCrewMember> moved, bool ksc)
        {
            foreach (var k in vessel.GetVesselCrew().Where(k => !Pax.Crew.Contains(k.name)).ToList())
            {
                string why = ksc ? OutAtSpaceCenter(k) : Passengers.Guests.Enter(vessel, k);
                if (why != null)
                {
                    string stuck = PassengersBack(moved);
                    moved.Clear();
                    return stuck != null ? why + "\n" + stuck : why;
                }
                moved.Add(k);
            }
            return null;
        }

        /// <summary>Those <see cref="PassengersOff"/> took off come back aboard (the scoring did not go through): a guest leaves
        /// the node's roster for the vessel again (Guests.Exit), one taken out at the Space Center sits in a free seat. Null —
        /// all are back, else the player's line naming who is not (logged too).</summary>
        private string PassengersBack(List<ProtoCrewMember> moved)
        {
            var stuck = new List<string>();
            foreach (var k in moved)
            {
                string why;
                try
                {
                    if (Passengers.Guests.Of(k.name) != null)
                        why = Passengers.Guests.Exit(k.name, vessel);
                    else
                    {
                        var seat = vessel.parts.FirstOrDefault(p => p.CrewCapacity > p.protoModuleCrew.Count
                                                                    && p.FindModuleImplementing<KerbalEVA>() == null);
                        why = seat == null ? "no free seat" : null;
                        if (seat != null)
                        {
                            seat.AddCrewmember(k);
                            if (!seat.protoModuleCrew.Contains(k))
                                why = "the seat did not take him";
                            else
                            {
                                k.seat?.SpawnCrew();
                                vessel.CrewListSetDirty();
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    why = e.Message;
                    Debug.LogError($"[Homestead] routes: {vessel.vesselName}: putting {k.name} back aboard failed: {e}");
                }
                if (why == null)
                    continue;
                stuck.Add(k.displayName);
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: {k.name} not put back aboard after the scoring stopped: {why}");
            }
            return stuck.Count == 0 ? null : Localizer.Format("#LOC_Homestead_PAX_NOT_BACK", string.Join(", ", stuck.ToArray()));
        }

        /// <summary>Н6 at the Space Center, before the ship joins: the kerbal out of the vessel, Available (nothing else yet — a
        /// scoring that stops puts him back as he was). Null — done.</summary>
        private string OutAtSpaceCenter(ProtoCrewMember k)
        {
            var part = vessel.parts.FirstOrDefault(p => p.protoModuleCrew.Contains(k));
            if (part == null || part.FindModuleImplementing<KerbalEVA>() != null)
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_EVA", k.displayName);
            try
            {
                part.RemoveCrewmember(k);
                k.seat = null;
                k.seatIdx = -1;
                k.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                vessel.CrewListSetDirty();
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: {k.name} could not leave for the Astronaut Complex: {e}");
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_FAILED", k.displayName);
            }
        }

        /// <summary>Н6 at the Space Center, after the ship has joined: the kerbal is home in the Astronaut Complex (П43: Kerbalism
        /// resets him at once; the flight closes as a recovery).</summary>
        private void HomeAtSpaceCenter(ProtoCrewMember k)
        {
            try
            {
                bool reset = Passengers.KerbalismHealth.Present && Passengers.KerbalismHealth.Restore(k.name, null, true);
                bool closed = Finance.CrewBook.CloseFlight(k);
                Debug.Log($"[Homestead] routes: {k.name} is home in the Astronaut Complex — health " +
                          $"{(reset ? "reset (home)" : "as Kerbalism has it")}, {(closed ? "flight closed" : "no flight closed")}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: {k.name} is in the Astronaut Complex, but his health or flight was not closed as at home: {e}");
            }
        }

        /// <summary>The ship of the fleet its sample makes (Б1): depots, class, dry mass, C and the containers, F of each leg (only
        /// what the model pays, kg), service, cycle and window, spares, the launch fee and the maintenance (the route's money).</summary>
        private FleetShip MakeShip(double now, IRoutePayload payload, CycleNumbers cycle)
        {
            var ship = new FleetShip
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = vessel.vesselName,
                VesselId = vessel.id.ToString("N"),
                HomeBody = OriginBody,
                HomeBiome = OriginBiome,
                AwayBody = DestinationBody,
                AwayBiome = DestinationBiome,
                Class = Sample.Class,
                DryT = cycle.DryT,
                // П1: a passenger ship — its seats S (the passengers of its sample), no containers
                ContainersKg = Pax.Any ? 0 : ((CargoRoutePayload)payload).Payload,
                Seats = Pax.Any ? Pax.Seats : 0,
                StartUT = Sample.StartUT,
                ArriveUT = Sample.ArriveUT,
                EndUT = Sample.EndUT,
                ScoredUT = now,
                FlightDays = cycle.FlightDays,
                ServiceDays = cycle.ServiceDays,
                CycleDays = cycle.CycleDays,
                WindowA = cycle.NoWindow ? null : cycle.Window?.Item1,
                WindowB = cycle.NoWindow ? null : cycle.Window?.Item2,
                SynodicDays = cycle.SynodicDays ?? 0,
                NoWindow = cycle.NoWindow,
                SparesKg = cycle.SparesKg,
                ServiceFunds = cycle.ServiceFunds,
                LaunchFee = Sample.LaunchFee,
                Takeoffs = Sample.Takeoffs,
                FeesUntracked = Sample.FeesUntracked,
            };
            ship.DepartUT[0] = Sample.DepartUT[0];
            ship.DepartUT[1] = Sample.DepartUT[1];
            // the route's crew: a passenger sample's marked at A and still aboard (the others leave at A, Н6); a cargo ship's — all aboard
            ship.CrewNames.AddRange(vessel.GetVesselCrew().Select(k => k.name).Where(n => !Pax.Any || Pax.Crew.Contains(n)));
            ship.Crew = ship.CrewNames.Count;
            // П35: a ship that keeps its window — the arc of each leg (unknown: its sample's own day)
            if (!cycle.NoWindow && cycle.Window != null && cycle.Legs != null)
                for (int leg = 0; leg < 2; leg++)
                {
                    ship.ArcBehind[leg] = cycle.Legs[leg].ArcBehind;
                    ship.ArcAhead[leg] = cycle.Legs[leg].ArcAhead;
                }
            for (int leg = 0; leg < 2; leg++)
            {
                ship.DeltaV[leg] = Sample.DeltaV[leg];
                ship.FuelRatio[leg] = FuelRatio(leg, cycle);
                foreach (var p in PaidKg(leg, cycle))
                    ship.FuelKg[leg][p.Key] = p.Value;
            }
            if (!Pax.Any)
                foreach (var m in vessel.FindPartModulesImplementing<Homestead_CargoModule>())
                    if (m != null && m.VerifyRoute(RouteId))
                        ship.Containers.Add(new FleetContainer { Part = m.part?.partInfo?.name ?? "?", Kg = m.EffectivePayload });
            return ship;
        }

        /// <summary>Who pays the route's fuel (8.6), for the window after scoring; by legs without a choice — why.</summary>
        private string PayerText(bool homePaysAll, List<string> refuelled)
        {
            string a = Depot(OriginBody, OriginBiome), b = Depot(DestinationBody, DestinationBiome);
            return homePaysAll ? Localizer.Format("#LOC_Homestead_ROUTE_PAYER_SUMMARY_HOME", a)
                : Localizer.Format("#LOC_Homestead_ROUTE_PAYER_SUMMARY_LEGS", a, b)
                  + (refuelled.Count > 0 ? " " + Localizer.Format("#LOC_Homestead_ROUTE_PAYER_SUMMARY_WHY", string.Join(", ", refuelled.Select(Fleets.Title))) : "");
        }

        /// <summary>«Без окон» (Б4): every leg pays the fuel of the mean day, not of the sample's own day — how many times as much.</summary>
        private double FuelRatio(int leg, CycleNumbers cycle)
        {
            double ratio = cycle.NoWindow ? cycle.Legs[leg].FuelRatio : 1;
            if (!double.IsNaN(ratio) && !double.IsInfinity(ratio) && ratio > 0)
                return ratio;
            // not reached: NoWindowLeg.Enough needs a finite ratio above 0
            Debug.LogError($"[Homestead] routes: {vessel.vesselName}: leg {leg} «без окон» with a fuel ratio {ratio} — paid as the sample");
            return 1;
        }

        /// <summary>What a depot pays for a leg of every flight, kg by resource: what the sample burned that the model has a step for.</summary>
        private List<KeyValuePair<string, double>> PaidKg(int leg, CycleNumbers cycle)
        {
            double ratio = FuelRatio(leg, cycle);
            var paid = new List<KeyValuePair<string, double>>();
            foreach (var p in Sample.Burned[leg])
            {
                double density = PartResourceLibrary.Instance?.GetDefinition(p.Key)?.density ?? 0;
                if (Samples.InModel(p.Key) && density > 0 && p.Value > 0 && !double.IsInfinity(p.Value))
                    paid.Add(new KeyValuePair<string, double>(p.Key, p.Value * density * 1000 * ratio));
            }
            return paid;
        }

        /// <summary>The fleet the ship joined: ships, intensity, what it carries now (a passenger fleet — seats a month).</summary>
        private static string FleetText(Route lead)
        {
            var fleet = lead?.Fleet;
            if (fleet == null)
                return string.Empty;
            var sb = new System.Text.StringBuilder();
            if (lead.Seats)
                sb.Append(UI.HsText.Format("#LOC_Homestead_PAX_FLEET_SUMMARY", fleet.Ships.Count, Percent(fleet.Share),
                    UI.Core.NumberFormat.Number(FleetMath.SeatsPerDay(fleet) * Finance.FinanceScenario.MonthSeconds / DaySeconds, 1, Ru)));
            else
                sb.Append(UI.HsText.Format("#LOC_Homestead_ROUTE_FLEET_SUMMARY", fleet.Ships.Count, Percent(fleet.Share),
                    Colonies.Units.Tonnes(FleetMath.CapacityKg(fleet))));
            if (fleet.Share <= 0)
                sb.Append("\n").Append(Item(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_SUMMARY_ZERO")));
            return sb.ToString();
        }

        private string RefusalText(SampleRefusal refusal, List<string> notInModel)
        {
            switch (refusal)
            {
                case SampleRefusal.NotStarted:
                    return Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_NOT_STARTED");
                case SampleRefusal.NotBack:
                    return Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_NOT_BACK");
                case SampleRefusal.Broken:
                    return BrokenText();
                case SampleRefusal.DryMass:
                    return Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_DRY_MASS",
                        Percent(Sample.DryShare(_dry)), Percent(SampleFlight.KeepDryShare));
                case SampleRefusal.NoContainers:
                    return INSUFFICIENT_PAYLOAD_MESSAGE;
                case SampleRefusal.EcPropellant:
                    return Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_EC_PROPELLANT", Title(Sample.EcPropellant));
                case SampleRefusal.PropellantNotInModel:
                    return Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_NOT_IN_MODEL", string.Join(", ", notInModel.Select(Fleets.Title)));
            }
            return refusal.ToString();
        }

        /// <summary>The window after scoring: the route, the legs, what each burned, the ship.</summary>
        private string Summary(double now, IRoutePayload payload, CycleNumbers cycle)
        {
            var sb = new System.Text.StringBuilder();
            if (Pax.Any)
                sb.Append(UI.HsText.Format("#LOC_Homestead_PAX_SAMPLE_SUMMARY_ROUTE", Depot(OriginBody, OriginBiome),
                    Depot(DestinationBody, DestinationBiome), Pax.Seats));
            else
                sb.Append(UI.HsText.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_ROUTE", Depot(OriginBody, OriginBiome),
                    Depot(DestinationBody, DestinationBiome), payload.GetDisplayValue()));
            for (int leg = 0; leg < 2; leg++)
            {
                double span = leg == 0 ? Sample.ArriveUT - Sample.LegFrom(0) : Sample.EndUT - Sample.LegFrom(1);
                sb.Append("\n\n").Append(UI.HsText.Format(leg == 0 ? "#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_OUT" : "#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_BACK",
                    Span(span)));
                var paid = Sample.Burned[leg].Where(p => Samples.InModel(p.Key)).OrderBy(p => p.Key).ToList();
                if (paid.Count == 0)
                    sb.Append("\n").Append(Item(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_NOTHING")));
                foreach (var p in paid)
                    sb.Append("\n").Append(Item(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_LINE", Title(p.Key), TonnesOf(p.Key, p.Value))));
            }
            sb.Append("\n\n").Append(UI.HsText.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_SHIP",
                // a passenger ship's crew is the route's crew marked at A and still aboard (the passengers leave at A, Н6)
                Localizer.Format("#LOC_Homestead_ROUTE_CLASS_" + Sample.Class), Percent(Sample.DryShare(_dry)),
                Pax.Any ? vessel.GetVesselCrew().Count(k => Pax.Crew.Contains(k.name)) : Sample.Crew,
                Sample.Takeoffs, UI.Core.NumberFormat.Whole(Sample.LaunchFee, Ru)));
            if (Sample.FeesUntracked)
                sb.Append("\n").Append(Item(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_FEES_UNTRACKED")));
            sb.Append("\n\n").Append(CycleText(cycle, Pax.Any));
            var unpaid = Samples.BurnedNotInModel(Sample);
            if (unpaid.Count > 0)
            {
                sb.Append("\n\n").Append(UI.HsText.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_UNPAID"));
                foreach (var r in unpaid)
                {
                    Sample.Burned[0].TryGetValue(r, out double outward);
                    Sample.Burned[1].TryGetValue(r, out double back);
                    sb.Append("\n").Append(Item(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_LINE", Title(r), TonnesOf(r, outward + back))));
                }
            }
            return sb.ToString();
        }

        /// <summary>Every physics frame of a loaded vessel recording a sample.</summary>
        public void FixedUpdate()
        {
            if (!RecordsSample || !Sample.Recording || !HighLogic.LoadedSceneIsFlight || vessel == null || !vessel.loaded)
                return;
            Feed();
        }

        /// <summary>
        /// Off rails: the thrust of the engines that really burn this frame, kN (their ve and propellants go to the sample). An
        /// engine's finalThrust and its propellants' currentAmount keep the last frame's values when it does not run — stopped
        /// from inside (Kerbalism's failure: 355 m/s «burned» without a drop of fuel, 2026-11-23). It counts only if enabled,
        /// ignited, not flamed out, and its propellant of the tanks' count fell this very frame at least
        /// <see cref="FellShare"/> of what all engines drawing it claim (another engine or a fuel cell on the same resource would
        /// otherwise keep a stopped one counting); one drawing only what the tanks do not count (the crew's water, intake air,
        /// charge) — by its flags. What is dropped goes to the sample's skipped thrust (logged at B and at scoring).
        /// </summary>
        private double FeedEngines()
        {
            var lib = PartResourceLibrary.Instance;
            double dt = TimeWarp.fixedDeltaTime, thrust = 0;
            _claims.Clear();
            foreach (var e in _engines)
                if (Burning(e))
                    foreach (var p in e.propellants)
                        if (p.currentAmount > 0 && CountedPropellant(lib, p))
                        {
                            _claims.TryGetValue(p.name, out double c);
                            _claims[p.name] = c + p.currentAmount;
                        }
            foreach (var e in _engines)
            {
                if (!Burning(e))
                    continue;
                bool counted = false, fell = false;
                foreach (var p in e.propellants)
                    if (p.currentAmount > 0 && CountedPropellant(lib, p))
                    {
                        counted = true;
                        fell |= Sample.FellNow.TryGetValue(p.name, out double f) && f >= FellShare * _claims[p.name];
                    }
                if (counted && !fell)
                {
                    Sample.Skipped(e.finalThrust, dt);
                    continue;
                }
                thrust += e.finalThrust;
                Sample.Exhaust(e.finalThrust, e.realIsp, dt);   // ve of the leg (Б4)
                Propellants(lib, e);
            }
            return thrust;
        }

        /// <summary>
        /// On rails nothing stock burns (a packed vessel's engines keep their last thrust — 2026-11-23: 32 549 km/s «measured»
        /// over a warp), but KSPIE's do: its warp engines (thermal and magnetic nozzles) and the engines of its electric and fusion
        /// controllers draw propellant and nudge the orbit under time warp. For those engines the burn is what left the tanks:
        /// their counted propellants that fell this frame, at their Isp (weighted by thrust; else the leg's ve so far) — Δv by the
        /// rocket equation (SampleFlight.RailsBurn). Returns 0: the thrust is not fed as acceleration.
        /// </summary>
        private double FeedRails()
        {
            var lib = PartResourceLibrary.Instance;
            _drained.Clear();
            double weight = 0, perIsp = 0, ispSum = 0;
            int isps = 0;
            foreach (var e in _engines)
            {
                if (!Burning(e) || !BurnsOnRails(e))
                    continue;
                bool drew = false;
                foreach (var p in e.propellants)
                    if (CountedPropellant(lib, p) && Sample.FellNow.ContainsKey(p.name))
                    {
                        _drained.Add(p.name);
                        drew = true;
                    }
                if (!drew)
                    continue;
                Propellants(lib, e);
                if (e.realIsp > 0 && !double.IsInfinity(e.realIsp))
                {
                    ispSum += e.realIsp;
                    isps++;
                    if (e.finalThrust > 0 && !double.IsInfinity(e.finalThrust))
                    {
                        weight += e.finalThrust;
                        perIsp += e.finalThrust / e.realIsp;
                    }
                }
            }
            if (_drained.Count == 0)
                return 0;
            double dm = 0;
            foreach (var r in _drained)
                dm += Sample.FellNow[r] * (lib.GetDefinition(r)?.density ?? 0);
            double ve = perIsp > 0 ? weight / perIsp * NoWindow.G0 : isps > 0 ? ispSum / isps * NoWindow.G0 : Sample.Ve(Sample.Leg);
            if (!(ve > 0))
            {
                if (!_railsWarned)
                {
                    _railsWarned = true;
                    Debug.LogWarning($"[Homestead] routes: {vessel.vesselName}: a burn on rails ({dm:F4} t) has no Isp to count it by — not counted");
                }
                return 0;
            }
            Sample.RailsBurn(dm, ve, vessel.GetTotalMass());
            return 0;
        }

        /// <summary>A share of the engines' claimed draw a propellant must have lost this frame for their thrust to count.</summary>
        private const double FellShare = 0.75;
        private readonly Dictionary<string, double> _claims = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly HashSet<string> _drained = new HashSet<string>(StringComparer.Ordinal);
        private bool _railsWarned, _paxTextWarned;

        // enabled — the module runs (a stopped one keeps its last thrust); not PartModule.isEnabled: false on a running stock
        // engine (seen 2026-11-23 — it dropped every burn)
        private static bool Burning(ModuleEngines e) =>
            e != null && e.enabled && e.EngineIgnited && !e.flameout && e.finalThrust > 0 && !double.IsInfinity(e.finalThrust);

        private static bool CountedPropellant(PartResourceLibrary lib, Propellant p)
        {
            var def = lib.GetDefinition(p.id);
            return def != null && def.density > 0 && !Samples.IsFree(p.name) && Samples.Counted(def);
        }

        /// <summary>KSPIE burns on rails (by type name, no reference): ModuleEnginesWarp and its nozzles, or an engine on a part
        /// with an electric (ElectricEngineControllerFX) or fusion (DaedalusEngineController) controller.</summary>
        private static bool BurnsOnRails(ModuleEngines e)
        {
            for (var t = e.GetType(); t != null && t != typeof(ModuleEngines); t = t.BaseType)
                if (t.Name == "ModuleEnginesWarp")
                    return true;
            foreach (var m in e.part.Modules)
            {
                string n = m.GetType().Name;
                if (n == "ElectricEngineControllerFX" || n == "DaedalusEngineController")
                    return true;
            }
            return false;
        }

        /// <summary>The engine's propellants to the sample: which it drew (for the EC rule and the model's steps) and what it drew
        /// of a resource the tanks do not count (the crew's water).</summary>
        private void Propellants(PartResourceLibrary lib, ModuleEngines e)
        {
            foreach (var p in e.propellants)
            {
                if (p.currentAmount <= 0)
                    continue;
                var def = lib.GetDefinition(p.id);
                bool massless = def == null || def.density <= 0;
                Sample.Propellant(p.name, Samples.MadeOfEc(p.name, def));
                if (!massless && !Samples.IsFree(p.name) && !Samples.Counted(def))
                    Sample.EngineDraw(p.name, p.currentAmount);   // the crew's water as a propellant: not in the tanks' count
            }
        }

        private void Feed()
        {
            if (!Sample.Recording || vessel == null || !vessel.loaded)
                return;
            try
            {
                if (_partsCached != vessel.parts.Count)
                {
                    _partsCached = vessel.parts.Count;
                    _engines.Clear();
                    _engines.AddRange(vessel.FindPartModulesImplementing<ModuleEngines>());
                    _wheels.Clear();
                    // landing legs are wheel modules too (wheelType LEG): a lander on legs is no plane
                    _wheels.AddRange(vessel.FindPartModulesImplementing<ModuleWheelBase>().Where(w => w.wheelType != WheelType.LEG));
                }
                if (!Finance.LaunchFees.Enabled)
                    Sample.FeesUntracked = true;
                FeedWear(false);
                Samples.ReadTanks(vessel, _tanks);
                Sample.Tanks(_tanks);
                // 8.6: filled on the way, or still (again) at depot A
                if (Sample.RoseNow.Count > 0 && (vessel.mainBody.name != OriginBody || GetVesselBiome() != OriginBiome))
                    Sample.RoseAway();

                double thrust = vessel.packed ? FeedRails() : FeedEngines();
                double mass = vessel.totalMass;
                if (mass > 0 && thrust > 0)
                    Sample.Thrust(thrust / mass, TimeWarp.fixedDeltaTime);   // kN / t = m/s²

                bool onGround = vessel.situation == Vessel.Situations.LANDED || vessel.situation == Vessel.Situations.SPLASHED
                                || vessel.situation == Vessel.Situations.PRELAUNCH;
                FeedPlace(onGround);
                bool wheels = false;
                foreach (var w in _wheels)
                    if (w != null && w.isGrounded)
                    {
                        wheels = true;
                        break;
                    }
                var body = vessel.mainBody;
                bool inAtmosphere = body.atmosphere && vessel.altitude < body.atmosphereDepth;
                ShipClass before = Sample.Class;
                Sample.Situation(onGround, wheels, inAtmosphere, vessel.srfSpeed, vessel.radarAltitude);
                string planet = Samples.PlanetOf(body, out bool star);
                Sample.Body(body.name, planet, star);
                if (Sample.Class != before)
                    Debug.Log($"[Homestead] routes: {vessel.vesselName}: sample class {before} -> {Sample.Class} at {body.name}, " +
                              $"{vessel.situation}, {vessel.altitude:F0} m, {vessel.srfSpeed:F0} m/s");
            }
            catch (Exception e)
            {
                // A sample with frames missing would be scored with a wrong class, fuel or refusal: it breaks (and the frames stop).
                Debug.LogError($"[Homestead] routes: recording the sample of {vessel?.vesselName} failed, the sample breaks: {e}");
                BreakSample("error");
            }
        }

        private readonly WearReader _wear = new WearReader();

        /// <summary>Ф3-1: a look at the wear of the ship's nodes, when it is time or <paramref name="must"/>.</summary>
        internal void FeedWear(bool must) => _wear.Feed(vessel, Sample, must);

        private double _placeLookUT = double.NaN;
        private string _boundOf;
        private List<string> _boundChain;

        /// <summary>
        /// Ф1 (todo/freight-tz.md): once a second of the game's time (every frame on rails) — where the ship is: at the depot its leg leaves, else
        /// held by a body it may wait for a launch window at; the ways count from the last such moment (SampleFlight.Departure) to when it came
        /// to the other depot (<see cref="SampleFlight.PlaceUT"/>). After this frame's thrust. A vessel not loaded gives no looks and needs none:
        /// it leaves nowhere by itself.
        /// </summary>
        private void FeedPlace(bool onGround)
        {
            double now = Planetarium.GetUniversalTime();
            Sample.Coast(now);
            if (Math.Abs(now - _placeLookUT) < 1)
                return;
            _placeLookUT = now;
            string body = vessel.mainBody.name, biome = GetVesselBiome();
            if (biome.Length > 0 && !biome.EndsWith(Homestead.Colonies.Core.OrbitBand.Unknown, StringComparison.Ordinal))
            {
                string key = Depot(body, biome);
                Sample.Place(key, now, onGround && key != Sample.PlaceKey && GroundRenamed(biome));
            }
            Sample.StoodLat = onGround ? vessel.latitude : double.NaN;
            Sample.StoodLon = onGround ? vessel.longitude : double.NaN;
            string depotBody = Sample.Leg == 0 ? OriginBody : DestinationBody;
            if (body == depotBody && biome == (Sample.Leg == 0 ? OriginBiome : DestinationBiome))
            {
                Sample.AtDepot(now);
                return;
            }
            if (_boundOf != depotBody)
            {
                _boundOf = depotBody;
                _boundChain = Chain(depotBody);
            }
            if (_boundChain.Contains(body))
                Sample.Bound(body, now, onGround, vessel.orbit.eccentricity, vessel.orbit.ApR, vessel.mainBody.sphereOfInfluence);
        }

        /// <summary>Where the ship stood at the last look is called <paramref name="biome"/> now: a base was founded round it (or the bases switched
        /// on), it has not moved into one.</summary>
        private bool GroundRenamed(string biome)
        {
            double lat = Sample.StoodLat, lon = Sample.StoodLon;
            if (double.IsNaN(lat) || double.IsNaN(lon) || !string.IsNullOrEmpty(vessel.landedAt))
                return false;
            return Homestead.Bases.BaseLocator.Resolve(vessel.mainBody, ScienceUtil.GetExperimentBiome(vessel.mainBody, lat, lon), lat, lon) == biome;
        }

        /// <summary>ГМ25: a refuelling at the node <paramref name="body"/>:<paramref name="biome"/> counts in the way of the sample — the key of the port window's
        /// text; null — it is an end of the route. On the way out B is not known yet.</summary>
        internal string PortPlace(string body, string biome) =>
            body == OriginBody && biome == OriginBiome ? null
            : Sample.Phase == SamplePhase.Out ? "SampleOut"
            : body == DestinationBody && biome == DestinationBiome ? null : "SampleThird";

        /// <summary>The bodies a leg from <paramref name="body"/> to <paramref name="other"/> may wait for its launch window at (ГМ2): the depot's body
        /// and its parents up to the window's; null — the pair has no window.</summary>
        private static List<string> WindowChain(string body, string other)
        {
            var chain = Chain(body);
            var pair = RouteCycle.WindowPair(chain, Chain(other));
            return pair == null ? null : RouteCycle.UpTo(chain, pair.Item1);
        }

        /// <summary>For the log: a leg of the sample — its way, and what stood before it.</summary>
        private string Way(int leg)
        {
            double from = Sample.LegFrom(leg), to = leg == 0 ? Sample.ArriveUT : Sample.EndUT, connected = leg == 0 ? Sample.StartUT : Sample.ArriveUT;
            return $"{(leg == 0 ? "out" : "back")} {(to - from) / DaySeconds:F3} d after {(from - connected) / DaySeconds:F3} d of stay" +
                   (double.IsNaN(Sample.DepartUT[leg]) ? " (the departure not recorded)" : "");
        }

        /// <summary>Test (MCP): what the recorder of the sample knows of its ways, days from now.</summary>
        public string McpSample()
        {
            double now = Planetarium.GetUniversalTime();
            string D(double ut) => double.IsNaN(ut) ? "—" : ((ut - now) / DaySeconds).ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            return $"{Sample.Phase}: start {D(Sample.StartUT)}, arrive {(Sample.ArriveUT > 0 ? D(Sample.ArriveUT) : "—")}, end {D(Sample.EndUT)}; depart {D(Sample.DepartUT[0])} / " +
                   $"{D(Sample.DepartUT[1])}; at depot {D(Sample.AtDepotUT[0])} / {D(Sample.AtDepotUT[1])}; place «{Sample.PlaceKey}» since {D(Sample.PlaceUT)}; coast since " +
                   $"{D(Sample.CoastFrom)}; bound {string.Join(", ", Sample.BoundUT.Select(p => p.Key + " " + D(p.Value)).ToArray())}; Δv {Sample.DeltaV[0]:F1} / {Sample.DeltaV[1]:F1}";
        }

        private void OnPartCouple(GameEvents.FromToAction<Part, Part> a)
        {
            try
            {
                if (vessel == null || (a.from?.vessel != vessel && a.to?.vessel != vessel))
                    return;
                // A kerbal sitting down in an external command seat couples his part to the seat (KerbalEVA.On_seatBoard ->
                // Part.Couple): not docking.
                if (a.from != null && (a.from.vessel?.isEVA == true || a.from.FindModuleImplementing<KerbalEVA>() != null))
                    return;
                BreakSample("docking");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: a docking of {vessel?.vesselName} was not checked (sample {Sample.Phase}): {e}");
            }
        }

        /// <summary>A kerbal attached a part by EVA construction: a part the vessel did not leave A with came from elsewhere — a
        /// tank from another vessel would be a transfer (8.1), so the sample breaks. Moving the vessel's own parts does not.</summary>
        private void OnEvaPartAttached(Vessel v, Part p)
        {
            try
            {
                if (v != vessel || p == null || !Sample.Recording || Sample.StartDry.ContainsKey(p.persistentId))
                    return;
                Debug.Log($"[Homestead] routes: {vessel.vesselName}: {p.partInfo?.name} ({p.persistentId}) attached by EVA construction, not one of its parts at A");
                BreakSample("part");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: a part attached to {vessel?.vesselName} was not checked (sample {Sample.Phase}): {e}");
            }
        }

        /// <summary>Н5: a passenger who goes on EVA on the way to B has left the sample — it opens no seats.</summary>
        private void OnCrewOnEva(GameEvents.FromToAction<Part, Part> a)
        {
            try
            {
                if (vessel == null || a.from?.vessel != vessel)
                    return;
                foreach (var k in a.to?.protoModuleCrew ?? new List<ProtoCrewMember>())
                    PassengerLeft(k, "EVA");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: an EVA from {vessel?.vesselName} was not checked for passengers (sample {Sample.Phase}): {e}");
            }
        }

        /// <summary>Н5: a passenger moved to a part of another vessel on the way to B has left the sample (a move inside the vessel
        /// has not).</summary>
        private void OnCrewTransferred(GameEvents.HostedFromToAction<ProtoCrewMember, Part> a)
        {
            try
            {
                if (vessel == null || a.from?.vessel != vessel || a.to == null || a.to.vessel == vessel)
                    return;
                PassengerLeft(a.host, a.to.vessel?.isEVA == true ? "EVA" : "transfer");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: a crew transfer from {vessel?.vesselName} was not checked for passengers (sample {Sample.Phase}): {e}");
            }
        }

        private void PassengerLeft(ProtoCrewMember k, string how)
        {
            if (k == null || !RecordsSample || Sample.Phase != SamplePhase.Out || !Pax.Left(k.name))
                return;
            Debug.Log($"[Homestead] routes: {vessel.vesselName}: the passenger {k.name} left the vessel ({how}) on the way to B — the sample opens no seats");
            DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_SAMPLE_LEFT", k.displayName));
            UpdatePawItems();
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            if (!RecordsSample || Sample.Phase == SamplePhase.None)
                return;
            var n = node.AddNode(SAMPLE_NODE_NAME);
            Sample.Save((k, v) => n.AddValue(k, v));
            Pax.Save((k, v) => n.AddValue(k, v));
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            var n = node.GetNode(SAMPLE_NODE_NAME);
            // In the editor a sample means nothing (a craft or a ship of the store carries the one its vessel had): not read,
            // so it is not saved into the craft again.
            if (n == null || HighLogic.LoadedSceneIsEditor)
            {
                Sample.Reset();
                Pax.Reset();
                return;
            }
            bool loaded = Sample.Load(n.GetValue);
            if (loaded)
                Pax.Load(n.GetValue);
            else
                Pax.Reset();
            string who = vessel?.vesselName ?? part?.partInfo?.name ?? "?";
            if (loaded && Pax.LoadErrors.Count > 0)
            {
                // passengers whose check cannot be read: their seats cannot be judged
                Debug.LogWarning($"[Homestead] routes: {who}: the saved passengers of the sample have values it cannot read " +
                                 $"({string.Join(", ", Pax.LoadErrors)}): it breaks rather than be scored without them");
                Sample.Break("error");
            }
            if (loaded && Sample.Recording && Sample.Names(Homestead.Saves.Core.ReplacedResource.From))
            {
                // its tanks have turned over: read on, the sample would count all of the old fuel as burned at once
                Debug.LogWarning($"[Homestead] routes: {who}: the saved sample counts {Homestead.Saves.Core.ReplacedResource.From}, which is " +
                                 $"{Homestead.Saves.Core.ReplacedResource.To} now: it breaks, start again at the origin depot");
                Sample.Break("fuel");
            }
            if (Sample.LoadErrors.Count == 0)
                return;
            if (!loaded)
            {
                Debug.LogWarning($"[Homestead] routes: {who}: the saved sample cannot be read ({string.Join(", ", Sample.LoadErrors)}), dropped: " +
                                 "connect to the origin depot again");
                return;
            }
            Debug.LogWarning($"[Homestead] routes: {who}: the saved sample has values it cannot read ({string.Join(", ", Sample.LoadErrors)}): " +
                             "it breaks rather than be scored without them");
            Sample.Break("error");
        }

        private void OnDestroy()
        {
            if (_eventsSubscribed)
            {
                GameEvents.onPartCouple.Remove(OnPartCouple);
                GameEvents.OnEVAConstructionModePartAttached.Remove(OnEvaPartAttached);
                GameEvents.onCrewOnEva.Remove(OnCrewOnEva);
                GameEvents.onCrewTransferred.Remove(OnCrewTransferred);
            }
            _eventsSubscribed = false;
        }

        private void RefreshSampleText()
        {
            string text;
            switch (Sample.Phase)
            {
                case SamplePhase.Out:
                    text = Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_PAW_OUT", Span(Planetarium.GetUniversalTime() - Sample.OnWaySince),
                        Colonies.Units.Tonnes(Samples.Tonnes(Sample.Burned[0]) * 1000), ClassTitle(Sample.Class));
                    break;
                case SamplePhase.Back when Sample.OneWay:
                    // a one-way sample at B: nothing comes back, it is scored here (СЕР15)
                    text = Localizer.Format("#LOC_Homestead_OneWay_PawAtB", Span(Sample.ArriveUT - Sample.StartUT),
                        Colonies.Units.Tonnes(Samples.Tonnes(Sample.Burned[0]) * 1000));
                    break;
                case SamplePhase.Back:
                    text = Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_PAW_BACK", Span(Planetarium.GetUniversalTime() - Sample.OnWaySince),
                        Colonies.Units.Tonnes(Samples.Tonnes(Sample.Burned[1]) * 1000), ClassTitle(Sample.Class));
                    break;
                case SamplePhase.Broken:
                    text = Localizer.Format(BrokenKey("#LOC_Homestead_ROUTE_SAMPLE_PAW_BROKEN_"));
                    break;
                default:
                    text = string.Empty;
                    break;
            }
            SampleText = text;
        }

        /// <summary>The class of the sample so far, for the player (1.13: «самописец: класс») — it may still change on the way
        /// (a fast entry, a landing on wheels, leaving the planet).</summary>
        private string ClassTitle(ShipClass c) =>
            !Sample.ClassKnown ? Localizer.Format("#LOC_Homestead_ROUTE_CLASS_UNKNOWN")
            : Localizer.TryGetStringByTag("#LOC_Homestead_ROUTE_CLASS_" + c, out string s) ? s : c.ToString();

        /// <summary>The ship's cycle in the route (<see cref="Cycle"/>).</summary>
        private struct CycleNumbers
        {
            public double DryT, CargoT, FlightDays, ServiceDays, CycleDays, PerDayT;
            /// <summary>The service of a flight by the sample's wear (ГМ13): MaterialKits of depot A …</summary>
            public RouteWork Work;
            /// <summary>… or, with an end on Kerbin's surface (<see cref="OnKerbin"/>), money (ГМ14).</summary>
            public bool OnKerbin;
            public double ServiceFunds;
            /// <summary>The parts that did not come back, for the player.</summary>
            public string Lost;
            public double SparesKg => OnKerbin ? 0 : Work.Kg;
            /// <summary>The parts of the flight: the way out, the stay at B that counts (RouteCycle.StayDays), the way back.</summary>
            public double OutDays, StayDays, BackDays;
            /// <summary>The window pair (null — none needed) and its period, days (null — no window: none needed or «без окон»).</summary>
            public Tuple<string, string> Window;
            public double? SynodicDays;
            /// <summary>Both legs against every day of departure (Б4), for a pair with a window; null — none needed, or they
            /// could not be judged (<see cref="NoWindowWhy"/>).</summary>
            public NoWindowLeg[] Legs;
            public string NoWindowWhy;
            /// <summary>«Без окон»: both legs have the reserve — no rounding up to windows, fuel of the mean day.</summary>
            public bool NoWindow;
            /// <summary>Counted for a route flown on A's fuel alone (8.6).</summary>
            public bool OneFilling;
        }

        /// <summary>The ship's cycle in the route by its sample (8.3–8.4; RouteCycle): flight + service of its class, a launch
        /// window between the bodies of A and B, what it carries a day, its spare parts or the money of its maintenance (RouteService). The fleet runs on it
        /// (FleetShip). False — no numbers of routes or tables of maintenance (the error is in KSP.log): the ship cannot join a fleet.
        /// <paramref name="homePaysAll"/> — the route is flown on A's fuel alone (8.6): «без окон» only if one filling lasts both legs.</summary>
        private bool Cycle(double now, IRoutePayload payload, bool homePaysAll, out CycleNumbers c)
        {
            c = default(CycleNumbers);
            var rules = RouteNumbers.Rules;
            if (rules == null)
            {
                Debug.Log($"[Homestead] routes: {vessel?.vesselName}: no numbers of routes — no cycle, the sample stays");
                return false;
            }
            if (!Homestead.Service.ServiceData.Loaded)
            {
                Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: no tables of maintenance (Service/Nodes.cfg, the yard's parts) — the service of its " +
                               "flights cannot be counted, the sample stays");
                return false;
            }
            double day = DaySeconds;
            // The model's dry mass is the ship without its containers: a box weighs its cargo (7д), which the model counts
            // apart as C (balance.toml: «dry — сухая масса, C — вместимость»; R1: service 2 + 0,02 × 25 t, not 40).
            double cargoT = 0;
            foreach (var m in vessel.FindPartModulesImplementing<Homestead_CargoModule>())
                if (m?.part != null && Sample.StartDry.TryGetValue(m.part.persistentId, out double boxT))
                    cargoT += boxT;
            double dryT = Math.Max(0, Sample.StartDry.Values.Sum() - cargoT);
            double classDays = RouteCycle.ServiceDays(rules, Sample.Class, dryT);
            var pair = RouteCycle.WindowPair(Chain(OriginBody), Chain(DestinationBody));
            double containersT = ((CargoRoutePayload)payload).Payload / 1000d;
            double? synodicDays = null;
            NoWindowLeg[] legs = null;
            string why = null;
            bool noWindow = false;
            CelestialBody a = null, b = null;
            if (pair != null)
            {
                a = FlightGlobals.GetBodyByName(pair.Item1);
                b = FlightGlobals.GetBodyByName(pair.Item2);
                if (a?.orbit != null && b?.orbit != null)
                {
                    synodicDays = RouteCycle.Synodic(a.orbit.period, b.orbit.period) / day;
                    legs = NoWindowLegs(a, b, dryT, containersT, homePaysAll, out why);
                    noWindow = legs != null && (homePaysAll ? NoWindow.BothOnOneFilling(legs[0], legs[1]) : legs[0].Enough && legs[1].Enough);
                }
            }
            // ГМ15а: from the departure at A to the arrival there, the stay at B as a ship of the route would have it
            double outDays = (Sample.ArriveUT - Sample.LegFrom(0)) / day, backDays = (Sample.EndUT - Sample.LegFrom(1)) / day;
            double stayed = (Sample.LegFrom(1) - Sample.ArriveUT) / day, opensAfter = double.NaN, flightDays, stayDays;
            if (Sample.DeparturesKnown)
            {
                double? waits = noWindow ? null : synodicDays;
                if (waits != null)
                    opensAfter = OpensAfter(b, a, legs?[1], waits.Value * day, rules.StayMaxDays);
                stayDays = RouteCycle.StayDays(stayed, rules.StayMaxDays, waits, opensAfter);
                flightDays = RouteCycle.FlightDays(outDays, stayed, backDays, rules.StayMaxDays, waits, opensAfter);
            }
            else
            {
                // begun before 0.9.37, a departure not recorded: from the connection to now, as it was
                flightDays = (now - Sample.StartUT) / day;
                stayDays = Math.Max(0, flightDays - outDays - backDays);
            }
            // ГМ13–ГМ15: the cycle by the class's service, the work by that cycle (the calendar of its nodes), the cycle once more by the work
            var table = Homestead.Service.ServiceData.Table;
            double r0 = noWindow ? legs[0].FuelRatio : 1, r1 = noWindow ? legs[1].FuelRatio : 1;
            var nodes = WearReader.Nodes(vessel, Sample);
            LostParts(out double lostT, out double lostFunds, out string lost);
            bool onKerbin = Homestead.Colonies.Places.IsHomeSurfaceDepot(OriginBody, OriginBiome) || Homestead.Colonies.Places.IsHomeSurfaceDepot(DestinationBody, DestinationBiome);
            double serviceDays = classDays, cycleDays = RouteCycle.CycleDays(flightDays, classDays, noWindow ? null : synodicDays), serviceFunds = 0;
            var work = RouteService.Work(nodes, lostT, r0, r1, cycleDays, table.LeastShare);
            if (onKerbin)
                serviceFunds = RouteService.Funds(Homestead.Ships.ShipCopies.RouteCopies(vessel.BackupVessel()), nodes, lostFunds, r0, r1, table.LeastShare);
            else
            {
                serviceDays = RouteService.Days(classDays, work.WorkT, table.WorkshopTPerDay);
                cycleDays = RouteCycle.CycleDays(flightDays, serviceDays, noWindow ? null : synodicDays);
                work = RouteService.Work(nodes, lostT, r0, r1, cycleDays, table.LeastShare);
            }
            if (!Sample.WearWhole)
                Debug.LogWarning($"[Homestead] routes: {vessel?.vesselName}: its sample began before 0.9.39 — the wear before its first load since is not counted");
            if (legs != null)
                for (int leg = 0; leg < 2; leg++)
                {
                    var l = legs[leg];
                    Debug.Log($"[Homestead] routes: {vessel?.vesselName}: «без окон», leg {leg}: {l.TofS / day:F3} d, ideal Δv of its day " +
                              $"{l.IdealSample:F0} m/s, of all days mean {l.Mean:F0} / 90 % {l.P90:F0} ({l.Solved} of {l.Phases} days solved); " +
                              $"measured {l.Measured:F0} m/s, k {l.K:F3}{(l.ThirdBody ? " (third body: at least 1)" : "")}; ship Δv {l.ShipDv:F0} m/s " +
                              $"(ve {l.Ve:F0} m/s) vs k × 90 % {l.K * l.P90:F0}; propellant burned {l.BurnedT:F4} t, by the recorded thrust " +
                              $"{l.RecordedT:F4} t; fuel of the mean day ×{l.FuelRatio:F3}; window arc −{l.ArcBehind * 180 / Math.PI:F1}° / " +
                              $"+{l.ArcAhead * 180 / Math.PI:F1}° — " +
                              (l.Reason != NoWindowReason.None ? $"not judged: {l.Reason}" : l.Enough ? "enough" : "short"));
                }
            else if (pair != null)
                Debug.Log(synodicDays == null
                    ? $"[Homestead] routes: {vessel?.vesselName}: the window's bodies {pair.Item1}, {pair.Item2} not found — no window"
                    : $"[Homestead] routes: {vessel?.vesselName}: «без окон» not judged ({why}) — the window stays");
            double perDayT = RouteCycle.MaxTonnesPerDay(containersT, cycleDays);
            Debug.Log($"[Homestead] routes: {vessel?.vesselName}: cycle — flight {flightDays:F3} d (out {outDays:F3}, stay {stayDays:F3} of {stayed:F3}" +
                      $"{(double.IsNaN(opensAfter) ? "" : $", the window back opens {opensAfter:F3} d after the arrival")}, back {backDays:F3}) + service {serviceDays:F3} d " +
                      $"({Sample.Class}, dry {dryT:F3} t without containers {cargoT:F3} t)" +
                      (pair == null || synodicDays == null ? ", no window" : noWindow ? $", «без окон» ({pair.Item1}–{pair.Item2})"
                    : $", window {pair.Item1}–{pair.Item2} every {synodicDays:F3} d") +
                      $" = {cycleDays:F3} d; {perDayT:F4} t a day each way; service of a flight: engines {work.EnginesKg:F2}, other nodes {work.OthersKg:F2}, not back " +
                      $"{work.LostKg:F2} kg{(lost == null ? "" : " (" + lost + ")")} — " + (onKerbin ? $"on Kerbin, {serviceFunds:F1} funds" : "MaterialKits"));
            c = new CycleNumbers
            {
                DryT = dryT, CargoT = cargoT, FlightDays = flightDays, OutDays = outDays, StayDays = stayDays, BackDays = backDays, ServiceDays = serviceDays, CycleDays = cycleDays, PerDayT = perDayT,
                Work = work, OnKerbin = onKerbin, ServiceFunds = serviceFunds, Lost = lost, Window = synodicDays == null ? null : pair, SynodicDays = noWindow ? null : synodicDays,
                Legs = legs, NoWindowWhy = why, NoWindow = noWindow, OneFilling = homePaysAll,
            };
            return true;
        }

        /// <summary>ГМ13, ГМ14: what was aboard at the connection to A and is not now: tonnes, price, the names for the player («Decoupler ×2»; null — nothing).
        /// A sample begun before 0.9.39 has no prices: nothing counted.</summary>
        private void LostParts(out double tonnes, out double funds, out string names)
        {
            tonnes = funds = 0;
            var here = new HashSet<uint>(vessel.parts.Select(p => p.persistentId));
            var gone = Sample.StartParts.Where(p => !here.Contains(p.Key)).ToList();
            foreach (var p in gone)
            {
                tonnes += Sample.StartDry.TryGetValue(p.Key, out double t) ? t : 0;
                funds += Math.Max(0, p.Value.Cost);
            }
            names = gone.Count == 0 ? null : string.Join(", ", gone.GroupBy(p => p.Value.Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
                Localizer.Format("<<1>>", PartLoader.getPartInfoByName(g.Key)?.title ?? g.Key) + (g.Count() > 1 ? " ×" + g.Count() : "")).ToArray());
        }

        /// <summary>ГМ15а: how long after the arrival at B the window of the way back (<paramref name="from"/> — the body on B's side) first opens, not
        /// sooner than the stay that always counts, days: the arc of the leg around the phase of its own departure, as the route's flights wait for
        /// it (ShipWindow). NaN — not found.</summary>
        private double OpensAfter(CelestialBody from, CelestialBody to, NoWindowLeg back, double periodS, double stayMaxDays)
        {
            try
            {
                double sample = PhaseAt(from, to, Sample.LegFrom(1));
                LaunchWindow.Arc(back?.ArcBehind ?? double.NaN, back?.ArcAhead ?? double.NaN, out double behind, out double ahead);
                if (LaunchWindow.Next(ut => PhaseAt(from, to, ut), Sample.ArriveUT + stayMaxDays * DaySeconds, periodS, sample, behind, ahead, out double opens, out _))
                    return (opens - Sample.ArriveUT) / DaySeconds;
                Debug.LogWarning($"[Homestead] routes: {vessel?.vesselName}: the window of the way back not found — whole windows missed at B are left out of the flight");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: the window of the way back not worked out — whole windows missed at B are left out of the flight: {e}");
            }
            return double.NaN;
        }

        private static string CycleText(CycleNumbers c, bool seats)
        {
            double day = DaySeconds;
            var sb = new System.Text.StringBuilder();
            sb.Append(UI.HsText.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_CYCLE", Span(c.OutDays * day), Span(c.StayDays * day), Span(c.BackDays * day),
                Span(c.ServiceDays * day), Span(c.CycleDays * day)));
            sb.Append("\n").Append(Item(c.Window == null
                ? Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_NO_WINDOW")
                : c.NoWindow
                    ? Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_NOWINDOW", BodyTitle(c.Window.Item1), BodyTitle(c.Window.Item2))
                    : Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_WINDOW", BodyTitle(c.Window.Item1), BodyTitle(c.Window.Item2),
                        Span(c.SynodicDays.Value * day))));
            // «без окон» (Б4): each leg — the ship's Δv against k_п × Δv of 90 % of days, the fuel of the mean day
            if (c.Legs != null)
                for (int leg = 0; leg < 2; leg++)
                {
                    var l = c.Legs[leg];
                    string name = Localizer.Format(leg == 0 ? "#LOC_Homestead_ROUTE_LEG_OUT" : "#LOC_Homestead_ROUTE_LEG_BACK");
                    string line = l.Reason != NoWindowReason.None
                        ? Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_NOWINDOW_NOT_" + l.Reason, name)
                        : Localizer.Format(l.Enough ? "#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_NOWINDOW_LEG" : "#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_NOWINDOW_SHORT",
                            name, UI.Core.NumberFormat.Whole(l.ShipDv, Ru), UI.Core.NumberFormat.Number(l.K, 2, Ru),
                            UI.Core.NumberFormat.Whole(l.P90, Ru), UI.Core.NumberFormat.Number(l.FuelRatio, 2, Ru));
                    sb.Append("\n").Append(Item("  " + line));
                }
            else if (c.Window != null && c.NoWindowWhy != null)
                sb.Append("\n").Append(Item("  " + Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_NOWINDOW_NOT_JUDGED")));
            if (c.OneFilling && !c.NoWindow && c.Legs != null && c.Legs[0].Enough && c.Legs[1].Enough)
                sb.Append("\n").Append(Item("  " + Localizer.Format("#LOC_Homestead_ROUTE_PAYER_WINDOW")));
            if (!seats)   // a passenger ship carries no cargo
                sb.Append("\n").Append(Item(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_PER_DAY", Colonies.Units.Tonnes(c.PerDayT * 1000))));
            sb.Append("\n").Append(Item(c.OnKerbin
                ? Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_SERVICE_MONEY", Fleets.Funds(c.ServiceFunds))
                : Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_SPARES", Colonies.Units.Tonnes(c.SparesKg), Colonies.Units.Tonnes(c.Work.EnginesKg),
                    Colonies.Units.Tonnes(c.Work.OthersKg))));
            if (c.Lost != null)
                sb.Append("\n").Append(Item(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_SUMMARY_LOST", c.Lost)));
            return sb.ToString();
        }

        /// <summary>
        /// «Без окон» (ECONOMY.md Б4, Б5): both legs of the sample against every day of departure, at the time each leg took
        /// (from its departure to its arrival, ГМ2): the window pair <paramref name="a"/> (A's side) and <paramref name="b"/> go round one body;
        /// the ends go down to the depots (a moon's depot through its planet, a surface depot with its ascent or landing).
        /// The ship's Δv: full tanks of the propellants its engines drew, its dry mass without containers and their payload as
        /// cargo (8.4: «полные баки, полный груз»). With <paramref name="homePaysAll"/> the tanks last both legs: the days a leg may leave on
        /// (П35) are those left by what the other leg burned. Null — cannot be judged (<paramref name="why"/>): the route keeps its window.
        /// </summary>
        private NoWindowLeg[] NoWindowLegs(CelestialBody a, CelestialBody b, double dryT, double cargoT, bool homePaysAll, out string why)
        {
            why = null;
            try
            {
                var rules = RouteNumbers.NoWindow;
                if (rules == null)
                {
                    why = "no NOWINDOW numbers (Economy/Routes.cfg)";
                    return null;
                }
                var parent = a.referenceBody;
                if (parent == null || parent != b.referenceBody)
                {
                    why = $"{a.name} and {b.name} do not go round one body";
                    return null;
                }
                var endA = LegEndOf(OriginBody, a.name, !(OriginBiome ?? "").StartsWith("Orbit"), rules);
                var endB = LegEndOf(DestinationBody, b.name, !(DestinationBiome ?? "").StartsWith("Orbit"), rules);
                if (endA == null || endB == null)
                {
                    why = "a depot's body is not under its window body";
                    return null;
                }
                // Б5: a body other than A, B and their parents — a flyby, tied to that body's phase
                var allowed = new HashSet<string>(Chain(OriginBody).Concat(Chain(DestinationBody)));
                bool third = Sample.Bodies.Any(x => !allowed.Contains(x));
                double propellantT = PropellantCapacityT();
                var legs = new NoWindowLeg[2];
                for (int leg = 0; leg < 2; leg++)
                {
                    double t0 = Sample.LegFrom(leg), t1 = leg == 0 ? Sample.ArriveUT : Sample.EndUT;
                    CelestialBody from = leg == 0 ? a : b, to = leg == 0 ? b : a;
                    double ve = Sample.Ve(leg);
                    // what the leg burned of its engines' propellants (from the tanks) against what its recorded thrust took
                    double burnedT = 0;
                    foreach (var p in Sample.Burned[leg])
                        if (Sample.Propellants.Contains(p.Key))
                            burnedT += p.Value * (PartResourceLibrary.Instance?.GetDefinition(p.Key)?.density ?? 0);
                    double phase = PhaseAt(from, to, t0);
                    var l = legs[leg] = NoWindow.Leg(parent.gravParameter, from.orbit.semiMajorAxis, to.orbit.semiMajorAxis, t1 - t0,
                        phase, leg == 0 ? endA : endB, leg == 0 ? endB : endA, rules, Sample.DeltaV[leg], third,
                        NoWindow.ShipDv(ve, dryT, cargoT, propellantT), ve, burnedT, Sample.ImpulsePropellantT[leg]);
                    // П35: the window of a leg that keeps it — the days the ship's Δv covers; a leg whose k_п is not to be trusted
                    // (thrust lost — checked here, as Leg names only the first reason; no exhaust speed or tanks) keeps its sample's
                    // own day (FleetShip.ArcBehind NaN). Its own try: a failure must not cost the ship its «без окон»
                    bool thrustLost = burnedT > NoWindow.ThrustLostShare * Math.Max(0, Sample.ImpulsePropellantT[leg]) + 1e-6;
                    if ((l.Reason == NoWindowReason.None || l.Reason == NoWindowReason.FewDays) && !thrustLost)
                        try
                        {
                            NoWindow.OpenArc(parent.gravParameter, from.orbit.semiMajorAxis, to.orbit.semiMajorAxis, t1 - t0, phase,
                                leg == 0 ? endA : endB, leg == 0 ? endB : endA, rules, l.K,
                                homePaysAll ? l.ShipDv - Sample.DeltaV[1 - leg] : l.ShipDv, out l.ArcBehind, out l.ArcAhead);
                        }
                        catch (Exception e)
                        {
                            l.ArcBehind = l.ArcAhead = double.NaN;
                            Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: the window arc of leg {leg} not worked out — its " +
                                           $"passengers' window is the sample's own day: {e}");
                        }
                }
                return legs;
            }
            catch (Exception e)
            {
                why = "failed: " + e.Message;
                Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: judging «без окон» failed, the window stays: {e}");
                return null;
            }
        }

        /// <summary>The end of a leg at a depot on <paramref name="depotBody"/>: that body, its parent and so on up to the window's
        /// body; null — the window's body is not above it.</summary>
        private static LegEnd LegEndOf(string depotBody, string windowBody, bool surface, NoWindowRules rules)
        {
            var end = new LegEnd { Surface = surface };
            var body = FlightGlobals.GetBodyByName(depotBody);
            while (body != null)
            {
                end.Chain.Add(new EndBody
                {
                    Name = body.name, Mu = body.gravParameter, OrbitRadius = body.orbit?.semiMajorAxis ?? 0,
                    Park = rules.ParkRadius(body.name, body.Radius, body.atmosphere ? body.atmosphereDepth : 0),
                });
                if (body.name == windowBody)
                    return end;
                body = body.referenceBody == body ? null : body.referenceBody;
            }
            return null;
        }

        /// <summary>
        /// How far <paramref name="to"/> is ahead of <paramref name="from"/> (rad, 0..2π, in the direction of motion) at
        /// <paramref name="ut"/>: in the plane of <paramref name="from"/>'s orbit. The sign of the plane's normal is checked against
        /// the motion itself (the phase must change as n_to − n_from over a short time), so the frame's handedness cannot flip it.
        /// </summary>
        internal static double PhaseAt(CelestialBody from, CelestialBody to, double ut)
        {
            double Raw(double t)
            {
                Vector3d p = from.orbit.getRelativePositionAtUT(t), q = to.orbit.getRelativePositionAtUT(t), n = from.orbit.GetOrbitNormal();
                return NoWindow.Phase(new[] { p.x, p.y, p.z }, new[] { q.x, q.y, q.z }, new[] { n.x, n.y, n.z });
            }
            double dt = Math.Min(from.orbit.period, to.orbit.period) / 1000;
            double p0 = Raw(ut), p1 = Raw(ut + dt);
            double change = Math.IEEERemainder(p1 - p0, 2 * Math.PI);
            double expected = (2 * Math.PI / to.orbit.period - 2 * Math.PI / from.orbit.period) * dt;
            if (Math.Sign(change) != Math.Sign(expected) && Math.Abs(expected) > 1e-9)
                p0 = (2 * Math.PI - p0) % (2 * Math.PI);
            return p0;
        }

        /// <summary>Full tanks of the propellants the sample's engines drew (with mass; not electric charge or intake air), t.</summary>
        private double PropellantCapacityT()
        {
            var lib = PartResourceLibrary.Instance;
            double t = 0;
            foreach (var part in vessel.parts)
                foreach (PartResource r in part.Resources)
                {
                    if (!Sample.Propellants.Contains(r.resourceName) || Samples.IsFree(r.resourceName))
                        continue;
                    double density = lib?.GetDefinition(r.resourceName)?.density ?? 0;
                    if (density > 0)
                        t += r.maxAmount * density;
                }
            return t;
        }

        /// <summary>The body's name for the player (its display name without the gender mark), else the internal one.</summary>
        private static string BodyTitle(string bodyName)
        {
            var b = FlightGlobals.GetBodyByName(bodyName);
            return b == null || string.IsNullOrEmpty(b.displayName) ? bodyName : Localizer.Format("<<1>>", b.displayName);
        }

        /// <summary>The body, its parent and so on up to the root of the tree (names), for the window (RouteCycle.WindowPair).
        /// In this build every body leads to the Sun: the Polaris stars of Strange New Worlds orbit a barycenter that orbits
        /// the Sun.</summary>
        private static List<string> Chain(string bodyName)
        {
            var chain = new List<string>();
            var b = FlightGlobals.GetBodyByName(bodyName);
            while (b != null && !chain.Contains(b.name))
            {
                chain.Add(b.name);
                if (b.referenceBody == null || b.referenceBody == b)
                    break;
                b = b.referenceBody;
            }
            return chain;
        }

        /// <summary>One item under a group's title: indented like the template's lines (a cfg value loses its leading spaces).</summary>
        private static string Item(string text) => UI.Core.TextLayout.Indented("  " + text);

        private static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        private static double DaySeconds => FlightGlobals.GetHomeBody()?.solarDayLength ?? 21600;

        private static string Depot(string body, string biome) =>
            string.IsNullOrEmpty(biome) ? body ?? "" : $"{body}:{biome}";

        private static string Percent(double share) => UI.Core.NumberFormat.Number(share * 100, 1, Ru) + " %";

        private static string Title(string resource) =>
            PartResourceLibrary.Instance?.GetDefinition(resource)?.displayName ?? resource;

        private static string TonnesOf(string resource, double units) =>
            Colonies.Units.Tonnes(units * (PartResourceLibrary.Instance?.GetDefinition(resource)?.density ?? 0) * 1000);

        /// <summary>Days from one day of the home world, hours from an hour, else minutes.</summary>
        private static string Span(double seconds)
        {
            if (seconds >= DaySeconds)
                return Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_DAYS", UI.Core.NumberFormat.Number(seconds / DaySeconds, 1, Ru));
            if (seconds >= 3600)
                return Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_HOURS", UI.Core.NumberFormat.Number(seconds / 3600, 1, Ru));
            return Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_MINUTES", UI.Core.NumberFormat.Whole(Math.Max(1, Math.Round(seconds / 60)), Ru));
        }

        private string Burned(int leg) => Units(Sample.Burned[leg]);

        private static string Units(Dictionary<string, double> d) =>
            string.Join(", ", d.OrderBy(p => p.Key).Select(p => $"{p.Key} {p.Value:F3}"));

        public override string GetInfo()
        {
            return PartInfo;
        }

        protected override void GetLocalizedTextValues()
        {
            base.GetLocalizedTextValues();

            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_INSUFFICIENT_PAYLOAD_MESSAGE", out string payloadMessage))
            {
                INSUFFICIENT_PAYLOAD_MESSAGE = payloadMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_INVALID_CONNECTION_MESSAGE", out string invalidConnectionMessage))
            {
                INVALID_CONNECTION_MESSAGE = invalidConnectionMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_ROUTE_IN_PROGRESS_MESSAGE", out string routeInProgressMessage))
            {
                ROUTE_IN_PROGRESS_MESSAGE = routeInProgressMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_ROUTE_STARTED_MESSAGE", out string routeStartedMessage))
            {
                ROUTE_STARTED_MESSAGE = routeStartedMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_ROUTE_CANCELLED_MESSAGE", out string routeCancelledMessage))
            {
                ROUTE_CANCELLED_MESSAGE = routeCancelledMessage;
            }

            if (Localizer.TryGetStringByTag("#LOC_Homestead_CURRENT_BIOME_GUI_NAME", out string currentBiomeGuiName))
            {
                CURRENT_BIOME_GUI_NAME = currentBiomeGuiName;
            }
            Fields[nameof(CurrentBiome)].guiName = CURRENT_BIOME_GUI_NAME;

            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_ORIGIN_DEPOT_GUI_NAME", out string originDepotGuiName))
            {
                ORIGIN_DEPOT_GUI_NAME = originDepotGuiName;
            }
            Fields[nameof(OriginDepotDisplay)].guiName = ORIGIN_DEPOT_GUI_NAME;

            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_ROUTE_COST_GUI_NAME", out string routeCostGuiName))
            {
                ROUTE_COST_GUI_NAME = routeCostGuiName;
            }
            Fields[nameof(RouteCost)].guiName = ROUTE_COST_GUI_NAME;
            // the key was there but never put on the field: the menu said «Route payload» in Russian too
            if (Localizer.TryGetStringByTag(ROUTE_PAYLOAD_GUI_NAME, out string routePayloadGuiName))
                Fields[nameof(RoutePayload)].guiName = routePayloadGuiName;

            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_CANCEL_ROUTE_GUI_NAME", out string cancelRouteGuiName))
            {
                CANCEL_ROUTE_GUI_NAME = cancelRouteGuiName;
            }
            Events[nameof(CancelRouteEvent)].guiName = CANCEL_ROUTE_GUI_NAME;
            Actions[nameof(CancelRouteAction)].guiName = CANCEL_ROUTE_GUI_NAME;

            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_CONNECT_TO_ORIGIN_GUI_NAME", out string originGuiName))
            {
                CONNECT_TO_ORIGIN_GUI_NAME = originGuiName;
            }
            Events[nameof(ConnectToOriginEvent)].guiName = CONNECT_TO_ORIGIN_GUI_NAME;
            Actions[nameof(ConnectToOriginAction)].guiName = CONNECT_TO_ORIGIN_GUI_NAME;

            if (Localizer.TryGetStringByTag(
                "#LOC_Homestead_TRANSPORTER_CONNECT_TO_DESTINATION_GUI_NAME",
                out string destinationGuiName))
            {
                CONNECT_TO_DESTINATION_GUI_NAME = destinationGuiName;
            }
            Events[nameof(ConnectToDepotEvent)].guiName = CONNECT_TO_DESTINATION_GUI_NAME;
            Actions[nameof(ConnectToDepotAction)].guiName = CONNECT_TO_DESTINATION_GUI_NAME;

            if (Localizer.TryGetStringByTag("#LOC_Homestead_ROUTE_SAMPLE_SCORE_GUI_NAME", out string scoreGuiName))
            {
                Events[nameof(ScoreSampleEvent)].guiName = scoreGuiName;
                Actions[nameof(ScoreSampleAction)].guiName = scoreGuiName;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_ROUTE_SAMPLE_GUI_NAME", out string sampleGuiName))
                Fields[nameof(SampleText)].guiName = sampleGuiName;
            if (Localizer.TryGetStringByTag("#LOC_Homestead_PAX_PAW_GUI_NAME", out string paxGuiName))
                Fields[nameof(PaxText)].guiName = paxGuiName;
            if (Localizer.TryGetStringByTag("#LOC_Homestead_ROUTE_SAMPLE_BREAKS_GUI_NAME", out string breaksGuiName))
                Fields[nameof(SampleBreaksText)].guiName = breaksGuiName;
            SampleBreaksText = Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_BREAKS");
            Fields[nameof(SampleBreaksText)].group.displayName = Localizer.Format(PAW_GROUP_DISPLAY_NAME);
            Fields[nameof(PaxText)].group.displayName = Localizer.Format(PAW_GROUP_DISPLAY_NAME);

            var pawGroupDisplayName = "#LOC_Homestead_PAW_TransporterModule_GroupDisplayName";
            Localizer.TryGetStringByTag(
                "#LOC_Homestead_PAW_TransporterModule_GroupDisplayName",
                out pawGroupDisplayName);

            Events[nameof(CancelRouteEvent)].group.displayName = pawGroupDisplayName;
            Events[nameof(ConnectToOriginEvent)].group.displayName = pawGroupDisplayName;
            Events[nameof(ConnectToDepotEvent)].group.name = PAW_GROUP_NAME;
            Events[nameof(ConnectToDepotEvent)].group.displayName = pawGroupDisplayName;
            Fields[nameof(OriginDepotDisplay)].group.displayName = pawGroupDisplayName;
            Fields[nameof(RouteCost)].group.displayName = pawGroupDisplayName;
            Fields[nameof(RoutePayload)].group.displayName = pawGroupDisplayName;
            Fields[nameof(RoutePayloadCost)].group.displayName = pawGroupDisplayName;
            Events[nameof(ScoreSampleEvent)].group.displayName = pawGroupDisplayName;
            Fields[nameof(SampleText)].group.displayName = pawGroupDisplayName;
        }

        protected override void LazyUpdate()
        {
            base.LazyUpdate();

            UpdatePawItems();
            if (HighLogic.LoadedSceneIsFlight && vessel != null && vessel.mainBody != null)
            {
                // П13, ПЛ17: the button shows while this body has a base, a place of view or a pad
                bool pads = Homestead.Bases.BasesOptions.IsOn && Homestead.Bases.BasesScenario.Catalog.Bases.Any(b => b.Body == vessel.mainBody.name)
                            || Passengers.PassengersScenario.AllPads.Any(p => p.Body == vessel.mainBody.name);
                if (Events[nameof(PadTargetEvent)].guiActive != pads)
                {
                    Events[nameof(PadTargetEvent)].guiActive = pads;
                    MonoUtilities.RefreshPartContextWindow(part);
                }
            }
        }

        /// <summary>П13, ПЛ17 «Цель посадки»: the list of the landing places of this body — the tab «Площадки» of the colonies window.</summary>
        [KSPEvent(guiActive = false, guiActiveEditor = false, guiName = "#LOC_Homestead_PAX_TARGET",
            groupName = PAW_GROUP_NAME, groupDisplayName = PAW_GROUP_DISPLAY_NAME)]
        public void PadTargetEvent()
        {
            ColonyUI.ColonyWindow.Show("sites");
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);

            CacheCargoModules();
            TogglePawItems();
            ShowOriginDepot();

            if (RecordsSample && HighLogic.LoadedSceneIsFlight)
            {
                if (Sample.Phase != SamplePhase.None && SampleLaunchId != part.launchID)
                {
                    // a copy launched again (store, craft file): the sample is the vessel's it was made from
                    Debug.Log($"[Homestead] routes: {vessel?.vesselName}: a sample of another launch ({SampleLaunchId}, this one " +
                              $"{part.launchID}) dropped: connect to the origin depot to start one");
                    ResetRoute();
                }
                GameEvents.onPartCouple.Add(OnPartCouple);
                GameEvents.OnEVAConstructionModePartAttached.Add(OnEvaPartAttached);
                GameEvents.onCrewOnEva.Add(OnCrewOnEva);
                GameEvents.onCrewTransferred.Add(OnCrewTransferred);
                _eventsSubscribed = true;
                try
                {
                    Finance.NearbyTransferLink.Apply();   // a transfer from another vessel breaks the sample (8.1)
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] routes: transfers between vessels will not break samples: {e}");
                }
            }
        }

        protected virtual void ResetRoute()
        {
            OriginBody = string.Empty;
            OriginBiome = string.Empty;
            OriginDepotDisplay = string.Empty;
            Fields[nameof(OriginDepotDisplay)].guiActive = false;
            RouteId = string.Empty;
            RoutePayload = "0";
            RoutePayloadCost = 0d;
            StartingVesselMass = 0d;
            IsConnectedToOrigin = false;
            OneWayShipId = string.Empty;
            Sample.Reset();
            Pax.Reset();
            if (vessel != null)
                Passengers.PassengersScenario.Instance?.Storms.Remove(vessel.id);
            DestinationBody = DestinationBiome = string.Empty;
            SampleText = string.Empty;
            PaxText = string.Empty;

            if (_cargoModules != null && _cargoModules.Count > 0)
            {
                foreach (var module in _cargoModules)
                {
                    module.ClearRoute();
                }
            }

            TogglePawItems();
        }

        protected void ShowOriginDepot()
        {
            if (!string.IsNullOrEmpty(OriginBody) && !string.IsNullOrEmpty(OriginBiome))
            {
                OriginDepotDisplay = string.Format("{0}:{1}", OriginBody, OriginBiome);
                Fields[nameof(OriginDepotDisplay)].guiActive = true;
            }
        }

        protected virtual void TogglePawItems()
        {
            Events[nameof(CancelRouteEvent)].active = IsConnectedToOrigin;
            if (RecordsSample)
            {
                // A -> B -> A (порция 4-1); a broken sample, or one connected before samples existed, starts again at A
                Events[nameof(ConnectToDepotEvent)].active = IsConnectedToOrigin && Sample.Phase == SamplePhase.Out;
                Events[nameof(ScoreSampleEvent)].active = IsConnectedToOrigin && Sample.Phase == SamplePhase.Back;
                Events[nameof(ConnectToOriginEvent)].active = !IsConnectedToOrigin || !Sample.Recording;
                Fields[nameof(SampleText)].guiActive = IsConnectedToOrigin && Sample.Phase != SamplePhase.None;
                Fields[nameof(PaxText)].guiActive = IsConnectedToOrigin && Sample.Phase != SamplePhase.None && Pax.Any;
                Fields[nameof(SampleBreaksText)].guiActive = IsConnectedToOrigin && Sample.Recording;
                // П1: a passenger ship carries no cargo — its «payload» line would only say 0 t
                Fields[nameof(RoutePayload)].guiActive = IsConnectedToOrigin && !Pax.Any;
            }
            else
            {
                Events[nameof(ConnectToDepotEvent)].active = IsConnectedToOrigin;
                Events[nameof(ScoreSampleEvent)].active = false;
                Actions[nameof(ScoreSampleAction)].active = false;
                Events[nameof(ConnectToOriginEvent)].active = !IsConnectedToOrigin;
                Fields[nameof(SampleText)].guiActive = false;
                Fields[nameof(PaxText)].guiActive = false;
                Fields[nameof(SampleBreaksText)].guiActive = false;
                Fields[nameof(RoutePayload)].guiActive = IsConnectedToOrigin;
            }
            Fields[nameof(OriginDepotDisplay)].guiActive
                = IsConnectedToOrigin && !string.IsNullOrEmpty(OriginDepotDisplay);
            Fields[nameof(RoutePayloadCost)].guiActive = false;   // ВЭ-К2: no cost until Б2

            MonoUtilities.RefreshPartContextWindow(part);
        }

        protected virtual void UpdatePawItems()
        {
            var payload = CalculateRoutePayload();
            if (HighLogic.LoadedSceneIsEditor)
            {
                CacheCargoModules();
                RoutePayload = payload.GetDisplayValue();
            }
            else if (IsConnectedToOrigin)
            {
                if (RecordsSample)
                {
                    RefreshSampleText();
                    try
                    {
                        RefreshPaxText();
                    }
                    catch (Exception e)
                    {
                        PaxText = "?";
                        if (!_paxTextWarned)
                        {
                            _paxTextWarned = true;
                            Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: the passengers' line of the menu failed: {e}");
                        }
                    }
                }
                RouteCost = CalculateRouteCost();
                RoutePayload = payload.GetDisplayValue();
                RoutePayloadCost = Math.Round(payload.GetRouteCostRatio(RouteCost), 2);
            }
            else
            {
                RouteCost = 0;
                RoutePayload = "0";
                RoutePayloadCost = 0d;
            }
        }
    }
}
