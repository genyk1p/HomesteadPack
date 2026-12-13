using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Contracts;
using Homestead.Discovery.Core;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;

namespace Homestead.Discovery
{
    /// <summary>
    /// The discoveries of this game (todo/discovery-tz.md ДС-1, ДС-2, ДС-5, ДС-6): which bodies are open, what each telescope part has
    /// watched, who observes close up at a star. It hides the rest — the stock's level of knowledge of a body (no name, orbit or
    /// target), its icon on the map, the contracts that name it —, looks at the vessels near hidden bodies every quarter of a day,
    /// and opens a body when its data have come home. In the save:
    ///   SCENARIO { name = DiscoveryScenario; version; OPEN { body; how; ut } … SCOPE { part; star; target; watched; last } … NEAR { star; vessel; body } …
    ///     PROGRESS { &lt;body&gt; = &lt;share&gt; } MIGRATION {…} }
    /// MIGRATION is written by tools/discovery/kz2_migrate.py into a career brought over from Research Bodies: what it gave back and
    /// took off — told to the player once (<see cref="TellMigration"/>).
    /// A save without <c>version</c> is seen for the first time: what Research Bodies had opened in it stays open, and the bodies the
    /// player has reached or has a vessel at (<see cref="FirstTime"/>).
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.SPACECENTER, GameScenes.FLIGHT, GameScenes.TRACKSTATION, GameScenes.EDITOR)]
    public class DiscoveryScenario : ScenarioModule
    {
        public static DiscoveryScenario Instance { get; private set; }
        internal DiscoveryStore Store { get; private set; } = new DiscoveryStore();

        const int Version = 1;
        /// <summary>The vessels near hidden bodies and the data come home are looked at this often, of a game day; and at least so
        /// often of real time, s.</summary>
        const double TickDays = 0.25;
        const float TickEvery = 10;

        bool _first;
        double _tickUt = -1;
        float _nextTick;
        string _failed;
        /// <summary>Nodes of the save that did not read: kept as they were.</summary>
        readonly List<ConfigNode> _unread = new List<ConfigNode>();
        /// <summary>The vessels told once this session that their drives have no room (the scenario is made anew in every scene).</summary>
        static readonly HashSet<string> _noRoom = new HashSet<string>(StringComparer.Ordinal);
        Coroutine _icons;
        ConfigNode _migration;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Discovery_" + key, args);

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
            GameEvents.OnMapEntered.Add(OnMap);
            GameEvents.Contract.onOffered.Add(OnOffered);
            GameEvents.onVesselSOIChanged.Add(OnSoi);
            GameEvents.onVesselRecovered.Add(OnRecovered);
            GameEvents.OnGameSettingsApplied.Add(OnSettings);
        }

        void OnDestroy()
        {
            GameEvents.OnMapEntered.Remove(OnMap);
            GameEvents.Contract.onOffered.Remove(OnOffered);
            GameEvents.onVesselSOIChanged.Remove(OnSoi);
            GameEvents.onVesselRecovered.Remove(OnRecovered);
            GameEvents.OnGameSettingsApplied.Remove(OnSettings);
            if (Instance == this) Instance = null;
        }

        // instance handlers: a static one breaks EventData.Add (memory reference_ksp_gameevents_instance)
        void OnSoi(GameEvents.HostedFromToAction<Vessel, CelestialBody> a) => _nextTick = 0;
        void OnRecovered(ProtoVessel pv, bool quick) => _nextTick = 0;

        void OnSettings()
        {
            ApplyLevels();
            OnMap();
        }

        // ------------------------------------------------------------------ the save

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            var st = new DiscoveryStore();
            _unread.Clear();
            _migration = null;
            _first = !node.HasValue("version");
            foreach (var n in node.GetNodes())
            {
                try
                {
                    switch (n.name)
                    {
                        case "OPEN":
                            var o = new OpenBody { Name = Need(n, "body"), Ut = Number(n, "ut") };
                            if (!Enum.TryParse(n.GetValue("how"), out o.How)) o.How = OpenHow.Transfer;
                            st.Open[o.Name] = o;
                            break;
                        case "SCOPE":
                            var r = st.Scope(uint.Parse(Need(n, "part"), CultureInfo.InvariantCulture));
                            r.Star = n.GetValue("star") ?? "";
                            r.Target = n.GetValue("target") ?? "";
                            r.WatchedS = Math.Max(0, Number(n, "watched"));
                            r.LastUt = n.HasValue("last") ? Number(n, "last") : 0;
                            break;
                        case "NEAR":
                            var near = new NearRecord { Star = Need(n, "star"), Vessel = Need(n, "vessel"), Body = Need(n, "body") };
                            st.Near[near.Star] = near;
                            break;
                        case "PROGRESS":
                            foreach (ConfigNode.Value v in n.values)
                                st.Progress[v.name] = double.Parse(v.value, NumberStyles.Float, CultureInfo.InvariantCulture);
                            break;
                        case "MIGRATION":
                            _migration = n.CreateCopy();
                            break;
                        default:
                            _unread.Add(n.CreateCopy());
                            break;
                    }
                }
                catch (Exception e)
                {
                    _unread.Add(n.CreateCopy());
                    Debug.LogError(Discoveries.Log + $"a {n.name} in the save not read ({e.Message}) — kept as it was:\n{n}");
                }
            }
            Store = st;
            _tickUt = -1;
        }

        static string Need(ConfigNode n, string key)
        {
            string v = n.GetValue(key);
            if (string.IsNullOrEmpty(v)) throw new FormatException("no " + key);
            return v;
        }

        static double Number(ConfigNode n, string key) => double.Parse(Need(n, key), NumberStyles.Float, CultureInfo.InvariantCulture);

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            // not looked at yet (the discovery sleeps: Research Bodies here): the save stays «seen for the first time»
            if (!_first) node.AddValue("version", Version);
            string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            foreach (var o in Store.Open.Values.OrderBy(o => o.Ut))
            {
                var n = node.AddNode("OPEN");
                n.AddValue("body", o.Name);
                n.AddValue("how", o.How);
                n.AddValue("ut", R(o.Ut));
            }
            foreach (var r in Store.Scopes.Values)
            {
                var n = node.AddNode("SCOPE");
                n.AddValue("part", r.PartId);
                n.AddValue("star", r.Star ?? "");
                n.AddValue("target", r.Target ?? "");
                n.AddValue("watched", R(r.WatchedS));
                n.AddValue("last", R(r.LastUt));
            }
            foreach (var near in Store.Near.Values)
            {
                var n = node.AddNode("NEAR");
                n.AddValue("star", near.Star);
                n.AddValue("vessel", near.Vessel);
                n.AddValue("body", near.Body);
            }
            if (Store.Progress.Count > 0)
            {
                var n = node.AddNode("PROGRESS");
                foreach (var kv in Store.Progress) n.AddValue(kv.Key, R(kv.Value));
            }
            if (_migration != null) node.AddNode(_migration.CreateCopy());
            foreach (var n in _unread) node.AddNode(n.CreateCopy());
        }

        /// <summary>ДС-13, ДС-14: a career brought over from Research Bodies — what came back and what was taken off, said once
        /// (and to the career's journal).</summary>
        void TellMigration()
        {
            if (_migration == null || _migration.GetValue("told") == "True") return;
            _migration.SetValue("told", "True", true);
            double Of(string key) => _migration.HasValue(key) ? Number(_migration, key) : 0;
            double funds = Of("funds"), pool = Of("fromPool"), nodes = Of("fromNodes"), left = Of("left");
            var closed = _migration.GetValues("node");
            string F(double v) => UI.Core.NumberFormat.Number(v, 0, Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru"));
            var names = closed.Select(id => ResearchAndDevelopment.GetTechnologyTitle(id) is string t && t.Length > 0 ? t : id).ToArray();
            string text = UI.HsText.Format("#LOC_Homestead_Discovery_Migration", F(funds), F(pool + nodes), F(pool), F(nodes));
            if (names.Length > 0) text += "\n" + L("MigrationNodes", string.Join(", ", names));
            if (left > 0) text += "\n" + L("MigrationLeft", F(left));
            Debug.Log(Discoveries.Log + $"the career came over from Research Bodies: funds +{funds:F2}, science -{pool:F2} off the rest and -{nodes:F2} by nodes " +
                      $"[{string.Join(", ", closed)}], not taken {left:F2}");
            Diagnostics.CareerEvents.Fire("rb_migration", () => Diagnostics.CareerEvents.F("funds", funds, "science_pool", pool, "science_nodes", nodes,
                "nodes", closed.Cast<object>().ToList(), "science_left", left));
            Tell(text);
        }

        // ------------------------------------------------------------------ the start

        void Start()
        {
            StartCoroutine(Begin());
        }

        IEnumerator Begin()
        {
            // the other scenarios (the progress tracking, Kerbalism's) and the bodies are up by then
            yield return null;
            yield return null;
            try
            {
                if (_first && Discoveries.Active) FirstTime();
                ApplyLevels();
                if (Discoveries.Active) TellMigration();
                foreach (var c in ContractSystem.Instance?.Contracts?.Where(c => c != null && c.ContractState == Contract.State.Offered).ToList() ?? new List<Contract>())
                    OnOffered(c);
            }
            catch (Exception e)
            {
                Debug.LogError(Discoveries.Log + "the start of the scene failed: " + e);
            }
        }

        /// <summary>
        /// ДС-9, ДС-12: a game the discovery meets for the first time. What Research Bodies had opened (its scenario's node stays in
        /// the save without the mod) is open; the bodies the player has reached, or has a vessel at, are open — with no science. A new
        /// game has none of these.
        /// </summary>
        void FirstTime()
        {
            var open = new SortedSet<string>(StringComparer.Ordinal);
            var rb = HighLogic.CurrentGame?.scenarios?.FirstOrDefault(s => s != null && s.moduleName == "ResearchBodies")?.GetData()?.GetNode("RBGameSettings");
            foreach (var n in rb?.GetNodes("BODY") ?? new ConfigNode[0])
                if (bool.TryParse(n.GetValue("isResearched"), out bool researched) && researched && n.GetValue("body") is string b)
                    open.Add(b);
            int byRb = open.Count;
            foreach (var v in FlightGlobals.Vessels ?? new List<Vessel>())
                if (v != null && v.mainBody != null && v.vesselType != VesselType.SpaceObject && v.vesselType != VesselType.Unknown)
                    open.Add(v.mainBody.name);
            foreach (var t in ProgressTracking.Instance?.celestialBodyNodes ?? new KSPAchievements.CelestialBodySubtree[0])
                if (t != null && t.Body != null && t.IsReached)
                    open.Add(t.Body.name);
            double now = Planetarium.GetUniversalTime();
            foreach (var b in open.Where(Discoveries.Hidden).ToList())
                Store.Open[b] = new OpenBody { Name = b, How = OpenHow.Transfer, Ut = now };
            _first = false;
            Debug.Log(Discoveries.Log + $"this game for the first time: {(rb == null ? "no Research Bodies in the save" : byRb + " bodies Research Bodies knew")}, " +
                      $"opened {string.Join(", ", Store.Open.Keys.ToArray())}; hidden {string.Join(", ", Discoveries.HiddenBodies().Select(b => b.Name).ToArray())}");
        }

        // ------------------------------------------------------------------ hiding (ДС-1)

        /// <summary>Every body's level of knowledge by what is hidden now: hidden — its presence only (no name, orbit, target). With
        /// Research Bodies in the game nothing is touched; with the discovery off every body is known.</summary>
        internal static void ApplyLevels()
        {
            if (Discoveries.ResearchBodiesHere) return;
            foreach (var b in FlightGlobals.Bodies ?? new List<CelestialBody>())
            {
                if (b?.DiscoveryInfo == null) continue;
                var level = Discoveries.Hidden(b) ? DiscoveryLevels.Presence : DiscoveryLevels.Owned;
                if (b.DiscoveryInfo.Level != level) b.DiscoveryInfo.SetLevel(level);
            }
        }

        void OnMap()
        {
            if (Discoveries.ResearchBodiesHere || _icons != null || !isActiveAndEnabled) return;
            _icons = StartCoroutine(Icons());
        }

        /// <summary>The icons of the hidden bodies off the map (the map's nodes are made some frames after it opens).</summary>
        IEnumerator Icons()
        {
            for (int n = 0; n < 300 && KSP.UI.Screens.Mapview.MapNode.AllMapNodes.Count <= 5; n++) yield return null;
            for (int n = 0; n < 5; n++) yield return null;
            try
            {
                foreach (var node in KSP.UI.Screens.Mapview.MapNode.AllMapNodes)
                {
                    var b = node?.mapObject?.celestialBody;
                    if (b != null) node.VisualIconData.iconEnabled = !Discoveries.Hidden(b);
                }
            }
            catch (Exception e)
            {
                Debug.LogError(Discoveries.Log + "the icons of the hidden bodies not taken off the map: " + e);
            }
            _icons = null;
        }

        /// <summary>A stock contract offered that targets a hidden body (a body field of it or of a parameter; its whole name in a title)
        /// is withdrawn; Contract Configurator's are left alone.</summary>
        void OnOffered(Contract c)
        {
            try
            {
                if (c == null || !Discoveries.Active || c.GetType().Name == "ConfiguredContract") return;
                string body = HiddenIn(c) ?? c.AllParameters.Select(HiddenIn).FirstOrDefault(b => b != null) ?? HiddenInText(c.Title);
                if (body == null) return;
                Debug.Log(Discoveries.Log + $"the contract «{c.Title}» withdrawn: it names {body}, not known yet");
                c.Withdraw();
            }
            catch (Exception e)
            {
                Debug.LogError(Discoveries.Log + $"an offered contract ({c?.GetType().Name}) not looked at: {e}");
            }
        }

        static string HiddenIn(object o)
        {
            for (var t = o?.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (f.FieldType == typeof(CelestialBody) && f.GetValue(o) is CelestialBody b && Discoveries.Hidden(b))
                        return b.name;
            return null;
        }

        static string HiddenInText(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            foreach (var b in Discoveries.HiddenBodies())
                if (System.Text.RegularExpressions.Regex.IsMatch(text, @"\b" + System.Text.RegularExpressions.Regex.Escape(Discoveries.Title(b.Name)) + @"\b"))
                    return b.Name;
            return null;
        }

        // ------------------------------------------------------------------ the look at the vessels and the data

        void Update()
        {
            if (!Discoveries.Active || HighLogic.LoadedSceneIsEditor)
            {
                _tickUt = -1;   // switched on again, the time it was off is not observed
                return;
            }
            double now = Planetarium.GetUniversalTime();
            if (_tickUt < 0 || now < _tickUt) _tickUt = now;   // the first look of the scene, or the game went back
            bool due = now - _tickUt >= TickDays * Discoveries.DaySeconds;
            if (!due && Time.realtimeSinceStartup < _nextTick) return;
            _nextTick = Time.realtimeSinceStartup + TickEvery;
            double dt = now - _tickUt;
            _tickUt = now;
            try
            {
                if (_first)
                {
                    // the switch was off at the scene's start
                    FirstTime();
                    ApplyLevels();
                }
                Near(dt);
                Delivered();
                _failed = null;
            }
            catch (Exception e)
            {
                if (_failed != e.Message)
                {
                    _failed = e.Message;
                    Debug.LogError(Discoveries.Log + "the look at the vessels and the data failed (logged when it changes): " + e);
                }
            }
        }

        /// <summary>The science of a body not yet written anywhere (without Kerbalism — the share not yet gathered).</summary>
        internal double Left(string body) => DiscoveryScience.Ready ? DiscoveryScience.Read(body).Left
            : 1 - (Store.Progress.TryGetValue(body, out double p) ? p : 0);

        /// <summary>Kerbalism keeps the data, but does not say them yet of any hidden body (its database is not loaded): nothing is
        /// chosen by them.</summary>
        static bool Unread() => DiscoveryScience.Ready && Discoveries.HiddenBodies().Any() && !Discoveries.HiddenBodies().Any(b => DiscoveryScience.Read(b.Name).Known);

        /// <summary>ДС-5: the close-up observations over <paramref name="dt"/> seconds — one a star.</summary>
        void Near(double dt)
        {
            var sky = Discoveries.TheSky;
            var hidden = Discoveries.HiddenBodies().ToList();
            if (Unread()) return;
            foreach (var star in hidden.Select(b => sky.StarOf(b.Name)).Where(s => s != null).Distinct().ToList())
            {
                var ships = Ships(star, hidden);
                Store.Near.TryGetValue(star.Name, out var was);
                var now = DiscoveryStore.PickNear(was, star.Name, ships, Left);
                if (now == null)
                {
                    Store.Near.Remove(star.Name);
                    continue;
                }
                Store.Near[star.Name] = now;
                var v = VesselOf(now.Vessel);
                if (was == null || was.Vessel != now.Vessel || was.Body != now.Body)
                {
                    Debug.Log(Discoveries.Log + $"«{v?.vesselName}» observes {now.Body} close up");
                    Tell(L("NearStarted", v?.vesselName ?? "?", N(Discoveries.Settings.NearDays)));
                    continue;   // it starts now
                }
                if (dt <= 0 || v == null) continue;
                double share = dt / (Discoveries.Settings.NearDays * Discoveries.DaySeconds);
                if (!DiscoveryScience.Ready)
                {
                    Gather(now.Body, share);
                    continue;
                }
                var d = DiscoveryScience.Read(now.Body);
                double points = Math.Min(d.Left, d.Whole * share);
                Write(v, DiscoveryScience.Near, now.Body, points);
            }
        }

        void Write(Vessel v, string experiment, string body, double points)
        {
            if (!(points > 0)) return;
            double written = DiscoveryScience.Write(v, experiment, body, points);
            if (written >= 0 && written < points * 0.999) NoRoom(v);   // below zero — a failure, KSP.log has it
        }

        /// <summary>Without Kerbalism (ДС-12): the body's data gathered by a share.</summary>
        internal void Gather(string body, double share)
        {
            Store.Progress.TryGetValue(body, out double p);
            Store.Progress[body] = Math.Min(1, p + share);
        }

        internal void NoRoom(Vessel v)
        {
            if (v == null || !_noRoom.Add(HighLogic.SaveFolder + "|" + v.id)) return;
            Debug.LogWarning(Discoveries.Log + $"«{v.vesselName}»: no room on its drives — the observation's data go slower or are lost (said once a session)");
            Tell(L("NoRoom", v.vesselName));
        }

        /// <summary>ОН7: the vessels near the star that may be observed from, each with its hidden bodies in order: the one whose sphere
        /// it is in, the moons of that body in the camera's reach, the star's planets in its reach.</summary>
        static List<NearShip> Ships(SkyBody star, List<SkyBody> hidden)
        {
            var sky = Discoveries.TheSky;
            var list = new List<NearShip>();
            foreach (var v in FlightGlobals.Vessels ?? new List<Vessel>())
            {
                if (v == null || v.mainBody == null || sky.StarOf(v.mainBody.name) != star || !Controlled(v)) continue;
                var ship = new NearShip { Id = v.id.ToString() };
                var place = v.GetWorldPos3D();
                double To(string body)
                {
                    var b = FlightGlobals.GetBodyByName(body);
                    return b == null ? double.PositiveInfinity : (b.position - place).magnitude;
                }
                string at = v.mainBody.name;
                ship.Candidates.AddRange(hidden.Where(b => b.Name == at).Select(b => b.Name));
                if (at != star.Name)
                    ship.Candidates.AddRange(hidden.Where(b => b.Parent == at && To(at) <= Discoveries.NavRange(b.Name)).Select(b => b.Name));
                ship.Candidates.AddRange(hidden.Where(b => b.Parent == star.Name && b.Name != at && To(b.Name) <= Discoveries.NavRange(b.Name)).Select(b => b.Name));
                if (ship.Candidates.Count == 0) continue;
                ship.Full = DiscoveryScience.Ready && !DiscoveryScience.Room(v);
                list.Add(ship);
            }
            return list;
        }

        /// <summary>ОНВ5: a vessel with a command module (a cabin or a probe core). A probe without a link counts (решено
        /// разработчиком): its camera observes, the data wait on its drive for a link or the way home.</summary>
        static bool Controlled(Vessel v)
        {
            switch (v.vesselType)
            {
                case VesselType.Debris:
                case VesselType.SpaceObject:
                case VesselType.Unknown:
                case VesselType.Flag:
                case VesselType.EVA:
                    return false;
            }
            if (v.loaded) return v.FindPartModuleImplementing<ModuleCommand>() != null;
            var parts = v.protoVessel?.protoPartSnapshots;
            return parts != null && parts.Any(p => p != null && p.modules.Any(m => m != null && m.moduleName == "ModuleCommand"));
        }

        static Vessel VesselOf(string id) => FlightGlobals.Vessels?.FirstOrDefault(v => v != null && v.id.ToString() == id);

        /// <summary>ДС-6 (ОН18): the bodies whose data have come home are opened — by the state of Kerbalism's subjects, whatever way
        /// they came (an antenna, a recovery).</summary>
        void Delivered()
        {
            if (Unread()) return;
            if (DiscoveryScience.Ready)
                // the others read, this one does not: Kerbalism has no data for it (another planet pack?) — it could never be opened
                foreach (var b in Discoveries.HiddenBodies().Select(b => b.Name).Where(b => !DiscoveryScience.Read(b).Known).ToList())
                {
                    Discoveries.NoData.Add(b);
                    Debug.LogError(Discoveries.Log + $"{b} has no data in Kerbalism (Discovery/Experiments.cfg does not name it) — taken as known");
                    ApplyLevels();
                }
            foreach (var b in Discoveries.HiddenBodies().Select(b => b.Name).ToList())
            {
                if (!DiscoveryScience.Ready)
                {
                    if (Store.Progress.TryGetValue(b, out double p) && p >= 1 - 1e-9) Open(b, OpenHow.Near);
                    continue;
                }
                var d = DiscoveryScience.Read(b);
                if (d.Delivered) Open(b, d.TelescopeHome >= d.NearHome ? OpenHow.Telescope : OpenHow.Near);
            }
        }

        internal void Open(string body, OpenHow how)
        {
            Store.Open[body] = new OpenBody { Name = body, How = how, Ut = Planetarium.GetUniversalTime() };
            Store.Progress.Remove(body);
            foreach (var r in Store.Scopes.Values.Where(r => r.Target == body)) r.Target = "";
            foreach (var n in Store.Near.Values.Where(n => n.Body == body).ToList()) Store.Near.Remove(n.Star);
            ApplyLevels();
            OnMap();
            Debug.Log(Discoveries.Log + $"{body} is open ({how})");
            var parent = FlightGlobals.GetBodyByName(body)?.referenceBody;
            Tell(L(DiscoveryScience.Ready ? "Opened" : "OpenedPlain", Discoveries.Title(body), parent == null ? "?" : Discoveries.Title(parent.name)));
        }

        static string N(double v) => UI.Core.NumberFormat.Number(v, v < 10 ? 1 : 0, Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru"));

        /// <summary>On the screen and in the game's messages (the player may be far away, under warp).</summary>
        static void Tell(string text)
        {
            Messenger.DisplayMessage(text);
            try
            {
                MessageSystem.Instance?.AddMessage(new MessageSystem.Message(L("Title"), text,
                    MessageSystemButton.MessageButtonColor.BLUE, MessageSystemButton.ButtonIcons.MESSAGE));
            }
            catch (Exception e)
            {
                Debug.LogError(Discoveries.Log + $"«{text}» not put in the game's messages: {e}");
            }
        }

        // ------------------------------------------------------------------ the telescopes (ДС-4)

        /// <summary>
        /// A telescope has watched the star for <paramref name="seconds"/> (its power was there): the days count for every planet of it
        /// at once; the one it writes the data of — the target — gets its share of the month's science, what the drives hold.
        /// </summary>
        internal void Observe(Vessel v, uint partId, ScopeInstrument i, SkyBody star, double seconds)
        {
            var r = Store.Scope(partId);
            if (r.Star != star.Name)
            {
                r.Star = star.Name;
                r.Target = "";
                r.WatchedS = 0;
            }
            r.WatchedS += seconds;
            r.LastUt = Planetarium.GetUniversalTime();
            if (Unread()) return;   // the days count all the same
            string target = Store.PickTarget(r, Discoveries.FindDays(star, i), Discoveries.DaySeconds, Left, r.LastUt);
            if (target != r.Target)
            {
                Debug.Log(Discoveries.Log + $"«{v?.vesselName}» ({i.Part}): after {r.WatchedS / Discoveries.DaySeconds:F1} d it writes the data of " +
                          (target.Length > 0 ? target : "nothing"));
                if (target.Length > 0) Tell(L("Found", v?.vesselName ?? "?", Discoveries.Title(star.Name)));
                r.Target = target;
            }
            if (target.Length == 0) return;
            double month = seconds / (Discoveries.Settings.MonthDays * Discoveries.DaySeconds);
            if (!DiscoveryScience.Ready)
            {
                // without Kerbalism a body takes as long as its science would be at ×1 (ДС-12)
                double whole = Discoveries.Settings.ScienceCap * (FlightGlobals.GetBodyByName(target)?.scienceValues?.InSpaceHighDataValue ?? 1);
                Gather(target, i.SciencePerMonth * month / Math.Max(1, whole));
                return;
            }
            Write(v, DiscoveryScience.Telescope, target, Math.Min(Left(target), i.SciencePerMonth * month));
        }

        // ------------------------------------------------------------------ the tab «Вехи» (ДС-7)

        /// <summary>The discoveries in a few lines: how many bodies are known, which vessels gather the data of an unknown one, what is
        /// written of the others and not yet all home. Empty — the discovery is off.</summary>
        internal static List<string> Lines()
        {
            var lines = new List<string>();
            var s = Instance;
            if (s == null || !Discoveries.Active) return lines;
            int all = FlightGlobals.Bodies?.Count ?? 0, hidden = Discoveries.HiddenBodies().Count();
            lines.Add(L("Count", all - hidden, all));
            string Share(string body)
            {
                if (DiscoveryScience.Ready) return N(DiscoveryScience.Read(body).WrittenShare * 100);
                s.Store.Progress.TryGetValue(body, out double p);
                return N(p * 100);
            }
            var said = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in s.Store.Near.Values)
            {
                said.Add(n.Body);
                lines.Add(L("LineNear", VesselOf(n.Vessel)?.vesselName ?? "?", Share(n.Body)));
            }
            double now = Planetarium.GetUniversalTime();
            foreach (var r in s.Store.Scopes.Values.Where(r => DiscoveryStore.Writes(r, Discoveries.DaySeconds, now) && ScopeWork.HaltOf(r.PartId) == ScopeHalt.None))
            {
                var v = FlightGlobals.Vessels?.FirstOrDefault(x => x != null && (x.loaded ? x.parts.Any(p => p.flightID == r.PartId)
                    : x.protoVessel?.protoPartSnapshots?.Any(p => p.flightID == r.PartId) == true));
                if (v == null) continue;
                said.Add(r.Target);
                lines.Add(L("LineScope", v.vesselName, Share(r.Target)));
            }
            // nobody writes them now: all written and on its way home, or the one who wrote is gone
            if (DiscoveryScience.Ready)
                foreach (var b in Discoveries.HiddenBodies().Where(b => !said.Contains(b.Name)).ToList())
                {
                    var d = DiscoveryScience.Read(b.Name);
                    if (d.WrittenShare < 0.001) continue;
                    var star = Discoveries.TheSky.StarOf(b.Name);
                    lines.Add(L("LineData", star == null ? "?" : Discoveries.Title(star.Name), N(d.WrittenShare * 100), N(d.HomeShare * 100)));
                }
            return lines;
        }

        // ------------------------------------------------------------------ MCP

        /// <summary>Test (MCP): what is open, hidden, watched, observed.</summary>
        public static string McpState()
        {
            var s = Instance;
            if (s == null) return "no scenario";
            var lines = new List<string>
            {
                $"active {Discoveries.Active} (Research Bodies {Discoveries.ResearchBodiesHere}, switch {DiscoveryParameters.On}), Kerbalism {DiscoveryScience.Ready}, first {s._first}",
                "open: " + string.Join(", ", s.Store.Open.Values.Select(o => $"{o.Name} {o.How} {o.Ut:F0}").ToArray()),
                "hidden: " + string.Join(", ", Discoveries.HiddenBodies().Select(b => b.Name).ToArray()),
            };
            foreach (var r in s.Store.Scopes.Values)
                lines.Add($"scope {r.PartId}: {r.Star} watched {r.WatchedS / Discoveries.DaySeconds:F3} d (last at {r.LastUt:F0}), target «{r.Target}»");
            foreach (var n in s.Store.Near.Values)
                lines.Add($"near {n.Star}: «{VesselOf(n.Vessel)?.vesselName}» {n.Vessel} of {n.Body}");
            foreach (var p in s.Store.Progress) lines.Add($"progress {p.Key} {p.Value:F4}");
            var icons = KSP.UI.Screens.Mapview.MapNode.AllMapNodes.Where(m => Discoveries.Hidden(m?.mapObject?.celestialBody)).ToList();
            lines.Add($"map: {icons.Count} icons of hidden bodies, {icons.Count(m => m.VisualIconData.iconEnabled)} shown");
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>Test (MCP): a body's data — Kerbalism's numbers of it —, its level, how far the camera sees it, the days each
        /// telescope needs to find it.</summary>
        public static string McpBody(string body)
        {
            var b = FlightGlobals.GetBodyByName(body);
            if (b == null) return "no body " + body;
            var d = DiscoveryScience.Read(body);
            var sky = Discoveries.TheSky;
            var star = sky.StarOf(body);
            var sb = sky[body];
            return $"{body} «{Discoveries.Title(body)}»: level {b.DiscoveryInfo.Level}, hidden {Discoveries.Hidden(body)}, star {star?.Name} light {star?.Light:F3}, " +
                   $"albedo {sb?.Albedo}, camera {Discoveries.NavRange(body):E4} m; data known {d.Known}, whole {d.Whole:F2}, left {d.Left:F3}, home {d.TelescopeHome:F3} + {d.NearHome:F3}, " +
                   $"a MB {d.TelescopePerMb:E3} / {d.NearPerMb:E3}" + (star != null && Discoveries.Settings != null && sky.IsPlanet(sb)
                       ? "; found in " + string.Join(", ", Discoveries.Settings.Instruments.Select(i => i.Part + " " +
                           (Discoveries.FindDays(star, i).FirstOrDefault(x => x.Key == body).Value).ToString("F2", CultureInfo.InvariantCulture)).ToArray()) : "");
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): a body opened at once.</summary>
        public static string McpOpen(string body)
        {
            if (Instance == null || !Discoveries.Hidden(body)) return $"{body} is not hidden";
            Instance.Open(body, OpenHow.Transfer);
            return McpState();
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): science <paramref name="points"/> of a body's data come home at once — through
        /// Kerbalism's own door (as a transmission); <paramref name="near"/> — of its close-up.</summary>
        public static string McpDeliver(string body, bool near, double points)
        {
            string done = DiscoveryScience.Deliver(near ? DiscoveryScience.Near : DiscoveryScience.Telescope, body, points);
            if (Instance != null) Instance._nextTick = 0;
            return done + "\n" + McpBody(body);
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): a telescope's watching taken as <paramref name="days"/> long.</summary>
        public static string McpWatched(uint partId, double days)
        {
            if (Instance == null) return "no scenario";
            Instance.Store.Scope(partId).WatchedS = days * Discoveries.DaySeconds;
            return McpState();
        }
    }
}
