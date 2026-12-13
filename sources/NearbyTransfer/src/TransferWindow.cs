using System;
using System.Collections.Generic;
using System.Linq;
using KSP.Localization;
using KSP.UI.Screens;
using NearbyTransfer.Core;
using NearbyTransfer.UI;
using NearbyTransfer.UI.Core;
using TMPro;
using UnityEngine;

namespace NearbyTransfer
{
    /// <summary>
    /// The window «Перелив ресурсов» in flight (own toolbar button, flight and map): the vessels within the radius of the
    /// difficulty settings around the active one, each with «А» and «Б» to pick the pair; a line whether the pair may transfer
    /// (free docking ports that could dock, TransferApi.Refusal); the resources both have — the amount and capacity on each
    /// side, «в А» and «в Б» with a field between them: the number in the field, or, when it is empty, as much as goes. A
    /// running transfer's button says «Стоп». The transfer moves 10 % of the receiver's capacity a second (TransferRules),
    /// in the physics step; it stops when the window closes, the pair changes or may not transfer any more, and when time
    /// warp goes on rails. The window is refreshed twice a second.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class TransferWindow : MonoBehaviour
    {
        const string IconPath = "NearbyTransfer/Icons/Transfer";
        const float NameMin = 120, DistanceWidth = 64, PickWidth = 40, AmountWidth = 150, MoveWidth = 64, FieldWidth = 96;

        sealed class Job
        {
            public PartResourceDefinition Res;
            public bool ToB;
            public bool Limited;       // the player asked for an amount: Remaining of it is left; else as much as goes
            public double Remaining;
        }

        ApplicationLauncherButton button;
        HsWindow window;
        bool failed;

        Guid idA, idB;
        readonly Dictionary<int, Job> jobs = new Dictionary<int, Job>();
        string notice;

        TextMeshProUGUI nearbyTitle, noneNearby, pairLine, noticeLine, noCommon, headA, headB;
        RectTransform vesselList, resourceBox, resourceList;
        readonly List<Action> refreshers = new List<Action>();
        readonly List<(Guid id, TextMeshProUGUI distance)> distances = new List<(Guid, TextMeshProUGUI)>();
        string vesselKey, resourceKey;
        float nextRefresh;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_NearbyTransfer_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        void Start()
        {
            Settings.Load();
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(RemoveButton);
            if (ApplicationLauncher.Ready) AddButton();
        }

        void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(RemoveButton);
            jobs.Clear();
            window?.Destroy();
            window = null;
            RemoveButton(HighLogic.LoadedScene);
        }

        void AddButton()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            var icon = GameDatabase.Instance.GetTexture(IconPath, false) ?? Texture2D.whiteTexture;
            button = ApplicationLauncher.Instance.AddModApplication(Open, Hide, null, null, null, null,
                ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW, icon);
        }

        void RemoveButton(GameScenes _)
        {
            if (button == null) return;
            ApplicationLauncher.Instance?.RemoveModApplication(button);
            button = null;
        }

        /// <summary>Open from code (the MCP bridge, tests): as the toolbar button does.</summary>
        public void Show()
        {
            if (button != null) button.SetTrue(true);
            else Open();
        }

        void Open()
        {
            if (failed || (window == null && HsCanvas.Get() == null))
            {
                button?.SetFalse(false);
                if (!failed) Log.Warning("the game's UI canvas is not up yet: the window opens on the next click");
                ScreenMessages.PostScreenMessage(L(failed ? "Failed" : "NotReady"), 5f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            try
            {
                if (window == null) Build();
                window.Visible = true;
                vesselKey = resourceKey = null;
                Refresh();
            }
            catch (Exception e)
            {
                failed = true;
                Log.Error($"the window failed to open: {e}");
                ScreenMessages.PostScreenMessage(L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                button?.SetFalse(false);
                window?.Destroy();
                window = null;
            }
        }

        void Hide()
        {
            jobs.Clear();
            if (window != null) window.Visible = false;
        }

        void Build()
        {
            window = new HsWindow("transfer", L("Title"), GameDatabase.Instance.GetTexture(IconPath, false), HsStyle.TransferWidth, false);
            window.Closed = () =>
            {
                jobs.Clear();
                button?.SetFalse(false);
            };
            var root = HsUi.Vertical(window.Body, "content", HsStyle.Step).transform;
            nearbyTitle = HsUi.Text(root, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            vesselList = HsUi.Vertical(root, "vessels", 0).GetComponent<RectTransform>();
            noneNearby = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.Step);
            pairLine = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            noticeLine = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Ember);

            resourceBox = HsUi.Vertical(root, "resources", 0).GetComponent<RectTransform>();
            HsUi.Gap(resourceBox, HsStyle.GroupGap - HsStyle.Step);
            var head = new HsRow(resourceBox, false);
            HsUi.Layout(head.Label(L("ColResource"), NameMin, HsStyle.SizeLabel, HsStyle.Lichen), NameMin, flexWidth: 1);
            headA = head.Number(AmountWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            headB = head.Number(AmountWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            resourceList = HsUi.Vertical(resourceBox, "list", 0).GetComponent<RectTransform>();
            noCommon = HsUi.Text(resourceBox, L("NoCommon"), HsStyle.SizeLabel, HsStyle.Lichen);
        }

        void Update()
        {
            if (window == null || !window.Visible || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + HsStyle.RefreshSeconds;
            try
            {
                Refresh();
            }
            catch (Exception e)
            {
                failed = true;
                jobs.Clear();
                Log.Error($"the window failed and closes: {e}");
                ScreenMessages.PostScreenMessage(L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                window.Visible = false;
                button?.SetFalse(false);
            }
        }

        static Vessel Find(Guid id) => id == Guid.Empty ? null : FlightGlobals.VesselsLoaded.FirstOrDefault(v => v != null && v.id == id);

        void Refresh()
        {
            int radius = TransferOptions.Radius;
            var near = TransferApi.Nearby(radius);
            Vessel active = FlightGlobals.ActiveVessel;

            // The pair: kept while both are near; A the active vessel, B the nearest other, unless the player picked others.
            Guid wasA = idA, wasB = idB;
            if (!near.Any(x => x.vessel.id == idA)) idA = near.Any(x => x.vessel == active) ? active.id : Guid.Empty;
            if (idB == idA || !near.Any(x => x.vessel.id == idB))
                idB = near.Where(x => x.vessel.id != idA).Select(x => x.vessel.id).FirstOrDefault();
            if ((idA != wasA || idB != wasB) && jobs.Count > 0)
            {
                // A vessel of the pair went out of range (or the active vessel changed): the transfer must not go on into
                // the vessel picked in its place.
                jobs.Clear();
                notice = L("PairLost");
            }
            Vessel a = Find(idA), b = Find(idB);

            HsUi.Set(nearbyTitle, L("Nearby", radius));
            string key = string.Join(";", near.Select(x => x.vessel.id.ToString("N"))) + "|" + idA + "|" + idB;
            if (key != vesselKey)
            {
                vesselKey = key;
                BuildVessels(near);
            }
            foreach (var (id, label) in distances)
            {
                var x = near.FirstOrDefault(n => n.vessel.id == id);
                if (x.vessel != null && x.vessel != active) HsUi.Set(label, L("Metres", NumberFormat.Whole(x.distance, Ru)));
            }
            HsUi.Show(vesselList, near.Count > 0);
            HsUi.Show(noneNearby, near.Count < 2);
            HsUi.Set(noneNearby, L("NoneNearby", radius));

            string why = near.Count < 2 ? null : TransferApi.Refusal(a, b);
            bool ok = near.Count >= 2 && why == null;
            if (!ok) jobs.Clear();
            HsUi.Show(pairLine, near.Count >= 2);
            HsUi.Set(pairLine, why ?? L("PairOk"), why == null ? HsStyle.Lichen : HsStyle.Ember);
            HsUi.Show(noticeLine, !string.IsNullOrEmpty(notice));
            HsUi.Set(noticeLine, notice ?? "");

            var shared = ok ? TransferApi.Shared(a, b) : new List<PartResourceDefinition>();
            foreach (int id in jobs.Keys.ToList())
                if (!shared.Any(r => r.id == id)) jobs.Remove(id);
            string rkey = ok ? idA + "|" + idB + "|" + string.Join(",", shared.Select(r => r.id)) : null;
            if (rkey != resourceKey)
            {
                resourceKey = rkey;
                BuildResources(a, b, shared);
            }
            HsUi.Show(resourceBox, ok);
            HsUi.Show(resourceList, shared.Count > 0);
            HsUi.Show(noCommon, ok && shared.Count == 0);
            if (ok)
            {
                HsUi.Set(headA, L("ColA", a.GetDisplayName()));
                HsUi.Set(headB, L("ColB", b.GetDisplayName()));
            }
            foreach (var r in refreshers) r();
            window.FitHeight();
        }

        void BuildVessels(List<(Vessel vessel, double distance)> near)
        {
            for (int i = vesselList.childCount - 1; i >= 0; i--) Destroy(vesselList.GetChild(i).gameObject);
            distances.Clear();
            Vessel active = FlightGlobals.ActiveVessel;
            for (int i = 0; i < near.Count; i++)
            {
                Vessel v = near[i].vessel;
                Guid id = v.id;
                var row = new HsRow(vesselList, i % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2);
                string name = v.GetDisplayName() + (v == active ? " " + L("Active") : "");
                var label = row.Label(name, NameMin);
                HsUi.Layout(label, NameMin, flexWidth: 1);
                var distance = row.Number(DistanceWidth);
                distance.text = v == active ? "" : L("Metres", NumberFormat.Whole(near[i].distance, Ru));
                distances.Add((id, distance));
                HsButton.Create(row.T, L("A"), () => Pick(id, true), id == idA, PickWidth).SetTip(L("PickA", name));
                HsButton.Create(row.T, L("B"), () => Pick(id, false), id == idB, PickWidth).SetTip(L("PickB", name));
            }
        }

        /// <summary>The vessel becomes side A (or B); if it was the other side, the sides swap.</summary>
        void Pick(Guid id, bool sideA)
        {
            if (sideA ? id == idA : id == idB) return;
            if (sideA)
            {
                if (id == idB) idB = idA;
                idA = id;
            }
            else
            {
                if (id == idA) idA = idB;
                idB = id;
            }
            jobs.Clear();
            notice = null;
            vesselKey = resourceKey = null;
            Refresh();
        }

        void BuildResources(Vessel a, Vessel b, List<PartResourceDefinition> shared)
        {
            refreshers.Clear();
            for (int i = resourceList.childCount - 1; i >= 0; i--) Destroy(resourceList.GetChild(i).gameObject);
            for (int i = 0; i < shared.Count; i++)
            {
                PartResourceDefinition res = shared[i];
                var box = HsUi.Vertical(resourceList, "resource", HsStyle.Step / 2);
                var top = new HsRow(box.transform, i % 2 == 1);
                HsUi.Layout(top.Label(TransferApi.Title(res), NameMin), NameMin, flexWidth: 1);
                var amountA = top.Number(AmountWidth);
                var amountB = top.Number(AmountWidth);
                var lockA = HsUi.Tooltip(amountA, "");
                var lockB = HsUi.Tooltip(amountB, "");
                amountA.raycastTarget = amountB.raycastTarget = true;

                var bottom = new HsRow(box.transform, i % 2 == 1, HsStyle.FieldHeight + HsStyle.Step);
                bottom.Group.childAlignment = TextAnchor.MiddleRight;
                HsButton toA = null, toB = null;
                HsField field = null;
                toA = HsButton.Create(bottom.T, L("ToA"), () => Toggle(res, false, field), false, MoveWidth);
                field = HsField.Create(bottom.T, FieldWidth);
                toB = HsButton.Create(bottom.T, L("ToB"), () => Toggle(res, true, field), false, MoveWidth);
                HsUi.Tooltip(field, L("FieldTip"));

                refreshers.Add(() =>
                {
                    Vessel va = Find(idA), vb = Find(idB);
                    if (va == null || vb == null) return;
                    TransferApi.Sum(va, res.id, out double haveA, out double capA, out bool lockedA);
                    TransferApi.Sum(vb, res.id, out double haveB, out double capB, out bool lockedB);
                    HsUi.Set(amountA, Amounts(haveA, capA, lockedA));
                    HsUi.Set(amountB, Amounts(haveB, capB, lockedB));
                    lockA.Text = lockedA ? L("Locked") : "";
                    lockB.Text = lockedB ? L("Locked") : "";
                    jobs.TryGetValue(res.id, out Job job);
                    Button(toA, job != null && !job.ToB, L("ToA"), haveB, capA - haveA, vb, va, res);
                    Button(toB, job != null && job.ToB, L("ToB"), haveA, capB - haveB, va, vb, res);
                });
            }
        }

        /// <summary>«1 200 / 2 000»; a star when some tank of the side is locked (its tooltip says so).</summary>
        static string Amounts(double have, double capacity, bool locked)
        {
            int decimals = capacity < 100 ? 2 : capacity < 10000 ? 1 : 0;
            string s = L("Of", NumberFormat.Number(have, decimals, Ru), NumberFormat.Number(capacity, decimals, Ru));
            return locked ? s + " *" : s;
        }

        static void Button(HsButton b, bool running, string label, double giverHas, double receiverRoom, Vessel giver, Vessel receiver,
                           PartResourceDefinition res)
        {
            b.SetText(running ? L("Stop") : label);
            if (running)
                b.SetEnabled(true);
            else if (giverHas <= TransferRules.Tolerance)
                b.SetEnabled(false, L("GiverEmpty", giver.GetDisplayName(), TransferApi.Title(res)));
            else if (receiverRoom <= TransferRules.Tolerance)
                b.SetEnabled(false, L("ReceiverFull", receiver.GetDisplayName(), TransferApi.Title(res)));
            else
            {
                b.SetEnabled(true);
                b.SetTip(L("MoveTip", giver.GetDisplayName(), receiver.GetDisplayName()));
            }
        }

        /// <summary>«в А» / «в Б»: start the transfer that way (the field's number, or as much as goes), or stop it.</summary>
        void Toggle(PartResourceDefinition res, bool toB, HsField field)
        {
            notice = null;
            if (jobs.TryGetValue(res.id, out Job job) && job.ToB == toB)
                jobs.Remove(res.id);
            else
            {
                string digits = GroupedInput.Digits(field != null ? field.Text : "");
                double remaining = -1;
                if (digits.Length > 0)
                {
                    if (!long.TryParse(digits, out long n) || n <= 0)
                    {
                        notice = L("ZeroAmount");
                        foreach (var r in refreshers) r();
                        return;
                    }
                    remaining = n;
                }
                jobs[res.id] = new Job { Res = res, ToB = toB, Limited = remaining > 0, Remaining = Math.Max(0, remaining) };
            }
            foreach (var r in refreshers) r();
        }

        void FixedUpdate()
        {
            if (jobs.Count == 0) return;
            try
            {
                if (window == null || !window.Visible)
                {
                    jobs.Clear();
                    return;
                }
                if (TimeWarp.CurrentRateIndex > 0 && TimeWarp.WarpMode == TimeWarp.Modes.HIGH)
                {
                    jobs.Clear();
                    notice = L("Warp");
                    return;
                }
                Vessel a = Find(idA), b = Find(idB);
                if (a == null || b == null || TransferApi.Refusal(a, b) != null)
                {
                    jobs.Clear();
                    return;
                }
                double dt = TimeWarp.fixedDeltaTime;
                foreach (Job job in jobs.Values.ToList())
                {
                    Vessel giver = job.ToB ? a : b, receiver = job.ToB ? b : a;
                    TransferApi.Sum(giver, job.Res.id, out double has, out _, out _);
                    TransferApi.Sum(receiver, job.Res.id, out double holds, out double capacity, out _);
                    double amount = TransferRules.Step(dt, capacity, has, capacity - holds, job.Limited ? job.Remaining : -1);
                    double moved = amount > 0 ? TransferApi.MoveNow(giver, receiver, job.Res, amount) : 0;
                    if (amount > 0 && moved <= TransferRules.Tolerance)
                    {
                        // There was room and resource, and the game moved nothing: say so, rather than the button going back quietly.
                        notice = L("NothingMoved");
                        Log.Warning($"{job.Res.name} from «{giver.GetDisplayName()}» to «{receiver.GetDisplayName()}»: {amount} asked, nothing moved");
                    }
                    // The game may store a rounding step more than asked: an amount never goes below zero (it would read as «all»).
                    if (job.Limited) job.Remaining = Math.Max(0, job.Remaining - moved);
                    if (moved <= TransferRules.Tolerance || (job.Limited && job.Remaining <= TransferRules.Tolerance))
                        jobs.Remove(job.Res.id);
                }
            }
            catch (Exception e)
            {
                jobs.Clear();
                Log.Error($"a transfer failed and stopped: {e}");
                notice = L("StepFailed");
            }
        }
    }
}
