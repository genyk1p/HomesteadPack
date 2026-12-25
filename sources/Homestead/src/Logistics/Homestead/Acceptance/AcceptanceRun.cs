using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Acceptance.Core;
using UnityEngine;

namespace Homestead.Acceptance
{
    /// <summary>
    /// The measurement of the active ship for a node (todo/accept-tz.md, Д8-1): ПМ1 — a trial of an hour, ten minutes of warm-up and
    /// a counted day, on rails, up to ×1000. The mod puts the tanks at a low level, pours in what the station's processes take, and
    /// gives every tank back at the end, however it ends.
    ///
    /// A step is Kerbalism's own (a postfix on its resource step, <see cref="Stepped"/>): its brokers and the tanks are of one
    /// moment. Off rails nothing is swapped: the tanks are swapped in the first step with the ship packed, and the moment the
    /// time warp leaves the rails — inside the game's event, before the ship is unpacked — they are put back
    /// (<see cref="OnWarp"/>). What other mods may do meanwhile is looked at before anything is poured in (<see cref="Check"/>).
    ///
    /// To the rails the mod goes by the lowest rate and raises it once the ship is packed: a rate set at once from ×1 runs a step
    /// of 20 s with the physics on, which breaks the orbit (seen in the game 2026-12-18: 120 × 120 km became 196 × 44).
    /// </summary>
    internal static partial class AcceptanceRun
    {
        const string LockId = "HomesteadAcceptance";
        /// <summary>Real seconds to get on rails; between the tries to bring the rate back to the mod's.</summary>
        const float RailsWait = 10, RateEvery = 3;
        const string Energy = "ElectricCharge", Heat = "WasteHeat";

        /// <summary>One resource of the ship: its ledger and the live open tanks behind it.</summary>
        sealed class LiveResource
        {
            public ResourceLedger Ledger;
            public readonly List<PartResource> Open = new List<PartResource>();
            public double[] Levels, Rooms;
            /// <summary>Of each open tank: the share that goes by itself, a second (<see cref="KspieSide.Fades"/>).</summary>
            public readonly List<double> Fades = new List<double>();

            public double Faded(double seconds)
            {
                double sum = 0;
                for (int i = 0; i < Open.Count; i++) sum += Fades[i] * Open[i].amount * seconds;
                return sum;
            }

            public double Now()
            {
                double sum = 0;
                for (int i = 0; i < Open.Count; i++) sum += Open[i].amount;
                return sum;
            }
        }

        struct Valve
        {
            public PartResource Tank;
            public bool Open;
            /// <summary>Closed for good: it must hold <see cref="Level"/>. The arrow of a KSPIE battery's tank stops nothing (<see cref="LiveResource.Fades"/>): it is
            /// watched as an open one.</summary>
            public bool Closed;
            public double Level;
        }

        /// <summary>The ship as it was when the measurement began (ПМ16).</summary>
        sealed class ShipState
        {
            public Vessel Vessel;
            public CelestialBody Body;
            public HashSet<uint> Parts;
            public HashSet<string> Crew;
            public bool Landed;
            public double Period, Ecc, Inc, Lat, Lon, Alt;
            public List<ModuleEngines> Engines;
            public List<ReactorAboard> Reactors;
            public List<Part> AllParts;
            public Dictionary<string, double> DoseLimits;
            /// <summary>A gas scoop was on when the measurement began.</summary>
            public bool Scoop;
        }

        internal struct CrewSupply
        {
            public string Resource;
            public double Have, Need;
        }

        static Measurement m;
        static ShipState ship;
        static readonly Dictionary<ResourceLedger, LiveResource> live = new Dictionary<ResourceLedger, LiveResource>();
        static readonly List<Valve> valves = new List<Valve>();
        static int rate;              // the time warp index of this measurement
        static bool settingRate;
        /// <summary>The ship's tanks are at the measurement's levels: from the moment they are put so until they are given back.</summary>
        static bool swapped;
        static float startedReal, rateTried;
        static double startedUT, steppedUT;
        /// <summary>The watch for Kerbalism's steps (<see cref="Frame"/>): so many physics steps of the game without one of them.</summary>
        const int SilentSteps = 100;
        /// <summary>The words of the message of Kerbalism that stops the time warp now (<see cref="KeepsWarp"/>).</summary>
        static string stopper;
        static int stopperFrame;
        static Guid lastShip;

        // ---- the joining (Д8-2 … Д8-4)
        /// <summary>The ship for its node; the power the player declared, kW (0 — none); only a trial: no booking, no «Принять».</summary>
        static ShipFacts facts;
        static int declaredKW;
        static bool trial;
        static PowerLoad load;
        /// <summary>What the measurement holds in the node (ПМ6).</summary>
        static readonly Dictionary<string, int> booked = new Dictionary<string, int>(StringComparer.Ordinal);
        static string bookedBody, bookedBiome;
        /// <summary>The processes the ship ran since the measurement began (ПМ13).</summary>
        static readonly HashSet<string> processes = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The resources the game's own drills dug (how much they do not tell), and KSPIE's count of this step.</summary>
        static readonly HashSet<string> stockDrills = new HashSet<string>(StringComparer.Ordinal);
        static Dictionary<string, double> minedNow = new Dictionary<string, double>();
        /// <summary>The booking follows the measured flows this often, game seconds.</summary>
        const double BookEvery = 600;
        static double bookedAt;

        internal static bool Trial => trial;
        internal static ShipFacts Facts => facts;
        internal static int DeclaredKW => declaredKW;
        internal static PowerLoad Load => load;
        internal static IDictionary<string, int> Booked => booked;
        internal static string BookedBody => bookedBody;
        internal static string BookedBiome => bookedBiome;

        /// <summary>What the measurement holds of <paramref name="resource"/> at a node (the debt's valve names its holders).</summary>
        internal static int HeldAt(string body, string biome, string resource) =>
            body == bookedBody && biome == bookedBiome && booked.TryGetValue(resource, out int n) ? n : 0;

        /// <summary>A measurement is going (the ship goes on rails, or is on them with its tanks swapped).</summary>
        internal static bool Measuring => m != null && m.Phase != MeasurePhase.Result;
        /// <summary>The tanks of the ship are swapped now: a save made now carries the way back.</summary>
        internal static bool Swapped => swapped;
        internal static Measurement Current => m;
        internal static Vessel Ship => ship?.Vessel;
        static string lastEnd;
        /// <summary>How the last measurement of <paramref name="v"/> ended without a result, for the window; null — it did not.</summary>
        internal static string LastEnd(Vessel v)
        {
            if (lastEnd != null && Planetarium.GetUniversalTime() < lastEndUT) lastEnd = null;   // a save from before it was loaded
            return v != null && v.id == lastShip ? lastEnd : null;
        }
        static double lastEndUT;
        internal static int RateIndex => rate;

        internal static string L(string key, params object[] args) => Loc.T("#LOC_Homestead_Accept_" + key, args);

        /// <summary>Why ships are not accepted in this game at all; null — they are.</summary>
        internal static string Unavailable()
        {
            if (!Bases.BasesOptions.AcceptanceOn) return L("Off");
            if (KerbalismSide.Missing != null) return L("NoKerbalism");
            if (AcceptanceConfig.Missing != null) return L("NoConfig");
            return null;
        }

        static int ResourceId(string name) => PartResourceLibrary.Instance.GetDefinition(name)?.id ?? name.GetHashCode();

        static double Total(Vessel v, string resource, out double room)
        {
            v.GetConnectedResourceTotals(ResourceId(resource), out double now, out room);
            return now;
        }

        /// <summary>Game seconds of a whole measurement.</summary>
        internal static double Length => AcceptanceConfig.Numbers.TotalSeconds(KSPUtil.dateTimeFormatter.Day);

        // ------------------------------------------------------------------ the start

        /// <summary>What keeps <paramref name="v"/> from being measured now (ПМ16, ПМ17, Br2-1, Br2-2), for the player; empty — nothing.</summary>
        internal static List<string> Refusals(Vessel v)
        {
            var why = new List<string>();
            string no = Unavailable();
            if (no != null)
            {
                why.Add(no);
                return why;
            }
            if (Measuring)
            {
                why.Add(L("Going"));
                return why;
            }
            if (v == null || v.state == Vessel.State.DEAD || !v.isActiveVessel || !v.loaded || v.isEVA || v.vesselType == VesselType.Flag || v.vesselType == VesselType.SpaceObject)
            {
                why.Add(L("NoShip"));
                return why;
            }
            if (TimeWarp.CurrentRateIndex != 0) why.Add(L("StopWarp"));
            if (FlightInputHandler.state.mainThrottle > 0) why.Add(L("Throttle"));
            var engine = v.FindPartModulesImplementing<ModuleEngines>().FirstOrDefault(Pushes);
            if (engine != null) why.Add(L("EngineOn", engine.part.partInfo?.title));
            // ГМ26: what a fuel port pours would count as the station's own output
            if (Ports.PortFills.Of(v) != null) why.Add(KSP.Localization.Localizer.Format("#LOC_Homestead_Port_StopIt"));
            if (v.GetCrewCount() > 0)
            {
                foreach (var s in CrewSupplies(v, Length))
                    if (s.Have < s.Need) why.Add(L("CrewShort", Title(s.Resource), Amount(s.Have), Amount(s.Need)));
                var hurt = KerbalismSide.OverDose(v, KerbalismSide.DoseLimits(v), Length, out double dose, out double limit);
                if (hurt != null) why.Add(L("DoseAhead", hurt.displayName.LocalizeRemoveGender(), Amount(dose), Amount(limit)));
                if (KerbalismSide.Storm(v, true)) why.Add(L("StormNow"));
            }
            return why;
        }

        /// <summary>ПМ8 е: what the crew with its life support will take of every resource in <paramref name="seconds"/>, with the
        /// margin, against what is aboard.</summary>
        internal static List<CrewSupply> CrewSupplies(Vessel v, double seconds)
        {
            var list = new List<CrewSupply>();
            foreach (var name in v.parts.SelectMany(p => p.Resources.Cast<PartResource>()).Select(r => r.resourceName).Distinct())
            {
                if (name == Energy || name.StartsWith("_") || AcceptanceConfig.IsBus(name)) continue;
                var brokers = KerbalismSide.Brokers(v, name);
                if (!Brokers.CrewLivesBy(brokers)) continue;
                double taken = -AcceptanceConfig.Crew.CrewAverageRate(brokers);
                if (taken <= 1e-12) continue;   // the recycler gives back more than the crew takes
                list.Add(new CrewSupply { Resource = name, Have = Total(v, name, out _), Need = taken * seconds * AcceptNumbers.Margin });
            }
            return list;
        }

        /// <summary>An engine that would push on rails (KSPIE's ModuleEnginesWarp keeps the flow of ×1, ПМ-Ф16), or pushes now.</summary>
        static bool Pushes(ModuleEngines e) =>
            e != null && e.getIgnitionState && (e.currentThrottle > 0 || e.requestedMassFlow > 0 || e.finalThrust > 0);

        /// <summary>The game's alarm that will stop the time warp before a measurement begun now is over (Cr2-11; Homestead's own
        /// autopauses wait for its end, Autopauses). Its title and how soon; null — none.</summary>
        internal static string AlarmAhead(out double inSeconds)
        {
            inSeconds = 0;
            double now = Planetarium.GetUniversalTime();
            var alarm = AlarmClockScenario.GetNextAlarm(now);
            if (alarm == null || alarm.ut - now > Length) return null;
            inSeconds = alarm.ut - now;
            return string.IsNullOrEmpty(alarm.title) ? "?" : alarm.title;
        }

        /// <summary>ПМ10, ПМ-Ф15: the time warp of a measurement of <paramref name="v"/>: by what it draws from its batteries through
        /// Kerbalism over what it gives there, seen in the last step, and <paramref name="extraLoad"/> more, units a second.</summary>
        internal static int RateFor(Vessel v, double extraLoad = 0)
        {
            double net = extraLoad;
            foreach (var b in KerbalismSide.Brokers(v, Energy))
                if (b.Key[1] != "Others") net -= b.Value;
            Total(v, Energy, out double room);
            return AcceptanceConfig.Numbers.WarpIndex(TimeWarp.fetch.warpRates, net, room, Time.fixedDeltaTime / Math.Max(1, TimeWarp.CurrentRate));
        }

        /// <summary>ПМ4: what the reactors lack to last the measurement at <paramref name="kW"/>, each by the share of its power.</summary>
        internal static List<string> FuelRefusals(ShipFacts f, int kW)
        {
            var why = new List<string>();
            if (f?.Power == null || f.Running.Count == 0) return why;
            foreach (var r in f.Running)
                foreach (var n in KspieSide.FuelNeeds(r, kW / 1000.0 / f.Running.Count, Length))
                    if (n.Have < n.Need) why.Add(L("FuelShort", r.Part.partInfo?.title, Title(n.Resource), Amount(n.Have), Amount(n.Need)));
            return why;
        }

        /// <summary>The plan of the ship by what it ran and gave in the phase (<paramref name="flows"/> null — its power alone).</summary>
        static JoinPlan PlanOf(ShipFacts f, int kW, Dictionary<string, double> flows, List<string> without)
        {
            if (flows == null) return JoinRules.Plan(f.DryT, f.DryCost, f.Power, kW, null, null, null, Waste.WasteSites.IsWaste);
            var recipes = JoinRules.Choose(processes.OrderBy(p => p, StringComparer.Ordinal), AcceptanceConfig.Processes, f.Body, flows, Trials.FieldTrials.IsRecipeOpen, without);
            // СГ13: the scoop by the gas it collects
            var scoop = f.Scoop;
            if (scoop != null && scoop.GasT > 0)
                for (int i = 0; i < recipes.Count; i++)
                    if (recipes[i].Recipe.Key == AcceptanceConfig.ScoopAt(f.Body)?.Key) recipes[i] = JoinRules.ScoopOf(recipes[i].Recipe, scoop.GasT, scoop.Eats);
            var mines = JoinRules.Mine(MinedSteps(flows, recipes, without, out var eaten), eaten, AcceptanceConfig.Processes[KspieSide.Harvest], f.Body, Trials.FieldTrials.IsRecipeOpen, without);
            return JoinRules.Plan(f.DryT, f.DryCost, f.Power, kW, recipes, mines, flows, Waste.WasteSites.IsWaste, m.DrawnKW);
        }

        /// <summary>Steps a day the drills dug, by the resources of the model: a gas (Nitrogen, Ammonia) as its liquid, by mass. A stock
        /// drill does not tell how much: what is left of it after the processes aboard. <paramref name="eaten"/> — these of which the
        /// processes aboard took. What the model has no vein of (Alumina) is dug as Minerals, by what the processes ate of it (В-acc-6); one the
        /// model says nothing of goes to <paramref name="without"/> when they live by it: the node has no vein to charge for it.</summary>
        static Dictionary<string, double> MinedSteps(Dictionary<string, double> flows, List<JoinRules.Running> recipes, List<string> without, out HashSet<string> eaten)
        {
            var mined = new Dictionary<string, double>(StringComparer.Ordinal);
            eaten = new HashSet<string>(StringComparer.Ordinal);
            foreach (var l in m.Ledgers.Values)
            {
                double units = m.MinedPerDay(l);
                if (units <= 0) continue;
                bool ate = m.PerDay(l) < units * 0.98;   // less is left than was dug
                string name = Colonies.Units.Table.TryGet(l.Name, out _) ? l.Name : "Lqd" + l.Name;
                var gas = PartResourceLibrary.Instance.GetDefinition(l.Name);
                if (gas == null || !Colonies.Units.Table.TryGet(name, out var step))
                {
                    if (!ate) continue;
                    double? vein = gas == null ? null : JoinRules.MineralsFor(AcceptanceConfig.Raws, l.Name, units * gas.density, m.PerDay(l) * gas.density, recipes);
                    if (vein == null || !Colonies.Units.Table.TryGet(RawVein.Vein, out var minerals)) without?.Add(l.Name);
                    else
                    {
                        mined.TryGetValue(RawVein.Vein, out double before);
                        mined[RawVein.Vein] = before + vein.Value * 1000 / minerals.StepKg;
                        eaten.Add(RawVein.Vein);
                    }
                    continue;
                }
                if (ate) eaten.Add(name);
                mined.TryGetValue(name, out double was);
                mined[name] = was + (name == l.Name ? units / step.StepOfUnit : units * gas.density * 1000 / step.StepKg);
            }
            foreach (var r in stockDrills)
                if (flows.TryGetValue(r, out double left) && left > 0 && !mined.ContainsKey(r)) mined[r] = left;
            return mined;
        }

        /// <summary>The plan before the measurement: the declared power station alone; a ship with a gas scoop — what the measure of its mass would give too (СГ12), so
        /// that the energy of the node and the money are asked before the time is spent.</summary>
        internal static JoinPlan PlanBefore(ShipFacts f, int kW)
        {
            var scoop = ScoopOf(f);
            return scoop != null ? JoinRules.ScoopOption(f.DryT, f.DryCost, f.Power, kW, scoop, f.Scoop.GasT, Waste.WasteSites.IsWaste, f.Scoop.Tanks.Contains) : PlanOf(f, kW, null, null);
        }

        /// <summary>The measure for the ship's gas scoop (СГ11), when it is on and may be taken here; null — none.</summary>
        internal static AnalogRecipe ScoopOf(ShipFacts f) =>
            f?.Scoop != null && f.Scoop.Keeping && f.Scoop.GasT > 0 ? AcceptanceConfig.ScoopAt(f.Body) : null;

        /// <summary>A gas of the scoop being measured, by the game's name.</summary>
        internal static bool IsScoopGas(string resource) =>
            ship != null && ship.Scoop && ScoopOf(facts) is AnalogRecipe scoop && scoop.Out.ContainsKey(AcceptanceConfig.AliasOf(resource) ?? resource);

        /// <summary>The plan by the measurement so far; <paramref name="without"/> — its processes of no recipe.</summary>
        internal static JoinPlan PlanNow(List<string> without = null)
        {
            var flows = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var l in m.Ledgers.Values)
            {
                if (l.Energy || !l.Swapped && !l.Fuel || !InSteps(l.Name, m.PerDay(l), out string name, out double steps)) continue;
                if (Math.Abs(steps) < 1e-3) continue;
                flows.TryGetValue(name, out double was);   // a gas and the same as a liquid (ALIAS)
                flows[name] = was + steps;
            }
            return PlanOf(facts, declaredKW, flows, without);
        }

        /// <summary>Units of a resource of the game as steps of the node's: its own, or the one it is there under another name (ALIAS, by mass). False — the node has none.</summary>
        internal static bool InSteps(string resource, double units, out string name, out double steps)
        {
            name = resource;
            steps = 0;
            if (Colonies.Units.Table.TryGet(resource, out var own))
            {
                steps = units / own.StepOfUnit;
                return true;
            }
            name = AcceptanceConfig.AliasOf(resource);
            if (name == null || !Colonies.Units.Table.TryGet(name, out var other)) return false;
            steps = JoinRules.StepsByMass(units, PartResourceLibrary.Instance.GetDefinition(resource)?.density ?? 0, other.StepKg);
            return true;
        }

        static bool OfNode(string resource) => Colonies.Units.Table.TryGet(resource, out _) || AcceptanceConfig.AliasOf(resource) != null;

        /// <summary>ПМ6: the node holds what the ship takes by the measurement so far — more when the pace grows; null — held.</summary>
        static string BookNow() => trial || facts.Depot == null ? null : ShipJoining.Book(facts.Depot, ShipJoining.Needs(facts, PlanNow()), booked);

        /// <summary>«Начать»: the ship goes on rails. <paramref name="asTrial"/> — only to see what it can: no node is asked, nothing is
        /// held, it cannot be accepted after. <paramref name="kW"/> — the power declared (ПМ12). Null — going; else why not.</summary>
        internal static string Begin(Vessel v, bool asTrial, int kW)
        {
            var why = Refusals(v);
            if (why.Count > 0) return string.Join("\n", why.ToArray());
            var f = ShipFacts.Of(v);
            kW = Math.Max(0, Math.Min(kW, f.MaxKW));
            why.AddRange(FuelRefusals(f, kW));
            if (!asTrial) why.AddRange(JoinRefusals(f, kW));
            if (why.Count > 0) return string.Join("\n", why.ToArray());
            AcceptanceConfig.CheckProfile();
            lastEnd = stopper = null;
            facts = f;
            declaredKW = kW;
            trial = asTrial;
            processes.Clear();
            stockDrills.Clear();
            if (booked.Count > 0) ShipJoining.Release(bookedBody, bookedBiome, booked);   // never left: an error on the way to a measurement
            bookedAt = 0;
            bookedBody = f.Body;
            bookedBiome = f.Biome;
            rate = RateFor(v);
            ship = Record(v);
            m = new Measurement(AcceptanceConfig.Numbers, KSPUtil.dateTimeFormatter.Day) { Crewed = v.GetCrewCount() > 0 };
            startedReal = Time.realtimeSinceStartup;
            startedUT = Planetarium.GetUniversalTime();
            if (!asTrial)
            {
                // the last thing that may refuse: from here the booking goes with the measurement
                string lacks = ShipJoining.Book(f.Depot, ShipJoining.Needs(f, PlanBefore(f, kW)), booked);
                if (lacks != null)
                {
                    Forget();
                    return L("NodeLacks", lacks);
                }
                Debug.Log($"[Homestead] acceptance: {v.vesselName}: held in {f.Node} for its measurement [{Construction.Brigades.BookedText(booked)}]");
            }
            try
            {
                if (kW > 0) load = PowerLoad.Start(v, kW);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] acceptance: no load for {v.vesselName} (KSPIE changed?): {e}");
                End(MeasureFail.ModError, e.Message);
                return lastEnd;
            }
            InputLockManager.SetControlLock(ControlTypes.QUICKSAVE | ControlTypes.QUICKLOAD | ControlTypes.VESSEL_SWITCHING | ControlTypes.THROTTLE
                                            | ControlTypes.STAGING | ControlTypes.CUSTOM_ACTION_GROUPS | ControlTypes.ACTIONS_SHIP | ControlTypes.RCS, LockId);
            Debug.Log($"[Homestead] acceptance: {v.vesselName} goes on rails to be measured, up to ×{TimeWarp.fetch.warpRates[rate]}");
            TimeWarp.fetch.Mode = TimeWarp.Modes.HIGH;
            SetRate(1, false);
            if (m != null && TimeWarp.CurrentRateIndex == 0)
                End(MeasureFail.NoRails, FlightGlobals.GetNotClearToSaveStatusReason(FlightGlobals.ClearToSave(), ""));
            return m == null ? lastEnd : null;
        }

        /// <summary>What keeps the ship from its node, asked before the measurement (ПМ13, ПМ17, Cr2-3): the node, its reactors' kind, its
        /// running processes, the joining itself with the declared power.</summary>
        internal static List<string> JoinRefusals(ShipFacts f, int kW)
        {
            var why = new List<string>();
            if (f.PowerWhy != null) why.Add(f.PowerWhy);
            var now = RunningNow(f.Vessel);
            if (KspieSide.ScoopsFreely(f.Vessel, now))
            {
                why.Add(L("ScoopFree"));
                now.Remove("kspie:AtmosphereProcessor");
            }
            string scoop = ScoopRefusal(f);
            if (scoop != null) why.Add(scoop);
            foreach (var p in now.OrderBy(x => x, StringComparer.Ordinal)) why.AddRange(ProcessRefusals(p, f.Body));
            var verdict = ShipJoining.Check(f, PlanBefore(f, kW));
            if (verdict.Ok && f.Depot == null) why.Add(L("NoNode"));
            why.AddRange(verdict.Why);
            if (why.Count == 0 && kW <= 0 && now.Count == 0) why.Add(L("NothingToTake"));
            return why;
        }

        /// <summary>СГ14: a dish aboard above the air that does not collect; null — nothing against it. A body the scoops are not measured for — ProcessRefusals.</summary>
        static string ScoopRefusal(ShipFacts f)
        {
            var s = f.Scoop;
            var v = f.Vessel;
            if (s == null || v.LandedOrSplashed || !v.mainBody.atmosphere || v.altitude < v.mainBody.atmosphereDepth) return null;
            if (s.OldFork) return L("ScoopOldFork");
            if (s.State == "WaitDocked") return L("ScoopDocked", s.Extra);
            if (!s.Keeping) return s.StopReason.Length == 0 ? L("ScoopOff") : L(s.Refused ? "ScoopRefused" : "ScoopStopped", s.StopReason);
            return null;
        }

        /// <summary>The processes running aboard at this moment, Kerbalism's too.</summary>
        internal static HashSet<string> RunningNow(Vessel v)
        {
            var now = new HashSet<string>(StringComparer.Ordinal);
            KspieSide.Running(v, now);
            foreach (var name in v.parts.SelectMany(p => p.Resources.Cast<PartResource>()).Select(r => r.resourceName).Distinct())
                if (name != Energy && !name.StartsWith("_") && !AcceptanceConfig.IsBus(name))
                    foreach (var b in KerbalismSide.Brokers(v, name))
                        if (b.Value != 0 && AcceptanceConfig.Crew.ProcessOf(b.Key[0], b.Key[1]) is string process) now.Add(process);
            return now;
        }

        /// <summary>ПМ13: a process of no recipe, or of closed ones only.</summary>
        static IEnumerable<string> ProcessRefusals(string process, string body)
        {
            string name = ProcessTitle(process);
            if (!AcceptanceConfig.Processes.TryGetValue(process, out var recipes) || recipes.Count == 0)
            {
                yield return L("NoProcessKind", name);
                yield break;
            }
            if (AcceptanceConfig.IsRawUnknown(process))
            {
                yield return L("RawUnknown", name);
                yield break;
            }
            var here = recipes.Where(r => r.WorksOn(body)).ToList();
            if (here.Count == 0) yield return process == JoinRules.Scoop && body == "Nara" ? L("ScoopNara") : L("NoProcessHere", name);
            else if (!here.Any(r => Trials.FieldTrials.IsRecipeOpen(r.Key)))
                yield return Trials.FieldTrials.ClosedMessage(here[0].Key, Trials.FieldTrials.RecipeTitle(here[0].Key));
        }

        /// <summary>«kspie:WaterElectrolyzer» for the player: Kerbalism's processes as it calls them, others — the recipe it is taken by, or
        /// its own name.</summary>
        internal static string ProcessTitle(string process) =>
            JoinRules.Drills.Contains(process) ? L("Drill")
            : process.StartsWith("kerbalism:") && KerbalismSide.ProcessTitle(process.Substring(10)) is string title ? title
            : AcceptanceConfig.Processes.TryGetValue(process, out var recipes) && recipes.Count > 0 ? Trials.FieldTrials.RecipeTitle(recipes[0].Key)
            : process.Substring(process.IndexOf(':') + 1);

        static void SetRate(int index, bool instant)
        {
            settingRate = true;
            try
            {
                rateTried = Time.realtimeSinceStartup;
                TimeWarp.SetRate(index, instant, false);
            }
            finally
            {
                settingRate = false;
            }
        }

        static ShipState Record(Vessel v) => new ShipState
        {
            Vessel = v, Body = v.mainBody, Landed = v.LandedOrSplashed,
            Parts = new HashSet<uint>(v.parts.Select(p => p.persistentId)),
            Crew = new HashSet<string>(v.GetVesselCrew().Select(c => c.name)),
            Period = v.orbit.period, Ecc = v.orbit.eccentricity, Inc = v.orbit.inclination,
            Lat = v.latitude, Lon = v.longitude, Alt = v.altitude,
            Engines = v.FindPartModulesImplementing<ModuleEngines>(),
            Reactors = KspieSide.Reactors(v),
            AllParts = new List<Part>(v.parts),
            DoseLimits = KerbalismSide.DoseLimits(v),
            Scoop = KspieSide.Scoop(v)?.Keeping == true,
        };

        /// <summary>ПМ7, ПМ8: the ledgers of the ship's resources, its tanks as they are now.</summary>
        static void ReadTanks()
        {
            live.Clear();
            valves.Clear();
            var own = new Dictionary<Part, HashSet<string>>();
            var fuel = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in ship.Reactors)
            {
                if (!own.TryGetValue(r.Part, out var mine)) own[r.Part] = mine = new HashSet<string>(StringComparer.Ordinal);
                mine.UnionWith(r.Own);
                fuel.UnionWith(r.Common);
            }
            foreach (var p in ship.Vessel.parts)
                foreach (PartResource r in p.Resources)
                {
                    string name = r.resourceName;
                    if (r.maxAmount <= 0 || name.StartsWith("_") || AcceptanceConfig.IsBus(name)) continue;
                    if (own.TryGetValue(p, out var reactors) && reactors.Contains(name)) continue;   // ПМ8 в
                    if (!m.Ledgers.TryGetValue(name, out var ledger))
                    {
                        bool energy = name == Energy, burnt = fuel.Contains(name);
                        m.Ledgers[name] = ledger = new ResourceLedger
                        {
                            Name = name, Energy = energy, Fuel = burnt,
                            Swapped = energy || !burnt && !AcceptanceConfig.IsCrewOnly(name) && OfNode(name),
                        };
                        if (ledger.Swapped && !energy) ledger.Least = AcceptanceConfig.Crew.MealRate(KerbalismSide.Brokers(ship.Vessel, name)) * AcceptNumbers.MealsHeld;
                        live[ledger] = new LiveResource { Ledger = ledger };
                    }
                    double fades = ledger.Swapped ? 0 : KspieSide.Fades(p, name);
                    // a KSPIE battery fades, feeds its bus and is charged from it past the arrow
                    bool closed = !r.flowState && !(fades > 0);
                    ledger.Tanks.Add(new TankRecord { Part = p.persistentId, Level = r.amount, Room = r.maxAmount, Closed = closed });
                    valves.Add(new Valve { Tank = r, Open = r.flowState, Closed = closed, Level = r.amount });
                    if (closed) continue;
                    live[ledger].Open.Add(r);
                    live[ledger].Fades.Add(fades);
                }
            foreach (var res in live.Values)
            {
                res.Levels = new double[res.Open.Count];
                res.Rooms = res.Open.Select(r => r.maxAmount).ToArray();
            }
        }

        // ------------------------------------------------------------------ a step

        /// <summary>Kerbalism's resource step of <paramref name="v"/> is done (its Harmony postfix).</summary>
        internal static void Stepped(Vessel v, double elapsed)
        {
            if (!Measuring || v != ship.Vessel) return;
            steppedUT = Planetarium.GetUniversalTime();
            try
            {
                if (m.Phase == MeasurePhase.Start)
                {
                    if (v.packed) OnRails();
                    return;
                }
                if (!v.packed)
                {
                    End(MeasureFail.OffRails);
                    return;
                }
                Check(v);
                if (load != null)
                {
                    load.Take();
                    if (m.Phase == MeasurePhase.Day && load.LastShare < 0.999) m.Failed(MeasureFail.Power, HomesteadUnits.Format((int)(declaredKW * load.LastShare)));
                }
                minedNow = KspieSide.Mined(v, elapsed);
                foreach (var r in minedNow)
                    if (r.Value < 0) stockDrills.Add(r.Key);
                m.Draw(KspieSide.PlantsKW(v) + AcceptanceConfig.Crew.PlantsRate(KerbalismSide.Brokers(v, Energy), KspieSide.TanksTitle), elapsed);
                var phase = m.Phase;
                bool level = m.Step(elapsed, l => Read(v, l, elapsed), HeatShare(v));
                // СГ14: in the warm-up a shortage of power is not judged; with the counted day its average starts anew
                if (ship.Scoop && m.Phase != phase && m.Phase != MeasurePhase.Result) KspieSide.ScoopMeasure(v, true, m.Phase != MeasurePhase.Warmup);
                Write(level);
                Pace(v);
                if (m.PhaseSeconds < bookedAt) bookedAt = 0;   // a new phase
                if (m.Fail == MeasureFail.None && (m.Phase == MeasurePhase.Result || m.PhaseSeconds - bookedAt >= BookEvery)) Follow(v);
                if (m.Fail != MeasureFail.None) End(m.Fail, m.FailDetail);
                else if (m.Phase == MeasurePhase.Result) Finish();
                else if (level)
                    Debug.Log($"[Homestead] acceptance: {v.vesselName}: the trial is over, the tanks at {AcceptanceConfig.Numbers.LevelDay:P0}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] acceptance: the measurement of {v.vesselName} stopped by an error: {e}");
                End(MeasureFail.ModError, e.Message);
            }
        }

        /// <summary>The step must be short for the tanks: a process that drinks a low tank dry in a step is measured slower than it is
        /// (seen by the reviewer: Sabatier of the stock ISRU at ×1000 — a quarter of its pace).</summary>
        static void Pace(Vessel v)
        {
            if (m.Fail != MeasureFail.None || m.Phase == MeasurePhase.Result) return;
            int index = m.SlowerIndex(TimeWarp.fetch.warpRates, rate);
            if (index < rate)
            {
                Debug.Log($"[Homestead] acceptance: {v.vesselName} draws {m.Drain:P0} of its {m.DrainOf} in a step: ×{TimeWarp.fetch.warpRates[rate]} down to ×{TimeWarp.fetch.warpRates[index]}");
                rate = index;
                SetRate(rate, true);
            }
            else if (m.TankTooSmall(rate)) m.Failed(MeasureFail.TankSmall, m.DrainOf);
        }

        /// <summary>Every ten minutes of the game, and at the end: which processes run, and the node holds what they take.</summary>
        static void Follow(Vessel v)
        {
            bookedAt = m.PhaseSeconds;
            KspieSide.Running(v, processes);
            string lacks = BookNow();
            // at the end the result stands: «Принять» says what the node lacks (ПМ6)
            if (lacks != null && m.Phase != MeasurePhase.Result) m.Failed(MeasureFail.NodeShort, lacks);
        }

        /// <summary>The ship is packed: its tanks are recorded and put at the trial's level (ПМ7, ПМ16).</summary>
        static void OnRails()
        {
            ReadTanks();
            m.Begin();
            swapped = true;
            if (ship.Scoop) KspieSide.ScoopMeasure(ship.Vessel, true, true);
            Write(true);
            Debug.Log($"[Homestead] acceptance: {ship.Vessel.vesselName} on rails at UT {Planetarium.GetUniversalTime():F0}, " +
                      $"{ship.Reactors.Count} reactors; the trial's level {AcceptanceConfig.Numbers.LevelProbe:P0}: " +
                      string.Join(", ", m.Ledgers.Values.Select(l => $"{l.Name} {l.Start:0.###}/{l.Room:0.###}{(l.Swapped ? "" : l.Fuel ? " fuel" : " watched")}").ToArray()));
        }

        static StepReading Read(Vessel v, ResourceLedger l, double elapsed)
        {
            if (l.Energy) return new StepReading { Now = live[l].Now() };
            var brokers = KerbalismSide.Brokers(v, l.Name);
            foreach (var b in brokers)
                if (b.Value != 0 && AcceptanceConfig.Crew.ProcessOf(b.Key[0], b.Key[1]) is string process) processes.Add(process);
            minedNow.TryGetValue(l.Name, out double dug);
            return new StepReading
            {
                Now = live[l].Now(), Crew = AcceptanceConfig.Crew.CrewRate(brokers) * elapsed,
                Mined = Brokers.MinedRate(brokers) * elapsed + Math.Max(0, dug), Fades = live[l].Faded(elapsed),
            };
        }

        /// <summary>The ledgers' amounts into the tanks: a phase's level evenly, a step's change by the room or the amount.</summary>
        static void Write(bool evenly)
        {
            foreach (var res in live.Values)
            {
                var l = res.Ledger;
                if (!l.Swapped || res.Open.Count == 0 || !(l.Room > 0)) continue;
                if (evenly)
                {
                    for (int i = 0; i < res.Open.Count; i++) res.Open[i].amount = res.Rooms[i] * (l.Last / l.Room);
                    continue;
                }
                if (Math.Abs(res.Now() - l.Last) <= 1e-12 * Math.Max(1, l.Room)) continue;
                for (int i = 0; i < res.Open.Count; i++) res.Levels[i] = res.Open[i].amount;
                ResourceLedger.Move(res.Levels, res.Rooms, l.Last);
                for (int i = 0; i < res.Open.Count; i++) res.Open[i].amount = res.Levels[i];
            }
        }

        static double HeatShare(Vessel v)
        {
            double now = Total(v, Heat, out double room);
            return room > 0 ? now / room : 0;
        }

        /// <summary>ПМ16: the ship is the one the measurement began on, where it was, and nothing pushes it; the kerbals are safe (Br2-1).</summary>
        static void Check(Vessel v)
        {
            if (!v.isActiveVessel) m.Failed(MeasureFail.OtherVessel);
            if (v.mainBody != ship.Body) m.Failed(MeasureFail.Body);
            if (v.parts.Count != ship.Parts.Count || v.parts.Any(p => !ship.Parts.Contains(p.persistentId))) m.Failed(MeasureFail.Parts);
            var crew = v.GetVesselCrew();
            if (crew.Count != ship.Crew.Count || crew.Any(c => !ship.Crew.Contains(c.name))) m.Failed(MeasureFail.Crew);
            var engine = ship.Engines.FirstOrDefault(Pushes);
            if (engine != null) m.Failed(MeasureFail.Thrust, engine.part.partInfo?.title);
            if (ship.Landed)
            {
                // Cr2-12: the orbit of a ship on the ground turns with the body — its place is compared
                if (!v.LandedOrSplashed || Math.Abs(v.latitude - ship.Lat) > 1e-2 || Math.Abs(v.altitude - ship.Alt) > 50
                    || Math.Abs(Mathf.DeltaAngle((float)v.longitude, (float)ship.Lon)) > 1e-2) m.Failed(MeasureFail.Place);
            }
            else if (v.LandedOrSplashed || !AcceptanceConfig.Numbers.SameOrbit(ship.Period, ship.Ecc, ship.Inc, v.orbit.period, v.orbit.eccentricity, v.orbit.inclination))
                m.Failed(MeasureFail.Orbit);
            foreach (var valve in valves)
                if (valve.Tank.flowState != valve.Open || valve.Tank.part == null || valve.Tank.part.Resources.Get(valve.Tank.info.id) != valve.Tank
                    || valve.Closed && Math.Abs(valve.Tank.amount - valve.Level) > 1e-6 * Math.Max(1, valve.Tank.maxAmount))
                {
                    m.Failed(MeasureFail.Tanks, valve.Tank.resourceName);
                    break;
                }
            if (ship.Scoop)
            {
                var scoop = KspieSide.Scoop(v);
                if (scoop == null || !scoop.Keeping) m.Failed(MeasureFail.Scoop, scoop == null || scoop.StopReason.Length == 0 ? L("ScoopByHand") : scoop.StopReason);
            }
            if (m.Phase == MeasurePhase.Day)
                foreach (var r in ship.Reactors)
                    if (r.WasOn && !KspieSide.On(r.Module)) m.Failed(MeasureFail.Reactor, r.Part.partInfo?.title);
            if (crew.Count == 0) return;
            var hurt = KerbalismSide.OverDose(v, ship.DoseLimits, 0, out _, out _);
            if (hurt != null) m.Failed(MeasureFail.Dose, hurt.displayName.LocalizeRemoveGender());
            if (KerbalismSide.Storm(v, false)) m.Failed(MeasureFail.Storm);
        }

        // ------------------------------------------------------------------ the end

        /// <summary>The way back as it is now (ПМ9): for the save, and for the end.</summary>
        internal static RollbackRecord Way()
        {
            var record = new RollbackRecord { Vessel = ship.Vessel.id, Name = ship.Vessel.vesselName };
            foreach (var res in live.Values)
            {
                var l = res.Ledger;
                double target = l.Target(res.Now());
                var item = new RollbackRecord.Item
                {
                    Resource = l.Name, Exact = l.Swapped, Total = double.IsNaN(target) ? Math.Max(0, l.Start + l.Crew) : target,
                };
                item.Tanks.AddRange(l.Tanks);
                record.Items.Add(item);
            }
            return record;
        }

        /// <summary>The tanks go back, the controls are freed. A failure is said, and the way back kept by the scenario: tried again, and
        /// saved with the game.</summary>
        static void GiveBack()
        {
            RollbackRecord way = null;
            try
            {
                if (!swapped) return;
                way = Way();
                int found = way.ApplyLive(ship.AllParts), all = way.Items.Sum(i => i.Tanks.Count);
                Debug.Log($"[Homestead] acceptance: {way.Name}: {found} of {all} tanks given back: " +
                          string.Join(", ", live.Values.Select(r => $"{r.Ledger.Name} {r.Now():0.###}").ToArray()));
                if (found < all) Debug.LogError($"[Homestead] acceptance: {way.Name}: {all - found} tanks are gone with their parts");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] acceptance: the tanks of {ship?.Vessel?.vesselName} NOT all given back: {e}");
                Messenger.DisplayMessage(L("NotBack", ship?.Vessel?.vesselName));
                AcceptanceScenario.Keep(way);
            }
            finally
            {
                swapped = false;
                InputLockManager.RemoveControlLock(LockId);
                StopLoad();
                UsualScoop();
            }
        }

        /// <summary>The scoop goes back to its own rules: full tanks make it wait again.</summary>
        static void UsualScoop()
        {
            try
            {
                if (ship != null && ship.Scoop) KspieSide.ScoopMeasure(ship.Vessel, false, true);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] acceptance: the gas scoop still thinks it is measured (until the ship is loaded again): {e}");
            }
        }

        static void StopLoad()
        {
            try
            {
                load?.Stop();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] acceptance: the load of the measurement not taken off: {e}");
            }
            load = null;
        }

        /// <summary>«Принять»: the result's plan joins the node. Null — the ship is in it; else why not.</summary>
        internal static string Accept(Waste.Core.WastePlan waste)
        {
            if (m == null || m.Phase != MeasurePhase.Result || trial) return L("NoResult");
            var f = ShipFacts.Of(facts.Vessel);
            if (f.Depot == null || f.Node != facts.Node) return L("NotAtNode", facts.Node);
            // the player took something off the ship after the measurement: lighter — measured anew, cheaper — pays by what is left
            if (f.DryT < facts.DryT - 1e-3) return L("ShipChanged");
            facts.DryCost = f.DryCost = Math.Min(f.DryCost, facts.DryCost);
            var plan = PlanNow();
            return ShipJoining.Join(f, plan, waste, booked, () => Forget());
        }

        /// <summary>Why the result may not join its node now, and the ways of its waste.</summary>
        internal static ShipJoining.Verdict ResultVerdict(out JoinPlan plan)
        {
            var without = new List<string>();
            plan = PlanNow(without);
            var verdict = ShipJoining.Check(facts, plan, booked);
            if (facts.PowerWhy != null) verdict.Why.Insert(0, facts.PowerWhy);
            foreach (var p in without) verdict.Why.Insert(0, p.IndexOf(':') < 0 ? L("NoMineHere", Title(p)) : L("NoProcessKind", ProcessTitle(p)));
            if (plan.Empty) verdict.Why.Insert(0, L("NothingToTake"));
            double? kg = JoinRules.MassFromNothing(plan, StepKg);
            if (kg != null) verdict.Why.Insert(0, L("FromNothing", Amount(kg.Value)));
            // СГ13: the propellant the scoop's engine takes of the tanks: they hold a day of it at least
            if (ScoopOf(facts) != null)
                foreach (var l in m.Ledgers.Values)
                    if (-m.PerDay(l) > l.Room && facts.Scoop.Eats.Contains(AcceptanceConfig.AliasOf(l.Name) ?? l.Name))
                        verdict.Why.Insert(0, L("ScoopSmallTank", Title(l.Name), Amount(-m.PerDay(l)), Amount(l.Room)));
            return verdict;
        }

        internal static double StepKg(string resource)
        {
            return Colonies.Units.Table.TryGet(resource, out var s) ? s.StepKg : 0;
        }

        static void Forget()
        {
            m = null;
            ship = null;
            facts = null;
            live.Clear();
            valves.Clear();
            processes.Clear();
        }

        /// <summary>The measurement (or its result, not taken yet) ends: the tanks first (ПМ9, ПМ16), then everything else.</summary>
        internal static void End(MeasureFail why, string detail = null)
        {
            if (m == null) return;
            // an error in the last step comes with the phase «Result» already, and the tanks still at the measurement's levels
            bool going = Measuring || swapped;
            if (going) GiveBack();
            var was = m;
            string name = ship.Vessel?.vesselName;
            lastShip = ship.Vessel != null ? ship.Vessel.id : Guid.Empty;
            Forget();
            Debug.Log($"[Homestead] acceptance: {name}: {(going ? "measurement" : "result")} ended at UT {Planetarium.GetUniversalTime():F0}, " +
                      $"phase {was.Phase}, {was.PhaseSeconds:F0} s of it: {why}{(string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")")}");
            ShipJoining.Release(bookedBody, bookedBiome, booked);
            if (!going) return;
            string text = L("Why_" + why, detail != null && was.Ledgers.ContainsKey(detail) ? Title(detail) : detail ?? "");
            lastEnd = text;
            lastEndUT = Planetarium.GetUniversalTime();
            if (why == MeasureFail.SceneLeft) return;
            if (HighLogic.LoadedSceneIsFlight && TimeWarp.fetch != null && TimeWarp.CurrentRateIndex > 0) SetRate(0, true);
            ScreenMessages.PostScreenMessage(L("Ended", text), 12f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>Cr2-1: the counted day is over: the tanks go back first, then the ship leaves the rails, and the result waits
        /// for the player.</summary>
        static void Finish()
        {
            var v = ship.Vessel;
            GiveBack();
            SetRate(0, true);
            Debug.Log($"[Homestead] acceptance: {v.vesselName} measured in {Time.realtimeSinceStartup - startedReal:F0} s, " +
                      $"{Planetarium.GetUniversalTime() - startedUT:F0} game s: " + Summary());
            ScreenMessages.PostScreenMessage(L("Done", v.vesselName), 12f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>The flows of the phase, for the log and MCP.</summary>
        internal static string Summary()
        {
            if (m == null) return "no measurement";
            var lines = new List<string>();
            foreach (var l in m.Ledgers.Values)
            {
                double day = m.PerDay(l);
                if (l.Energy || Math.Abs(day) < 1e-9) continue;
                lines.Add($"{l.Name} {day:0.######}/day" + (InSteps(l.Name, day, out string name, out double steps)
                    ? $" = {steps:F0} steps{(name == l.Name ? "" : " of " + name)}" : " (not of the model)"));
            }
            var e = m.Energy;
            if (m.DrawnKW > 0) lines.Add($"the processes took {m.DrawnKW:0.#} kW");
            if (e != null) lines.Add($"energy {m.EnergyAtDay:0.#} to {e.Last:0.#} of {e.Room:0.#}, lowest {m.EnergyLow:P1}");
            return string.Join("; ", lines.ToArray());
        }

        // ------------------------------------------------------------------ the game's events (AcceptanceScenario hands them in)

        /// <summary>The time warp changed — inside the change itself: off the rails the tanks go back before the ship is unpacked.</summary>
        internal static void OnWarp()
        {
            if (!Measuring || settingRate) return;
            if (TimeWarp.CurrentRateIndex != 0 && TimeWarp.WarpMode == TimeWarp.Modes.HIGH) return;
            if (stopper != null && stopperFrame == Time.frameCount) End(MeasureFail.Message, stopper);
            else End(MeasureFail.OffRails);
        }

        /// <summary>Every frame: the rate is the mod's (the player's «.», the game's limit near a body, Kerbalism's drop to ×100).</summary>
        internal static void Frame()
        {
            if (!Measuring) return;
            if (m.Phase == MeasurePhase.Start)
            {
                if (Time.realtimeSinceStartup - startedReal > RailsWait) End(MeasureFail.NoRails, "");
                return;
            }
            // the whole count lives in Kerbalism's step: an error of it on another ship (one loop over all of them) would leave this
            // one at the measurement's levels with the time running
            double silent = Planetarium.GetUniversalTime() - steppedUT;
            if (silent > SilentSteps * (double)TimeWarp.fixedDeltaTime)
            {
                Debug.LogError($"[Homestead] acceptance: no resource step of Kerbalism on {ship.Vessel?.vesselName} for {silent:F0} game s — the measurement is ended");
                End(MeasureFail.ModError);
                return;
            }
            int now = TimeWarp.CurrentRateIndex;
            if (now == rate || now == 0) return;
            if (now < rate && Time.realtimeSinceStartup - rateTried < RateEvery && rateTried > startedReal) return;
            SetRate(rate, true);
            // the game (or another mod inside the same event) may have answered by leaving the rails
            if (Swapped && TimeWarp.CurrentRateIndex == 0) End(MeasureFail.OffRails);
        }

        /// <summary>The player, a workshop or a brigade takes of the ship's tanks: not at the measurement's levels — the tanks go back
        /// first, and it takes of the player's own (else the mod would pour in from the node what was taken).</summary>
        internal static void Touched(Vessel v)
        {
            if (swapped && v != null && v == ship?.Vessel) End(MeasureFail.Transfer);
        }

        /// <summary>A resource was pumped between two vessels (NearbyTransfer's window does not on rails, its interface for scripts
        /// does): what left the ship since the last step is the player's loss (ResourceLedger.Target).</summary>
        internal static void Transferred(Vessel giver, Vessel receiver)
        {
            if (Swapped && (giver == ship.Vessel || receiver == ship.Vessel)) End(MeasureFail.Transfer);
        }

        /// <summary>
        /// Cr2-6: a message of Kerbalism wants the time warp stopped (inside its Message.Post). True — it is let go:
        /// about the measured ship — its supplies (low because the mod put them low; what its crew and its batteries have is watched
        /// in every step) and warnings; about any other — a link lost, and everything about a ship without a crew (its batteries run
        /// empty in every shadow), a storm at a planet where nobody is: dozens of them a day in a career, and no measurement would last. Anything about another
        /// crew — its supplies, a storm, a danger, a death — stops the time as ever, and the measurement ends with the message's
        /// words.
        /// </summary>
        internal static bool KeepsWarp()
        {
            if (!Measuring) return false;
            string kind = Messages.MessageHub.PostingKind;
            bool warning = Messages.MessageHub.PostingSeverity == Messages.Core.MessageSeverity.Warning;
            if (Messages.MessageHub.PostingVessel == ship.Vessel.persistentId)
            {
                if (warning || kind.StartsWith("k:Supply:")) return true;
            }
            else if (kind.StartsWith("k:KERBALISM.Storm."))
            {
                // of a planet, not of a vessel: it matters when there is somebody (they are announced for every planet with a probe)
                if (!FlightGlobals.Vessels.Any(v => v != null && v.GetCrewCount() > 0 && KerbalismSide.StormAt(v))) return true;
            }
            else if (warning && kind.StartsWith("k:KERBALISM.CommsMessages.") || !HasCrew(Messages.MessageHub.PostingVessel))
                return true;
            stopper = Messages.MessageHub.PostingText;
            stopperFrame = Time.frameCount;
            return false;
        }

        static bool HasCrew(uint vessel)
        {
            var v = FlightGlobals.Vessels.FirstOrDefault(x => x != null && x.persistentId == vessel);
            return v == null || v.GetCrewCount() > 0;
        }

        /// <summary>A new scene's scenario finds a measurement of the last one still going: an error on the way out. It is dropped
        /// (the tanks were put right in the game's snapshot, or are by the save's record).</summary>
        internal static void DropStale()
        {
            if (m == null) return;
            Debug.LogError($"[Homestead] acceptance: the measurement of {ship?.Vessel?.vesselName} outlived its scene — dropped");
            StopLoad();
            swapped = false;
            Forget();
            booked.Clear();
        }

        // ------------------------------------------------------------------ words

        internal static string Title(string resource) =>
            PartResourceLibrary.Instance?.GetDefinition(resource)?.displayName?.LocalizeRemoveGender() ?? resource;

        /// <summary>A quantity with a few digits: 1 234, 12,3, 0,045.</summary>
        internal static string Amount(double v)
        {
            double a = Math.Abs(v);
            int decimals = a >= 100 ? 0 : a >= 10 ? 1 : a >= 1 ? 2 : 3;
            return UI.Core.NumberFormat.Number(v, decimals, ColonyUI.ColonyWindow.Ru);
        }
    }
}
