using Homestead.Routes;
using Homestead.Routes.Core;
using Homestead.Ships.Series;
using KSP.Localization;
using System;
using System.Linq;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// The sample of a one-way route (todo/serial-tz.md Н-22; rules_serial.txt СЕР14–СЕР17): a rocket of the list, queued with a
    /// draft «годится», connects at the Space Center's depot on its pad — the player picks «образец» (round trip, as before) or
    /// «образец одноразового маршрута» (Cr2-5); the rocket is checked against its draft (СЕР15: the copies' set and links, and the
    /// ship of the list; prices and masses are the VAB's, Cr2-6), flies to a node on a low orbit of Kerbin, connects there and is
    /// scored at once: the launcher of the series (or a new file in the rocket folder), the fleet A -> B, and the vessel leaves.
    /// </summary>
    public partial class Homestead_TransporterModule
    {
        /// <summary>The ship of the list a one-way sample flies (its draft in the finance scenario); empty — not one-way.</summary>
        [KSPField(isPersistant = true)]
        public string OneWayShipId = string.Empty;

        private static PopupDialog _kindDialog;
        /// <summary>StartAtOrigin runs for a one-way sample: it says nothing of its own (its text is of the round trip).</summary>
        private bool _oneWayStarting;

        private static string OneWayL(string key, params object[] args) => Localizer.Format("#LOC_Homestead_OneWay_" + key, args);

        /// <summary>The draft of this rocket's ship of the list, if it stands at the Space Center's depot of the home world.</summary>
        private RouteDraft DraftHere()
        {
            if (vessel == null || vessel.mainBody == null || vessel.mainBody.name != FlightGlobals.GetHomeBodyName() || GetVesselBiome() != "KSC")
                return null;
            var fin = Finance.FinanceScenario.Instance;
            string shipId = Ships.ShipCopies.ShipIdOf(vessel);
            return string.IsNullOrEmpty(shipId) ? null : fin?.RouteDraftOf(shipId);
        }

        /// <summary>
        /// Cr2-5: a rocket with a draft «годится» at the Space Center — the player picks the kind of the sample; true — the dialog is
        /// up (the connection waits for it). Without a fitting draft — false: the round trip as before (a reusable rocket or a
        /// spaceplane with containers on the same pair is never taken for a one-way one).
        /// </summary>
        private bool OfferOneWay()
        {
            var draft = DraftHere();
            if (draft != null && !draft.Good)
            {
                // queued as a cargo rocket, but not fit for a one-way route: the round trip starts, and the player is told why
                DisplayMessage(OneWayL("NotOffered", RouteRockets.Reason(draft.Why)));
                return false;
            }
            if (draft == null)
                return false;
            var options = new DialogGUIBase[]
            {
                new DialogGUIButton(OneWayL("KindRound"), () => Safely(() => StartAtOrigin(null)), true),
                new DialogGUIButton(OneWayL("KindOneWay"), () => Safely(() => StartOneWay(draft)), true),
                new DialogGUIButton(Localizer.Format("#LOC_Homestead_PAX_CREW_CANCEL"), () => { }, true),
            };
            try
            {
                if (_kindDialog != null)
                    _kindDialog.Dismiss();
                _kindDialog = null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] routes: the old kind dialog not closed: {e.Message}");
            }
            _kindDialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadSampleKind", OneWayL("KindAsk", draft.Name, RouteRockets.Line(draft, Finance.FinanceScenario.Instance)),
                    OneWayL("KindTitle"), HighLogic.UISkin, 420, options), false, HighLogic.UISkin);
            return true;
        }

        private void Safely(Func<string> start)
        {
            try
            {
                string why = start();
                if (why != null)
                    DisplayMessage(why);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: {vessel?.vesselName}: connecting at A failed: {e}");
                DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        /// <summary>
        /// СЕР15: the one-way sample starts here — the rocket is its draft's (the same copies and links, the ship of its list), no
        /// kerbal aboard, the finance module and LauncherRating there. Null — started, else why not (nothing changed).
        /// </summary>
        private string StartOneWay(RouteDraft draft)
        {
            if (draft == null || !draft.Good)
                return OneWayL("NoDraft");
            if (!Finance.Finances.Enabled || Finance.FinanceScenario.Instance == null)
                return OneWayL("NeedFinance");
            if (!LauncherApi.Available)
                return Localizer.Format("#LOC_Homestead_Serial_NoLauncherRating");
            if (vessel.GetCrewCount() > 0)
                return OneWayL("NoCrew");
            string why = DraftMismatch(draft);
            if (why != null)
                return why;
            _oneWayStarting = true;
            try
            {
                why = StartAtOrigin(null);
            }
            finally
            {
                _oneWayStarting = false;
            }
            if (why != null)
                return why;
            Sample.OneWay = true;
            OneWayShipId = draft.ShipId;
            Debug.Log($"[Homestead] routes: {vessel.vesselName}: a one-way sample from {OriginBody}:{OriginBiome} (ship of the list {draft.ShipId})");
            Messenger.DisplayMessage(UI.HsText.Format("#LOC_Homestead_OneWay_Started", Depot(OriginBody, OriginBiome)));
            UpdatePawItems();
            TogglePawItems();
            return null;
        }

        /// <summary>The live rocket against its draft (СЕР15, Cr2-6): every copy of the ship of the list, the same set and links.</summary>
        private string DraftMismatch(RouteDraft draft)
        {
            var parts = vessel.parts;
            int foreign = parts.Count(p => (p.Modules.GetModule<Ships.Homestead_PartRecord>()?.shipId ?? "") != draft.ShipId);
            if (foreign > 0)
                return OneWayL("Mismatch", OneWayL("MismatchShip", foreign));
            var m = Finance.Finances.Model;
            if (m == null)
                return OneWayL("NeedFinance");
            string key = Ships.Series.Core.Fingerprint.Key(Ships.ShipCopies.SeriesOfParts(parts, m));
            if (key != draft.RocketKey)
            {
                Debug.Log($"[Homestead] routes: {vessel.vesselName}: the rocket is not its draft's — fingerprint {key} against {draft.RocketKey}");
                return OneWayL("Mismatch", OneWayL("MismatchParts"));
            }
            return null;
        }

        /// <summary>СЕР14: B of a one-way route is a node on a low orbit of the home world.</summary>
        private bool LowHomeOrbit() =>
            vessel.mainBody != null && vessel.mainBody.name == FlightGlobals.GetHomeBodyName() && vessel.situation == Vessel.Situations.ORBITING
            && ScienceUtil.GetExperimentSituation(vessel) == ExperimentSituations.InSpaceLow;

        /// <summary>
        /// СЕР15, СЕР17: at B — the one-way sample scored. The launcher: the one of the series the draft found (+1 when the sample's
        /// liftoff did not count it, СЕР4) or a new file of the rocket folder written by LauncherRating from the draft's craft (its key
        /// gets k 1 — the sample; an edit of a marked launcher keeps k' with no +1, Br2-3). Then the fleet A -> B (checked first, a
        /// refusal changes nothing), and the vessel leaves: the rocket is spent, its containers burn (СР12).
        /// </summary>
        private void ScoreOneWay()
        {
            string body = vessel.mainBody.name, biome = GetVesselBiome();
            if (body != DestinationBody || biome != DestinationBiome)
            {
                DisplayMessage(OneWayL("NotAtB", Depot(DestinationBody, DestinationBiome), Depot(body, biome)));
                return;
            }
            Feed();
            Samples.ReadDry(vessel, _dry);
            var payload = CalculateRoutePayload();
            var refusal = Sample.Check(_dry, payload.HasMinimumPayload(MINIMUM_PAYLOAD), null);
            if (refusal != SampleRefusal.None)
            {
                Debug.Log($"[Homestead] routes: {vessel.vesselName}: one-way sample not scored: {refusal}");
                DisplayMessage(RefusalText(refusal, new System.Collections.Generic.List<string>()));
                return;
            }
            if (vessel.GetCrewCount() > 0)
            {
                DisplayMessage(OneWayL("NoCrew"));
                return;
            }
            var fin = Finance.FinanceScenario.Instance;
            if (!Finance.Finances.Enabled || fin == null)
            {
                DisplayMessage(OneWayL("NeedFinance"));
                return;
            }
            if (!LauncherApi.Available)
            {
                DisplayMessage(Localizer.Format("#LOC_Homestead_Serial_NoLauncherRating"));
                return;
            }
            var draft = fin.RouteDraftOf(OneWayShipId);
            if (draft == null || !draft.Good)
            {
                DisplayMessage(OneWayL("NoDraft"));
                return;
            }
            var registry = _registry as ScenarioPersister;
            if (registry == null)
            {
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: no registry of routes, the one-way sample stays");
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_FAILED"));
                return;
            }
            double now = Planetarium.GetUniversalTime();
            double days = (Sample.ArriveUT - Sample.StartUT) / DaySeconds;
            var trip = new OneWayTrip();
            var tripValues = new System.Collections.Generic.Dictionary<string, string>();
            draft.Trip.Save((k, v) => tripValues[k] = v);
            if (!trip.Load(k => tripValues.TryGetValue(k, out var v) ? v : null))
            {
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: the draft's trip does not read ({string.Join(", ", trip.LoadErrors)}) — not scored");
                DisplayMessage(OneWayL("NoDraft"));
                return;
            }
            // a new launcher is read into the series at once (СЕР17): not while the series of this save is unread
            if (draft.MatchKey.Length == 0 && !fin.SeriesReadable)
            {
                DisplayMessage(Localizer.Format("#LOC_Homestead_Serial_Unread"));
                return;
            }
            var ship = new FleetShip
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = vessel.vesselName,
                VesselId = vessel.id.ToString("N"),
                HomeBody = OriginBody, HomeBiome = OriginBiome, AwayBody = DestinationBody, AwayBiome = DestinationBiome,
                Class = Sample.Class,
                ContainersKg = ((CargoRoutePayload)payload).Payload,
                StartUT = Sample.StartUT, ArriveUT = Sample.ArriveUT, EndUT = now, ScoredUT = now,
                FlightDays = days, CycleDays = days,
                Takeoffs = Sample.Takeoffs, FeesUntracked = Sample.FeesUntracked,
                Disposable = true, Trip = trip,
            };
            ship.DepartUT[0] = Sample.DepartUT[0];   // the cargo's way (ГМ2); the rocket's own cycle stays from the connection (СЕР15)
            foreach (var cm in vessel.FindPartModulesImplementing<Homestead_CargoModule>())
                if (cm != null && cm.VerifyRoute(RouteId))
                    ship.Containers.Add(new FleetContainer { Part = cm.part?.partInfo?.name ?? "?", Kg = cm.EffectivePayload });
            // The ship joins first, the series after (a refused join changes nothing; a failed series takes the ship out again):
            // the key the trips grow — the one found, or a placeholder until the file of a new launcher is read (СЕР17).
            ship.Trip.LauncherKey = draft.MatchKey.Length > 0 ? draft.MatchKey : "new";
            string failure;
            try
            {
                if (!registry.AddOneWayShip(ship, false, out failure))
                {
                    DisplayMessage(OneWayL("Refused", failure));
                    return;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: the one-way ship did not join its fleet, the sample stays: {ex}");
                DisplayMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_FAILED"));
                return;
            }
            Finance.FinanceScenario.Launcher launcher = null;
            string launcherWhy = null;
            try
            {
                launcher = SeriesLauncher(fin, draft, out launcherWhy);
            }
            catch (Exception ex)
            {
                launcherWhy = ex.Message;
                Debug.LogError($"[Homestead] series: one-way sample — the launcher of the series failed: {ex}");
            }
            if (launcher == null)
            {
                // the series did not take it: the ship leaves the fleet again, the sample stays to be scored once more
                if (!registry.RemoveOneWayShip(ship, false, out string back))
                    Debug.LogError($"[Homestead] routes: {vessel.vesselName}: the one-way ship {ship.Id} stays in its fleet without a launcher " +
                                   $"of the series ({back}) — its trips go without a series discount");
                DisplayMessage(OneWayL("NoLauncher", RouteRockets.Reason(launcherWhy ?? "?")));
                return;
            }
            ship.Trip.LauncherKey = launcher.Key;
            // the ship is in the fleet and the series counted: its vessel must go, whatever the text does
            string text = null;
            try
            {
                string depotA = Depot(OriginBody, OriginBiome), depotB = Depot(DestinationBody, DestinationBiome);
                string at = $"{DestinationBody}:{DestinationBiome}";
                fin.DropRouteDraft(OneWayShipId);
                OneWayShipId = string.Empty;
                ResetRoute();
                double series = Finance.Core.Experience.Series(Finance.Finances.Model, launcher.K);
                text = UI.HsText.Format("#LOC_Homestead_OneWay_Scored", depotA, depotB, launcher.Name, Ui(launcher.K, 2),
                    Finance.FinanceScenario.Money(ship.Trip.Cost(k => Finance.Core.Experience.Multiplier(Finance.Finances.Model, fin.Pieces(k)), series)),
                    Ui(ship.Trip.Work(series), 1), Ui(days * 24, 1), Colonies.Units.Tonnes(ship.ContainersKg));
                Debug.Log($"[Homestead] routes: {vessel.vesselName}: one-way sample scored at {at} after {days:F3} d, " +
                          $"{ship.ContainersKg:F0} kg, launcher {launcher.Key} k {launcher.K:0.###}; ship {ship.Id}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] routes: {vessel.vesselName}: the one-way ship joined its fleet, but its summary failed: {ex}");
            }
            Fleets.Leave(vessel, text ?? OneWayL("ScoredTitle", vessel.vesselName), OneWayL("ScoredTitle", vessel.vesselName));
        }

        private static string Ui(double v, int digits) =>
            UI.Core.NumberFormat.Number(v, digits, Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru"));

        /// <summary>
        /// СЕР17: the launcher of the series the trips grow. Found by the draft — +1 now unless the sample's liftoff counted its
        /// marked copy (СЕР4). Not found — LauncherRating writes the draft's craft into the rocket folder (the root on the top of
        /// the stack, the name by its tonnes, a line of Homestead), Homestead reads the file: a new key gets k 1 (the sample), an
        /// edit of a marked launcher keeps its k' (Br2-3). Null — no launcher, <paramref name="why"/>.
        /// </summary>
        private Finance.FinanceScenario.Launcher SeriesLauncher(Finance.FinanceScenario fin, RouteDraft draft, out string why)
        {
            why = null;
            var l = fin.SeriesLauncher(draft.MatchKey);
            if (l != null)
            {
                if (!draft.Marked)
                    fin.AddSeriesUnits(l.Key, 1);
                Debug.Log($"[Homestead] series: one-way sample — launcher {l.Key} of the series{(draft.Marked ? " (counted at its liftoff)" : ", +1")}, k {l.K:0.###}");
                return l;
            }
            // another copy of the same new design may have been scored since this one was queued: its launcher is in the series now
            var m = Finance.Finances.Model;
            var piece = Ships.ShipCopies.SeriesOfCraft(draft.Craft, m, out _, out int unknown);
            l = unknown == 0 ? SeriesRegistry.Find(fin, piece, m.SerialFpTol) : null;
            if (l != null)
            {
                if (!draft.Marked)
                    fin.AddSeriesUnits(l.Key, 1);
                Debug.Log($"[Homestead] series: one-way sample — launcher {l.Key} of the series since its queueing, +1, k {l.K:0.###}");
                return l;
            }
            string date = Finance.FinTab.Date(Planetarium.GetUniversalTime());
            string extra = OneWayL("FileLine", Depot(OriginBody, OriginBiome), Depot(DestinationBody, DestinationBiome), date);
            string path = LauncherApi.WriteLauncher(draft.Craft, draft.Top, draft.Tonnes, extra);
            if (path == null)
            {
                why = LauncherApi.LastWhy();
                Debug.LogError($"[Homestead] series: one-way sample — the launcher not written into the rocket folder: {why}");
                return null;
            }
            l = SeriesRegistry.RegisterRouteFile(path, out why);
            if (l == null)
            {
                // the file is no launcher of the series: taken away, a retry writes it again (no pile of files)
                Debug.LogError($"[Homestead] series: one-way sample — {path} written, but not a launcher of the series: {why}; the file is removed");
                SeriesRegistry.ForgetRouteFile(path);
                return null;
            }
            bool edit = l.Anchor != l.Key;
            if (!edit && l.K < 1)
                fin.SetSeriesK(l.Key, 1);
            Debug.Log($"[Homestead] series: one-way sample — launcher written to {path}, key {l.Key}{(edit ? $", an edit of anchor {l.Anchor}" : "")}, k {l.K:0.###}");
            return l;
        }

        /// <summary>Tests (MCP): «Connect to origin depot» as a one-way sample; «ok» or the refusal.</summary>
        public string McpConnectOneWay()
        {
            var draft = DraftHere();
            if (draft == null)
                return "no draft here";
            return StartOneWay(draft) ?? "ok";
        }
    }
}
