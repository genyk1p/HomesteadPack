using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The construction brigades (ECONOMY_draft.txt 24.3, Р11–Р23; stage 7, portion 7-1в): a vessel with «Модуль стройбригады»
    /// connects to the node it stands at (Р16: on the surface in the base's circle, on orbit in the node's band — the same place
    /// «Подключить» asks), its crew on the module's seats covering the professions (Р13, Р14); the node gets its CP while it is
    /// connected (Р15). Power and MaterialKits — the player's choice in the part's window (Р17 а / б / в, Р19 а / б): the node's are
    /// booked in the depot at the connection and held until it disconnects (Р20); the vessel's own are taken by Kerbalism's steps
    /// (Р18, <see cref="Step"/>); a cable distributor's power is drawn by those steps from its counter (Р17 в, Distributors).
    /// It disconnects (Р20, Р23): by the button; when its vessel is away from the node 10 s on end (KSP throws a vessel up for
    /// a moment when it loads, B-M14); when the crew on the seats no longer covers the professions; when the module is gone
    /// (the vessel recovered, destroyed, terminated). Checked once a second in every scene of ConstructionScenario and at once
    /// on a crew move. The CP it earns go to the node's work queue (7-1г, Jobs.Credit); without a work that takes them it
    /// waits and takes nothing of its own. A connected brigade lifts for the node's warehouse (Р26, portion 7-1в-3:
    /// <see cref="LiftAt"/>, Unloading.Site) and is listed under its depot in the Homestead window (<see cref="DepotLines"/>).
    /// </summary>
    internal static class Brigades
    {
        /// <summary>Р20, B-M14: away from the node this long on end disconnects.</summary>
        public const double AwaySeconds = 10;
        const float Every = 1f;
        /// <summary>After a scene loads, its vessels may not be there yet: no «module gone» before this many seconds.</summary>
        const float Settle = 3f;
        const string Power = "Power", Kits = "MaterialKits";

        static float _next, _loadedAt = -1;
        static bool _now;
        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>A crew move or a vessel change: check at the next frame.</summary>
        public static void Poke() => _now = true;

        /// <summary>The scenario has (re)loaded its records: their vessels come in a moment.</summary>
        public static void Loaded()
        {
            _loadedAt = Time.unscaledTime;
            _unseenSince.Clear();
        }

        static string Node(string body, string biome) => $"{body}:{biome}";

        static void SayOnce(string key, string text)
        {
            if (_said.Add(key)) Debug.LogError(text);
        }

        /// <summary>Whether the work queue of a node has a work that takes CP now (Jobs: begun, nothing pauses it).</summary>
        public static bool HasWork(string body, string biome) => Jobs.HasWork(body, biome);

        /// <summary>Р22, Р44: CP·days the brigade earned — its record's sum and the node's queue.</summary>
        static void Earn(BrigadeRecord r, double cpDays)
        {
            if (!(cpDays > 0)) return;
            r.CpDays += cpDays;
            // called inside a Kerbalism step too: a failure here must not skip the step's request after it
            try
            {
                Jobs.Credit(r.Body, r.Biome, cpDays);
            }
            catch (Exception e)
            {
                SayOnce("credit " + r.PartId, $"[Homestead] brigades: «{r.Vessel}»: its CP not given to the queue of {r.Node} (logged once a brigade): {e}");
            }
        }

        static double DaySeconds => Routes.Fleets.DaySeconds;

        // ------------------------------------------------------------------ the part's numbers

        static readonly Dictionary<string, Homestead_ModuleBrigade> _prefabs = new Dictionary<string, Homestead_ModuleBrigade>(StringComparer.Ordinal);

        /// <summary>The brigade module of a part's prefab (its numbers are the config's: the snapshot of an unloaded part has none);
        /// kept by name — the warehouse tab, the Homestead window and the VAB planner ask again and again (a lookup goes through
        /// every part of the game), and the game's parts do not change while it runs.</summary>
        static Homestead_ModuleBrigade Prefab(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            // a kept module destroyed since (the game's database reloaded, prefabs made anew) is looked up again: Unity's null
            if (_prefabs.TryGetValue(partName, out var m) && m != null) return m;
            m = PartLoader.getPartInfoByName(partName)?.partPrefab?.FindModuleImplementing<Homestead_ModuleBrigade>();
            // only a module found is kept: a name the game has no part of (yet) is asked again
            if (m != null) _prefabs[partName] = m;
            return m;
        }

        /// <summary>The brigade module of a part by its name (its prefab's numbers), or null.</summary>
        internal static Homestead_ModuleBrigade PrefabModule(string partName) => Prefab(partName);

        /// <summary>A record of Homestead before 0.8.85 has no part name until its first check (3 s after a scene loads): it is
        /// found now by the part's persistentId among the scene's vessels (the lift must not be 0 meanwhile).</summary>
        static void FillPartName(BrigadeRecord r)
        {
            if (!string.IsNullOrEmpty(r.PartName) || FlightGlobals.Vessels == null) return;
            if (Locate(new[] { r.PartId }).TryGetValue(r.PartId, out var at))
                r.PartName = (at.Part != null ? at.Part.partInfo?.name : at.Snap?.partName) ?? "";
        }

        /// <summary>The brigade's CP: the record's (the part's at the connection), else its prefab's.</summary>
        static double PointsOf(BrigadeRecord r) => r.Points > 0 ? r.Points : Prefab(r.PartName)?.points ?? 0;

        /// <summary>The kW the brigade uses (its prefab's powerKW, Р17); 0 — not known.</summary>
        internal static double PowerOf(BrigadeRecord r)
        {
            double kw = Prefab(r?.PartName)?.powerKW ?? 0;
            return kw > 0 && !double.IsInfinity(kw) ? kw : 0;
        }

        /// <summary>The CP of node body:biome's brigades that work now (the queue's «идёт: N CP»).</summary>
        internal static double WorkingCp(string body, string biome) =>
            ConstructionScenario.AllBrigades.Where(r => r.Body == body && r.Biome == biome && r.State == BrigadeRecord.Working).Sum(PointsOf);

        /// <summary>The CP of node body:biome's brigades at the node, working or not (the queue's estimate of days).</summary>
        internal static double CpHere(string body, string biome) =>
            ConstructionScenario.AllBrigades.Where(r => r.Body == body && r.Biome == biome && r.AwaySince < 0).Sum(PointsOf);

        static List<SeatedKerbal> Seated(IEnumerable<ProtoCrewMember> crew) =>
            (crew ?? Enumerable.Empty<ProtoCrewMember>()).Where(k => k != null).Select(k => new SeatedKerbal(k.trait, k.experienceLevel)).ToList();

        /// <summary>The professions missing, as the player reads them: «механик 1, пилот 1».</summary>
        internal static string ShortText(IEnumerable<CrewNeed> shortfall) =>
            string.Join(", ", shortfall.Select(n => $"{TraitTitle(n.Trait)} {n.Points}").ToArray());

        static string TraitTitle(string trait)
        {
            var cfg = GameDatabase.Instance?.ExperienceConfigs?.GetExperienceTraitConfig(trait);
            var title = cfg?.Title;
            return string.IsNullOrEmpty(title) ? trait : Localizer.Format(title).ToLower();
        }

        /// <summary>The depot steps a day of MaterialKits for <paramref name="kg"/> kg a day (Units.cfg); 0 — unknown (logged).</summary>
        static int KitSteps(double kg)
        {
            if (!Colonies.Units.Table.TryGet(Kits, out var info) || !(info.StepKg > 0))
            {
                SayOnce("kits-step", $"[Homestead] brigades: no depot step of {Kits} (Economy/Units.cfg) — its booking unknown");
                return 0;
            }
            return Math.Max(1, (int)Math.Round(kg / info.StepKg));
        }

        // ------------------------------------------------------------------ where

        /// <summary>The node <paramref name="vessel"/> stands at for a brigade — null, or why not (the words of «Подключить»).</summary>
        internal static string Where(Vessel vessel, out string body, out string biome)
        {
            body = vessel?.mainBody?.name;
            biome = vessel == null ? "" : Homestead_AbstractPartModule.GetVesselBiome(vessel);
            if (string.IsNullOrEmpty(biome))
                return Messenger.INVALID_SITUATION_MESSAGE;
            if (biome.StartsWith("Orbit") && biome != "Orbit")
                return Messenger.INVALID_ORBIT_SITUATION_MESSAGE + Messenger.OrbitRefusal(vessel, biome);
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.HasEstablishedDepot(body, biome))
                return Messenger.MISSING_DEPOT_MESSAGE;
            return null;
        }

        static bool Holds(Vessel vessel, string resource)
        {
            foreach (var p in vessel.parts)
                foreach (var r in p.Resources)
                    if (r.resourceName == resource && r.maxAmount > 0) return true;
            return false;
        }

        // ------------------------------------------------------------------ connect

        /// <summary>Р16: connects the brigade of module <paramref name="m"/> to the node its vessel stands at; the message.</summary>
        public static string Connect(Homestead_ModuleBrigade m)
        {
            var part = m?.part;
            var vessel = part?.vessel;
            if (vessel == null || !HighLogic.LoadedSceneIsFlight)
                return Localizer.Format("#LOC_Homestead_Brigade_NotFlight");
            if (!ConstructionScenario.IsLoaded)
                return Localizer.Format("#LOC_Homestead_Brigade_NoScenario");
            if (ConstructionScenario.BrigadeOf(part.persistentId) != null)
                return Localizer.Format("#LOC_Homestead_Brigade_Already");
            var where = Where(vessel, out string body, out string biome);
            if (where != null) return where;
            var needs = m.Needs(out string error);
            if (needs == null)
            {
                Debug.LogError($"[Homestead] brigades: {part.partInfo?.name}: crewNeeds {error} — no connection");
                return Localizer.Format("#LOC_Homestead_Brigade_BadPart");
            }
            var shortfall = BrigadeRules.Shortfall(needs, Seated(part.protoModuleCrew));
            if (shortfall.Count > 0)
                return Localizer.Format("#LOC_Homestead_Brigade_CrewShort", ShortText(shortfall));
            var energy = m.Energy;
            if (energy == EnergySource.Own && !Holds(vessel, "ElectricCharge"))
                return Localizer.Format("#LOC_Homestead_Brigade_NoOwnPower");
            uint feed = 0;
            string feedVessel = null;
            if (energy == EnergySource.Distributor)
            {
                if (!(m.powerKW > 0)) return Localizer.Format("#LOC_Homestead_Brigade_BadPart");
                // Р17 в: a distributor on the ground within its range, with room under its cap
                var why = Distributors.PickFor(vessel, m.powerKW, out feed, out feedVessel);
                if (why != null) return Localizer.Format("#LOC_Homestead_Brigade_NoDistributor", why);
            }
            if (!m.kitsFromNode && !Holds(vessel, Kits))
                return Localizer.Format("#LOC_Homestead_Brigade_NoOwnKits");
            if (!m.kitsFromNode && !(KitsPerSecond(m.kitsKgPerDay) > 0))
                return Localizer.Format("#LOC_Homestead_Brigade_BadPart");

            var booking = new Dictionary<string, int>(StringComparer.Ordinal);
            if (energy == EnergySource.Node) booking[Power] = Math.Max(1, (int)Math.Round(m.powerKW));
            if (m.kitsFromNode)
            {
                int steps = KitSteps(m.kitsKgPerDay);
                if (steps <= 0) return Localizer.Format("#LOC_Homestead_Brigade_BadPart");
                booking[Kits] = steps;
            }
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(body, biome, out var depot) || depot == null)
                return Messenger.MISSING_DEPOT_MESSAGE;
            if (booking.Count > 0 && depot.NegotiateConsumer(booking) is FailedNegotiationResult failed)
            {
                var missing = string.Join(", ", failed.MissingResources.Select(x => $"{x.Key} {HomesteadUnits.Format(x.Value)}").ToArray());
                return Localizer.Format("#LOC_Homestead_Brigade_NodeShort", Node(body, biome), missing);
            }

            double now = Planetarium.GetUniversalTime();
            var r = new BrigadeRecord
            {
                PartId = part.persistentId, PartName = part.partInfo?.name ?? "", Body = body, Biome = biome, Vessel = vessel.vesselName ?? "",
                Energy = energy, Feed = feed,
                NodeKits = m.kitsFromNode, Since = now, CountedTo = now, Points = m.points,
            };
            foreach (var kv in booking) r.Booked[kv.Key] = kv.Value;
            r.SetState(StateOf(r, true), now);
            if (!ConstructionScenario.AddBrigade(r))
            {
                Release(r.Booked, r.Node, r.Vessel, depot);
                return Localizer.Format("#LOC_Homestead_Brigade_NoScenario");
            }
            Distributors.Attach(r);
            Debug.Log($"[Homestead] brigades: «{r.Vessel}» (part {r.PartId}) connected to {r.Node}: energy {EnergySources.Word(r.Energy)}" +
                      (feed != 0 ? $" (part {feed} «{feedVessel}»)" : "") + ", " +
                      $"kits {(r.NodeKits ? "node" : "own")}, booked [{string.Join(", ", r.Booked.Select(x => $"{x.Key} {x.Value}").ToArray())}], " +
                      $"crew {string.Join(", ", part.protoModuleCrew.Select(k => $"{k.name} {k.trait} {k.experienceLevel}").ToArray())}");
            return Localizer.Format("#LOC_Homestead_Brigade_Connected", r.Vessel, r.Node, Num(m.points),
                EnergyText(r, m.powerKW, feedVessel),
                r.NodeKits ? Localizer.Format("#LOC_Homestead_Brigade_KitsNode", Num(m.kitsKgPerDay)) : Localizer.Format("#LOC_Homestead_Brigade_KitsOwn"));
        }

        static string Num(double v) => v.ToString("0.##");

        /// <summary>The brigade's power as the player reads it: the node's (<paramref name="nodeKW"/> booked; NaN — not known), its
        /// vessel's own, or a distributor's (<paramref name="feedVessel"/> — its vessel's name; null — the one feeding it now).</summary>
        static string EnergyText(BrigadeRecord r, double nodeKW, string feedVessel)
        {
            switch (r.Energy)
            {
                case EnergySource.Node:
                    return Localizer.Format("#LOC_Homestead_Brigade_EnergyNode", double.IsNaN(nodeKW) ? "?" : Num(nodeKW));
                case EnergySource.Distributor:
                    return feedVessel != null
                        ? Localizer.Format("#LOC_Homestead_Brigade_EnergyDistributor", feedVessel)
                        : Distributors.EnergyText(r);
                default:
                    return Localizer.Format("#LOC_Homestead_Brigade_EnergyOwn");
            }
        }

        // ------------------------------------------------------------------ disconnect

        /// <summary>Р23: the button. The message.</summary>
        public static string DisconnectByButton(uint partId)
        {
            var r = ConstructionScenario.BrigadeOf(partId);
            if (r == null) return Localizer.Format("#LOC_Homestead_Brigade_NotConnected");
            bool booked = r.Booked.Count > 0;
            bool freed = Disconnect(r, "the button");
            return Localizer.Format("#LOC_Homestead_Brigade_Disconnected", r.Vessel, r.Node)
                   + (booked && freed ? " " + Localizer.Format("#LOC_Homestead_Brigade_Freed") : "");
        }

        /// <summary>Counts its CP to now, gives back what the brigade held in its depot (Р20) and drops its record. A depot not there
        /// now (its node did not read: the registry keeps it and writes it back) keeps the booking for later — a pending release of
        /// the scenario, given back once the depot is there; false then.</summary>
        static bool Disconnect(BrigadeRecord r, string why)
        {
            double now = Planetarium.GetUniversalTime();
            Count(r, now);
            bool freed = true;
            if (r.Booked.Count > 0)
            {
                var reg = Routes.Fleets.Registry;
                if (reg != null && reg.TryGetDepot(r.Body, r.Biome, out var depot) && depot != null)
                    Release(r.Booked, r.Node, r.Vessel, depot);
                else
                {
                    freed = false;
                    ConstructionScenario.AddPendingRelease(r.Body, r.Biome, r.Booked);
                    Debug.LogError($"[Homestead] brigades: «{r.Vessel}» (part {r.PartId}): no depot {r.Node} now — its booking " +
                                   $"[{BookedText(r.Booked)}] kept to give back when the depot is there");
                }
                r.Booked.Clear();
            }
            // the record goes: radiation (8.6) finds no brigade of this part, which is «not working»
            ConstructionScenario.RemoveBrigade(r);
            Debug.Log($"[Homestead] brigades: «{r.Vessel}» (part {r.PartId}) disconnected from {r.Node}: {why}; worked {r.CpDays:0.###} CP·days");
            return freed;
        }

        internal static string BookedText(IDictionary<string, int> booked) =>
            string.Join(", ", booked.Select(x => $"{x.Key} {x.Value}").ToArray());

        /// <summary>A booking back to the depot's streams: straight off their outgoing (a release through NegotiateConsumer would
        /// fail where the stream is short now — a module went — and keep the booking for ever).</summary>
        internal static void Release(IDictionary<string, int> booked, string node, string who, IDepot depot)
        {
            var streams = depot.GetResources();
            foreach (var kv in booked)
            {
                var s = streams.FirstOrDefault(x => x.ResourceName == kv.Key);
                if (s == null)
                {
                    Debug.LogError($"[Homestead] brigades: «{who}»: no stream {kv.Key} at {node} — {kv.Value} not given back");
                    continue;
                }
                if (s.Outgoing < kv.Value)
                    Debug.LogError($"[Homestead] brigades: «{who}»: {kv.Key} at {node} has outgoing {s.Outgoing} < the booking {kv.Value}");
                s.Outgoing = Math.Max(0, s.Outgoing - kv.Value);
            }
        }

        // ------------------------------------------------------------------ the check

        /// <summary>Whether the scene's vessels are there to look for the brigades' parts: in flight when the game says so; in the
        /// space center and the tracking station when the vessel list holds the game's vessels (an empty list is right only for a
        /// game with none — the last vessel recovered there must still disconnect its brigade).</summary>
        internal static bool Ready()
        {
            if (_loadedAt >= 0 && Time.unscaledTime - _loadedAt < Settle) return false;
            if (HighLogic.LoadedSceneIsFlight) return FlightGlobals.ready;
            if (HighLogic.LoadedScene != GameScenes.SPACECENTER && HighLogic.LoadedScene != GameScenes.TRACKSTATION) return false;
            var vessels = FlightGlobals.Vessels;
            if (vessels == null) return false;
            return vessels.Count > 0 || (HighLogic.CurrentGame?.flightState?.protoVessels?.Count ?? 1) == 0;
        }

        /// <summary>Once a second (at once after a crew move): the Р20 check and the count of every brigade; the pending releases.</summary>
        public static void Tick()
        {
            if (!_now && Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            ConstructionScenario.TryPendingReleases();
            var list = ConstructionScenario.AllBrigades;
            if (list.Count == 0)
            {
                _now = false;
                return;
            }
            if (!Ready()) return;
            _now = false;
            double now = Planetarium.GetUniversalTime();
            var found = Locate(list.Select(r => r.PartId));
            foreach (var r in list.ToList())
            {
                try
                {
                    Check(r, now, found);
                }
                catch (Exception e)
                {
                    SayOnce("check " + r.PartId, $"[Homestead] brigades: «{r.Vessel}» (part {r.PartId}) at {r.Node} not checked " +
                                                 $"(logged once a brigade): {e}");
                }
            }
        }

        /// <summary>A part not found this long of real time on end, and at so many looks, is gone (<see cref="Gone"/>; the looks —
        /// a long frame of a loading game is not a time the part was looked for).</summary>
        const float GoneSeconds = 3f;
        const int GoneLooks = 3;
        static readonly Dictionary<string, KeyValuePair<float, int>> _unseenSince = new Dictionary<string, KeyValuePair<float, int>>(StringComparer.Ordinal);

        static string PartKey(uint pid) => "part " + pid;

        /// <summary>
        /// Whether part <paramref name="pid"/>, not found among the scene's vessels now, is gone for good: not seen
        /// <see cref="GoneSeconds"/> of real time on end. A vessel coming into the physics range is for a moment neither loaded parts
        /// nor a snapshot (2026-11-28, 7-3в: a brigade was disconnected «module gone» 0,15 s after its vessel 1,5 km away began to
        /// load) — taken as gone at once, its brigade, crane or work would go with it. <see cref="Locate"/> and <see cref="Seen"/>
        /// start the count anew when the part is there.
        /// </summary>
        internal static bool Gone(uint pid) => GoneKey(PartKey(pid));

        /// <summary>As <see cref="Gone"/>, for anything a record names (a vessel of a carry: «carry &lt;work&gt;»).</summary>
        internal static bool GoneKey(string key)
        {
            float now = Time.unscaledTime;
            if (!_unseenSince.TryGetValue(key, out var seen))
            {
                _unseenSince[key] = new KeyValuePair<float, int>(now, 1);
                return false;
            }
            int looks = seen.Value + 1;
            if (now - seen.Key < GoneSeconds || looks < GoneLooks)
            {
                _unseenSince[key] = new KeyValuePair<float, int>(seen.Key, looks);
                return false;
            }
            _unseenSince.Remove(key);
            return true;
        }

        /// <summary>Part <paramref name="pid"/> is there now (found by another look than <see cref="Locate"/>).</summary>
        internal static void Seen(uint pid) => _unseenSince.Remove(PartKey(pid));

        /// <summary>What <see cref="GoneKey"/> counts is there now.</summary>
        internal static void SeenKey(string key) => _unseenSince.Remove(key);

        /// <summary>The loaded part or the snapshot of each of <paramref name="ids"/> among the scene's vessels (a part found is
        /// <see cref="Seen"/>).</summary>
        internal static Dictionary<uint, (Part Part, ProtoPartSnapshot Snap)> Locate(IEnumerable<uint> ids)
        {
            var want = new HashSet<uint>(ids);
            var found = new Dictionary<uint, (Part, ProtoPartSnapshot)>();
            foreach (var v in FlightGlobals.Vessels)
            {
                if (v == null) continue;
                if (v.loaded)
                {
                    foreach (var p in v.parts)
                        if (p != null && want.Contains(p.persistentId)) found[p.persistentId] = (p, null);
                }
                else if (v.protoVessel?.protoPartSnapshots != null)
                {
                    foreach (var s in v.protoVessel.protoPartSnapshots)
                        if (s != null && want.Contains(s.persistentId)) found[s.persistentId] = (null, s);
                }
            }
            foreach (var id in found.Keys) _unseenSince.Remove(PartKey(id));
            return found;
        }

        static void Check(BrigadeRecord r, double now, Dictionary<uint, (Part Part, ProtoPartSnapshot Snap)> found)
        {
            if (!found.TryGetValue(r.PartId, out var at))
            {
                if (!Gone(r.PartId))
                {
                    // not seen for a moment (its vessel loading): no CP for that moment, nothing else changes
                    r.CountedTo = now;
                    return;
                }
                Disconnect(r, "the module is gone (the vessel recovered, destroyed or terminated)");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Brigade_Gone", r.Vessel, r.Node));
                return;
            }
            string partName = at.Part != null ? at.Part.partInfo?.name : at.Snap.partName;
            var module = at.Part != null ? at.Part.FindModuleImplementing<Homestead_ModuleBrigade>() : Prefab(at.Snap.partName);
            if (module == null)
            {
                Disconnect(r, $"part {partName} has no brigade module any more");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Brigade_Gone", r.Vessel, r.Node));
                return;
            }
            // a record of Homestead before 0.8.85 has no part name: its lift (Р26) and window lines need it
            if (!string.IsNullOrEmpty(partName) && r.PartName != partName) r.PartName = partName;
            // the CP of the time since the last check, by the state that held through it (a change below holds from now on)
            Count(r, now);
            var needs = module.Needs(out string needsError);
            if (needs == null)
            {
                // the part's config (a mod update), not anything the player did: the brigade stays as it is, its crew unchecked
                SayOnce("needs " + partName, $"[Homestead] brigades: {partName}: crewNeeds {needsError} — its brigades are not checked " +
                                             "for crew (logged once a part)");
            }
            else
            {
                var crew = at.Part != null ? at.Part.protoModuleCrew : at.Snap.protoModuleCrew;
                var shortfall = BrigadeRules.Shortfall(needs, Seated(crew));
                if (shortfall.Count > 0)
                {
                    Disconnect(r, $"the crew on the seats lacks {string.Join(", ", shortfall.Select(n => $"{n.Trait} {n.Points}").ToArray())}");
                    Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Brigade_CrewLeft", r.Vessel, r.Node, ShortText(shortfall)));
                    return;
                }
            }
            // Р20, B-M14: away from the node 10 s on end. An unloaded vessel too (it keeps its place or orbit — no throw at a load
            // there; and one that left and unloaded at once still goes); not known (the node's depot or its band unreadable now) —
            // the clock stands as it was.
            var vessel = at.Part != null ? at.Part.vessel : at.Snap.pVesselRef?.vesselRef;
            bool? here = At(vessel, r, out string nowAt);
            if (here == true)
                r.AwaySince = -1;
            else if (here == false)
            {
                if (r.AwaySince < 0)
                    r.AwaySince = now;
                else if (now - r.AwaySince >= AwaySeconds)
                {
                    Disconnect(r, $"its vessel away from the node {now - r.AwaySince:0.#} s (now {nowAt})");
                    Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Brigade_Left", r.Vessel, r.Node));
                    return;
                }
            }
            if (r.Points <= 0) r.Points = module.points;
            // the first seconds after a load Kerbalism has not stepped anything yet (seen 2026-11-28: the line after every start)
            bool settled = _loadedAt < 0 || Time.unscaledTime - _loadedAt > NoStepGrace;
            if (OwnAny(r) && settled && r.AwaySince < 0 && HasWork(r.Body, r.Biome) && !Stepped(r, now) && now - r.Since > StepStale)
                SayOnce("nostep " + r.PartId, $"[Homestead] brigades: «{r.Vessel}» (part {r.PartId}) on its vessel's own power or kits " +
                                              $"is not stepped by Kerbalism (vessel type {vessel?.vesselType}; a vessel it does not simulate) — " +
                                              "it waits, takes nothing, earns nothing (logged once a brigade)");
            r.SetState(StateOf(r, r.AwaySince < 0), now);
        }

        /// <summary>Whether <paramref name="vessel"/> stands at the brigade's node: true, false, or null — not known now (no registry;
        /// the node's depot not read — depots are never removed; an orbit's band not checked). <paramref name="nowAt"/> — where it is,
        /// for KSP.log. GetVesselBiome is safe for an unloaded vessel: its landed and splashed checks act on a loaded one only.</summary>
        static bool? At(Vessel vessel, BrigadeRecord r, out string nowAt) => AtNode(vessel, r.Body, r.Biome, out nowAt);

        /// <summary>Whether <paramref name="vessel"/> stands at node <paramref name="nodeBody"/>:<paramref name="nodeBiome"/> — as
        /// <see cref="At"/> (a crane's vessel too, Cranes).</summary>
        internal static bool? AtNode(Vessel vessel, string nodeBody, string nodeBiome, out string nowAt)
        {
            nowAt = "?";
            var reg = Routes.Fleets.Registry;
            if (vessel == null || reg == null || !reg.HasEstablishedDepot(nodeBody, nodeBiome)) return null;
            string body = vessel.mainBody?.name;
            string biome = Homestead_AbstractPartModule.GetVesselBiome(vessel);
            nowAt = $"{body}:{biome}";
            if (biome != null && biome.EndsWith(Colonies.Core.OrbitBand.Unknown)) return null;
            return body == nodeBody && biome == nodeBiome;
        }

        /// <summary>
        /// The game gives a part arriving with the id of a part already in the scene a new one (FlightGlobals.CheckPartpersistentId:
        /// the same craft launched again, a vessel loaded or docked whose ids collide) — the part already there keeps its id. A record
        /// of <paramref name="oldId"/> follows to the new id only if no part of its name (<paramref name="partName"/>; "" — any) has
        /// <paramref name="oldId"/> now: else the arriving copy would take the deployed crane, the connected brigade, the queued work.
        /// </summary>
        internal static bool StillThere(uint oldId, string partName)
        {
            if (FlightGlobals.Vessels == null) return false;
            // every part with the old id (two may have it in this moment), not one of them
            foreach (var v in FlightGlobals.Vessels)
            {
                if (v == null) continue;
                if (v.loaded)
                {
                    foreach (var p in v.parts)
                        if (p != null && p.persistentId == oldId && (string.IsNullOrEmpty(partName) || p.partInfo?.name == partName)) return true;
                }
                else if (v.protoVessel?.protoPartSnapshots != null)
                {
                    foreach (var s in v.protoVessel.protoPartSnapshots)
                        if (s != null && s.persistentId == oldId && (string.IsNullOrEmpty(partName) || s.partName == partName)) return true;
                }
            }
            return false;
        }

        /// <summary>The points a brigade module part <paramref name="partName"/> needs (its prefab's crewNeeds); null — not a brigade
        /// module, or its needs do not read.</summary>
        internal static List<CrewNeed> NeedsOf(string partName) => Prefab(partName)?.Needs(out _);

        /// <summary>Radiation's state (8.6): working — at its node, the node has work for its CP, and both its power and its
        /// MaterialKits are there (the node's — booked; the vessel's own — its last step was met, Core/BrigadeEnergy);
        /// else waiting.</summary>
        static string StateOf(BrigadeRecord r, bool here) =>
            here && HasWork(r.Body, r.Biome) && (!OwnAny(r) || !r.Step.Starved && Stepped(r, Planetarium.GetUniversalTime()))
                ? BrigadeRecord.Working : BrigadeRecord.Waiting;

        /// <summary>Р22: CP·days by the scenario's clock since the last count, by the state that held through that time — for a
        /// brigade on the node's power and kits; one on its vessel's own is credited by its steps (<see cref="Step"/>).</summary>
        static void Count(BrigadeRecord r, double now)
        {
            if (r.CountedTo < 0 || r.CountedTo > now) r.CountedTo = now;
            double dt = now - r.CountedTo;
            r.CountedTo = now;
            if (!OwnAny(r) && r.State == BrigadeRecord.Working && r.Points > 0 && dt > 0 && DaySeconds > 0)
                Earn(r, r.Points * dt / DaySeconds);
        }

        // ------------------------------------------------------------------ the vessel's own power and kits (Р17 б, Р18, Р19 б)

        static bool? _kerbalism;

        /// <summary>Kerbalism is in the game: it steps the brigades' own power and kits (ResourceUpdate, BackgroundUpdate of the
        /// module); without it a loaded vessel's brigade takes them the stock way each physics frame, an unloaded one gets nothing.</summary>
        internal static bool KerbalismHere =>
            _kerbalism ?? (_kerbalism = AssemblyLoader.loadedAssemblies.Any(a => a.name == "Kerbalism")).Value;

        /// <summary>The brigade takes its power or its kits (or both) from its vessel, or its power from a cable distributor: its
        /// CP come from its steps, not the clock.</summary>
        internal static bool OwnAny(BrigadeRecord r) => !r.NodeEnergy || !r.NodeKits;

        const string EC = "ElectricCharge";

        /// <summary>MaterialKits units a second for <paramref name="kgPerDay"/> (the resource's density); 0 — unknown (logged once).</summary>
        internal static double KitsPerSecond(double kgPerDay)
        {
            var def = PartResourceLibrary.Instance?.GetDefinition(Kits);
            if (def == null || !(def.density > 0) || !(DaySeconds > 0))
            {
                SayOnce("kits-density", $"[Homestead] brigades: no density of {Kits} — a brigade on the vessel's kits asks none");
                return 0;
            }
            return kgPerDay / (def.density * 1000) / DaySeconds;
        }

        static double Amount(IDictionary<string, double> available, string resource) =>
            available != null && available.TryGetValue(resource, out double v) ? v : 0;

        /// <summary>
        /// One Kerbalism step of a brigade on its vessel's own power or kits (Р18; the rule — Core/BrigadeEnergy): checks the step
        /// asked before by what the vessel has now (above 0 — met in full) and credits its CP·days; then asks this step's rates
        /// (EC 1 a second per kW; MaterialKits by the day), if the brigade works (at its node, the node has work — without work it
        /// takes nothing) and the step after a failed one is not the battery's. On a distributor's power (Р17 в) the step's power is
        /// drawn from the distributor's counter at once (not the vessel's EC): the step is credited by the share it got, and its
        /// kits are asked by that share (none got — none asked). <paramref name="numbers"/> — the module (the prefab's for an
        /// unloaded part).
        /// </summary>
        internal static void Step(BrigadeRecord r, Homestead_ModuleBrigade numbers, IDictionary<string, double> available,
                                  List<KeyValuePair<string, double>> requests, double elapsed)
        {
            if (r == null || numbers == null || requests == null || !OwnAny(r)) return;
            r.Step.LastStepUT = Planetarium.GetUniversalTime();
            bool working = r.AwaySince < 0 && HasWork(r.Body, r.Biome);
            // the kits' rate unknown (no density) — none taken, so no work on them either (they would come for free)
            double kitsRate = r.NodeKits ? 0 : KitsPerSecond(numbers.kitsKgPerDay);
            // the node's power and a distributor's are not the vessel's EC
            bool ecOk = r.Energy != EnergySource.Own || Amount(available, EC) > BrigadeEnergy.Empty;
            bool kitsOk = r.NodeKits || (kitsRate > 0 && Amount(available, Kits) > BrigadeEnergy.Empty);
            double credited = BrigadeEnergy.Advance(r.Step, working, ecOk, kitsOk, elapsed, out bool ask);
            double points = r.Points > 0 ? r.Points : numbers.points;
            if (credited > 0 && DaySeconds > 0)
                Earn(r, points * credited / DaySeconds);
            if (!ask)
            {
                // not drawing now: out of its distributor's demand at once (Distributors.Demand), or its EC would be asked in vain
                r.Step.LastAskUT = -1;
                return;
            }
            r.Step.LastAskUT = r.Step.LastStepUT;
            double share = 1;
            if (r.Energy == EnergySource.Distributor)
            {
                double want = numbers.powerKW * elapsed;
                share = want > 0 ? Distributors.Draw(r, want) / want : 0;
                BrigadeEnergy.Fed(r.Step, share);
                if (!(share > 0)) return;
            }
            if (r.Energy == EnergySource.Own)
                requests.Add(new KeyValuePair<string, double>(EC, -numbers.powerKW));
            if (!r.NodeKits)
                requests.Add(new KeyValuePair<string, double>(Kits, -kitsRate * share));
        }

        /// <summary>Without Kerbalism, a loaded vessel, each physics frame (Р18 as written for a loaded part): the brigade takes this
        /// frame's power and kits the stock way (a distributor's power — from its counter, Р17 в); its CP of the frame are CP × the
        /// share it got (the smaller of the two).</summary>
        internal static void StockStep(BrigadeRecord r, Homestead_ModuleBrigade m, double dt)
        {
            if (r == null || m?.part == null || !OwnAny(r) || !(dt > 0)) return;
            r.Step.LastStepUT = Planetarium.GetUniversalTime();
            r.Step.LastStepS = dt;
            r.Step.Steps++;
            if (!(r.AwaySince < 0 && HasWork(r.Body, r.Biome)))
            {
                r.Step.LastAskUT = -1;
                return;
            }
            double needEc = r.Energy == EnergySource.Own ? m.powerKW * dt : 0;
            double needKits = r.NodeKits ? 0 : KitsPerSecond(m.kitsKgPerDay) * dt;
            // both looked at first: one missing must not burn the other in vain
            m.part.GetConnectedResourceTotals(PartResourceLibrary.Instance.GetDefinition(EC).id, out double haveEc, out _);
            double haveKits = 0;
            var kitsDef = PartResourceLibrary.Instance.GetDefinition(Kits);
            if (kitsDef != null) m.part.GetConnectedResourceTotals(kitsDef.id, out haveKits, out _);
            bool lackEc = r.Energy == EnergySource.Own && haveEc <= BrigadeEnergy.Empty;
            bool lackKits = !r.NodeKits && (!(needKits > 0) || haveKits <= BrigadeEnergy.Empty);
            bool fed = r.Energy == EnergySource.Distributor;
            double ecShare = 1, kitsShare = 1;
            r.Step.LastAskUT = !lackEc && !lackKits ? r.Step.LastStepUT : -1;
            if (!lackEc && !lackKits)
            {
                if (fed)
                {
                    double want = m.powerKW * dt;
                    ecShare = want > 0 ? Math.Min(1, Distributors.Draw(r, want) / want) : 0;
                }
                else if (needEc > 0) ecShare = m.part.RequestResource(EC, needEc) / needEc;
                // on a distributor's power the kits by the share it gave (none — none taken)
                double kitsAsk = fed ? needKits * ecShare : needKits;
                if (kitsAsk > 0) Acceptance.AcceptanceRun.Touched(m.vessel);
                if (kitsAsk > 0) kitsShare = m.part.RequestResource(Kits, kitsAsk) / needKits;
                else if (needKits > 0) kitsShare = 0;
            }
            else
                ecShare = kitsShare = 0;
            double share = Math.Max(0, Math.Min(1, Math.Min(ecShare, kitsShare)));
            r.Step.Starved = share < BrigadeEnergy.FullShare;
            // what stopped it: the distributor gave nothing, the vessel's own EC, its kits (a share of kits cut by the
            // distributor's share is the distributor's)
            r.Step.LackFeed = fed && !lackKits && ecShare <= 0;
            r.Step.LackEc = !fed && (lackEc || ecShare < BrigadeEnergy.FullShare);
            r.Step.LackKits = lackKits || (kitsShare < BrigadeEnergy.FullShare && !(fed && ecShare < BrigadeEnergy.FullShare));
            if (share > 0 && DaySeconds > 0)
                Earn(r, (r.Points > 0 ? r.Points : m.points) * share * dt / DaySeconds);
        }

        /// <summary>A brigade on its vessel's own was stepped lately (Kerbalism steps a vessel it simulates: not one typed debris,
        /// say — then its own power is never taken, and it must not look «working»).</summary>
        internal static bool Stepped(BrigadeRecord r, double now) =>
            r.Step.LastStepUT >= 0 && now - r.Step.LastStepUT <= Math.Max(StepStale, 3 * r.Step.LastStepS);

        /// <summary>Game seconds without a step after which a brigade on its own is taken as not stepped (Kerbalism holds an
        /// unloaded vessel's background up to 120 s at a time).</summary>
        const double StepStale = 300;

        /// <summary>Real seconds after the scenario loads before «not stepped by Kerbalism» is said (the game's time of the brigade
        /// since its connection is long then, its steps since the load not begun).</summary>
        const float NoStepGrace = 30f;

        // ------------------------------------------------------------------ for the part's window

        /// <summary>The status line of the part's window.</summary>
        public static string Status(Homestead_ModuleBrigade m)
        {
            var r = m?.part == null ? null : ConstructionScenario.BrigadeOf(m.part.persistentId);
            if (r == null) return Localizer.Format("#LOC_Homestead_Brigade_StatusOff");
            return Status(r, m.points, m.powerKW, r.Node);
        }

        /// <summary>The state of a connected brigade as the player reads it, after <paramref name="label"/> — its node in the part's
        /// window, its vessel in the depot's lines of the Homestead window.</summary>
        static string Status(BrigadeRecord r, double points, double powerKW, string label)
        {
            if (r.AwaySince >= 0)
                return Localizer.Format("#LOC_Homestead_Brigade_StatusAway", label,
                    Math.Ceiling(Math.Max(0, AwaySeconds - (Planetarium.GetUniversalTime() - r.AwaySince))).ToString("0"));
            if (r.State == BrigadeRecord.Working)
                return Localizer.Format("#LOC_Homestead_Brigade_StatusWorking", label, Num(points));
            if (OwnAny(r) && HasWork(r.Body, r.Biome) && !Stepped(r, Planetarium.GetUniversalTime()))
                return Localizer.Format("#LOC_Homestead_Brigade_StatusNoSteps", label);
            if (OwnAny(r) && r.Step.Starved && HasWork(r.Body, r.Biome))
            {
                // Р17 в: its distributor gave nothing — why
                if (r.Step.LackFeed)
                    return Localizer.Format("#LOC_Homestead_Brigade_StatusNoFeed", label, Distributors.Why(r));
                // Р18: what a step needs, for the battery at this warp
                if (r.Step.LackEc)
                    return Localizer.Format("#LOC_Homestead_Brigade_StatusNoEc", label,
                        HomesteadUnits.Format((int)Math.Ceiling(powerKW * Math.Max(1, r.Step.LastStepS))),
                        Math.Ceiling(Math.Max(1, r.Step.LastStepS)).ToString("0"));
                if (r.Step.LackKits)
                    return Localizer.Format("#LOC_Homestead_Brigade_StatusNoKits", label);
            }
            return Localizer.Format("#LOC_Homestead_Brigade_StatusWaiting", label);
        }

        // ------------------------------------------------------------------ the node: the lift for its warehouse, the window's lines

        /// <summary>
        /// Р26: the lift a brigade connected to node body:biome gives its warehouse, kN — the largest of them (a piece is lifted by
        /// one brigade, Р32: «the largest of»), with its vessel's name in <paramref name="vessel"/>; 0 and null — none. Also at CP = 0
        /// (no work, no power, no kits): the lift is the brigade's, not its work's. A brigade whose vessel is away from the node now
        /// (the 10 s before it disconnects) lifts nothing. In the editor, where ConstructionScenario is not, — the brigades of the
        /// game's last save (the VAB's planner asks what «Подключить» would refuse). A failure — 0 (the kerbals' lift then), logged once.
        /// </summary>
        internal static double LiftAt(string body, string biome, out string vessel)
        {
            vessel = null;
            double best = 0;
            try
            {
                if (ConstructionScenario.IsLoaded)
                {
                    foreach (var r in ConstructionScenario.AllBrigades)
                    {
                        if (r.Body != body || r.Biome != biome || r.AwaySince >= 0) continue;
                        FillPartName(r);
                        double kn = LiftOf(r.PartName);
                        if (kn > best)
                        {
                            best = kn;
                            vessel = r.Vessel;
                        }
                    }
                }
                else
                {
                    foreach (var r in SavedRecords(body, biome))
                    {
                        double kn = LiftOf(r.PartName);
                        if (kn > best)
                        {
                            best = kn;
                            vessel = r.Vessel;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                SayOnce("lift", $"[Homestead] brigades: the lift of the brigades at {Node(body, biome)} not read — the warehouse counts " +
                                $"the kerbals' only (logged once): {e}");
                vessel = null;
                return 0;
            }
            return best;
        }

        /// <summary>The brigades of node body:biome in the game's last save — for the editor, where ConstructionScenario is not:
        /// read as the scenario reads them (a node it keeps unread — broken, a part's second record — counts nowhere, so not here
        /// either).</summary>
        static List<BrigadeRecord> SavedRecords(string body, string biome)
        {
            var list = new List<BrigadeRecord>();
            var data = HighLogic.CurrentGame?.scenarios?.FirstOrDefault(s => s?.moduleName == nameof(ConstructionScenario))?.GetData();
            if (data == null) return list;
            var seen = new HashSet<uint>();
            foreach (var n in data.GetNodes(BrigadeRecord.NodeName))
            {
                if (n.GetValue("body") != body || n.GetValue("biome") != biome) continue;
                var r = BrigadeRecord.Load(n, out _, new List<string>());
                if (r != null && seen.Add(r.PartId)) list.Add(r);
            }
            return list;
        }

        /// <summary>The lift of a brigade module part, kN (its prefab's liftKN); 0 — not known.</summary>
        static double LiftOf(string partName)
        {
            double kn = Prefab(partName)?.liftKN ?? 0;
            return kn > 0 && !double.IsInfinity(kn) ? kn : 0;
        }

        /// <summary>How many brigades are connected to node body:biome (in the editor — those of the last save). The colonies
        /// window says it on the depot's line: the lines of <see cref="DepotLines"/> hold the cranes too.</summary>
        internal static int CountAt(string body, string biome) =>
            ConstructionScenario.IsLoaded
                ? ConstructionScenario.AllBrigades.Count(r => r.Body == body && r.Biome == biome)
                : SavedRecords(body, biome).Count;

        /// <summary>
        /// The brigades of node body:biome in the «Депо» tab of the Homestead window, under its residents, with the level of each
        /// line's indent: a heading (0) — how many, the CP at work now, the lift for the warehouse (Р26); then for each brigade its
        /// vessel and state (1; as the part's window says it: working, waiting for work, for its vessel's power or kits, away) and
        /// its power and kits (2); then the node's cranes (Cranes.DepotLines, 7.3). Empty — none there. In the editor (no
        /// ConstructionScenario) — the brigades of the last save, with the state it holds (working or waiting, no reason: the steps and
        /// the work are not there), and no cranes.
        /// </summary>
        internal static List<KeyValuePair<int, string>> DepotLines(string body, string biome)
        {
            var lines = new List<KeyValuePair<int, string>>();
            bool saved = !ConstructionScenario.IsLoaded;
            var here = (saved ? SavedRecords(body, biome) : ConstructionScenario.AllBrigades.Where(r => r.Body == body && r.Biome == biome))
                .OrderBy(r => r.Since).ToList();
            // the node's cranes under its brigades (7.3)
            if (here.Count == 0) return Cranes.DepotLines(body, biome);
            double working = here.Where(r => r.State == BrigadeRecord.Working).Sum(PointsOf);
            // on orbit and on Kerbin's ground the warehouse has no weight limit at all: no number there
            string lift = Unloading.NoWeightLimit(body, biome)
                ? Localizer.Format("#LOC_Homestead_Store_LiftFree")
                : Unloading.Kn(LiftAt(body, biome, out _));
            lines.Add(new KeyValuePair<int, string>(0, Localizer.Format("#LOC_Homestead_Depot_Brigades", here.Count, Num(working), lift)));
            foreach (var r in here)
            {
                var numbers = Prefab(r.PartName);
                lines.Add(new KeyValuePair<int, string>(1, saved
                    ? Localizer.Format(r.State == BrigadeRecord.Working ? "#LOC_Homestead_Brigade_StatusWorking" : "#LOC_Homestead_Brigade_StatusSaved",
                        $"«{r.Vessel}»", Num(PointsOf(r)))
                    : Status(r, PointsOf(r), numbers?.powerKW ?? 0, $"«{r.Vessel}»")));
                string energy = EnergyText(r, r.Booked.TryGetValue(Power, out int kw) ? kw : double.NaN, null);
                string kits = r.NodeKits
                    ? Localizer.Format("#LOC_Homestead_Brigade_KitsNode", numbers != null ? Num(numbers.kitsKgPerDay) : "?")
                    : Localizer.Format("#LOC_Homestead_Brigade_KitsOwn");
                lines.Add(new KeyValuePair<int, string>(2, Localizer.Format("#LOC_Homestead_Depot_BrigadeSupply", energy, kits)));
            }
            lines.AddRange(Cranes.DepotLines(body, biome));
            return lines;
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>The game gave a part a new persistentId (two parts with one id met — <see cref="StillThere"/>): its brigade
        /// record follows it, or the next check would find «no module» and disconnect it.</summary>
        internal static void PartIdChanged(uint oldId, uint newId)
        {
            var r = ConstructionScenario.BrigadeOf(oldId);
            if (r == null || oldId == newId) return;
            if (StillThere(oldId, r.PartName))
            {
                Debug.Log($"[Homestead] brigades: a part arriving with id {oldId} got {newId}; «{r.Vessel}»'s module keeps {oldId}");
                return;
            }
            if (ConstructionScenario.BrigadeOf(newId) != null)
            {
                Debug.LogError($"[Homestead] brigades: part {oldId} became {newId}, which has a brigade of its own — the record stays");
                return;
            }
            r.PartId = newId;
            Debug.Log($"[Homestead] brigades: «{r.Vessel}»: its module part {oldId} is now {newId}");
        }

        /// <summary>
        /// Test (MCP; the bridge's «wolf_brigades», ТЗ З9): the brigades, a line each — the record (part, vessel, node, power and
        /// kits, booking, state, CP·days, away, the state changes, Kerbalism's steps), the lift its part gives (Р26) and the
        /// part's window line; then each node with brigades — its lift for the warehouse and who gives it, and the lines of the
        /// «Депо» tab. <paramref name="node"/> — a part of «body:biome» (case ignored); "" — all.
        /// </summary>
        public static string McpBrigades(string node)
        {
            if (!ConstructionScenario.IsLoaded) return "ConstructionScenario not loaded";
            string want = node ?? "";
            var list = ConstructionScenario.AllBrigades.Where(r => r.Node.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var working = ConstructionScenario.AllJobs.Where(j => j.Goes).Select(j => j.Node).Distinct().ToArray();
            var lines = new List<string> { $"{list.Count} of {ConstructionScenario.AllBrigades.Count} brigades; work at [{string.Join(", ", working)}]" };
            foreach (var r in list)
                lines.Add($"part {r.PartId} {(string.IsNullOrEmpty(r.PartName) ? "?" : r.PartName)} «{r.Vessel}» {r.Node} " +
                          $"energy={EnergySources.Word(r.Energy)}{(r.Energy == EnergySource.Distributor ? $"(feed {(r.Feed == 0 ? "none" : r.Feed.ToString())})" : "")} " +
                          $"kits={(r.NodeKits ? "node" : "own")} " +
                          $"booked=[{BookedText(r.Booked)}] state={r.State} cp={PointsOf(r):0.##} cpDays={r.CpDays:0.######} " +
                          $"lift={LiftOf(r.PartName):0.##} kN away={(r.AwaySince < 0 ? "no" : $"{Planetarium.GetUniversalTime() - r.AwaySince:0.#} s")} " +
                          $"transitions={r.Transitions.Count} last={(r.Transitions.Count > 0 ? $"{r.Transitions.Last().Value}@{r.Transitions.Last().Key:0}" : "-")} " +
                          $"steps={r.Step.Steps} asked={r.Step.AskedS:0.##} s credited={r.Step.CreditedS:0.##} s failed={r.Step.Failed} " +
                          $"starved={r.Step.Starved} lastStep={r.Step.LastStepS:0.###} s | " +
                          Status(r, PointsOf(r), Prefab(r.PartName)?.powerKW ?? 0, r.Node));
            foreach (var g in list.GroupBy(r => (r.Body, r.Biome)).OrderBy(g => g.Key.Body + ":" + g.Key.Biome, StringComparer.Ordinal))
            {
                double lift = LiftAt(g.Key.Body, g.Key.Biome, out string who);
                lines.Add($"node {g.Key.Body}:{g.Key.Biome}: lift {lift:0.##} kN by «{who ?? "-"}»");
                lines.AddRange(DepotLines(g.Key.Body, g.Key.Biome).Select(l => new string(' ', 2 + 2 * l.Key) + l.Value));
            }
            return string.Join("\n", lines);
        }

        /// <summary>Test (MCP): what lifts a piece at the warehouse of body:biome for <paramref name="kerbals"/> aboard (Р32) —
        /// Unloading.Site as the warehouse tab, the unloading and the loading ask it.</summary>
        public static string McpLift(string body, string biome, int kerbals)
        {
            var site = Unloading.Site(FlightGlobals.GetBodyByName(body), biome, kerbals, false);
            return $"{Node(body, biome)} kerbals={kerbals}: lift={site.LiftKN:0.###} kN brigade={site.BrigadeKN:0.##} kN «{site.Brigade ?? "-"}» " +
                   $"noLimit={site.NoWeightLimit} g={site.G:0.###} | {Unloading.Lifters(kerbals, site)}";
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): hires kerbals into the roster, available — «Mechanic:1,Technician:0,…»
        /// (profession:stars); their names, comma-separated.</summary>
        public static string McpHire(string spec)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return "no game";
            var names = new List<string>();
            foreach (var item in (spec ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var bits = item.Split(':');
                int level = 0;
                if (bits.Length > 1 && !int.TryParse(bits[1].Trim(), out level)) return $"«{item}»: stars not a number";
                var k = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                KerbalRoster.SetExperienceTrait(k, bits[0].Trim());
                // stars as the academy gives them (an entry of the career log): the game counts the level from the log again at
                // every load, a level set alone is gone after it
                if (level > 0) Training.TrainingRules.GrantTrainedLevel(k, level);
                k.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                names.Add(k.name);
            }
            return string.Join(",", names.ToArray());
        }

        /// <summary>Test (MCP): the depot's stream of a resource at a node — incoming, outgoing, available.</summary>
        public static string McpStream(string body, string biome, string resource)
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(body, biome, out var depot) || depot == null) return $"no depot {Node(body, biome)}";
            var s = depot.GetResources().FirstOrDefault(x => x.ResourceName == resource);
            return s == null ? $"{Node(body, biome)}: no stream {resource}" : $"{Node(body, biome)} {resource}: in {s.Incoming} out {s.Outgoing} free {s.Available}";
        }

        /// <summary>Test (MCP, god mode, mcp_* saves only): the depot of body:biome gets <paramref name="steps"/> steps a day more of
        /// <paramref name="resource"/> (a provider out of nothing — as a plant that is not there); negative — takes them back off
        /// what is free. Then the stream as <see cref="McpStream"/> says it.</summary>
        public static string McpStreamGive(string body, string biome, string resource, int steps)
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(body, biome, out var depot) || depot == null) return $"no depot {Node(body, biome)}";
            var change = new Dictionary<string, int>(StringComparer.Ordinal) { [resource] = Math.Abs(steps) };
            var r = steps >= 0 ? depot.NegotiateProvider(change) : depot.NegotiateConsumer(change);
            Debug.Log($"[Homestead] MCP: {Node(body, biome)} {resource} {steps:+0;-0} steps a day ({r.GetType().Name})");
            return (r is FailedNegotiationResult ? "failed; " : "") + McpStream(body, biome, resource);
        }
    }
}
