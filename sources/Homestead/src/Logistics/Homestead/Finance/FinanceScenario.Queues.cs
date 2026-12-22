using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;
using KSP.Localization;
using UnityEngine;
using Upgradeables;

namespace Homestead.Finance
{
    /// <summary>
    /// Where the departments' work goes (todo/finance-module-tz.md, Ф-5, Ф-6, Ф-7): the science queue (ФН14), the building
    /// queue (ФН15) and the crew book (ФН23, ФН30); the ship department's work — to the ships' queue (step 2, Ф-12:
    /// FinanceScenario.Ships.cs). Work nobody takes is lost (ФН16).
    /// </summary>
    public partial class FinanceScenario
    {
        public readonly ScienceQueue Science = new ScienceQueue();
        /// <summary>Science studied but not yet given to R&amp;D: credited in pieces of 0.1 and more (R&amp;D fires events on
        /// every change) and on payday; saved, so nothing is lost between saves.</summary>
        public double ScienceUncredited;
        public readonly BuildingQueue Buildings = new BuildingQueue();
        public readonly CrewBook Crew = new CrewBook();
        /// <summary>What was finished since the last payday, for the month report.</summary>
        public readonly List<string> DoneThisMonth = new List<string>();

        const double ScienceCreditStep = 0.1;
        bool flightTrackerHooked;

        void HookEvents(bool add)
        {
            if (add)
            {
                GameEvents.onKerbalStatusChanged.Add(OnKerbalStatusChanged);
                GameEvents.onPartDeCoupleNewVesselComplete.Add(OnVesselSplit);
                GameEvents.onPartWillDie.Add(OnPartWillDie);
                GameEvents.OnGameSettingsApplied.Add(OnGameSettingsApplied);
                flightTrackerHooked = CrewBook.HookFlightTracker(OnFlightTracker, true);
                HookRecords(true);
            }
            else
            {
                GameEvents.onKerbalStatusChanged.Remove(OnKerbalStatusChanged);
                GameEvents.onPartDeCoupleNewVesselComplete.Remove(OnVesselSplit);
                GameEvents.onPartWillDie.Remove(OnPartWillDie);
                GameEvents.OnGameSettingsApplied.Remove(OnGameSettingsApplied);
                if (flightTrackerHooked) CrewBook.HookFlightTracker(OnFlightTracker, false);
                flightTrackerHooked = false;
                HookRecords(false);
            }
        }

        /// <summary>The difficulty settings were applied: the payday alarm takes the autopause switch again, the autopauses
        /// foresee again.</summary>
        void OnGameSettingsApplied()
        {
            Autopause.Autopauses.Changed = true;
            if (NextPayday >= 0) SetAlarm();
        }

        void LoadQueues(ConfigNode node)
        {
            Science.Topics.Clear();
            var sq = node.GetNode("SCIENCE_QUEUE");
            if (sq != null)
                foreach (var t in sq.GetNodes("TOPIC"))
                {
                    string id = t.GetValue("id");
                    if (string.IsNullOrEmpty(id)) continue;
                    Science.Topics.Add(new ScienceTopic
                    {
                        Id = id, Title = t.GetValue("title") ?? id, Total = Saved(t, "total", 0), Left = Saved(t, "left", 0),
                    });
                }
            Buildings.Jobs.Clear();
            unreadSites.Clear();
            HomeSites.Sites.Loaded();
            var bq = node.GetNode("BUILDING_QUEUE");
            Buildings.LastSite = 0;
            bq?.TryGetValue("lastSite", ref Buildings.LastSite);
            if (bq != null)
                foreach (var j in bq.GetNodes("JOB"))
                {
                    string id = j.GetValue("facility");
                    if (string.IsNullOrEmpty(id)) continue;
                    if (id.StartsWith(SiteJob.IdPrefix, StringComparison.Ordinal))
                    {
                        Buildings.SeenSite(id);
                        LoadSite(j);
                        continue;
                    }
                    int to = 0;
                    j.TryGetValue("toLevel", ref to);
                    bool done = false;
                    j.TryGetValue("done", ref done);
                    Buildings.Jobs.Add(new BuildingJob
                    {
                        FacilityId = id, Name = j.GetValue("name") ?? id, ToLevel = to, Price = Saved(j, "price", 0),
                        Total = Saved(j, "total", 0), Left = Saved(j, "left", 0), Done = done,
                    });
                }
            Crew.Load(node.GetNode("CREW"));
            DoneThisMonth.Clear();
            DoneThisMonth.AddRange(node.GetValues("doneThisMonth"));
        }

        void SaveQueues(ConfigNode node)
        {
            var sq = node.AddNode("SCIENCE_QUEUE");
            foreach (var t in Science.Topics)
            {
                var n = sq.AddNode("TOPIC");
                n.AddValue("id", t.Id);
                n.AddValue("title", t.Title);
                n.AddValue("total", t.Total.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("left", t.Left.ToString("R", CultureInfo.InvariantCulture));
            }
            var bq = node.AddNode("BUILDING_QUEUE");
            bq.AddValue("lastSite", Buildings.LastSite);
            foreach (var j in Buildings.Jobs)
            {
                var n = bq.AddNode("JOB");
                n.AddValue("facility", j.FacilityId);
                n.AddValue("name", j.Name);
                n.AddValue("toLevel", j.ToLevel);
                n.AddValue("price", j.Price.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("total", j.Total.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("left", j.Left.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("done", j.Done);
                if (j is SiteJob site) SaveSite(site, n);
            }
            foreach (var u in unreadSites) bq.AddNode(u.CreateCopy());
            Crew.Save(node.AddNode("CREW"));
            foreach (var d in DoneThisMonth) node.AddValue("doneThisMonth", d);
        }

        /// <summary>Give the departments' work to the queues (called by Grow).</summary>
        void TakeWork()
        {
            var done = new List<ScienceTopic>();
            bool hadScience = Science.Topics.Count > 0;
            double scienceBefore = RndScience + ScienceUncredited;
            double studied = Science.Study(Produced[(int)Dept.Science], done);
            ScienceUncredited += studied;
            State(Dept.Science).Account(Produced[(int)Dept.Science], studied);
            Produced[(int)Dept.Science] = 0;
            foreach (var t in done)
            {
                DoneThisMonth.Add(Localizer.Format("#LOC_Homestead_Finance_ScienceDone", $"{t.Title} ({t.Total:F1})"));
                var topic = t;
                Diagnostics.CareerEvents.Fire("science_done", () => Diagnostics.CareerEvents.F("id", topic.Id, "title", topic.Title,
                    "amount", topic.Total));
            }
            CheckScienceNode(scienceBefore);
            CreditScience(false);
            CheckIdle(Dept.Science, hadScience, Science.Topics.Count > 0);

            var built = new List<BuildingJob>();
            bool hadBuilding = Buildings.Jobs.Any(j => !j.Done);
            State(Dept.Construction).Account(Produced[(int)Dept.Construction], Buildings.Build(Produced[(int)Dept.Construction], built, Now()));
            Produced[(int)Dept.Construction] = 0;
            if (built.Count > 0)
            {
                foreach (var j in built)
                {
                    if (j is SiteJob s)
                    {
                        // ФН42: on Kerbin's surface — it stands up at once or waits for its place (HomeSites.Tick says which)
                        Debug.Log($"[Homestead] finance: {s.FacilityId} «{s.Name}»: work done ({s.Total:F2} t)");
                        HomeSites.Sites.Poke();
                        continue;
                    }
                    Debug.Log($"[Homestead] finance: {j.Name} level {j.ToLevel}: work done ({j.Total:F1} t)");
                    var job = j;
                    Diagnostics.CareerEvents.Fire("build_done", () => Diagnostics.CareerEvents.F("facility", job.FacilityId,
                        "name", job.Name, "to_level", job.ToLevel, "price", job.Price, "work_t", job.Total));
                    // The event is the work done (in any scene); the level is set when the building is loaded.
                    Autopause.Autopauses.Event(Autopause.Core.AutopauseKind.BuildingBuilt,
                        Localizer.Format("#LOC_Homestead_Finance_UpgradeDone", FinTab.Building(j.FacilityId), j.ToLevel));
                }
                ApplyFinishedUpgrades();
            }
            CheckIdle(Dept.Construction, hadBuilding, Buildings.Jobs.Any(j => !j.Done));

            bool hadShips = Yard.Jobs.Count > 0;
            ShipWork();
            CheckIdle(Dept.Ship, hadShips, Yard.Jobs.Count > 0);
        }

        void CreditScience(bool all)
        {
            if (ScienceUncredited <= 0 || ResearchAndDevelopment.Instance == null) return;
            if (!all && ScienceUncredited < ScienceCreditStep) return;
            ResearchAndDevelopment.Instance.AddScience((float)ScienceUncredited, TransactionReasons.ScienceTransmission);
            ScienceMonth += ScienceUncredited;
            ScienceUncredited = 0;
        }

        /// <summary>UT when the science department, at its sum of now, has studied <paramref name="units"/> more units from
        /// the queue (the queue goes in order, so a topic is done when the units of it and of all topics before it are studied);
        /// +infinity when it never does. The same forecast the autopauses stop the warp by (<see cref="WorkUT"/>), so the date
        /// agrees with the real queue, growth of the output included (the tab «Наука», todo/science-queue-tab-tz.md).</summary>
        public double ScienceReadyUT(double units) => WorkUT(Dept.Science, units);

        /// <summary>Units of science the department studies a month at its output of now (paid output and duty shift).</summary>
        public double SciencePerMonth()
        {
            var st = State(Dept.Science);
            return st.Paid + Model[Dept.Science].BasePoints;
        }

        /// <summary>New science for the queue (ScienceIntake: stock and Kerbalism).</summary>
        public void AddScience(string id, string title, double amount)
        {
            if (!(amount > 0)) return;
            // Subject titles carry the game's grammatical gender marks inside («низины^pf»); LocalizeRemoveGender strips
            // only one at the end.
            title = System.Text.RegularExpressions.Regex.Replace(title ?? id ?? "", @"\^[A-Za-z]{1,3}\b", "");
            Science.Add(id, title, amount);
            Diagnostics.CareerEvents.Fire("science_in", () => Diagnostics.CareerEvents.F("id", id, "title", title, "amount", amount,
                "queue_left", Science.Left, "vessel", FlightGlobals.ActiveVessel?.vesselName));
            Autopause.Autopauses.Changed = true;
            Debug.Log($"[Homestead] finance: science {title} +{amount:F2} queued ({Science.Topics.Count} topics, {Science.Left:F2} left)");
        }

        public static string FacilityTitle(string facilityId)
        {
            if (string.IsNullOrEmpty(facilityId)) return "";
            int slash = facilityId.LastIndexOf('/');
            return slash >= 0 ? facilityId.Substring(slash + 1) : facilityId;
        }

        /// <summary>The building menu's upgrade button (ФН15): into the construction department's queue, no money now.
        /// Returns "" when queued, else why not.</summary>
        public string QueueUpgrade(UpgradeableFacility facility)
        {
            if (!Finances.Enabled) return "finance module off";
            if (facility == null) return "no building";
            int level = facility.FacilityLevel;   // 0-based
            if (level >= facility.MaxLevel) return Localizer.Format("#LOC_Homestead_Finance_UpgradeTop");
            if (Buildings.Has(facility.id)) return Localizer.Format("#LOC_Homestead_Finance_UpgradeAlready");
            double price = facility.GetUpgradeCost();
            var job = Buildings.Add(Model, facility.id, FacilityTitle(facility.id), level + 2, price);
            if (job == null) return Localizer.Format("#LOC_Homestead_Finance_UpgradeAlready");
            Debug.Log($"[Homestead] finance: {job.Name} {level + 1} -> {job.ToLevel} queued, price {price:F0}, work {job.Total:F1} t");
            Diagnostics.CareerEvents.Fire("build_queued", () => Diagnostics.CareerEvents.F("facility", job.FacilityId, "name", job.Name,
                "from_level", level + 1, "to_level", job.ToLevel, "price", price, "work_t", job.Total, "free", job.Done));
            if (job.Done)
            {
                // No work (a free upgrade): built at once by the player's own click, so a plain message, not an autopause.
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Finance_UpgradeDone", FinTab.Building(job.FacilityId), job.ToLevel), 8f, ScreenMessageStyle.UPPER_CENTER);
                ApplyFinishedUpgrades();
            }
            Autopause.Autopauses.Changed = true;
            return "";
        }

        /// <summary>Cancel a building's upgrade (ФН15, Ф40 = А): the line leaves, its work done is lost, no money moves.
        /// Returns "" when cancelled, else why not (built and waiting for the level; not in the queue).</summary>
        public string CancelUpgrade(string facilityId)
        {
            var queued = Buildings.Jobs.Find(x => x.FacilityId == facilityId);
            if (queued == null) return Localizer.Format("#LOC_Homestead_FinWin_CancelGone");
            if (queued is SiteJob) return "paid when queued: HomeSites.Sites.Cancel gives its price back";   // the windows go there
            if (queued.Done) return Localizer.Format("#LOC_Homestead_FinWin_CancelBuilt");
            bool hadWork = Buildings.Jobs.Any(x => !x.Done);
            var j = Buildings.Cancel(facilityId);
            if (j == null) return Localizer.Format("#LOC_Homestead_FinWin_CancelGone");
            double done = BuildingQueue.WorkDone(j);
            Debug.Log($"[Homestead] finance: {j.Name} -> {j.ToLevel} cancelled, {done:F1} of {j.Total:F1} t done lost");
            Diagnostics.CareerEvents.Fire("build_cancel", () => Diagnostics.CareerEvents.F("facility", j.FacilityId, "name", j.Name,
                "to_level", j.ToLevel, "price", j.Price, "work_t", j.Total, "done_t", done));
            Autopause.Autopauses.Changed = true;
            CheckIdle(Dept.Construction, hadWork, Buildings.Jobs.Any(x => !x.Done));   // the queue emptied by the player: paid for nothing
            return "";
        }

        /// <summary>Move a building's upgrade one place up the queue (ФН15).</summary>
        public bool MoveUpgradeUp(string facilityId)
        {
            Autopause.Autopauses.Changed = true;
            return Buildings.MoveUp(facilityId);
        }

        /// <summary>UT when the construction department, at its sum of now, has worked <paramref name="tonnes"/> more; +infinity — never.</summary>
        public double ConstructionReadyUT(double tonnes) => WorkUT(Dept.Construction, tonnes);

        /// <summary>Tonnes the construction department works a day at its output of now (paid output and duty shift).</summary>
        public double ConstructionPerDay() => Model == null ? 0 : State(Dept.Construction).Paid + Model[Dept.Construction].BasePoints;

        /// <summary>Set the level of upgrades whose work is done; a building not loaded (outside the Space Center) waits.
        /// A building below the level the upgrade was queued from holds it (message); one already at the target drops it.
        /// The message «built» comes when the work is done (TakeWork, an autopause; a free upgrade — QueueUpgrade), not here.</summary>
        public void ApplyFinishedUpgrades()
        {
            foreach (var j in Buildings.Jobs.Where(x => x.Done && !(x is SiteJob)).ToList())
            {
                if (!ScenarioUpgradeableFacilities.protoUpgradeables.TryGetValue(j.FacilityId, out var proto)
                    || proto.facilityRefs.Count == 0)
                    continue;
                int now = proto.facilityRefs[0].FacilityLevel + 1;   // 1-based
                if (now < j.ToLevel - 1)
                {
                    // Held (a building that lost a level since, e.g. a cheat or another mod; the idea is Bureaucracy's KCT
                    // branch, Bur:2666 — KCT itself left the modpack in 0.6.6, Ф-14): the paid work stays and the level is set
                    // when the building is back at the level the upgrade was queued from.
                    ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Finance_UpgradeHeld", FinTab.Building(j.FacilityId)), 10f, ScreenMessageStyle.UPPER_CENTER);
                    Debug.LogWarning($"[Homestead] finance: {j.Name}: upgrade to {j.ToLevel} built, but the building is at level {now} — held");
                    continue;
                }
                Buildings.Remove(j.FacilityId);
                if (now == j.ToLevel - 1)
                {
                    foreach (var f in proto.facilityRefs) f.SetLevel(j.ToLevel - 1);
                    DoneThisMonth.Add(Localizer.Format("#LOC_Homestead_Finance_UpgradeDone", FinTab.Building(j.FacilityId), j.ToLevel));
                    Debug.Log($"[Homestead] finance: {j.Name} upgraded to level {j.ToLevel}");
                    var set = j;
                    Diagnostics.CareerEvents.Fire("build_level", () => Diagnostics.CareerEvents.F("facility", set.FacilityId,
                        "name", set.Name, "level", set.ToLevel));
                }
                else
                    Debug.Log($"[Homestead] finance: {j.Name} is already at level {now}: the upgrade to {j.ToLevel} is not needed");
            }
        }

        void CrewTick(double now)
        {
            Crew.Sync(Model, now);
            if (Homestead.Aevumin.AevuminRules.Active) Crew.LengthenTerms(now);
            CheckRetire(now, true);
        }

        /// <summary>Ф-К1: a breakup — the pieces' losses count with the ship (CrewBook.OnSplit).</summary>
        void OnVesselSplit(Vessel from, Vessel to)
        {
            try
            {
                Crew.OnSplit(from, to);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: a split of {from?.vesselName} not noted — a loss on its piece may cost a second penalty: {e}");
            }
        }

        /// <summary>Ф-К1: the crew of a dying part die with its ship (CrewBook.OnPartWillDie).</summary>
        void OnPartWillDie(Part p)
        {
            try
            {
                Crew.OnPartWillDie(p);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: the crew of dying {p?.partInfo?.name} not noted — their loss may cost a second penalty: {e}");
            }
        }

        void OnKerbalStatusChanged(ProtoCrewMember k, ProtoCrewMember.RosterStatus from, ProtoCrewMember.RosterStatus to)
        {
            if (!Finances.Enabled) return;
            try
            {
                Crew.OnStatusChanged(Model, k, from, to);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: loss of {k?.name} not counted: {e}");
            }
        }

        void OnFlightTracker(ProtoCrewMember k)
        {
            if (!Finances.Enabled || k == null) return;
            double launched = CrewBook.LaunchTime(k.name);
            double now = Now();
            // FlightTracker gives 0 for a kerbal whose launch it never saw (a rescued kerbal comes aboard without a
            // rollout): that would pay the whole game time as a flight (review 2026-11-12).
            if (double.IsNaN(launched) || launched <= 0 || launched > now)
            {
                Debug.Log($"[Homestead] finance: {k.name} back, but FlightTracker has no launch time — no bonus, no term extension");
                return;
            }
            Crew.Sync(Model, now);
            Crew.OnFlightRecorded(Model, k, now - launched);
        }
    }
}
