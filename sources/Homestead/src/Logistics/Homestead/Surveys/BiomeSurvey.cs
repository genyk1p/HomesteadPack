using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Surveys.Core;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;

namespace Homestead.Surveys
{
    /// <summary>A survey's saved fields — of the live module, or of an unloaded part's snapshot (Kerbalism's background).</summary>
    internal sealed class SurveyRecord
    {
        public SurveyState State;
        public double DoneS;
        public string Body = "";
        public bool Orbit;
        public double Lat, Lon;

        public void Clear()
        {
            State = SurveyState.Idle;
            DoneS = 0;
            Body = "";
            Orbit = false;
            Lat = Lon = 0;
        }

        public static SurveyRecord Of(Homestead_SurveyModule m)
        {
            SurveyRules.TryParse(m.surveyState, out var s);
            return new SurveyRecord
            {
                State = s, DoneS = SurveyRules.CleanDone(m.surveyDone, out _), Body = m.surveyBody ?? "", Orbit = m.surveyOrbit,
                Lat = m.surveyLat, Lon = m.surveyLon,
            };
        }

        public void To(Homestead_SurveyModule m)
        {
            m.surveyState = SurveyRules.Word(State);
            m.surveyDone = DoneS;
            m.surveyBody = Body ?? "";
            m.surveyOrbit = Orbit;
            m.surveyLat = Lat;
            m.surveyLon = Lon;
        }

        public static SurveyRecord Of(ProtoPartModuleSnapshot p)
        {
            var v = p.moduleValues;
            SurveyRules.TryParse(v.GetValue(nameof(Homestead_SurveyModule.surveyState)), out var s);
            double.TryParse(v.GetValue(nameof(Homestead_SurveyModule.surveyDone)), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double done);
            bool.TryParse(v.GetValue(nameof(Homestead_SurveyModule.surveyOrbit)), out bool orbit);
            double.TryParse(v.GetValue(nameof(Homestead_SurveyModule.surveyLat)), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double lat);
            double.TryParse(v.GetValue(nameof(Homestead_SurveyModule.surveyLon)), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double lon);
            return new SurveyRecord
            {
                State = s, DoneS = SurveyRules.CleanDone(done, out _), Body = v.GetValue(nameof(Homestead_SurveyModule.surveyBody)) ?? "",
                Orbit = orbit, Lat = lat, Lon = lon,
            };
        }

        public void To(ProtoPartModuleSnapshot p)
        {
            var v = p.moduleValues;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            v.SetValue(nameof(Homestead_SurveyModule.surveyState), SurveyRules.Word(State), true);
            v.SetValue(nameof(Homestead_SurveyModule.surveyDone), DoneS.ToString("R", inv), true);
            v.SetValue(nameof(Homestead_SurveyModule.surveyBody), Body ?? "", true);
            v.SetValue(nameof(Homestead_SurveyModule.surveyOrbit), Orbit ? "True" : "False", true);
            v.SetValue(nameof(Homestead_SurveyModule.surveyLat), Lat.ToString("R", inv), true);
            v.SetValue(nameof(Homestead_SurveyModule.surveyLon), Lon.ToString("R", inv), true);
        }

        public bool SameAs(SurveyRecord o) =>
            o != null && State == o.State && DoneS == o.DoneS && Body == o.Body && Orbit == o.Orbit && Lat == o.Lat && Lon == o.Lon;
    }

    /// <summary>
    /// The biome survey that takes time and power (todo/survey-timed-tz.md, п. 1–6): the checks of its start and its end
    /// (the same as the old one-press survey), its steps — with Kerbalism each of its steps on a loaded vessel and in the
    /// background of an unloaded one (Homestead_SurveyModule.ResourceUpdate / BackgroundUpdate, the brigades' way: the step
    /// asked is credited at the next one if the vessel's EC is above 0, Construction/Core/BrigadeEnergy); without Kerbalism a
    /// loaded vessel's survey takes its EC the stock way. Its end (all its time counted, in the flight scene) checks again and
    /// does what the one press did: the base, the survey of the depot, the veins, the rewards (А6), the messages. Outside the
    /// flight scene a survey with its time done waits at 100 % and ends at its first step there (the place's checks need the
    /// terrain of the flight scene).
    /// </summary>
    internal static class BiomeSurvey
    {
        internal const string Log = "[Homestead] survey: ";
        const string EC = "ElectricCharge";

        static Homestead_ScenarioModule _scenario;

        /// <summary>The scenario of depots (cached: steps run every physics frame; Unity's == finds it destroyed after a scene change).</summary>
        static Homestead_ScenarioModule Scenario()
        {
            if (_scenario == null)
                _scenario = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>();
            return _scenario;
        }

        // ------------------------------------------------------------------ the checks (п. 2 start, п. 4 end)

        /// <summary>
        /// The checks of a survey's start and of its end: a star, the place (surface or an orbit a depot may be in), the units
        /// table, the base plan. Null — it may survey: <paramref name="biome"/> — the depot's biome (a base's name or a biome),
        /// <paramref name="planned"/> — a new base to commit at the end (or null), <paramref name="surveyed"/> — the depot is
        /// surveyed already (п. 8.7: the caller decides — a repeat for the science file, or «биом уже обследован»). Refused for
        /// another base too near — <paramref name="tooClose"/>, <paramref name="biome"/> the plain biome under the vessel (the
        /// end writes its file then, 8.7 в). Changes nothing.
        /// </summary>
        internal static string Refusal(Vessel v, out string biome, out Homestead.Bases.Core.BaseSite planned, out bool surveyed,
                                       out bool tooClose)
        {
            planned = null;
            biome = null;
            surveyed = tooClose = false;
            var scenario = Scenario();
            var reg = scenario == null ? null : scenario.Registry;
            if (reg == null)
            {
                Debug.LogError(Log + "no registry of depots in this scene — no survey");
                return Localizer.Format("#LOC_Homestead_Survey_NoRegistry");
            }
            var place = Homestead_DepotModule.PlaceRefusal(v, reg, isSurvey: true, out biome);
            if (place != null)
                return place;

            string units = UnitsRefusal(scenario.Configuration, out string missing);
            if (units != null)
            {
                Debug.LogError(Log + "refused: no VEIN or no step in Economy/Units.cfg for " + missing);
                return units;
            }

            // Homestead: outside every base a survey founds a new base here (bases with coordinates)
            string plain = biome;
            biome = Homestead.Bases.BaseLocator.PlanFounding(v, biome, out planned, out var baseMessage, out tooClose);
            if (biome == null)
            {
                if (tooClose) biome = plain;
                return baseMessage;
            }

            surveyed = reg.TryGetDepot(v.mainBody.name, biome, out IDepot depot) && depot != null && depot.IsSurveyed;
            return null;
        }

        /// <summary>
        /// А3: a survey marks the biome surveyed and its veins are shared by every later base — with the units table broken
        /// (Economy/Units.cfg) a vein would be missing for good: why no depot may be surveyed now, before anything changes; null — the table
        /// is whole. Asked by a depot founded by the construction department too (HomeSites.Sites).
        /// </summary>
        internal static string UnitsRefusal(Configuration config, out string missing)
        {
            var list = Homestead.Colonies.Units.Table.MissingVeins(config.AllowedHarvestableResources);
            // Y-16: a line of the table not read (an air vein, a vein's map types) would be missing as well
            list.AddRange(Homestead.Colonies.Units.Table.Unread);
            missing = string.Join(", ", list.ToArray());
            return list.Count == 0 ? null : Localizer.Format("#LOC_Homestead_SURVEY_UNITS_MISSING_MESSAGE", missing);
        }

        /// <summary>
        /// A press (п. 8.4, 8.7 а), after <see cref="Refusal"/> passed: what it does with the science file. Null — it goes
        /// (<paramref name="note"/> — a line for the player besides «started»: a repeat for the file only, the private drive full);
        /// else the refusal. Changes nothing.
        /// </summary>
        internal static string StartRefusal(Vessel v, uint partFlightId, string biome, bool surveyed, out string note)
        {
            note = null;
            var subject = SurveyScience.Subject(v, biome);
            var state = SurveyScience.State(subject);
            if (Unread(v, biome, state))
            {
                // a repeat is only for the file — none can be told; a first survey still founds the base (no file at its end)
                if (surveyed) return Localizer.Format("#LOC_Homestead_Survey_SubjectUnread");
            }
            var verdict = SurveyFileRules.AtStart(surveyed, state, SurveyScience.PrivateFreeMB(v, partFlightId));
            switch (verdict)
            {
                case SurveyStart.AlreadyDone:
                    return Localizer.Format("#LOC_Homestead_DEPOT_SURVEY_ALREADY_COMPLETE_MESSAGE");
                case SurveyStart.FileInFlight:
                    return Localizer.Format("#LOC_Homestead_Survey_FileInFlight");
                case SurveyStart.DriveFull:
                    return Localizer.Format("#LOC_Homestead_Survey_DriveFull");
                case SurveyStart.FileOnly:
                    note = Localizer.Format("#LOC_Homestead_Survey_FileOnly");
                    break;
                case SurveyStart.FullDriveFull:
                    note = Localizer.Format("#LOC_Homestead_Survey_DriveFullBase");
                    break;
            }
            return null;
        }

        /// <summary>
        /// The end of a survey (п. 4, 8.5, 8.7): the checks again — another vessel may have surveyed the biome, a base may have
        /// come near; refused — the player is told why. Then by SurveyFileRules.AtEnd: what the one press did (the base, the
        /// survey of the depot, the veins, the rewards) and the science file of the subject if it has some left; or the file only
        /// (the depot surveyed meanwhile, or a base founded nearby meanwhile — 8.7 б, в). <paramref name="partFlightId"/> — the
        /// scanner part (its private drive). False — refused. Exceptions go to the caller.
        /// </summary>
        internal static bool Complete(Vessel v, uint partFlightId)
        {
            var refusal = Refusal(v, out string biome, out var planned, out bool surveyed, out bool tooClose);
            if (refusal != null && !tooClose)
            {
                Refused(v, refusal);
                return false;
            }
            var subject = SurveyScience.Subject(v, biome);
            var state = SurveyScience.State(subject);
            bool unread = Unread(v, biome, state);
            if (unread && (surveyed || tooClose))
            {
                // only a file was left to give, and it cannot be told — not «already surveyed»: a repeat may give it later
                Refused(v, refusal ?? Localizer.Format("#LOC_Homestead_Survey_SubjectUnread"));
                return false;
            }
            var end = SurveyFileRules.AtEnd(surveyed, tooClose, state);
            if (end == SurveyEnd.AlreadyDone)
            {
                Refused(v, refusal ?? Localizer.Format("#LOC_Homestead_DEPOT_SURVEY_ALREADY_COMPLETE_MESSAGE"));
                return false;
            }
            if (end == SurveyEnd.FileOnly)
            {
                // 8.7 б, в: no base, no survey of the depot, no veins, no light, no rewards, no messages of a base — the file only
                if (tooClose)
                {
                    // the player pressed to found a base: why there is none
                    Debug.LogWarning(Log + $"{v.vesselName}: survey of {v.mainBody.name}:{biome} — no base (another founded too near " +
                                     $"meanwhile: {refusal}); the science file only");
                    Tell(v, Localizer.Format("#LOC_Homestead_Survey_NoBaseFileOnly", v.vesselName, refusal));
                }
                else
                    Debug.Log(Log + $"{v.vesselName}: survey of {v.mainBody.name}:{biome} — the depot is surveyed already: the science file only");
                WriteFile(v, partFlightId, subject, state, biome);
                return true;
            }
            var scenario = Scenario();
            var reg = scenario.Registry;
            string body = v.mainBody.name;
            // the veins measured before anything changes: a failure here leaves the biome not surveyed (a new survey may
            // run), not surveyed without its veins
            var abundance = Homestead_DepotModule.CalculateAbundance(v, scenario.Configuration);

            // А6: a save older than the reward marks gets them from its depots, before this survey sets its flag
            try
            {
                Homestead.Colonies.DepotRewards.EnsureSeeded(reg);
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] depot rewards: marks of the save not taken (an old biome may pay again): " + e);
            }

            if (!reg.TryGetDepot(body, biome, out IDepot depot))
            {
                Homestead.Bases.BaseLocator.Commit(planned, v);
                depot = reg.CreateDepot(body, biome);
            }
            var pooled = Veins(reg, depot, Homestead.Colonies.DepotRewards.PlaceKey(v, biome), abundance);

            Messenger.DisplayMessage(string.Format(Localizer.Format("#LOC_Homestead_DEPOT_SUCCESSFUL_SURVEY_MESSAGE"), biome, body));
            if (pooled != null)
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_DEPOT_SHARED_VEINS_MESSAGE", pooled.Biome));
            if (!IsActive(v))
                Tell(v, Localizer.Format("#LOC_Homestead_Survey_DoneMail", v.vesselName, biome, body), screen: false);
            Debug.Log(Log + $"{v.vesselName}: survey of {body}:{biome} done{(v.loaded ? "" : " (in the background)")}" +
                      (pooled != null ? $", veins shared with {pooled.Biome}" : ""));

            // п. 8.5: the science comes as a Kerbalism file of the subject (МГВ3), only while it has some left (8.7 в)
            if (end == SurveyEnd.FullWithFile)
                WriteFile(v, partFlightId, subject, state, biome);

            // Rewards (А6): the model's table, once per real biome — the survey itself pays nothing since п. 8.6 (its science is the file)
            try
            {
                Homestead.Colonies.DepotRewards.Give(v, biome, Homestead.Colonies.Core.DepotEvent.Survey);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] depot rewards: Survey at {body}: reward not paid or not complete — {e}");
            }
            return true;
        }

        /// <summary>
        /// The depot surveyed, its veins <paramref name="abundance"/> in it. А3: the veins of a real biome are one for all its bases. The
        /// first survey of the biome measures them (in steps a day, ResourceManager); a later base of the biome shares them — what one
        /// harvests, the others no longer have. <paramref name="veinKey"/> — «body|real biome». Returns the depot whose veins it shares,
        /// or null — its own. Also the founding by the construction department on Kerbin (HomeSites.Sites).
        /// </summary>
        internal static IDepot Veins(IDepotRegistry reg, IDepot depot, string veinKey, System.Collections.Generic.Dictionary<string, int> abundance)
        {
            depot.Survey();
            var pooled = reg.GetDepots().FirstOrDefault(d => d != depot && d.VeinKey == veinKey);
            if (pooled == null)
                depot.NegotiateProvider(abundance);
            reg.ShareVeins(depot, veinKey);
            // the biome was surveyed before some vein came to the mod, and none of its bases had coordinates (КТР-2): this one has
            if (pooled != null)
                Homestead.Prospect.LateVeins.Add(reg, veinKey);
            return pooled;
        }

        /// <summary>The place should have a survey subject (Kerbalism reached, not Kerbin's surface) and it was not found or not read:
        /// an error each time with the vessel and the place (SurveyScience says why, once a kind).</summary>
        static bool Unread(Vessel v, string biome, SurveySubject state)
        {
            if (state.Known || !SurveyScience.Expected(v)) return false;
            Debug.LogError(Log + $"{v.vesselName}: the survey subject at {v.mainBody.name}:{biome} not found or not read — no science file");
            return true;
        }

        static void Refused(Vessel v, string refusal)
        {
            Debug.LogWarning(Log + $"{v.vesselName} at {v.mainBody.name}: the survey's time is done, refused at the end: {refusal}");
            Tell(v, Localizer.Format("#LOC_Homestead_Survey_Refused", v.vesselName, refusal));
        }

        /// <summary>
        /// п. 8.5: the survey's science file — what is left of the subject ÷ science per MB — on the scanner's private drive, else
        /// another drive of the vessel with room; no room — the player is told (the biome's science comes by a repeat survey); no
        /// Kerbalism or not reached — KSP.log (the base and the veins stand). No state «the file waits for room» (МГ-К2).
        /// </summary>
        static void WriteFile(Vessel v, uint partFlightId, object subject, SurveySubject state, string biome)
        {
            double mb = SurveyFileRules.FileMB(state);
            if (subject == null || !(mb > 0))
                return;   // called only with something left (SurveyFileRules.AtEnd); an unread subject is logged by Unread
            string title = SurveyScience.Title(subject);
            string mbText = Homestead.UI.Core.NumberFormat.Number(mb, mb < 10 ? 1 : 0, Ru);
            switch (SurveyScience.Record(v, partFlightId, subject, mb))
            {
                case SurveyScience.Written.Private:
                case SurveyScience.Written.OtherDrive:
                    Debug.Log(Log + $"{v.vesselName}: science file of {v.mainBody.name} {title}: {mb:0.###} MB written");
                    Tell(v, Localizer.Format("#LOC_Homestead_Survey_FileWritten", v.vesselName, title, mbText));
                    break;
                case SurveyScience.Written.NoRoom:
                    Debug.LogWarning(Log + $"{v.vesselName}: science file of {v.mainBody.name} {title} ({mb:0.###} MB) — no room on the drives");
                    Tell(v, Localizer.Format("#LOC_Homestead_Survey_NoRoom", v.vesselName));
                    break;
                default:
                    Debug.LogError(Log + $"{v.vesselName}: science file of {v.mainBody.name} {title} not written (Kerbalism not reached, above)");
                    Tell(v, Localizer.Format("#LOC_Homestead_Survey_FileFailed", v.vesselName));
                    break;
            }
        }

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        // ------------------------------------------------------------------ the place

        /// <summary>The vessel now against the place the survey started at.</summary>
        internal static SurveyPlaceCheck PlaceOf(Vessel v, SurveyRecord r)
        {
            if (v == null || v.mainBody == null)
                return SurveyPlaceCheck.Moved;
            string orbitBiome = v.situation == Vessel.Situations.ORBITING ? Homestead_AbstractPartModule.GetVesselBiome(v) : null;
            bool onGround = v.situation == Vessel.Situations.LANDED || v.situation == Vessel.Situations.SPLASHED ||
                            v.situation == Vessel.Situations.PRELAUNCH;
            return SurveyRules.Check(r.Body, r.Orbit, r.Lat, r.Lon, v.mainBody.name, orbitBiome, onGround, v.latitude, v.longitude,
                v.mainBody.Radius, Homestead.Colonies.Core.OrbitBand.Unknown);
        }

        /// <summary>A new survey's place: where the vessel is now.</summary>
        internal static void TakePlace(Vessel v, SurveyRecord r)
        {
            r.Body = v.mainBody.name;
            r.Orbit = v.situation == Vessel.Situations.ORBITING;
            r.Lat = v.latitude;
            r.Lon = v.longitude;
        }

        // ------------------------------------------------------------------ the steps (п. 2, 3)

        /// <summary>What one step left to do after the record is written back.</summary>
        internal enum After
        {
            Nothing,
            /// <summary>The vessel left its place: tell the player (the record is cleared).</summary>
            Moved,
            /// <summary>All the time is counted, in the flight scene: <see cref="Finish"/> (the record is cleared).</summary>
            Finish,
        }

        static double Amount(IDictionary<string, double> available, string resource) =>
            available != null && available.TryGetValue(resource, out double x) ? x : 0;

        /// <summary>
        /// One Kerbalism step of a survey (a loaded vessel's or an unloaded one's): the place first (gone — the survey is broken
        /// off), then the step asked before is credited if the vessel's EC is above 0 now, then this step's EC is asked while the
        /// survey runs in place, its scanner works and its time is not all counted. <paramref name="working"/> — the module is
        /// not switched off (a broken scanner, Ships/ScienceFailures). The record is changed in place.
        /// </summary>
        internal static After Step(Vessel v, SurveyRecord r, BrigadeStep step, double totalS, double ecRate, bool working,
                                   IDictionary<string, double> available, List<KeyValuePair<string, double>> requests, double elapsed,
                                   out SurveyPlaceCheck place)
        {
            place = SurveyPlaceCheck.Here;
            if (r.State == SurveyState.Idle)
            {
                step.PendingS = 0;
                return After.Nothing;
            }
            place = PlaceOf(v, r);
            if (place == SurveyPlaceCheck.Moved)
            {
                r.Clear();
                step.PendingS = 0;
                step.Starved = false;
                return After.Moved;
            }
            step.LastStepUT = Planetarium.GetUniversalTime();
            if (elapsed > 0 && !double.IsInfinity(elapsed)) step.LastStepS = elapsed;
            bool ecOk = Amount(available, EC) > BrigadeEnergy.Empty;
            r.DoneS = SurveyRules.Advance(step, r.State, place, working, totalS, ecRate, r.DoneS, ecOk, elapsed, out bool ask);
            if (ask)
                requests.Add(new KeyValuePair<string, double>(EC, -ecRate));
            return EndIfDone(r, totalS, place, working);
        }

        /// <summary>Without Kerbalism, a loaded vessel, each physics frame: the frame's EC the stock way; its seconds are credited
        /// by the share the vessel gave.</summary>
        internal static After StockStep(Homestead_SurveyModule m, SurveyRecord r, BrigadeStep step, double totalS, bool working, double dt,
                                        out SurveyPlaceCheck place)
        {
            place = SurveyPlaceCheck.Here;
            if (r.State == SurveyState.Idle || !(dt > 0))
                return After.Nothing;
            place = PlaceOf(m.vessel, r);
            if (place == SurveyPlaceCheck.Moved)
            {
                r.Clear();
                step.Starved = false;
                return After.Moved;
            }
            step.LastStepUT = Planetarium.GetUniversalTime();
            step.LastStepS = dt;
            if (r.State == SurveyState.Running && place == SurveyPlaceCheck.Here && working && totalS > 0 && m.surveyEcRate > 0 &&
                !SurveyRules.Done(r.DoneS, totalS))
            {
                double need = m.surveyEcRate * dt;
                double got = m.part.RequestResource(EC, need);
                double share = need > 0 ? Math.Max(0, Math.Min(1, got / need)) : 0;
                step.Starved = share < BrigadeEnergy.FullShare;
                step.LackEc = step.Starved;
                if (share > 0)
                    r.DoneS = Math.Min(totalS, r.DoneS + dt * share);
            }
            return EndIfDone(r, totalS, place, working);
        }

        /// <summary>
        /// The end comes when SurveyRules.Finishes says so (running, in place, the scanner working, all the time counted) and the
        /// end can be checked here: the flight scene (the place's checks, the terrain of a new base) with the registry of depots.
        /// Otherwise the survey waits at 100 % — a bounce, an unchecked band, a scene without the registry would refuse it at the
        /// end and lose the whole survey.
        /// </summary>
        static After EndIfDone(SurveyRecord r, double totalS, SurveyPlaceCheck place, bool working)
        {
            if (SurveyRules.Finishes(r.State, place, working, r.DoneS, totalS) && HighLogic.LoadedSceneIsFlight)
            {
                var scenario = Scenario();
                if (scenario == null || scenario.Registry == null)
                    return After.Nothing;
                r.Clear();
                return After.Finish;
            }
            return After.Nothing;
        }

        /// <summary>Kerbalism stepped this survey lately (it steps the vessels it simulates — not one typed debris, say: then the
        /// survey never moves, and its window must not say «идёт»). The brigades' rule (Brigades.Stepped).</summary>
        internal static bool Stepped(BrigadeStep s, double now) =>
            s.LastStepUT >= 0 && now - s.LastStepUT <= Math.Max(StepStale, 3 * s.LastStepS);

        /// <summary>Game seconds without a step after which a survey is taken as not stepped (Kerbalism holds an unloaded
        /// vessel's background up to 120 s at a time).</summary>
        const double StepStale = 300;

        static bool IsActive(Vessel v) => v != null && FlightGlobals.ActiveVessel == v;

        /// <summary>
        /// A survey's news for the player: on the screen, and — for a vessel not in focus (its survey often ends while the
        /// player flies another under warp) — in the game's messages too, so a refusal or a break that wiped hours of work
        /// stays readable.
        /// </summary>
        static void Tell(Vessel v, string text, bool screen = true)
        {
            if (screen)
                Messenger.DisplayMessage(text);
            if (IsActive(v)) return;
            try
            {
                MessageSystem.Instance?.AddMessage(new MessageSystem.Message(Localizer.Format("#LOC_Homestead_Survey_Broker"), text,
                    MessageSystemButton.MessageButtonColor.ORANGE, MessageSystemButton.ButtonIcons.MESSAGE));
            }
            catch (Exception e)
            {
                Debug.LogError(Log + $"the message about {v?.vesselName} not put in the game's messages: {e}");
            }
        }

        /// <summary>The end, after the cleared record is written back (so an error can never give the result twice);
        /// <paramref name="partFlightId"/> — the scanner part (a loaded part's flightID, an unloaded one's snapshot's).</summary>
        internal static void Finish(Vessel v, uint partFlightId)
        {
            try
            {
                Complete(v, partFlightId);
            }
            catch (Exception e)
            {
                Debug.LogError(Log + $"{v?.vesselName}: the end of the survey failed — what it did may be in part: {e}");
                Tell(v, Localizer.Format("#LOC_Homestead_Survey_Error", v?.vesselName ?? "?"));
            }
        }

        internal static void TellMoved(Vessel v) =>
            Tell(v, Localizer.Format("#LOC_Homestead_Survey_Moved", v?.vesselName ?? "?"));

        // ------------------------------------------------------------------ the background (Kerbalism, unloaded vessels)

        /// <summary>The step asked by each unloaded surveyor part (its persistentId), not saved: a load loses at most the one
        /// step asked before it, as the brigades' — the list is dropped when another game is loaded (a quickload), or a step
        /// asked before the load would be credited after it.</summary>
        static readonly Dictionary<uint, BrigadeStep> BackgroundSteps = new Dictionary<uint, BrigadeStep>();
        static Game _stepsGame;

        internal static BrigadeStep BackgroundStep(uint partId)
        {
            if (!ReferenceEquals(HighLogic.CurrentGame, _stepsGame))
            {
                BackgroundSteps.Clear();
                _stepsGame = HighLogic.CurrentGame;
            }
            if (!BackgroundSteps.TryGetValue(partId, out var s))
                BackgroundSteps[partId] = s = new BrigadeStep();
            return s;
        }

        /// <summary>A part went loaded: its background step is no longer asked for (a later unload starts a new one).</summary>
        internal static void ForgetBackground(uint partId) => BackgroundSteps.Remove(partId);

        static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>Once a kind for each vessel: the place, the vessel, the exception's type and the method it came from (at
        /// most 50 lines a game run).</summary>
        internal static void LogOnce(string key, string vessel, Exception e)
        {
            if (Logged.Count < 50 && Logged.Add($"{key} {vessel} {e.GetType().Name} {e.TargetSite}"))
                Debug.LogError(Log + $"{key} of {vessel} failed (logged once a kind and vessel): {e}");
        }
    }
}
