using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Homestead.Finance.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>One kerbal of the crew roster as the finance module keeps it.</summary>
    public sealed class CrewRecord
    {
        public string Name;
        /// <summary>UT of the hire (as first seen by the module: the starting crew at the start of the game).</summary>
        public double HiredAt;
        /// <summary>UT of the retirement (ФН30), extended by flights.</summary>
        public double RetireAt;
        /// <summary>Long-flight bonus waiting for the next payday, funds.</summary>
        public double BonusDue;
        /// <summary>РД23: UT when Aevumin made the rest of the term ten times longer — once a kerbal; NaN — not yet.</summary>
        public double LengthenedAt = double.NaN;
    }

    /// <summary>
    /// Kerbals under the finance module (todo/finance-module-tz.md, Ф-7; rules_finance.txt ФН23, ФН30; moved from Bureaucracy
    /// 1.8.14 CrewManager, MIT, Finance/NOTICE.txt): every living crew kerbal gets a service term of RetireTermMin…Max years
    /// (whole years, as Bureaucracy) from the moment the module first sees it; a flight (FlightTracker's update on recovery)
    /// adds its long-flight bonus for the next payday and extends the term by RetireExtension × the flight time; a kerbal
    /// Available at the end of the term retires (stock status Dead, flight log archived — as Bureaucracy did); a kerbal lost
    /// (Dead or Missing) costs DeadKerbalRepPercent of the reputation through the stock AddReputation, once per disaster
    /// (Ф-К1: the kerbals of one vessel lost within LossWindowSeconds of game time).
    /// Morale, strikes, quitting and training of Bureaucracy are gone (ФН27). Owned and saved by FinanceScenario.
    /// FlightTracker is found by name at run time (as Homestead finds other mods): without it there are no bonuses and no
    /// extensions, with a warning in KSP.log.
    /// </summary>
    public sealed class CrewBook
    {
        public readonly Dictionary<string, CrewRecord> Records = new Dictionary<string, CrewRecord>();
        /// <summary>Long-flight bonuses of kerbals who settled into a node before the payday (Ф-18): earned, paid with the
        /// others; their record leaves the book (the node keeps the term, Colonies/Resident.cs).</summary>
        public double BonusLeft;
        readonly System.Random random = new System.Random();
        readonly HashSet<string> retiring = new HashSet<string>();
        /// <summary>Ф-К1: the game time of the last penalized loss on each vessel (Guid.Empty — kerbals whose vessel is not
        /// known). Not saved: a disaster that spans a save and a load is too rare to matter.</summary>
        readonly Dictionary<Guid, double> lossAt = new Dictionary<Guid, double>();

        /// <summary>Ф-К1 «одна беда — один штраф»: deaths on one vessel within this many seconds of game time are one disaster
        /// (a crash kills its crew within a few physics frames; a vessel destroyed on rails — at once); a later one is another.</summary>
        public const double LossWindowSeconds = 10;

        /// <summary>Ф-К1: a vessel that split off another one → that one and when. A crash breaks a ship up before its crew die (a
        /// dying part throws its children off as new vessels, Part.decouple, and their crew die there): a loss on a piece within
        /// the window counts with the ship it came from. Kept for the window only.</summary>
        readonly Dictionary<Guid, KeyValuePair<Guid, double>> splitFrom = new Dictionary<Guid, KeyValuePair<Guid, double>>();

        /// <summary>Ф-К1: the kerbals of a part about to die → the ship they die with and when. GameEvents.onPartWillDie comes
        /// before the dying part throws its children off and takes its crew off the vessel (Part.Die: decouple, disconnect —
        /// after that no crew list of the vessel holds them, and a kerbal of a part without an interior, or of a vessel that is
        /// not active, sits in no seat).</summary>
        readonly Dictionary<string, KeyValuePair<Guid, double>> dyingIn = new Dictionary<string, KeyValuePair<Guid, double>>();

        /// <summary>A part is about to die (a crash, overheating, an explosion): its crew die with its ship.</summary>
        public void OnPartWillDie(Part p)
        {
            if (p?.protoModuleCrew == null || p.protoModuleCrew.Count == 0 || p.vessel == null) return;
            double now = Planetarium.GetUniversalTime();
            var key = DisasterKey(p.vessel.id, now);
            foreach (var k in p.protoModuleCrew)
                if (k != null) dyingIn[k.name] = new KeyValuePair<Guid, double>(key, now);
        }

        /// <summary>A vessel split off another one (GameEvents.onPartDeCoupleNewVesselComplete: staging, a breakup).</summary>
        public void OnSplit(Vessel from, Vessel to)
        {
            if (from == null || to == null || from.id == to.id) return;
            double now = Planetarium.GetUniversalTime();
            if (splitFrom.Count > 256)
                foreach (var old in splitFrom.Where(x => !(now - x.Value.Value < LossWindowSeconds)).Select(x => x.Key).ToList())
                    splitFrom.Remove(old);
            splitFrom[to.id] = new KeyValuePair<Guid, double>(from.id, now);
        }

        /// <summary>The ship a loss on this vessel counts with: back along the splits made within the window.</summary>
        Guid DisasterKey(Guid vessel, double now)
        {
            for (int i = 0; i < 64 && vessel != Guid.Empty && splitFrom.TryGetValue(vessel, out var p)
                            && now - p.Value >= 0 && now - p.Value < LossWindowSeconds; i++)
                vessel = p.Key;
            return vessel;
        }

        static string VesselName(Guid id)
        {
            if (id == Guid.Empty) return "an unknown vessel";
            var v = FlightGlobals.FindVessel(id);
            return v != null ? $"«{v.vesselName}»" : $"vessel {id:N}";
        }

        static double YearSeconds => FlightGlobals.GetHomeBody()?.orbit?.period ?? 9203545;
        static double DaySeconds => FlightGlobals.GetHomeBody()?.solarDayLength ?? 21600;

        public void Save(ConfigNode node)
        {
            if (BonusLeft > 0) node.AddValue("bonusLeft", BonusLeft.ToString("R", CultureInfo.InvariantCulture));
            foreach (var r in Records.Values)
            {
                var n = node.AddNode("KERBAL");
                n.AddValue("name", r.Name);
                n.AddValue("hiredAt", r.HiredAt.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("retireAt", r.RetireAt.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("bonusDue", r.BonusDue.ToString("R", CultureInfo.InvariantCulture));
                if (!double.IsNaN(r.LengthenedAt)) n.AddValue("lengthenedAt", r.LengthenedAt.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        public void Load(ConfigNode node)
        {
            Records.Clear();
            BonusLeft = 0;
            if (node == null) return;
            BonusLeft = Math.Max(0, FinanceScenario.SavedNumber(node, "bonusLeft", 0));
            foreach (var n in node.GetNodes("KERBAL"))
            {
                string name = n.GetValue("name");
                if (string.IsNullOrEmpty(name)) continue;
                var r = new CrewRecord
                {
                    Name = name,
                    HiredAt = FinanceScenario.D(n, "hiredAt"),
                    RetireAt = FinanceScenario.SavedNumber(n, "retireAt", double.NaN),
                    BonusDue = Math.Max(0, FinanceScenario.SavedNumber(n, "bonusDue", 0)),
                    // a mark that does not read is still a mark (0): a second × 10 would be for good
                    LengthenedAt = n.HasValue("lengthenedAt") ? FinanceScenario.SavedNumber(n, "lengthenedAt", 0) : double.NaN,
                };
                if (double.IsNaN(r.RetireAt)) continue;   // no readable term: Sync gives the kerbal a new one (not «retire now»)
                Records[name] = r;
            }
        }

        /// <summary>Take in the living crew kerbals the book does not know (new hires, the starting crew) and forget the
        /// dead; cheap, called every few seconds.</summary>
        public void Sync(FinanceModel m, double now)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return;
            foreach (var k in roster.Crew)
            {
                bool gone = k.rosterStatus == ProtoCrewMember.RosterStatus.Dead || k.rosterStatus == ProtoCrewMember.RosterStatus.Missing;
                if (gone || Records.ContainsKey(k.name)) continue;
                Records[k.name] = new CrewRecord
                {
                    Name = k.name,
                    HiredAt = now,
                    RetireAt = now + CrewRules.TermYears(m, random.NextDouble()) * YearSeconds,
                };
            }
        }

        /// <summary>РД23 (И16): Aevumin works in this game — the rest of every kerbal's term becomes ten times longer, once a kerbal
        /// (the mark <see cref="CrewRecord.LengthenedAt"/>): those hired before at the first tick, a new hire at his first one. A
        /// term already over stays: its kerbal retires when he is free.</summary>
        public void LengthenTerms(double now)
        {
            int n = 0;
            foreach (var r in Records.Values)
            {
                if (!double.IsNaN(r.LengthenedAt) || !(r.RetireAt > now)) continue;
                r.RetireAt = Homestead.Aevumin.Core.AevuminMath.Tenfold(now, r.RetireAt);
                r.LengthenedAt = now;
                n++;
            }
            if (n > 0) Debug.Log($"[Homestead] finance: Aevumin — the rest of the term × {Homestead.Aevumin.Core.AevuminMath.TermFactor:0} of {n} kerbals");
        }

        public CrewRecord Get(string name) => name != null && Records.TryGetValue(name, out var r) ? r : null;

        /// <summary>Bonuses waiting for this payday, not taken (a forecast).</summary>
        public double BonusesDue => Math.Round(BonusLeft + Records.Values.Sum(r => r.BonusDue));

        /// <summary>Bonuses waiting for this payday; cleared (ФН2 step 2).</summary>
        public double TakeBonuses()
        {
            double sum = BonusLeft;
            BonusLeft = 0;
            foreach (var r in Records.Values)
            {
                sum += r.BonusDue;
                r.BonusDue = 0;
            }
            return Math.Round(sum);
        }

        /// <summary>A flight is over (FlightTracker updated the kerbal on recovery): bonus and a longer term.</summary>
        public void OnFlightRecorded(FinanceModel m, ProtoCrewMember kerbal, double flightSeconds)
        {
            var r = Get(kerbal?.name);
            if (r == null || !(flightSeconds > 0)) return;
            double bonus = CrewRules.LongFlightBonus(m, flightSeconds, YearSeconds, DaySeconds);
            double ext = CrewRules.TermExtension(m, flightSeconds);
            r.BonusDue += bonus;
            r.RetireAt += ext;
            Debug.Log($"[Homestead] finance: {kerbal.name} back after {flightSeconds / DaySeconds:F1} days: bonus {bonus:F0}, term +{ext / DaySeconds:F1} days");
        }

        /// <summary>Kerbals Available at the end of their term retire (ФН30).</summary>
        public void RetireDue(double now)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return;
            foreach (var k in roster.Crew.ToList())
            {
                var r = Get(k.name);
                if (r == null || k.rosterStatus != ProtoCrewMember.RosterStatus.Available || r.RetireAt > now) continue;
                retiring.Add(k.name);
                // Before the status: the game reports the new status «dead» as a death, and the log must know it is this.
                var gone = k;
                Diagnostics.CareerEvents.Fire("retire", () => Diagnostics.CareerEvents.F("kerbal", gone.name, "trait", gone.trait,
                    "level", gone.experienceLevel));
                try
                {
                    k.ArchiveFlightLog();
                    k.rosterStatus = ProtoCrewMember.RosterStatus.Dead;
                }
                finally
                {
                    retiring.Remove(k.name);
                }
                Records.Remove(k.name);
                Autopause.Autopauses.Event(Autopause.Core.AutopauseKind.Retired, Localizer.Format("#LOC_Homestead_Finance_Retired", k.displayName));
                Debug.Log($"[Homestead] finance: {k.name} retired");
                Routes.RouteCrew.Retired(k);   // of a route's crew: a new 0★ in his place (Б13)
            }
        }

        /// <summary>The earliest retirement date of a kerbal at the Space Center (only they retire, <see cref="RetireDue"/>),
        /// UT; +infinity when none.</summary>
        public double NextRetireAt()
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            double next = double.PositiveInfinity;
            if (roster == null) return next;
            foreach (var k in roster.Crew)
            {
                if (k.rosterStatus != ProtoCrewMember.RosterStatus.Available) continue;
                var r = Get(k.name);
                if (r != null && r.RetireAt < next) next = r.RetireAt;
            }
            return next;
        }

        /// <summary>ФН23: a kerbal lost — the penalty once per disaster (Ф-К1: the kerbals of one vessel lost within
        /// <see cref="LossWindowSeconds"/>; a later loss on the same vessel is a new disaster); a retirement is not a loss, nor is
        /// a kerbal settled into a node (Poof lets the crew «die» before it erases them: ФН23 «уход кербала в ноду смертью не
        /// считается»).</summary>
        public void OnStatusChanged(FinanceModel m, ProtoCrewMember k, ProtoCrewMember.RosterStatus from, ProtoCrewMember.RosterStatus to)
        {
            // Ф31 Б: crew and tourists (ФН23 as Bureaucracy had it); not the unowned of a rescue contract, not an applicant.
            if (k == null || (k.type != ProtoCrewMember.KerbalType.Crew && k.type != ProtoCrewMember.KerbalType.Tourist)
                || retiring.Contains(k.name)) return;
            if (to != ProtoCrewMember.RosterStatus.Dead && to != ProtoCrewMember.RosterStatus.Missing) return;
            if (from == ProtoCrewMember.RosterStatus.Dead || from == ProtoCrewMember.RosterStatus.Missing) return;
            if (Poof.Settling)
            {
                Settle(k.name);
                return;
            }
            Records.Remove(k.name);
            double now = Planetarium.GetUniversalTime();
            Guid vessel = dyingIn.TryGetValue(k.name, out var dying) && now - dying.Value >= 0 && now - dying.Value < LossWindowSeconds
                ? dying.Key
                : DisasterKey(VesselOf(k), now);
            dyingIn.Remove(k.name);
            if (lossAt.TryGetValue(vessel, out double at) && now - at >= 0 && now - at < LossWindowSeconds)
            {
                Debug.Log($"[Homestead] finance: {k.name} lost in the same disaster as the loss {now - at:F1} s ago on {VesselName(vessel)} — no second penalty (Ф-К1)");
                return;
            }
            lossAt[vessel] = now;
            if (Reputation.Instance == null) return;
            double penalty = CrewRules.DeathPenalty(m, Reputation.CurrentRep);
            if (penalty <= 0) return;
            Reputation.Instance.AddReputation((float)-penalty, TransactionReasons.VesselLoss);
            Debug.Log($"[Homestead] finance: {k.name} lost on {VesselName(vessel)}: reputation −{penalty:F2} (ФН23)");
        }

        /// <summary>The vessel the kerbal was lost with, when no part died with it (<see cref="OnPartWillDie"/> covers crashes):
        /// its seat's vessel; else the vessel whose crew lists it (a vessel destroyed on rails; the saved list may be older than
        /// the vessel); Guid.Empty when none does (Kerbalism takes a kerbal it kills off the vessel first; EVA lost on rails):
        /// such losses within the window count as one too — the price is that two such deaths on different vessels within the
        /// window cost one penalty.</summary>
        static Guid VesselOf(ProtoCrewMember k)
        {
            var seated = k.seat != null ? k.seat.vessel : null;
            if (seated != null) return seated.id;
            var vessels = FlightGlobals.Vessels;
            if (vessels != null)
                foreach (var v in vessels)
                    try
                    {
                        if (v != null && v.GetVesselCrew().Contains(k)) return v.id;
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Homestead] finance: the crew of {v?.vesselName} not read looking for lost {k.name}: {e}");
                    }
            var proto = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (proto != null)
                foreach (var pv in proto)
                    try
                    {
                        if (pv != null && pv.GetVesselCrew().Contains(k)) return pv.vesselID;
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Homestead] finance: the crew of saved {pv?.vesselName} not read looking for lost {k.name}: {e}");
                    }
            return Guid.Empty;
        }

        /// <summary>A kerbal settled into a node (Ф-18; ФН23 «уход кербала в ноду смертью не считается»): the record leaves the
        /// book — the node keeps the term (Colonies/Residents.Capture read it before Poof), and a name the game may give a new
        /// hire must not inherit it; a bonus already earned is paid at the payday. Called by the status change during Poof and
        /// by Residents.Settle after it (the module may be off then); a second call finds nothing.</summary>
        public void Settle(string name)
        {
            var settled = Get(name);
            if (settled == null) return;
            if (settled.BonusDue > 0) BonusLeft += settled.BonusDue;
            Records.Remove(name);
            Debug.Log($"[Homestead] finance: {name} settled into a node — not a loss (ФН23)" +
                      (settled.BonusDue > 0 ? $"; bonus {settled.BonusDue:F0} still paid at the payday" : ""));
        }

        // ------------------------------------------------------------------ FlightTracker by reflection

        static bool trackerTried;
        static object trackerEvent;
        static MethodInfo launchTime;
        static PropertyInfo trackerInstance;

        /// <summary>Subscribe <paramref name="handler"/> to FlightTracker's update (on recovery); false without FlightTracker.</summary>
        public static bool HookFlightTracker(EventData<ProtoCrewMember>.OnEvent handler, bool add)
        {
            FindTracker();
            if (!(trackerEvent is EventData<ProtoCrewMember> ev)) return false;
            if (add) ev.Add(handler);
            else ev.Remove(handler);
            return true;
        }

        /// <summary>FlightTracker's API (its update event, its instance, its launch times), looked up once.</summary>
        static void FindTracker()
        {
            if (!trackerTried)
            {
                trackerTried = true;
                try
                {
                    Type api = null;
                    AssemblyLoader.loadedAssemblies.TypeOperation(t =>
                    {
                        if (t.Name == "FlightTrackerApi") api = t;
                    });
                    trackerEvent = api?.GetField("OnFlightTrackerUpdated", BindingFlags.Static | BindingFlags.Public)?.GetValue(null);
                    trackerInstance = api?.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public);
                    var instanceField = trackerInstance == null ? api?.GetField("Instance", BindingFlags.Static | BindingFlags.Public) : null;
                    if (instanceField != null) instanceGetter = () => instanceField.GetValue(null);
                    else if (trackerInstance != null) instanceGetter = () => trackerInstance.GetValue(null, null);
                    launchTime = api?.GetMethod("GetLaunchTime", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
                    if (!(trackerEvent is EventData<ProtoCrewMember>) || launchTime == null || instanceGetter == null)
                        Debug.LogWarning("[Homestead] finance: FlightTracker API not found — no long-flight bonuses and no term extensions");
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] finance: FlightTracker not reachable ({e.Message}) — no long-flight bonuses and no term extensions");
                }
            }
        }

        static Func<object> instanceGetter;

        /// <summary>FlightTracker's launch time of the kerbal's last flight; 0 when FlightTracker never saw the kerbal
        /// launch (its TryGetValue default), NaN when FlightTracker cannot be read.</summary>
        public static double LaunchTime(string name)
        {
            try
            {
                var inst = instanceGetter?.Invoke();
                if (inst == null || launchTime == null) return double.NaN;
                return System.Convert.ToDouble(launchTime.Invoke(inst, new object[] { name }), CultureInfo.InvariantCulture);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] finance: FlightTracker launch time of {name} not read: {e.Message}");
                return double.NaN;
            }
        }

        // FlightTracker keeps a kerbal's flights in its internal KerbalTracker (ksp_decompile/FT): Flights, KerbalFlightTime and
        // LaunchTime by name; its API only reads the launch time. Closing and starting a flight outside a recovery (a kerbal
        // going on assignment with a route's ship and back, ECONOMY.md Б8, RB-13 а, Н3) writes them as its recovery does.
        static bool kerbalTrackerTried;
        static FieldInfo kerbalTrackerInstance, ktFlights, ktFlightTime, ktLaunchTime;

        static object KerbalTracker()
        {
            if (!kerbalTrackerTried)
            {
                kerbalTrackerTried = true;
                try
                {
                    Type kt = null;
                    AssemblyLoader.loadedAssemblies.TypeOperation(t =>
                    {
                        if (t.Name == "KerbalTracker" && t.Assembly.GetName().Name == "FlightTracker") kt = t;
                    });
                    const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic;
                    kerbalTrackerInstance = kt?.GetField("Instance", BindingFlags.Static | any);
                    ktFlights = kt?.GetField("Flights", BindingFlags.Instance | any);
                    ktFlightTime = kt?.GetField("KerbalFlightTime", BindingFlags.Instance | any);
                    ktLaunchTime = kt?.GetField("LaunchTime", BindingFlags.Instance | any);
                    if (kt != null && (kerbalTrackerInstance == null || ktFlights?.FieldType != typeof(Dictionary<string, int>)
                        || ktFlightTime?.FieldType != typeof(Dictionary<string, double>) || ktLaunchTime?.FieldType != typeof(Dictionary<string, double>)))
                    {
                        kerbalTrackerInstance = null;
                        Debug.LogError("[Homestead] finance: FlightTracker's KerbalTracker is not as expected — a route's crew gets no flight " +
                                         "closed or started (no bonus for the flight before the route, the route's time may count as a flight)");
                    }
                }
                catch (Exception e)
                {
                    kerbalTrackerInstance = null;
                    Debug.LogWarning($"[Homestead] finance: FlightTracker's KerbalTracker not reachable ({e.Message}) — a route's crew gets no flight closed or started");
                }
            }
            try
            {
                return kerbalTrackerInstance?.GetValue(null);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] finance: FlightTracker's KerbalTracker not read: {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// Closes the kerbal's flight as a recovery does (RB-13 а: a kerbal going on assignment after a real flight): FlightTracker
        /// counts it (a flight more, its time logged) and fires its update — the finance module pays the long-flight bonus and
        /// extends the term from the launch time — then a new flight starts now (Б8: the route's time is no flight). No launch time
        /// (FlightTracker never saw the kerbal launch) — only the start. False — FlightTracker not there or not as expected.
        /// </summary>
        public static bool CloseFlight(ProtoCrewMember kerbal)
        {
            var kt = KerbalTracker();
            if (kt == null || kerbal == null) return false;
            try
            {
                double now = Planetarium.GetUniversalTime();
                var launch = (Dictionary<string, double>)ktLaunchTime.GetValue(kt);
                if (launch.TryGetValue(kerbal.name, out double started) && started > 0 && started < now)
                {
                    var flights = (Dictionary<string, int>)ktFlights.GetValue(kt);
                    var time = (Dictionary<string, double>)ktFlightTime.GetValue(kt);
                    flights.TryGetValue(kerbal.name, out int n);
                    flights[kerbal.name] = n + 1;
                    time.TryGetValue(kerbal.name, out double logged);
                    time[kerbal.name] = logged + (now - started);
                    Debug.Log($"[Homestead] finance: {kerbal.name}: flight closed after {(now - started) / DaySeconds:F1} days (goes on assignment)");
                    FindTracker();
                    if (trackerEvent is EventData<ProtoCrewMember> ev)
                        ev.Fire(kerbal);   // the bonus and the term (FinanceScenario.OnFlightTracker) read the launch time: before the start
                }
                return StartFlight(kerbal.name);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: closing the flight of {kerbal.name} failed: {e}");
                return false;
            }
        }

        /// <summary>A new flight of the kerbal starts now (Б8, Н3: FlightTracker's launch time; without it «close the flight» would
        /// count the whole time since the last launch). A kerbal FlightTracker does not know yet (a new hire, a rescued kerbal) gets
        /// its empty entries too, as its rollout does: it saves the launch time only of kerbals in its table of flights. False —
        /// FlightTracker not there or not as expected.</summary>
        public static bool StartFlight(string name)
        {
            var kt = KerbalTracker();
            if (kt == null || string.IsNullOrEmpty(name)) return false;
            try
            {
                ((Dictionary<string, double>)ktLaunchTime.GetValue(kt))[name] = Planetarium.GetUniversalTime();
                var flights = (Dictionary<string, int>)ktFlights.GetValue(kt);
                if (!flights.ContainsKey(name)) flights[name] = 0;
                var time = (Dictionary<string, double>)ktFlightTime.GetValue(kt);
                if (!time.ContainsKey(name)) time[name] = 0;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: starting a flight of {name} failed: {e}");
                return false;
            }
        }
    }
}
