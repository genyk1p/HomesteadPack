using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Ships.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// The list of ships on Kerbin (rules_finance.txt, section 11 «VAB и SPH»: the list of ready ships, launch only from
    /// here, the crew chosen at the launch; «Отделы»: the queue's order). Two parts: the ship department's queue (two lines
    /// per job: what, work left, days at the output now; then «Отменить», «Выше» at the right edge) and the ships of the
    /// list (built, on a launch
    /// site, back from a flight). Opened by a click on the launch pad or runway in the Space Center (the game's launch window
    /// is replaced) and from the finance window; shown in the Space Center and the editors. Refreshed twice a second while
    /// open; rebuilt when the set of lines changes.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class ShipsWindow : MonoBehaviour
    {
        const float NameWidth = 196, NumberWidth = 60, ButtonWidth = 78;
        static ShipsWindow instance;

        HsWindow window;
        RectTransform queueList, shipList, launcherList;
        TextMeshProUGUI rate, queueEmpty, shipEmpty;
        string signature;
        float refreshedAt;
        readonly List<Action> refreshers = new List<Action>();
        readonly Dictionary<string, int> siteChoice = new Dictionary<string, int>();
        CrewPicker crew;

        static bool SceneHasWindow => HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.EDITOR;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Ships_" + key, args);

        void Start()
        {
            if (!SceneHasWindow)
            {
                Destroy(this);
                return;
            }
            instance = this;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            crew?.Close();
            window?.Destroy();
            window = null;
        }

        /// <summary>Open the list (Space Center, editors).</summary>
        public static void Show()
        {
            if (instance == null || FinanceScenario.Instance == null) return;
            instance.Open();
        }

        void Open()
        {
            try
            {
                if (window == null)
                {
                    if (HsCanvas.Get() == null) return;
                    Build();
                }
                window.Visible = true;
                signature = null;
                Refresh();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships window failed to open: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
                window?.Destroy();
                window = null;
            }
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("ships", L("Title"), icon, HsStyle.FinanceWidth);
            var body = HsUi.Vertical(window.Body, "ships", 0);
            HsUi.Layout(body, -1, -1, 1);
            HsHint.On(HsUi.Text(body.transform, L("QueueTitle"), HsStyle.SizeHeader, HsStyle.Birch, true), "Ships_Queue");
            rate = HsUi.Text(body.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(body.transform, HsStyle.Step);
            queueList = (RectTransform)HsUi.Vertical(body.transform, "queue", 0).transform;
            queueEmpty = HsUi.Text(body.transform, L("QueueEmpty"), HsStyle.SizeTable, HsStyle.Lichen);
            HsUi.Gap(body.transform, HsStyle.SectionGap);
            HsHint.On(HsUi.Text(body.transform, L("ListTitle"), HsStyle.SizeHeader, HsStyle.Birch, true), "Ships_Store");
            HsUi.Gap(body.transform, HsStyle.Step);
            shipList = (RectTransform)HsUi.Vertical(body.transform, "list", 0).transform;
            shipEmpty = HsUi.Text(body.transform, L("ListEmpty"), HsStyle.SizeTable, HsStyle.Lichen);
            // the series of launchers (todo/serial-tz.md Н-8, rules СЕР13): what the rocket folder holds and how far each went
            HsUi.Gap(body.transform, HsStyle.SectionGap);
            HsUi.Text(body.transform, Localizer.Format("#LOC_Homestead_Serial_Title"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Gap(body.transform, HsStyle.Step);
            launcherList = (RectTransform)HsUi.Vertical(body.transform, "launchers", 0).transform;
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            var s = FinanceScenario.Instance;
            if (s == null || window == null) return;
            try
            {
                string sig = string.Join("|", s.Yard.Jobs.Select(j => j.Kind + j.ShipId + j.Site))
                             + "#" + string.Join("|", s.Yard.Ships.Select(x => x.Id + x.State + x.Site + x.NeedsService + x.Name))
                             + "#" + RefitSession.ShipId
                             + "#" + string.Join("|", s.SeriesLaunchers.Select(l => l.Key + l.K.ToString("R") + l.Name + l.Tonnes + l.ByStock))
                             + "#" + string.Join("|", Series.SeriesRegistry.Files.Select(f => f.Name + f.Key + f.NotLauncher + f.ByStock));
                if (sig != signature)
                {
                    signature = sig;
                    Rebuild(s);
                    window.FitHeight();
                }
                double points = s.QueuePointsNow(), reserve = s.ShipReserve();
                HsUi.Set(rate, reserve > 0 ? L("RateReserve", FinTab.N(points, 1), FinTab.N(reserve, 2))   // СЕР25
                                           : L("Rate", FinTab.N(points, 1)));
                foreach (var r in refreshers) r();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships window: refresh failed: {e}");
                window.Visible = false;
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        /// <summary>Rules СЕР13: a line per launcher of the series — its file, tonnes, built copies, the multiplier of its work
        /// now; files of the folder that are not launchers with why, and launchers saved by the stock «Save».</summary>
        void FillLaunchers(FinanceScenario s)
        {
            string SL(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Serial_" + key, args);
            var m = Finances.Model;
            if (!s.SeriesReadable)
            {
                HsUi.Text(launcherList, SL("Unread"), HsStyle.SizeTable, HsStyle.Ember);
                return;
            }
            var launchers = s.SeriesLaunchers.OrderBy(l => l.Name, StringComparer.Ordinal).ToList();
            var files = Series.SeriesRegistry.Files.ToList();
            if (!Series.LauncherApi.Available)
                HsUi.Text(launcherList, SL("NoLauncherRating"), HsStyle.SizeTable, HsStyle.Wheat);
            if (launchers.Count == 0 && files.Count == 0 || m == null)
            {
                if (Series.LauncherApi.Available) HsUi.Text(launcherList, SL("Empty"), HsStyle.SizeTable, HsStyle.Lichen);
                return;
            }
            foreach (var l in launchers)
                HsUi.Text(launcherList, SL("Row", l.Name.Length > 0 ? l.Name : l.Key, l.Tonnes, FinTab.N(l.K, 2),
                    FinTab.N(Finance.Core.Experience.Series(m, l.K), 3)), HsStyle.SizeTable, HsStyle.Birch);
            foreach (var f in files.Where(f => f.NotLauncher != null).OrderBy(f => f.Name, StringComparer.Ordinal))
                HsUi.Text(launcherList, SL("FileNot", f.Name, f.NotLauncher), HsStyle.SizeTable, HsStyle.Ember);
            foreach (var l in launchers.Where(l => l.ByStock))
                HsUi.Text(launcherList, SL("FileNot", l.Name, SL("ByStock", l.Tonnes)), HsStyle.SizeTable, HsStyle.Wheat);
        }

        static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
        }

        void Rebuild(FinanceScenario s)
        {
            refreshers.Clear();
            Clear(queueList);
            Clear(shipList);
            Clear(launcherList);
            FillLaunchers(s);
            var jobs = s.Yard.Jobs;
            for (int i = 0; i < jobs.Count; i++)
            {
                int index = i;
                var j = jobs[i];
                // Two lines, as a ship of the store: the job and its numbers, then the buttons at the right edge. In one line with
                // the buttons the job had NameWidth and «Восстановление: Стартовая площадка» ended in «...» (seen in the game
                // 2026-11-13); a job taking the free width moved the numbers of the rows with and without «Отменить» apart.
                if (i > 0) Divider(queueList);
                var box = HsUi.Vertical(queueList, "job", HsStyle.Step / 2);
                var row = new HsRow(box.transform, i % 2 == 1).FlushRight();   // the box ends in buttons (HsRow.FlushRight)
                var jobLabel = row.Label(JobText(j), NameWidth);
                HsUi.Layout(jobLabel, NameWidth, flexWidth: 1);   // the free width; a very long ship name still ends in «...»
                jobLabel.raycastTarget = true;
                HsUi.Tooltip(jobLabel, JobText(j));
                var left = row.Number(NumberWidth);
                var days = row.Number(NumberWidth);
                var buttons = new HsRow(box.transform, i % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
                buttons.Group.childAlignment = TextAnchor.MiddleRight;
                if (j.Kind != ShipJobKind.Recondition)
                {
                    string id = j.ShipId;
                    HsButton.Create(buttons.T, L("Cancel"), () => { string why = s.CancelShip(id); if (why != null) Say(why); Refresh(); },
                        false, ButtonWidth);
                }
                var up = HsButton.Create(buttons.T, L("Up"), () => { s.MoveShipJobUp(index); Refresh(); }, false, ButtonWidth);
                up.SetEnabled(i > 0, L("UpFirst"));
                refreshers.Add(() =>
                {
                    if (index >= s.Yard.Jobs.Count) return;
                    var job = s.Yard.Jobs[index];
                    HsUi.Set(left, L("Tonnes", FinTab.N(job.Left, 1)));
                    double d = s.Yard.DaysTo(index, s.QueuePointsNow());
                    HsUi.Set(days, double.IsInfinity(d) ? FinTab.L("Never") : L("Days", FinTab.N(d, 1)));
                });
            }
            HsUi.Show(queueList, jobs.Count > 0);
            HsUi.Show(queueEmpty, jobs.Count == 0);

            var ships = s.Yard.Ships.Where(x => x.State != ShipState.Building).ToList();
            for (int i = 0; i < ships.Count; i++)
                ShipRow(s, ships[i], i);
            HsUi.Show(shipList, ships.Count > 0);
            HsUi.Show(shipEmpty, ships.Count == 0);
        }

        /// <summary>«Разобрать» with what it brings in its tooltip (ФН35 by copies).</summary>
        void ScrapButton(FinanceScenario s, ShipEntry e, HsRow buttons)
        {
            string id = e.Id;
            var scrap = HsButton.Create(buttons.T, L("Scrap"), () => { string why = s.ScrapShip(id); if (why != null) Say(why); Refresh(); },
                false, ButtonWidth);
            double back = s.ScrapValue(e);
            if (double.IsNaN(back)) scrap.SetEnabled(false, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            else scrap.SetTip(L("ScrapBack", FinanceScenario.Money(back)));
        }

        internal static string JobText(ShipJob j)
        {
            switch (j.Kind)
            {
                case ShipJobKind.Build: return L("JobBuild", j.Name);
                case ShipJobKind.Service: return L("JobService", j.Name);
                case ShipJobKind.Rollout: return L("JobRollout", j.Name, FinanceScenario.SiteName(j.Site));
                case ShipJobKind.Refit: return L("JobRefit", j.Name);
                default: return L("JobRecondition", FinanceScenario.SiteName(j.Site));
            }
        }

        /// <summary>A thin line between two ships (or jobs): their name, state and buttons are one block (player's screenshot
        /// 2026-11-15, kerbalizm2: two ships of the store read as one, whose buttons were whose was not clear).</summary>
        static void Divider(Transform list)
        {
            HsUi.Gap(list, HsStyle.Step);
            HsUi.Box(list, "divider", HsStyle.Mist, -1, 1);
            HsUi.Gap(list, HsStyle.Step);
        }

        void ShipRow(FinanceScenario s, ShipEntry e, int i)
        {
            if (i > 0) Divider(shipList);
            var box = HsUi.Vertical(shipList, "ship", HsStyle.Step / 2);
            var top = new HsRow(box.transform, i % 2 == 1).FlushRight();   // the box ends in buttons (HsRow.FlushRight)
            top.Label(e.Name, NameWidth, bold: true);
            top.Label(L(e.Sph ? "SPH" : "VAB"), NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            top.Number(NumberWidth * 1.5f).text = L("Mass", FinTab.N(e.FullMass, 1));
            // The state on a line of its own: after the name, the building and the mass about 150 of the window's width are
            // left, and «ждёт запуска: Стартовая площадка» ran past the window's edge (player's screenshot 2026-11-13).
            var state = new HsRow(box.transform, i % 2 == 1).FlushRight().Label("", -1, HsStyle.SizeLabel, HsStyle.Lichen);
            var buttons = new HsRow(box.transform, i % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            string id = e.Id;
            if (RefitSession.ShipId == id)
            {
                // refit-C3-r2: its edit is open in the editor — locked, no buttons
                HsUi.Set(state, L("RefitOpen"));
                HsUi.Show(buttons.Group, false);
                return;
            }
            switch (e.State)
            {
                case ShipState.Ready when e.NeedsService:
                {
                    HsUi.Set(state, L("StateFlown"));
                    var service = HsButton.Create(buttons.T, L("Service"), () =>
                    {
                        string why = s.QueueShipService(id);
                        if (why != null) Say(why);
                        Refresh();
                    }, true, ButtonWidth * 1.3f);
                    refreshers.Add(() =>
                    {
                        string why = s.ServiceRefusal(id, out double price, out double work);
                        service.SetEnabled(why == null, why);
                        if (why == null) service.SetTip(L("ServiceTip", FinanceScenario.Money(price), FinTab.N(work, 2)));
                    });
                    RefitButton(s, e, buttons);
                    ScrapButton(s, e, buttons);
                    break;
                }
                case ShipState.Ready:
                {
                    HsUi.Set(state, e.Flown ? L("StateServiced") : L("StateReady"));
                    var sites = FinanceScenario.Sites(e.Sph);
                    if (!siteChoice.TryGetValue(id, out int k) || k >= sites.Count) k = 0;
                    siteChoice[id] = k;
                    HsButton siteButton = null;
                    siteButton = HsButton.Create(buttons.T, FinanceScenario.SiteName(sites[k]), () =>
                    {
                        int n = (siteChoice[id] + 1) % sites.Count;
                        siteChoice[id] = n;
                        siteButton.SetText(FinanceScenario.SiteName(sites[n]));
                    }, false, NameWidth);
                    if (sites.Count < 2) siteButton.SetEnabled(false, L("OneSite"));
                    var roll = HsButton.Create(buttons.T, L("Rollout"), () =>
                        s.Rollout(id, sites[siteChoice[id]], why => { if (why != null) Say(why); Refresh(); }), true, ButtonWidth * 1.3f);
                    refreshers.Add(() =>
                    {
                        string why = s.Yard.RolloutRefusal(id, sites[siteChoice[id]]);
                        roll.SetEnabled(why == null, why == null ? null : RefusalText(s, id, sites[siteChoice[id]]));
                    });
                    RefitButton(s, e, buttons);
                    ScrapButton(s, e, buttons);
                    break;
                }
                case ShipState.Servicing:
                    HsUi.Set(state, L("StateServicing"));
                    break;
                case ShipState.Refitting:
                    HsUi.Set(state, L("StateRefitting"));   // the cancel is the queue line's
                    break;
                case ShipState.RollingOut:
                    HsUi.Set(state, L("StateRollingOut", FinanceScenario.SiteName(e.Site)));
                    break;
                case ShipState.Launching:
                    HsUi.Set(state, L("StateLaunching", FinanceScenario.SiteName(e.Site)));
                    break;
                case ShipState.OnPad:
                    HsUi.Set(state, L("StateOnPad", FinanceScenario.SiteName(e.Site)));
                    HsButton.Create(buttons.T, L("Launch"), () => OpenCrew(s, id), true, ButtonWidth * 1.3f);
                    HsButton.Create(buttons.T, L("Back"), () => { s.RollBack(id); Refresh(); }, false, ButtonWidth * 1.3f).SetTip(L("BackTip"));
                    break;
            }
            if (buttons.T.childCount == 0) HsUi.Show(buttons.Group, false);
        }

        /// <summary>«Изменить» (todo/refit-tz.md Р9): the edit opens in the editor of the ship's building; grey with the reason
        /// (РЕД1) — in the window opened in the editor too: no edit from an editor.</summary>
        void RefitButton(FinanceScenario s, ShipEntry e, HsRow buttons)
        {
            string id = e.Id;
            var edit = HsButton.Create(buttons.T, L("Refit"), () =>
            {
                string why = s.BeginRefit(id);
                if (why != null) Say(why);
                Refresh();
            }, false, ButtonWidth);
            refreshers.Add(() =>
            {
                string why = s.RefitRefusal(id);
                edit.SetEnabled(why == null, why);
                if (why == null) edit.SetTip(L("RefitTip"));
            });
        }

        static string RefusalText(FinanceScenario s, string id, string site)
        {
            var other = s.Yard.OnSite(site);
            return other != null && other.Id != id ? L("SiteTaken", FinanceScenario.SiteName(site), other.Name) : L("NotReady");
        }

        static void Say(string text) => ScreenMessages.PostScreenMessage(text, 6f, ScreenMessageStyle.UPPER_CENTER);

        void OpenCrew(FinanceScenario s, string id)
        {
            var e = s.Yard.Find(id);
            var absent = new List<string>();
            var manifest = s.LaunchManifest(id, absent, out bool kept);
            if (e == null || manifest == null) return;
            crew?.Close();
            crew = new CrewPicker(e.Name, manifest, kept, absent, m =>
            {
                crew = null;
                if (m == null) return;
                s.Launch(id, m, why => { if (why != null) Say(why); });
            });
        }
    }

    /// <summary>
    /// The crew of a launch from the list (ФН37: chosen at the launch, the ship waits in the queue for days and the kerbals
    /// change): a line per seat of the ship's crewed parts, the seats numbered 1…N across the ship. The button of a seat (who
    /// sits there, or «пусто») opens a drop-down list (todo/crew-picker-tz.md): «пусто», then the available kerbals — crew and
    /// tourists — by profession (pilots, engineers, scientists, other professions, tourists) and name, with profession and
    /// level; one already in another seat is marked «место N», and picking them swaps the two (<see cref="CrewSeats.Assign"/>).
    /// Opens with the VAB's seating kept with the ship (todo/vab-crew-remember-tz.md; <c>kept</c>): its free kerbals in their
    /// seats, a line above the seats for each one who is not free (his seat stays empty), the seats the VAB left empty empty.
    /// A ship without it (queued before 0.8.48, back from a flight) is filled like the editor fills a new ship: the first
    /// crewed part, in roster order.
    /// </summary>
    public class CrewPicker
    {
        readonly HsWindow window;
        readonly Action<VesselCrewManifest> done;
        readonly List<(PartCrewManifest part, int seat, HsButton button)> seats = new List<(PartCrewManifest, int, HsButton)>();
        /// <summary>The available kerbals in the order of the list.</summary>
        readonly List<ProtoCrewMember> candidates;
        readonly VesselCrewManifest manifest;
        bool closed;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Ships_" + key, args);

        public CrewPicker(string shipName, VesselCrewManifest manifest, bool kept, IList<string> absent, Action<VesselCrewManifest> done)
        {
            this.manifest = manifest;
            this.done = done;
            var roster = HighLogic.CurrentGame.CrewRoster;
            // not those «on assignment» (inactive: a route's crew, the academy's teachers and students): KSP gives them no
            // control of a vessel and no EVA (the stock VAB dialog leaves them out too, DefaultCrewForVessel)
            var available = roster.Crew.Where(k => k.rosterStatus == ProtoCrewMember.RosterStatus.Available && !k.inactive)
                .Concat(roster.Tourist.Where(k => k.rosterStatus == ProtoCrewMember.RosterStatus.Available && !k.inactive)).ToList();
            var parts = manifest.GetCrewableParts();
            if (!kept && parts.Count > 0)
            {
                var first = parts[0];
                var free = available.Where(k => k.type == ProtoCrewMember.KerbalType.Crew).ToList();
                for (int i = 0; i < first.partCrew.Length && i < free.Count; i++)
                    first.AddCrewToSeat(free[i], i);
            }
            candidates = CrewSeats.Order(available, k => k.trait, k => k.type == ProtoCrewMember.KerbalType.Tourist, k => k.name);

            window = new HsWindow("ships_crew", L("CrewTitle", shipName), null, HsStyle.FinanceWidth);
            window.Closed = () => Finish(null);
            var body = HsUi.Vertical(window.Body, "crew", 0);
            HsUi.Layout(body, -1, -1, 1);
            if (parts.Count == 0)
                HsUi.Text(body.transform, L("CrewNoSeats"), HsStyle.SizeTable, HsStyle.Lichen);
            // who of the kept seating is not free: to be decided by the player (Ember — what needs his hand, homestead-ui)
            foreach (var line in absent ?? new List<string>())
                HsUi.Text(body.transform, line, HsStyle.SizeTable, HsStyle.Ember);
            if (absent != null && absent.Count > 0)
                HsUi.Gap(body.transform, HsStyle.Step);
            foreach (var p in parts)
                for (int i = 0; i < p.partCrew.Length; i++)
                {
                    int at = seats.Count;
                    var row = new HsRow(body.transform, at % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
                    row.Label(L("Seat", p.PartInfo?.title ?? "?", at + 1), SeatLabelWidth, HsStyle.SizeTable, HsStyle.Lichen);
                    var button = HsButton.Create(row.T, "", () => Pick(at));
                    HsUi.Layout(button, -1, HsStyle.ButtonHeight, 1);
                    button.SetTip(L("CrewPickTip"));
                    seats.Add((p, i, button));
                }
            HsUi.Gap(body.transform, HsStyle.GroupGap);
            var buttons = HsUi.Horizontal(body.transform, "buttons", HsStyle.Step * 2);
            HsButton.Create(buttons.transform, L("Launch"), LaunchNow, true, 120);
            HsButton.Create(buttons.transform, L("AskCancel"), () => Finish(null), false, 120);
            Show();
            window.Visible = true;
        }

        /// <summary>A kerbal who can still fly: the roster now, not the list taken when the window opened (while it is open, the
        /// player may fire a kerbal in the Astronaut Complex or another window may send one away). Crew or a tourist: a fired kerbal
        /// stays «available» as an applicant (KerbalRoster.SackAvailable) and must not fly.</summary>
        static ProtoCrewMember Free(string name)
        {
            var k = string.IsNullOrEmpty(name) ? null : HighLogic.CurrentGame?.CrewRoster?[name];
            return k != null && k.rosterStatus == ProtoCrewMember.RosterStatus.Available && !k.inactive
                   && (k.type == ProtoCrewMember.KerbalType.Crew || k.type == ProtoCrewMember.KerbalType.Tourist) ? k : null;
        }

        /// <summary>«Запустить»: a seated kerbal who is no longer available is taken out and the window stays open with the reason —
        /// the player sees the seat empty before the ship flies.</summary>
        void LaunchNow()
        {
            var gone = new List<string>();
            for (int i = 0; i < seats.Count; i++)
            {
                string name = seats[i].part.partCrew[seats[i].seat];
                if (string.IsNullOrEmpty(name) || Free(name) != null) continue;
                seats[i].part.RemoveCrewFromSeat(seats[i].seat);
                gone.Add(name);
            }
            if (gone.Count == 0)
            {
                Finish(manifest);
                return;
            }
            Show();
            Debug.LogWarning($"[Homestead] crew of a launch: no longer available, taken out: {string.Join(", ", gone)}");
            ScreenMessages.PostScreenMessage(L("CrewGone", string.Join(", ", gone)), 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>The seat's name column: «место 3: Mk1-3 Command Pod» (the number first: a long part name is cut, not it).</summary>
        const float SeatLabelWidth = 260;

        /// <summary>Who sits in each seat now (null — nobody), seats in the order of the window.</summary>
        string[] Names() => seats.Select(x => string.IsNullOrEmpty(x.part.partCrew[x.seat]) ? null : x.part.partCrew[x.seat]).ToArray();

        void Show()
        {
            foreach (var (part, seat, button) in seats)
            {
                string k = part.partCrew[seat];
                HsUi.Set(button.Label, string.IsNullOrEmpty(k) ? L("Empty") : k, string.IsNullOrEmpty(k) ? HsStyle.Lichen : HsStyle.Birch);
            }
        }

        /// <summary>The list of the seat <paramref name="at"/>: «пусто», then the kerbals.</summary>
        void Pick(int at)
        {
            var now = Names();
            var items = new List<HsDropdown.Item> { new HsDropdown.Item { Text = L("Empty"), Current = now[at] == null } };
            foreach (var k in candidates)
            {
                int where = CrewSeats.SeatOf(now, k.name);
                string note = L("CrewNote", Colonies.Residents.TraitTitle(k.trait), k.experienceLevel);
                if (where >= 0 && where != at) note = L("CrewNoteSeat", note, where + 1);
                items.Add(new HsDropdown.Item { Text = k.name, Note = note, Current = where == at });
            }
            HsDropdown.Open((RectTransform)seats[at].button.transform, items,
                i => Apply(CrewSeats.Assign(Names(), at, i == 0 ? null : candidates[i - 1].name)));
        }

        /// <summary>Write the seats into the crew manifest: first take out everyone who moves (a seat must be empty before a
        /// kerbal is put in — the game logs an error otherwise), then seat them one by one: a seat that fails (a kerbal no
        /// longer available, an error of the game) stays empty with the reason on the screen and the others are still seated;
        /// the buttons always show the manifest as it is.</summary>
        void Apply(string[] after)
        {
            if (closed) return;
            var before = Names();
            var failed = new List<string>();
            try
            {
                for (int i = 0; i < seats.Count; i++)
                    if (before[i] != after[i] && before[i] != null)
                        seats[i].part.RemoveCrewFromSeat(seats[i].seat);
                for (int i = 0; i < seats.Count; i++)
                {
                    if (before[i] == after[i] || after[i] == null) continue;
                    var k = Free(after[i]);
                    if (k == null)
                    {
                        Debug.LogWarning($"[Homestead] crew of a launch: «{after[i]}» is no longer available; seat {i + 1} left empty");
                        failed.Add(after[i]);
                        continue;
                    }
                    try
                    {
                        seats[i].part.AddCrewToSeat(k, seats[i].seat);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] crew of a launch: «{after[i]}» into seat {i + 1} failed: {e}");
                        failed.Add(after[i]);
                    }
                }
            }
            finally
            {
                Show();
            }
            if (failed.Count > 0)
                ScreenMessages.PostScreenMessage(L("CrewGone", string.Join(", ", failed)), 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        void Finish(VesselCrewManifest result)
        {
            if (closed) return;
            closed = true;
            HsDropdown.Close();
            window.Closed = null;
            window.Destroy();
            done?.Invoke(result);
        }

        public void Close() => Finish(null);
    }
}
