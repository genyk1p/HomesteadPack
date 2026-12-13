using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The cable distributors (ECONOMY_draft.txt 24.3, Р17 в, Н1; stage 7, portion 7-3в). A brigade whose power is «раздатчик»
    /// (Homestead_ModuleBrigade.energySource) is fed by one «Кабельный раздатчик» part: on a vessel on the ground of the same body,
    /// within its range (2 km) of the brigade's vessel, with room under its cap (100 kW a part: the kW of the brigades it feeds).
    /// Each second (<see cref="Tick"/>) a brigade keeps its distributor while it still fits, else takes the nearest that does; none —
    /// it waits («ждёт ЭЦ раздатчика», why in BrigadeRecord.FeedWhy) and stays connected (Р20: no power does not disconnect).
    /// The EC goes only through the counter of the distributor (Core/DistributorCounter): its Kerbalism step asks its own vessel for
    /// the demand of the brigades it feeds that draw now (asked a step lately — a brigade waiting for its own kits draws nothing),
    /// confirmed at the start of the next step if the vessel's EC is above 0 (Н1); a brigade's step draws its power out of the counter
    /// (Brigades.Step) and is credited by the share it got. A distributor whose vessel is not stepped (Kerbalism leaves debris and
    /// the like alone; without Kerbalism only a loaded vessel) feeds nobody: it is not picked, a brigade on it leaves it, and the
    /// brigade and the part's window say why (logged once a part). Who feeds whom is saved (BrigadeRecord.Feed); the counters are
    /// not (a load of the game loses at most a step). A distributor never powers a node.
    /// </summary>
    internal static class Distributors
    {
        const float Every = 1f;
        const string EC = "ElectricCharge";
        const string ModuleName = nameof(Homestead_ModuleDistributor);

        static float _next;

        /// <summary>A «Кабельный раздатчик» part of the scene at the last look.</summary>
        sealed class Site
        {
            public uint Pid;
            public string Vessel, Body;
            /// <summary>Its vessel's place, relative to the body's centre (turning with it): unloaded vessels have one too.</summary>
            public Vector3d Pos;
            public bool Ground;
            /// <summary>Its vessel is of a kind its steps come for (Kerbalism: not debris, a flag, an asteroid or «unknown»; without
            /// Kerbalism: loaded).</summary>
            public bool Stepping;
            public string Type;
            public double MaxKW, RangeM;
            /// <summary>The kW of the brigades given to it at this look.</summary>
            public double UsedKW;
        }

        static readonly Dictionary<uint, DistributorState> _states = new Dictionary<uint, DistributorState>();
        static Dictionary<uint, Site> _sites = new Dictionary<uint, Site>();
        static readonly Dictionary<uint, List<BrigadeRecord>> _fed = new Dictionary<uint, List<BrigadeRecord>>();
        /// <summary>Game time a part was first seen (a part with no step yet is «not stepped» only some time after it) and last seen on
        /// the ground (KSP throws a landed vessel up for a moment as it comes off the rails).</summary>
        static readonly Dictionary<uint, double> _firstSeen = new Dictionary<uint, double>(), _groundAt = new Dictionary<uint, double>();
        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        static void SayOnce(string key, string text)
        {
            if (_said.Count < 100 && _said.Add(key)) Debug.LogError(text);
        }

        /// <summary>The scenario has (re)loaded its records (a scene change, a load): who feeds whom comes from them (BrigadeRecord.Feed
        /// is saved), so a distributor's first step after the change sees its brigades' demand and they draw at once. The counters stay
        /// while the game runs — by the part, which keeps its id from scene to scene: the EC a distributor took before the change is
        /// confirmed after it (a counter of a part not in the scene goes in <see cref="Tick"/>).</summary>
        public static void Loaded()
        {
            _sites = new Dictionary<uint, Site>();
            _fed.Clear();
            _next = 0;
            foreach (var r in ConstructionScenario.AllBrigades)
                if (r.Energy == EnergySource.Distributor && r.Feed != 0) Attach(r);
        }

        /// <summary>A crew move or a vessel change: look again at the next frame.</summary>
        public static void Poke() => _next = 0;

        static DistributorState State(uint pid)
        {
            if (!_states.TryGetValue(pid, out var s)) _states[pid] = s = new DistributorState();
            return s;
        }

        static readonly Dictionary<string, Homestead_ModuleDistributor> _prefabs = new Dictionary<string, Homestead_ModuleDistributor>(StringComparer.Ordinal);

        /// <summary>The distributor module of a part's prefab (an unloaded part's snapshot has no numbers); kept by name, only when found.</summary>
        static Homestead_ModuleDistributor Prefab(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            if (_prefabs.TryGetValue(partName, out var m) && m != null) return m;
            m = PartLoader.getPartInfoByName(partName)?.partPrefab?.FindModuleImplementing<Homestead_ModuleDistributor>();
            if (m != null) _prefabs[partName] = m;
            return m;
        }

        static bool OnGround(Vessel v) => v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH;

        static Vector3d PlaceOf(Vessel v) => v.mainBody.GetRelSurfacePosition(v.latitude, v.longitude, v.altitude);

        static string Num(double v) => v.ToString("0.##");

        static string Km(double m) => Num(m / 1000);

        // ------------------------------------------------------------------ where they are

        /// <summary>Every distributor part on the scene's vessels.</summary>
        static Dictionary<uint, Site> Scan()
        {
            var sites = new Dictionary<uint, Site>();
            if (FlightGlobals.Vessels == null) return sites;
            foreach (var v in FlightGlobals.Vessels)
            {
                if (v == null || v.mainBody == null) continue;
                if (v.loaded)
                {
                    foreach (var p in v.parts)
                    {
                        var m = p == null ? null : p.FindModuleImplementing<Homestead_ModuleDistributor>();
                        if (m != null) Add(sites, p.persistentId, v, m);
                    }
                }
                else if (v.protoVessel?.protoPartSnapshots != null)
                {
                    foreach (var s in v.protoVessel.protoPartSnapshots)
                    {
                        if (s?.modules == null || !s.modules.Any(x => x?.moduleName == ModuleName)) continue;
                        var m = Prefab(s.partName);
                        if (m == null)
                        {
                            SayOnce("prefab " + s.partName, $"[Homestead] distributors: part {s.partName} saved with {ModuleName}, its prefab has none " +
                                                             "— it feeds nobody (logged once a part)");
                            continue;
                        }
                        Add(sites, s.persistentId, v, m);
                    }
                }
            }
            return sites;
        }

        static void Add(Dictionary<uint, Site> sites, uint pid, Vessel v, Homestead_ModuleDistributor m)
        {
            Brigades.Seen(pid);
            double now = Planetarium.GetUniversalTime();
            if (!_firstSeen.ContainsKey(pid)) _firstSeen[pid] = now;
            bool ground = OnGround(v);
            if (ground) _groundAt[pid] = now;
            if (!(m.maxKW > 0) || !(m.rangeM > 0))
                SayOnce("numbers " + pid, $"[Homestead] distributors: part {pid} «{v.vesselName}»: maxKW {m.maxKW}, rangeM {m.rangeM} — not above 0, it feeds " +
                                          "nobody (the part's config; logged once a part)");
            sites[pid] = new Site
            {
                Pid = pid, Vessel = v.vesselName ?? "", Body = v.mainBody.name, Pos = PlaceOf(v), Ground = ground,
                Stepping = StepsCome(v), Type = v.vesselType.ToString(),
                MaxKW = m.maxKW > 0 ? m.maxKW : 0, RangeM = m.rangeM > 0 ? m.rangeM : 0,
            };
        }

        /// <summary>Whether the steps of a distributor on <paramref name="v"/> come at all: Kerbalism simulates no debris, flag,
        /// asteroid or comet, or «unknown» vessel; without Kerbalism only a loaded one steps (Homestead_ModuleDistributor.FixedUpdate).</summary>
        static bool StepsCome(Vessel v) =>
            Brigades.KerbalismHere
                ? v.vesselType != VesselType.Debris && v.vesselType != VesselType.Flag && v.vesselType != VesselType.SpaceObject &&
                  v.vesselType != VesselType.Unknown
                : v.loaded;

        /// <summary>How long without a step a distributor is taken as not stepped, game seconds: ten seconds at the warp now (in a
        /// pause the game's time stands, nothing is «late»), at least three of its own last steps.</summary>
        static double StepLate(DistributorState s)
        {
            double rate = 1;
            try
            {
                if (TimeWarp.fetch != null) rate = Math.Max(1, TimeWarp.CurrentRate);
            }
            catch (Exception)
            {
                // the warp not readable in this scene: the time at ×1
            }
            return Math.Max(10 * rate, 3 * (s?.LastStepS ?? 0));
        }

        /// <summary>Part <paramref name="pid"/>'s steps do not come (none since it was first seen, or none lately).</summary>
        static bool Late(uint pid, double now)
        {
            _states.TryGetValue(pid, out var s);
            double since = s != null && s.LastStepUT >= 0 ? s.LastStepUT : _firstSeen.TryGetValue(pid, out double first) ? first : now;
            return now - since > StepLate(s);
        }

        /// <summary>Its steps come and are not late — or the reason they do not, in the player's words (and logged once a part).</summary>
        static string NotStepping(Site s, double now)
        {
            if (s.Stepping && !Late(s.Pid, now)) return null;
            SayOnce("nostep " + s.Pid, $"[Homestead] distributors: part {s.Pid} on «{s.Vessel}» (vessel type {s.Type}) is not stepped " +
                                       (Brigades.KerbalismHere ? "by Kerbalism (a vessel it does not simulate)" : "(no Kerbalism: only while its vessel is loaded)") +
                                       " — it feeds nobody (logged once a part)");
            return Brigades.KerbalismHere
                ? Localizer.Format("#LOC_Homestead_Distributor_WhyNoSteps", s.Vessel)
                : Localizer.Format("#LOC_Homestead_Distributor_WhyUnloaded", s.Vessel);
        }

        /// <summary>The distance from distributor <paramref name="s"/> to <paramref name="v"/>, m; +∞ — another body.</summary>
        static double Distance(Site s, Vessel v) =>
            v?.mainBody == null || v.mainBody.name != s.Body ? double.PositiveInfinity : (s.Pos - PlaceOf(v)).magnitude;

        /// <summary>On the ground — or, for the brigade it feeds already (<paramref name="keeping"/>), on it within the last
        /// <see cref="Brigades.AwaySeconds"/> (KSP throws a landed vessel up for a moment as it comes off the rails, B-M14).</summary>
        static bool Grounded(Site s, bool keeping, double now) =>
            s.Ground || keeping && _groundAt.TryGetValue(s.Pid, out double at) && now - at <= Brigades.AwaySeconds;

        /// <summary>Whether <paramref name="s"/> may feed <paramref name="kw"/> kW more to a brigade on <paramref name="v"/>: on the
        /// ground, its steps coming, within its range, with room under its cap.</summary>
        static bool Fits(Site s, Vessel v, double kw, bool keeping, double now) =>
            Grounded(s, keeping, now) && NotStepping(s, now) == null && Distance(s, v) <= s.RangeM && s.UsedKW + kw <= s.MaxKW + 1e-6;

        /// <summary>The nearest distributor that fits; none — null, and <paramref name="why"/> in the player's words (none within
        /// reach on the ground; those there not stepped; those there full).</summary>
        static Site Pick(Dictionary<uint, Site> sites, Vessel v, double kw, out string why)
        {
            why = null;
            Site best = null;
            double now = Planetarium.GetUniversalTime();
            double bestD = double.PositiveInfinity, freeNear = -1, range = 0;
            string dead = null;
            foreach (var s in sites.Values)
            {
                double d = Distance(s, v);
                range = Math.Max(range, s.RangeM);
                if (!s.Ground || d > s.RangeM) continue;
                string notStepping = NotStepping(s, now);
                if (notStepping != null)
                {
                    dead = dead ?? notStepping;
                    continue;
                }
                freeNear = Math.Max(freeNear, s.MaxKW - s.UsedKW);
                if (Fits(s, v, kw, false, now) && d < bestD)
                {
                    best = s;
                    bestD = d;
                }
            }
            if (best != null) return best;
            if (range <= 0) range = 2000;
            why = freeNear >= 0
                ? Localizer.Format("#LOC_Homestead_Distributor_WhyBusy", Km(range), Num(Math.Max(0, freeNear)), Num(kw))
                : dead ?? Localizer.Format("#LOC_Homestead_Distributor_WhyNone", Km(range));
            return null;
        }

        static Vessel VesselOf(Dictionary<uint, (Part Part, ProtoPartSnapshot Snap)> found, BrigadeRecord r) =>
            !found.TryGetValue(r.PartId, out var at) ? null : at.Part != null ? at.Part.vessel : at.Snap?.pVesselRef?.vesselRef;

        // ------------------------------------------------------------------ who feeds whom

        /// <summary>Once a second (at once after a poke): finds the distributors and gives each brigade on a distributor's power one.</summary>
        public static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            var list = ConstructionScenario.AllBrigades.Where(r => r.Energy == EnergySource.Distributor).OrderBy(r => r.Since).ToList();
            if (list.Count == 0)
            {
                _fed.Clear();
                return;
            }
            if (!Brigades.Ready()) return;
            var sites = Scan();
            var found = Brigades.Locate(list.Select(r => r.PartId));
            var fed = new Dictionary<uint, List<BrigadeRecord>>();
            var left = new List<KeyValuePair<BrigadeRecord, Vessel>>();
            // who keeps its distributor, in the order they connected; then the rest take the nearest with room
            foreach (var r in list)
            {
                var v = VesselOf(found, r);
                if (v == null)
                {
                    // its part is not in the scene now: the brigades' check disconnects it, or its vessel comes in a moment
                    continue;
                }
                double kw = Brigades.PowerOf(r);
                if (r.Feed != 0 && sites.TryGetValue(r.Feed, out var s) && Fits(s, v, kw, true, Planetarium.GetUniversalTime()))
                    Give(fed, s, r, kw);
                else
                    left.Add(new KeyValuePair<BrigadeRecord, Vessel>(r, v));
            }
            foreach (var kv in left)
            {
                var r = kv.Key;
                double kw = Brigades.PowerOf(r);
                var s = Pick(sites, kv.Value, kw, out string why);
                uint was = r.Feed;
                if (s != null)
                {
                    Give(fed, s, r, kw);
                    Debug.Log($"[Homestead] distributors: «{r.Vessel}» (part {r.PartId}) fed by «{s.Vessel}» (part {s.Pid}), " +
                              $"{Distance(s, kv.Value):0} m{(was != 0 ? $"; was part {was}" : "")}");
                }
                else
                {
                    if (was != 0 || r.FeedWhy != why)
                        Debug.Log($"[Homestead] distributors: «{r.Vessel}» (part {r.PartId}) fed by none: {why}{(was != 0 ? $"; was part {was}" : "")}");
                    r.Feed = 0;
                    r.FeedWhy = why;
                }
            }
            _sites = sites;
            _fed.Clear();
            foreach (var kv in fed) _fed[kv.Key] = kv.Value;
            // the counters of parts gone (not seen a few seconds on end: a vessel loading is for a moment not there — Brigades.Gone)
            foreach (var pid in _states.Keys.Concat(_firstSeen.Keys).Distinct().Where(k => !sites.ContainsKey(k)).ToList())
                if (Brigades.Gone(pid))
                {
                    _states.Remove(pid);
                    _firstSeen.Remove(pid);
                    _groundAt.Remove(pid);
                }
        }

        static void Give(Dictionary<uint, List<BrigadeRecord>> fed, Site s, BrigadeRecord r, double kw)
        {
            s.UsedKW += kw;
            r.Feed = s.Pid;
            r.FeedWhy = null;
            if (!fed.TryGetValue(s.Pid, out var l)) fed[s.Pid] = l = new List<BrigadeRecord>();
            l.Add(r);
        }

        /// <summary>
        /// For «Подключить бригаду» (Р16 with Р17 в): the distributor that would feed <paramref name="kw"/> kW to a brigade on
        /// <paramref name="v"/> — the nearest on the ground within its range with room under its cap, counting the brigades it
        /// feeds now. Null — one is, <paramref name="pid"/> and <paramref name="vessel"/> name it; else why not (the player's words).
        /// </summary>
        public static string PickFor(Vessel v, double kw, out uint pid, out string vessel)
        {
            pid = 0;
            vessel = null;
            var sites = Scan();
            foreach (var r in ConstructionScenario.AllBrigades)
                if (r.Energy == EnergySource.Distributor && r.Feed != 0 && sites.TryGetValue(r.Feed, out var used))
                    used.UsedKW += Brigades.PowerOf(r);
            var s = Pick(sites, v, kw, out string why);
            if (s == null) return why;
            pid = s.Pid;
            vessel = s.Vessel;
            return null;
        }

        /// <summary>A brigade just connected on <paramref name="r"/>.Feed: its distributor sees its demand at its next step, not a
        /// second later.</summary>
        public static void Attach(BrigadeRecord r)
        {
            if (r?.Feed == 0) return;
            if (!_fed.TryGetValue(r.Feed, out var l)) _fed[r.Feed] = l = new List<BrigadeRecord>();
            if (!l.Contains(r)) l.Add(r);
        }

        // ------------------------------------------------------------------ the steps

        /// <summary>How long after its last request a brigade still counts in its distributor's demand, game seconds (its own steps,
        /// at least a second: a loaded brigade asks each frame, an unloaded one each of its background steps).</summary>
        static double AskFresh(BrigadeRecord r) => Math.Max(1, 3 * r.Step.LastStepS);

        /// <summary>The demand of the brigades <paramref name="pid"/> feeds that draw now (at their node, asked their last step —
        /// Brigades.Step forgets the ask of a step it did not ask; or not stepped yet since the load: its first step draws), kW, and
        /// the longest step of those, s.</summary>
        static void Demand(uint pid, double now, out double kw, out double horizon, out int drawing)
        {
            kw = 0;
            horizon = 0;
            drawing = 0;
            if (!_fed.TryGetValue(pid, out var list)) return;
            foreach (var r in list)
            {
                if (r.Feed != pid || r.AwaySince >= 0) continue;
                bool fresh = r.Step.LastAskUT >= 0 ? now - r.Step.LastAskUT <= AskFresh(r) : r.Step.Steps == 0;
                if (!fresh) continue;
                kw += Brigades.PowerOf(r);
                horizon = Math.Max(horizon, r.Step.LastStepS);
                drawing++;
            }
        }

        static double Amount(IDictionary<string, double> available, string resource) =>
            available != null && available.TryGetValue(resource, out double v) ? v : 0;

        /// <summary>One Kerbalism step of distributor part <paramref name="pid"/> (Core/DistributorCounter.Advance): its vessel's EC
        /// above 0 now confirms the step before; this step's request is the demand of the brigades it feeds over the step, no more
        /// than its cap. <paramref name="numbers"/> — the module (the prefab's for an unloaded part).</summary>
        internal static void Step(uint pid, Homestead_ModuleDistributor numbers, IDictionary<string, double> available,
                                  List<KeyValuePair<string, double>> requests, double elapsed)
        {
            if (numbers == null || requests == null) return;
            var s = State(pid);
            double now = Planetarium.GetUniversalTime();
            s.LastStepUT = now;
            Demand(pid, now, out double kw, out double horizon, out _);
            bool ecOk = Amount(available, EC) > BrigadeEnergy.Empty;
            double ask = DistributorCounter.Advance(s, kw, horizon, numbers.maxKW, ecOk, elapsed);
            if (ask > 0 && elapsed > 0)
                requests.Add(new KeyValuePair<string, double>(EC, -ask / elapsed));
        }

        /// <summary>Without Kerbalism, a loaded distributor each physics frame: the stock request says at once what its vessel gave.</summary>
        internal static void StockStep(Homestead_ModuleDistributor m, double dt)
        {
            var p = m?.part;
            if (p == null || !(dt > 0)) return;
            var s = State(p.persistentId);
            double now = Planetarium.GetUniversalTime();
            s.LastStepUT = now;
            Demand(p.persistentId, now, out double kw, out double horizon, out _);
            var def = PartResourceLibrary.Instance?.GetDefinition(EC);
            if (def == null) return;
            p.GetConnectedResourceTotals(def.id, out double have, out _);
            double ask = DistributorCounter.Advance(s, kw, horizon, m.maxKW, have > BrigadeEnergy.Empty, dt);
            if (ask > 0)
                DistributorCounter.Confirm(s, ask, p.RequestResource(EC, ask));
        }

        /// <summary>A brigade's step draws <paramref name="ask"/> EC from the counter of the distributor feeding it; what it got (0 —
        /// none feeds it, or that distributor has not stepped since the load).</summary>
        internal static double Draw(BrigadeRecord r, double ask)
        {
            if (r == null || r.Feed == 0 || !_states.TryGetValue(r.Feed, out var s)) return 0;
            return DistributorCounter.Draw(s, ask);
        }

        // ------------------------------------------------------------------ the player's words

        /// <summary>The status line of the distributor part's window.</summary>
        internal static string Status(uint pid, Homestead_ModuleDistributor m)
        {
            // its own vessel now, not the last look (which stands while no brigade is on a distributor's power)
            var v = m.vessel;
            if (v != null && !OnGround(v))
                return Localizer.Format("#LOC_Homestead_Distributor_StatusNotGround");
            if (v != null && Brigades.KerbalismHere && !StepsCome(v))
                return Localizer.Format("#LOC_Homestead_Distributor_StatusNoSteps");
            int n = _fed.TryGetValue(pid, out var list) ? list.Count(r => r.Feed == pid) : 0;
            if (n == 0) return Localizer.Format("#LOC_Homestead_Distributor_StatusIdle", Km(m.rangeM));
            _states.TryGetValue(pid, out var s);
            if (s != null && s.Starved && s.LastKW > 0)
                return Localizer.Format("#LOC_Homestead_Distributor_StatusStarved", StepEc(s, list), Num(Math.Max(1, s.LastStepS)));
            return Localizer.Format("#LOC_Homestead_Distributor_StatusFeeds", Num(s?.LastKW ?? 0), Num(m.maxKW), n);
        }

        /// <summary>The EC a step of the distributor takes now (for the battery of its vessel at this warp).</summary>
        static string StepEc(DistributorState s, List<BrigadeRecord> list)
        {
            double kw = s.LastKW > 0 ? s.LastKW : list?.Where(r => r.Feed != 0).Sum(Brigades.PowerOf) ?? 0;
            return HomesteadUnits.Format((int)Math.Ceiling(kw * Math.Max(1, s.LastStepS)));
        }

        /// <summary>A brigade on a distributor's power, as its energy line in the «Депо» tab and its connection message say it.</summary>
        internal static string EnergyText(BrigadeRecord r)
        {
            if (r.Feed != 0 && _sites.TryGetValue(r.Feed, out var s))
                return Localizer.Format("#LOC_Homestead_Brigade_EnergyDistributor", s.Vessel);
            // fed by one not looked at yet (the seconds after a load; the editor's lines of the last save)
            if (r.Feed != 0) return Localizer.Format("#LOC_Homestead_Brigade_FromDistributor");
            return Localizer.Format("#LOC_Homestead_Brigade_EnergyDistributorNone");
        }

        /// <summary>Why a brigade on a distributor's power got none at its last step (the part's window, the «Депо» tab).</summary>
        internal static string Why(BrigadeRecord r)
        {
            if (r.Feed == 0)
                return r.FeedWhy ?? Localizer.Format("#LOC_Homestead_Distributor_WhyLooking");
            _sites.TryGetValue(r.Feed, out var site);
            string who = site?.Vessel ?? r.Feed.ToString();
            if (_states.TryGetValue(r.Feed, out var s) && s.Starved)
                return Localizer.Format("#LOC_Homestead_Distributor_WhyStarved", who,
                    StepEc(s, _fed.TryGetValue(r.Feed, out var l) ? l : null), Num(Math.Max(1, s.LastStepS)));
            if (site != null && NotStepping(site, Planetarium.GetUniversalTime()) is string dead) return dead;
            return Localizer.Format("#LOC_Homestead_Distributor_WhyStarting", who);
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>
        /// Test (MCP; the bridge's «wolf_distributors», ТЗ З9): each distributor part of the last look — its vessel, body, on the
        /// ground, cap and range, the brigades it feeds (their distance and kW; drawing now or not), its counter (balance, pending,
        /// asked, deposited, drawn, lost, steps, failed, starved, the kW and seconds of its last step, game seconds since it); then each
        /// brigade on a distributor's power — who feeds it or why none, and its steps (fed in part, fed none).
        /// </summary>
        public static string McpDistributors()
        {
            if (!ConstructionScenario.IsLoaded) return "ConstructionScenario not loaded";
            double now = Planetarium.GetUniversalTime();
            var lines = new List<string> { $"{_sites.Count} distributors at the last look, {_states.Count} counters" };
            var found = Brigades.Locate(ConstructionScenario.AllBrigades.Select(r => r.PartId));
            foreach (var site in _sites.Values.OrderBy(x => x.Pid))
            {
                _fed.TryGetValue(site.Pid, out var list);
                Demand(site.Pid, now, out double kw, out _, out int drawing);
                lines.Add($"part {site.Pid} «{site.Vessel}» {site.Body} type={site.Type} ground={site.Ground} stepping={site.Stepping} " +
                          $"late={Late(site.Pid, now)} max={Num(site.MaxKW)} kW range={Num(site.RangeM)} m " +
                          $"used={Num(site.UsedKW)} kW demand={Num(kw)} kW drawing={drawing}/{list?.Count ?? 0}");
                if (list != null)
                    foreach (var r in list)
                        lines.Add($"  feeds «{r.Vessel}» (part {r.PartId}) {Num(Brigades.PowerOf(r))} kW at {Distance(site, VesselOf(found, r)):0} m");
                if (_states.TryGetValue(site.Pid, out var s))
                    lines.Add($"  counter balance={s.Balance:0.###} pending={s.PendingEc:0.###} asked={s.AskedEc:0.###} deposited={s.DepositedEc:0.###} " +
                              $"drawn={s.DrawnEc:0.###} lost={s.LostEc:0.###} steps={s.Steps} failed={s.Failed} starved={s.Starved} skip={s.Skip} " +
                              $"lastKW={Num(s.LastKW)} lastStep={s.LastStepS:0.###} s ago={(s.LastStepUT < 0 ? "never" : $"{now - s.LastStepUT:0.#} s")}");
                else
                    lines.Add("  counter: none (no step since the load)");
            }
            foreach (var r in ConstructionScenario.AllBrigades.Where(x => x.Energy == EnergySource.Distributor))
                lines.Add($"brigade «{r.Vessel}» (part {r.PartId}) {r.Node} feed={(r.Feed == 0 ? $"none: {r.FeedWhy ?? "not looked yet"}" : r.Feed.ToString())} " +
                          $"steps={r.Step.Steps} fedShort={r.Step.FedShort} fedNone={r.Step.FedNone} lackFeed={r.Step.LackFeed} " +
                          $"credited={r.Step.CreditedS:0.##} s of asked {r.Step.AskedS:0.##} s lastAsk={(r.Step.LastAskUT < 0 ? "never" : $"{now - r.Step.LastAskUT:0.#} s ago")}");
            return string.Join("\n", lines);
        }
    }
}
