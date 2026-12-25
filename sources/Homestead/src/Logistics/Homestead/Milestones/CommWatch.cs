using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommNet;
using Homestead.Finance;
using Homestead.Milestones.Core;
using UnityEngine;

namespace Homestead.Milestones
{
    /// <summary>
    /// Looks after the milestones of the relay networks (todo/comm-milestones-tz.md СВЗ-3; rules_comm.txt СЗ10–СЗ13) for <see cref="MilestonesScenario"/>, which saves and
    /// pays them. 1.5 s after a scene loads and once a game day the game's network is read; if it is not the one that was counted — or 30 days have passed — the bodies with a
    /// relay of their own and a level not taken are counted, 1 ms a frame; when all of them are ready the levels the network holds are taken at once, with one message. What was
    /// counted is kept over scenes: a count cut short by a change of the scene goes on with the bodies that were left. Nothing of it is saved — it can be counted again.
    /// </summary>
    public static class CommWatch
    {
        /// <summary>A share of a frame for the count in the background.</summary>
        const double FrameMs = 1;
        const int MaxTries = 10;

        internal sealed class Held
        {
            public CommPrint Print;
            public CommResult Result;
            public string[] Names;
            public int Own;
            public double Ut => Print.Ut;
        }

        static readonly Dictionary<string, Held> _held = new Dictionary<string, Held>();
        static string _save;
        static double _lastUt;
        static bool _broken;

        static readonly CommArrays _arrays = new CommArrays();
        static CommSnapshot _shot;
        static CommPrint _print;
        static CommCheck _check;
        static int _frames, _garbage;
        static float _sceneAt = float.NaN, _waitUntil;
        static double _day = double.NaN;
        /// <summary>When the network was last compared with the one being counted.</summary>
        static double _lookedUt;
        static bool _due;
        static int _tries;

        /// <summary>The tab «Связь» and the third line of «Вехи» are there: a career, the switch on, the model readable.</summary>
        internal static bool Wanted => HighLogic.CurrentGame?.Mode == Game.Modes.CAREER && Finances.CommMilestones && Finances.Model != null;

        /// <summary>The networks are counted: the game's CommNet is on too.</summary>
        internal static bool On => Wanted && !_broken && CommNetScenario.CommNetEnabled;

        /// <summary>The count failed (KSP.log says how): nothing is counted until the game is started again.</summary>
        internal static bool Broken => _broken;

        static CommNumbers N => Finances.Model.Comm;
        internal static double Year => N.HorizonDays * Routes.Fleets.DaySeconds;

        /// <summary>The network as last read, null — not yet in this scene.</summary>
        internal static CommSnapshot Latest => _shot;

        internal static void NewScene()
        {
            _check = null;
            _shot = null;
            _print = null;
            _due = false;
            _tries = 0;
            _day = double.NaN;
            _waitUntil = 0;
            _sceneAt = Time.realtimeSinceStartup + 1.5f;
        }

        /// <summary>The count of a body for the network as it was last read; null — none.</summary>
        internal static Held Find(string body) => _print != null && _held.TryGetValue(body, out var h) && h.Print.Same(_print) ? h : null;

        internal static void Fail(Exception e)
        {
            _broken = true;
            _check = null;
            Debug.LogError($"[Homestead] comms: the count of the relay networks failed — no link milestones until the game is started again (those of the survey go on): {e}");
        }

        internal static void Tick(MilestonesScenario s)
        {
            if (!On)
            {
                _check = null;
                return;
            }
            try
            {
                Work(s);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        static void Work(MilestonesScenario s)
        {
            double ut = Planetarium.GetUniversalTime(), day = Routes.Fleets.DaySeconds;
            Forget(ut);
            if (!float.IsNaN(_sceneAt) && Time.realtimeSinceStartup >= _sceneAt)
            {
                _sceneAt = float.NaN;
                _due = true;
            }
            double today = Math.Floor(ut / day);
            if (double.IsNaN(_day)) _day = today;
            else if (today != _day)
            {
                _day = today;
                _due = true;
            }
            if (TimeWarp.CurrentRate > N.MaxWarp) return;
            // a day later the count goes on if the network is still the one it was begun for: at x1000 a day is 43 s, less than a big network takes
            if (_check != null && Math.Abs(ut - _lookedUt) > day && CommSnapshot.Ready)
            {
                _lookedUt = ut;
                if (!new CommPrint(new CommSnapshot(N).Scene).Same(_print))
                {
                    Debug.Log($"[Homestead] comms: the network has changed during its count — begun again ({_check.Ready.Count} bodies ready, {_check.Ms:F0} ms in {_frames} frames)");
                    _check = null;
                    _due = true;
                }
            }
            if (_check != null)
            {
                Count(s);
                return;
            }
            if (!_due || Time.realtimeSinceStartup < _waitUntil || Reputation.Instance == null) return;
            if (!CommSnapshot.Ready)
            {
                _waitUntil = Time.realtimeSinceStartup + 1;
                if (++_tries < MaxTries) return;
                _tries = 0;
                _due = false;
                Debug.LogWarning($"[Homestead] comms: the game's network was not ready for {MaxTries} s — the link milestones wait for the next day or scene");
                return;
            }
            _due = false;
            _tries = 0;
            Begin(s);
        }

        /// <summary>What is held is of this save and not of its future.</summary>
        static void Forget(double ut)
        {
            if (_save != HighLogic.SaveFolder)
            {
                _held.Clear();
                _save = HighLogic.SaveFolder;
            }
            else if (ut < _lastUt) ForgetAfter(ut);
            _lastUt = ut;
        }

        static void ForgetAfter(double ut)
        {
            foreach (string body in _held.Where(h => h.Value.Ut > ut).Select(h => h.Key).ToList()) _held.Remove(body);
        }

        /// <summary>May this body have milestones of the network now (СЗ10): known, with a surface, Kerbin — only without its ground stations.</summary>
        internal static bool Counts(CommSnapshot shot, int body)
        {
            var b = shot.Bodies[body];
            return b.pqsController != null && !b.isStar && ScanSatBridge.Discovered(b) && (body != shot.Scene.HomeBody || !shot.GroundStations);
        }

        static int NextLevel(MilestonesScenario s, string body)
        {
            for (int l = 1; l <= 3; l++)
                if (!s.IsTaken(body, MilestoneMath.Link(l))) return l;
            return 4;
        }

        static void Begin(MilestonesScenario s)
        {
            _shot = new CommSnapshot(N);
            _print = new CommPrint(_shot.Scene);
            _lookedUt = _shot.Scene.Ut;
            var scene = _shot.Scene;
            var bodies = new List<int>();
            foreach (int body in scene.Relays.Select(r => r.Body).Distinct())
            {
                if (!Counts(_shot, body) || NextLevel(s, scene.Bodies[body].Name) > 3) continue;
                var h = Find(scene.Bodies[body].Name);
                if (h == null || scene.Ut - h.Ut >= N.RecheckDays * Routes.Fleets.DaySeconds) bodies.Add(body);
            }
            if (bodies.Count == 0)
            {
                Collect(s);
                return;
            }
            _check = new CommCheck(scene, N, Year, bodies, _arrays);
            _frames = 0;
            _garbage = GC.CollectionCount(0);
        }

        static void Count(MilestonesScenario s)
        {
            _frames++;
            bool done = _check.Step(FrameMs);
            var scene = _shot.Scene;
            foreach (var r in _check.Ready)
            {
                if (_held.TryGetValue(scene.Bodies[r.Key].Name, out var h) && h.Result == r.Value) continue;
                Hold(scene, _print, r.Value);
            }
            if (!done) return;
            Debug.Log($"[Homestead] comms: {_check.Ready.Count} bodies counted, {scene.Relays.Count} relays, {_check.Ms:F0} ms in {_frames} frames, garbage collections {GC.CollectionCount(0) - _garbage}");
            _check = null;
            Collect(s);
        }

        /// <summary>Keeps a count, of the background or of the tab.</summary>
        internal static void Hold(CommScene scene, CommPrint print, CommResult r)
        {
            string body = scene.Bodies[r.Body].Name;
            _held[body] = new Held { Print = print, Result = r, Names = scene.Relays.Select(x => x.Name).ToArray(), Own = scene.Relays.Count(x => x.Body == r.Body) };
            Debug.Log($"[Homestead] comms: {body}: {P(r.Worst)} % at the worst place, {P(r.WithoutOne)} % without {(r.HoldsOn < 0 ? "one" : $"«{scene.Relays[r.HoldsOn].Name}»")}, level {r.Level(N)}");
        }

        static string P(double share) => (share * 100).ToString("F1", CultureInfo.InvariantCulture);

        /// <summary>The tab has counted a body of the network as it is now: take what it holds — unless the background is at work: it takes all at its end. A network the
        /// background does not know yet is then looked at by it too, for the other bodies.</summary>
        internal static void HeldByTab(CommSnapshot shot, CommPrint print, CommResult r)
        {
            if (_print != null && !print.Same(_print)) _due = true;
            _shot = _check == null ? shot : _shot;
            _print = _check == null ? print : _print;
            Hold(shot.Scene, print, r);
            var s = MilestonesScenario.Instance;
            if (_check == null && s != null && s.CommChecked && Reputation.Instance != null) Collect(s);
        }

        /// <summary>Takes every level that the counts of this very network hold and that is not taken yet (СЗ12: the first time — all that the network holds).</summary>
        static void Collect(MilestonesScenario s)
        {
            bool retro = !s.CommChecked;
            s.CommChecked = true;
            var due = new List<MilestonesScenario.Due>();
            foreach (var body in _shot.Bodies)
            {
                var h = Find(body.name);
                if (h == null || !Counts(_shot, _shot.Bodies.IndexOf(body))) continue;
                var r = h.Result;
                for (int l = 1; l <= r.Level(N); l++)
                {
                    if (s.IsTaken(body.name, MilestoneMath.Link(l))) continue;
                    int level = l;
                    due.Add(new MilestonesScenario.Due
                    {
                        Body = body, Kind = MilestoneMath.Link(l), Because = $"the worst place {P(r.Worst)} %, without one {P(r.WithoutOne)} %",
                        Fire = t => Diagnostics.CareerEvents.Fire("comm_milestone", () => Diagnostics.CareerEvents.F(
                            "body", t.Body, "level", level, "points", t.Points, "added", t.Added, "worst", r.Worst, "worst_without_one", r.WithoutOne,
                            "holds_on", r.HoldsOn < 0 ? "" : h.Names[r.HoldsOn], "own", h.Own, "relays", h.Names.Length, "retro", retro, "finance_on", Finances.Enabled)),
                    });
                }
            }
            s.Take(due, "#LOC_Homestead_Comm_Message");
        }

        // ---------------------------------------------------------------- for the checks in the game (tools/ksp_mcp, reflect_call)

        /// <summary>The game's network in lines.</summary>
        public static string McpSnapshot()
        {
            if (!On) return $"off: wanted {Wanted}, CommNet {CommNetScenario.CommNetEnabled}, broken {_broken}";
            return CommSnapshot.Ready ? string.Join("\n", new CommSnapshot(N).Lines().ToArray()) : "the game's network is not ready";
        }

        /// <summary>The share of the time a simple probe at that place has a link over so many days ahead, by the minute, and the longest gap (T-СЗ1).</summary>
        public static string McpPoint(string body, double lat, double lon, double days)
        {
            if (!On || !CommSnapshot.Ready) return "off or not ready";
            var shot = new CommSnapshot(N);
            int b = shot.Scene.Find(body);
            if (b < 0) return "no body " + body;
            var place = new CommPlace(shot.Scene, N, b, CommVec.Of(lat, lon), days * Routes.Fleets.DaySeconds, 60);
            place.Step(double.MaxValue);
            return string.Format(CultureInfo.InvariantCulture, "UT {0:F1}: {1:F2} % of the time, the longest gap {2:F2} h, {3:F0} ms", shot.Scene.Ut, 100 * place.Share, place.Gap / 3600, place.Ms);
        }

        /// <summary>What is counted and what goes on.</summary>
        public static string McpState()
        {
            var l = new List<string> { $"wanted {Wanted}, on {On}, broken {_broken}, due {_due}, counting {_check != null} ({_check?.Ready.Count ?? 0} ready), checked {MilestonesScenario.Instance?.CommChecked}" };
            if (Finances.Model != null)
                l.AddRange(_held.Select(h => $"{h.Key}: {P(h.Value.Result.Worst)} % / {P(h.Value.Result.WithoutOne)} %, level {h.Value.Result.Level(N)}, UT {h.Value.Ut:F0}, this network {Find(h.Key) != null}"));
            var s = MilestonesScenario.Instance;
            if (s != null) l.AddRange(s.All.Where(t => t.Name.StartsWith("link")).Select(t => string.Format(CultureInfo.InvariantCulture, "taken {0} {1} +{2:F2} ({3:F2}) UT {4:F0}", t.Body, t.Name, t.Points, t.Added, t.Ut)));
            return string.Join("\n", l.ToArray());
        }

        /// <summary>Check the network on the next frame, as at the change of a day.</summary>
        public static string McpCheck()
        {
            _due = true;
            _waitUntil = 0;
            return McpState();
        }
    }
}
