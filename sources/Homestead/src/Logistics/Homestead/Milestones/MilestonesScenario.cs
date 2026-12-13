using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance;
using Homestead.Milestones.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Milestones
{
    /// <summary>
    /// Survey milestones of SCANsat (todo/scan-milestones-tz.md, СВ-3, СВ-4; rules_scan.txt СК8–СК14): two per body with a surface
    /// — «map» (AltimetryHiRes and Biome) and «resources» (ResourceHiRes) — taken by themselves once every scan of the milestone
    /// covers the model's threshold of the body; reputation = points per recoveryValue × the body's recoveryValue, paid once by
    /// the stock AddReputation with its curve (as the stock milestones, ФН24). A taken milestone stays (a SCANsat map reset does
    /// not take it back). Works whatever the finance module's switch (СК-К1): the numbers come from <see cref="Finances.Model"/>,
    /// which reads Model.cfg whatever the switch; no model — no milestones (one line in KSP.log).
    /// Checked: 1.5 s of real time after a scene loads (after SCANsat's Start has filled and counted its maps), once a game day,
    /// and at once when the open tab «Вехи» asks (<see cref="RequestCheck"/>).
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToNewCareerGames | ScenarioCreationOptions.AddToExistingCareerGames,
        GameScenes.SPACECENTER, GameScenes.FLIGHT, GameScenes.TRACKSTATION)]
    public class MilestonesScenario : ScenarioModule
    {
        public static MilestonesScenario Instance { get; private set; }

        /// <summary>A taken milestone as saved: MILESTONE { body, name, ut, points, added }.</summary>
        public sealed class Taken
        {
            public string Body, Name;
            public double Ut, Points, Added;
        }

        readonly List<Taken> taken = new List<Taken>();
        /// <summary>Milestone nodes that do not read (another version) — kept in the save as they are.</summary>
        readonly List<ConfigNode> unread = new List<ConfigNode>();
        /// <summary>The save has been checked once (the career log's «retro» marks the first check of an old save).</summary>
        bool checkedOnce;
        float checkAt = float.NaN;
        double lastDay = double.NaN;
        bool asked;
        static bool noModelLogged;
        /// <summary>Bodies whose coverage failed to read: logged once a session (a check runs every 0.4 s at the highest warp).</summary>
        static readonly HashSet<string> coverageFailed = new HashSet<string>();

        public IReadOnlyList<Taken> All => taken;

        public bool IsTaken(string body, MilestoneKind kind)
        {
            string name = MilestoneMath.Name(kind);
            return taken.Any(t => t.Body == body && t.Name == name);
        }

        public Taken Find(string body, MilestoneKind kind)
        {
            string name = MilestoneMath.Name(kind);
            return taken.FirstOrDefault(t => t.Body == body && t.Name == name);
        }

        /// <summary>The tab «Вехи» sees a milestone covered and not taken: check on the next frame.</summary>
        public void RequestCheck() => asked = true;

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Start() => checkAt = Time.realtimeSinceStartup + 1.5f;

        static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        static double Read(ConfigNode n, string key) =>
            double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            taken.Clear();
            unread.Clear();
            checkedOnce = node.GetValue("checked") == "True";
            foreach (var n in node.GetNodes("MILESTONE"))
            {
                string body = n.GetValue("body"), name = n.GetValue("name");
                if (string.IsNullOrEmpty(body) || !MilestoneMath.TryParse(name, out _))
                {
                    Debug.LogWarning($"[Homestead] milestones: a milestone of the save does not read (body «{body}», name «{name}») — kept as it is");
                    unread.Add(n.CreateCopy());
                    continue;
                }
                // a body no longer in the game (a planet pack removed) is kept too: it is only not listed
                taken.Add(new Taken { Body = body, Name = name, Ut = Read(n, "ut"), Points = Read(n, "points"), Added = Read(n, "added") });
            }
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            if (checkedOnce) node.AddValue("checked", true);
            foreach (var t in taken)
            {
                var n = node.AddNode("MILESTONE");
                n.AddValue("body", t.Body);
                n.AddValue("name", t.Name);
                n.AddValue("ut", Num(t.Ut));
                n.AddValue("points", Num(t.Points));
                n.AddValue("added", Num(t.Added));
            }
            foreach (var n in unread) node.AddNode(n.CreateCopy());
        }

        void Update()
        {
            if (HighLogic.CurrentGame?.Mode != Game.Modes.CAREER || !ScanSatBridge.Found) return;
            bool due = false;
            if (!float.IsNaN(checkAt) && Time.realtimeSinceStartup >= checkAt)
            {
                checkAt = float.NaN;
                due = true;
            }
            double dayLength = KSPUtil.dateTimeFormatter?.Day ?? 0;
            if (dayLength > 0)
            {
                double day = Math.Floor(Planetarium.GetUniversalTime() / dayLength);
                if (double.IsNaN(lastDay)) lastDay = day;
                else if (day != lastDay)
                {
                    lastDay = day;
                    due = true;
                }
            }
            if (asked)
            {
                asked = false;
                due = true;
            }
            if (due && Reputation.Instance != null) Check();
        }

        /// <summary>One check: every milestone reached and not taken is taken — written first, then paid, one message for all.</summary>
        void Check()
        {
            var m = Finances.Model;
            if (m == null)
            {
                if (!noModelLogged) Debug.LogWarning("[Homestead] milestones: no finance model (Model.cfg missing or broken) — no survey milestones");
                noModelLogged = true;
                return;
            }
            bool retro = !checkedOnce;
            var bodies = ScanSatBridge.Bodies().ToList();
            var candidates = new List<MilestoneCandidate>();
            foreach (var b in bodies)
                try
                {
                    foreach (var kind in new[] { MilestoneKind.Map, MilestoneKind.Resources })
                        if (!IsTaken(b.name, kind))
                            candidates.Add(new MilestoneCandidate { Body = b.name, Kind = kind, Coverages = ScanSatBridge.Coverages(kind, b) });
                }
                catch (Exception e)
                {
                    candidates.RemoveAll(c => c.Body == b.name);   // that body is skipped, the others are checked
                    if (coverageFailed.Add(b.name))
                        Debug.LogError($"[Homestead] milestones: SCANsat coverage of {b.name} not read — its milestones are not checked (logged once): {e}");
                }
            checkedOnce = true;   // after the bodies are read: the career log's «retro» marks the first check that went through
            var due = MilestoneMath.Due(IsTaken, candidates, m.ScanMilestoneCoverage);
            if (due.Count == 0) return;
            var lines = new List<string>();
            double sum = 0;
            foreach (var c in due)
            {
                var body = bodies.First(b => b.name == c.Body);
                double perRv = c.Kind == MilestoneKind.Map ? m.ScanMapPointsPerRv : m.ScanResourcesPointsPerRv;
                double points = MilestoneMath.Points(body.scienceValues.RecoveryValue, perRv);
                var t = new Taken { Body = c.Body, Name = MilestoneMath.Name(c.Kind), Ut = Planetarium.GetUniversalTime(), Points = points };
                taken.Add(t);   // first taken: a failure of the payment loses the points, never pays them twice
                double added = 0;
                try
                {
                    if (points > 0) added = Reputation.Instance.AddReputation((float)points, TransactionReasons.Progression);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] milestones: {c.Body} {t.Name}: reputation not paid (the milestone stays taken): {e}");
                }
                t.Added = added;
                sum += points;
                string cov = string.Join(", ", MilestoneMath.Scans(c.Kind).Select((s, i) => $"{ScanName(s)} {c.Coverages[i]:F2} %"));
                Debug.Log($"[Homestead] milestones: {c.Body} {t.Name} taken, +{points:F2} ({added:F2} after the curve), coverage {cov}");
                var kind = c.Kind;
                var coverages = c.Coverages;
                Diagnostics.CareerEvents.Fire("scan_milestone", () => Diagnostics.CareerEvents.F(
                    "body", t.Body, "milestone", t.Name, "points", points, "added", added,
                    "coverage", kind == MilestoneKind.Map
                        ? Diagnostics.CareerEvents.F("AltimetryHiRes", coverages[0], "Biome", coverages[1])
                        : Diagnostics.CareerEvents.F("ResourceHiRes", coverages[0]),
                    "threshold", m.ScanMilestoneCoverage, "retro", retro, "finance_on", Finances.Enabled));
                lines.Add(Localizer.Format("#LOC_Homestead_Milestones_MessageLine", body.displayName.LocalizeRemoveGender(), Label(c.Kind), Points(points)));
            }
            string text = due.Count == 1
                ? Localizer.Format("#LOC_Homestead_Milestones_Message", bodies.First(b => b.name == due[0].Body).displayName.LocalizeRemoveGender(),
                    Label(due[0].Kind), Points(sum))
                : Localizer.Format("#LOC_Homestead_Milestones_MessageMany", due.Count, Points(sum)) + "\n" + string.Join("\n", lines);
            ScreenMessages.PostScreenMessage(text, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        static string ScanName(int scan) =>
            scan == MilestoneMath.AltimetryHiRes ? "AltimetryHiRes" : scan == MilestoneMath.Biome ? "Biome" : "ResourceHiRes";

        /// <summary>«Карта» / «Ресурсы».</summary>
        public static string Label(MilestoneKind kind) =>
            Localizer.Format(kind == MilestoneKind.Map ? "#LOC_Homestead_Milestones_Map" : "#LOC_Homestead_Milestones_Resources");

        /// <summary>Points as the windows write numbers: «2», «2,5» in Russian, «2.5» in English.</summary>
        public static string Points(double v)
        {
            int decimals = Math.Abs(v - Math.Round(v)) < 1e-9 ? 0 : Math.Abs(v * 10 - Math.Round(v * 10)) < 1e-9 ? 1 : 2;
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            return UI.Core.NumberFormat.Number(v, decimals, ru) ?? "?";
        }
    }
}
