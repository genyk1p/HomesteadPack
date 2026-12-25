using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Roads;
using Homestead.Routes;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The window «Перевозки по маршруту» (the old window's Homestead_GuiManageTransfers), opened by «Перевозки» of the routes
    /// tab: a route of ships or a way over the roads (ДО-4: a haul, or a joined pair of bases without one yet — ICargoWay) picked from all (a list, or «&lt;» / «&gt;» to the one before or after); the resources its origin depot can
    /// send — not veins, not crew, not the registry's blacklist, not waste (Е4: only its station puts waste on a route), only those
    /// with a step (7д: a route carries mass) — with what is free there and «Выбрать». The resource picked: free at the origin,
    /// free and incoming at the destination, «Сколько везти» and «Перевезти» — refused with a message past the free capacity of
    /// the route (kg, the parcels on the way hold their share, ТК15) or past what is free at the origin. Below — what the route
    /// carries now, what of it is on the way and when it comes, how much of it «Убрать» takes off and the button (the waste of a station stays: the route is permanent while it
    /// works, Е4), and the route's free and whole capacity. Under «Сколько везти» — when that much comes (Ф2, Routes/CargoCarriers). Refreshed twice a second while open; the lists are rebuilt when their resources change.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class TransfersWindow : MonoBehaviour
    {
        // the widest row (the route's) must fit inside: a row wider than the body widens every row and the window clips them
        const float Width = 560, ArrowWidth = 30, RouteWidth = 340, LabelWidth = 80, NumberWidth = 110, ButtonWidth = 90,
            FieldWidth = 110, GoWidth = 140, OffWidth = 70, ReleadWidth = 300;

        static TransfersWindow instance;

        HsWindow window;
        HsButton routeButton, prev, next, go;
        TextMeshProUGUI none, pickedName, originFree, destinationFree, freeCapacity, wholeCapacity;
        RectTransform sendList, carriedList, pickedBlock, routeBlock;
        HsField amount;
        /// <summary>When the cargo typed in comes.</summary>
        TextMeshProUGUI comes;
        /// <summary>«Пересчитать путь» of a road haul a shorter way was built for (ТС27).</summary>
        HsButton relead;
        RectTransform releadRow;
        /// <summary>How much «Убрать» takes off, by resource (empty — all).</summary>
        readonly Dictionary<string, HsField> takeOff = new Dictionary<string, HsField>();
        /// <summary>The route the list of its cargo (and <see cref="takeOff"/>) was built for.</summary>
        string carriedRoute;
        string routeKey, picked;
        /// <summary>The way of <see cref="routeKey"/> as the last refresh found it: the rows read it (looking for it lists every way of every network).</summary>
        ICargoWay shown;
        string sendSignature, carriedSignature;
        readonly List<Action> sendRefreshers = new List<Action>(), carriedRefreshers = new List<Action>();
        float refreshedAt;
        /// <summary>The last refresh error, whole with its stack (logged and said once a kind; null — the last refresh went
        /// through).</summary>
        string refreshFailed;
        /// <summary>Shown while the last refresh failed: what the window shows is not up to date.</summary>
        TextMeshProUGUI failedLine;
        readonly List<string> state = new List<string>();

        static string Gui(string key, params object[] args) => Localizer.Format("#LOC_Homestead_GUI_" + key, args);
        static string L(string key, params object[] args) => ColonyWindow.L(key, args);

        static bool SceneHasWindow =>
            HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.FLIGHT
            || HighLogic.LoadedScene == GameScenes.TRACKSTATION || HighLogic.LoadedScene == GameScenes.EDITOR;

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
            HsDropdown.Close();
            window?.Destroy();
            window = null;
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (Time.realtimeSinceStartup - refreshedAt >= HsStyle.RefreshSeconds) Refresh();
        }

        // ------------------------------------------------------------------ data

        static IRegistryCollection Registry()
        {
            var reg = FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
            return reg != null && reg.IsLoaded ? reg : null;
        }

        static List<ICargoWay> Ways(IRegistryCollection reg) =>
            (reg?.GetRoutes() ?? new List<IRoute>()).OfType<ICargoWay>().Concat(reg == null ? new List<ICargoWay>() : RoadHauls.Ways())
            .OrderBy(r => r.OriginBody, StringComparer.Ordinal).ThenBy(r => r.OriginBiome, StringComparer.Ordinal)
            .ThenBy(r => r.DestinationBody, StringComparer.Ordinal).ThenBy(r => r.DestinationBiome, StringComparer.Ordinal)
            .ToList();

        ICargoWay Current(IRegistryCollection reg, out List<ICargoWay> all)
        {
            all = Ways(reg);
            var r = all.FirstOrDefault(x => x.Key == routeKey) ?? all.FirstOrDefault();
            if (r != null && r.Key != routeKey)
            {
                routeKey = r.Key;
                picked = null;
            }
            return r;
        }

        /// <summary>What the origin depot may send on a route (the old window's GetAvailableResources).</summary>
        static List<IResourceStream> Sendable(IRegistryCollection reg, ICargoWay r) =>
            (r.OriginDepot?.GetResources() ?? new List<IResourceStream>())
                .Where(x => !x.ResourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX)
                    && !x.ResourceName.EndsWith(Homestead_CrewModule.CREW_RESOURCE_SUFFIX)
                    && !reg.TransferResourceBlacklist.Contains(x.ResourceName)
                    && !Waste.WasteSites.IsWaste(x.ResourceName)
                    && Colonies.Units.Table.TryGet(x.ResourceName, out _))
                .OrderBy(x => x.ResourceName, StringComparer.Ordinal)
                .ToList();

        // ------------------------------------------------------------------ opening

        /// <summary>«Перевозки»: open on the route <paramref name="key"/> (null — the one last picked), or close when open.</summary>
        internal static void Toggle(string key)
        {
            if (instance == null)
            {
                Debug.LogError("[Homestead] transfers window: no keeper in this scene");
                Messenger.DisplayMessage(L("TransfersFailed"));
                return;
            }
            if (instance.window != null && instance.window.Visible && key == null)
            {
                instance.window.Close();
                return;
            }
            instance.Open(key);
        }

        /// <summary>Null — open; else why not (for MCP; the player is told on the screen).</summary>
        string Open(string key)
        {
            if (window == null && HsCanvas.Get() == null)
            {
                // a moment after a scene change: the next press tries again
                Messenger.DisplayMessage(L("NotReady"));
                return "the game's UI is not up yet";
            }
            try
            {
                if (window == null) Build();
                if (key != null && key != routeKey)
                {
                    routeKey = key;
                    picked = null;
                }
                window.Visible = true;
                Refresh();
                return null;
            }
            catch (Exception e)
            {
                // half built: made anew at the next press
                Debug.LogError($"[Homestead] transfers window failed to open: {e}");
                Messenger.DisplayMessage(L("TransfersFailed"));
                window?.Destroy();
                window = null;
                return "failed: " + e.Message;
            }
        }

        void Build()
        {
            var house = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            bool placed = HsPrefs.Get("transfers").HasValue;
            window = new HsWindow("transfers", Gui("TRANSFERS_TITLE"), house, Width, false);
            window.Closed += () => HsDropdown.Close();
            // first opened beside the colonies window (its button is there), not over it
            if (!placed)
                window.Root.anchoredPosition = new Vector2(HsStyle.WindowStartX + ColonyWindow.Width + HsStyle.GroupGap, HsStyle.WindowStartY);
            var root = HsUi.Vertical(window.Body, "transfers", 0);
            HsUi.Layout(root, -1, -1, 1);
            var t = root.transform;

            failedLine = HsUi.Text(t, L("TransfersStale"), HsStyle.SizeLabel, HsStyle.Ember);
            HsUi.Show(failedLine, false);
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(none, false);
            routeBlock = (RectTransform)HsUi.Vertical(t, "route", 0).transform;
            HsUi.Layout(routeBlock, -1, -1, 1);
            var rt = routeBlock.transform;

            var pick = new HsRow(rt, false, HsStyle.ButtonHeight).FlushRight();
            pick.Label(Gui("TRANSFERS_ROUTE"), LabelWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            prev = HsButton.Create(pick.T, "<", () => Step(-1), false, ArrowWidth);
            routeButton = HsButton.Create(pick.T, "", PickRoute, false, RouteWidth);
            next = HsButton.Create(pick.T, ">", () => Step(1), false, ArrowWidth);

            HsUi.Gap(rt, HsStyle.GroupGap);
            var head = new HsRow(rt, false).FlushRight();
            head.Label(Gui("COL_RESOURCE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Gui("TRANSFERS_IN_DEPOT");
            head.Label("", ButtonWidth);
            sendList = (RectTransform)HsUi.Vertical(rt, "send", 0).transform;

            HsUi.Gap(rt, HsStyle.GroupGap);
            pickedBlock = (RectTransform)HsUi.Vertical(rt, "picked", 0).transform;
            HsUi.Layout(pickedBlock, -1, -1, 1);
            var pt = pickedBlock.transform;
            pickedName = Pair(pt, Gui("TRANSFERS_RESOURCE_COLON"));
            originFree = Pair(pt, Gui("TRANSFERS_ORIGIN_COLON"));
            destinationFree = Pair(pt, Gui("TRANSFERS_DESTINATION_COLON"));
            var send = new HsRow(pt, false, HsStyle.ButtonHeight).FlushRight();
            send.Label(Gui("TRANSFERS_AMOUNT"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            amount = HsField.Create(send.T, FieldWidth);
            go = HsButton.Create(send.T, Gui("TRANSFERS_GO"), () => Go(), true, GoWidth);
            // in line with the rows' labels (HsRow's margin)
            comes = HsUi.Text(HsUi.Vertical(pt, "comes", 0, new RectOffset(HsStyle.Step, HsStyle.Step, 0, 0)).transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(comes, false);
            amount.Changed = Refresh;

            HsUi.Gap(rt, HsStyle.GroupGap);
            var head2 = new HsRow(rt, false).FlushRight();
            head2.Label(Gui("COL_RESOURCE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            head2.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Gui("ROUTES_QUANTITY");
            head2.Number(OffWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("HowMuch");
            head2.Label("", ButtonWidth);
            carriedList = (RectTransform)HsUi.Vertical(rt, "carried", 0).transform;

            HsUi.Gap(rt, HsStyle.GroupGap);
            freeCapacity = Pair(rt, Gui("TRANSFERS_FREE_PAYLOAD"));
            wholeCapacity = Pair(rt, Gui("TRANSFERS_TOTAL_PAYLOAD"));
            var again = new HsRow(rt, false, HsStyle.ButtonHeight).FlushRight();
            releadRow = (RectTransform)again.T;
            again.Label("", -1);
            relead = HsButton.Create(again.T, "", () => Relead(), false, ReleadWidth);
            HsUi.Show(releadRow, false);
        }

        /// <summary>A line «label — value» (the value Birch, numbers right-aligned).</summary>
        static TextMeshProUGUI Pair(Transform parent, string label)
        {
            var row = new HsRow(parent, false).FlushRight();
            row.Label(label, -1, HsStyle.SizeLabel, HsStyle.Lichen);
            return row.Number(NumberWidth * 2);
        }

        void PickRoute()
        {
            var all = Ways(Registry());
            if (all.Count == 0) return;
            HsDropdown.Open((RectTransform)routeButton.transform, all.Select(r => new HsDropdown.Item
            {
                Text = r.Title, Note = Colonies.Units.Tonnes(r.WholeKg), Current = r.Key == routeKey,
            }).ToList(), i =>
            {
                routeKey = all[i].Key;
                picked = null;
                Refresh();
            });
        }

        void Step(int by)
        {
            var all = Ways(Registry());
            if (all.Count == 0) return;
            int i = all.FindIndex(r => r.Key == routeKey);
            i = ((i < 0 ? 0 : i + by) % all.Count + all.Count) % all.Count;
            routeKey = all[i].Key;
            picked = null;
            Refresh();
        }

        // ------------------------------------------------------------------ refresh

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            state.Clear();
            try
            {
                var reg = Registry();
                var r = shown = reg == null ? null : Current(reg, out _);
                string why = reg == null ? L("NotLoaded") : r == null ? Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_NO_ROUTES_MESSAGE") : null;
                HsUi.Set(none, why ?? "");
                HsUi.Show(none, why != null);
                HsUi.Show(routeBlock, why == null);
                if (why != null)
                {
                    state.Add("none: " + why);
                    sendSignature = carriedSignature = null;
                    window.FitHeight();
                    return;
                }
                bool changed = false;
                routeButton.SetText(r.Title);
                var sendable = Sendable(reg, r);
                if (picked != null && sendable.All(x => x.ResourceName != picked)) picked = null;
                string sig = routeKey + "|" + picked + "|" + string.Join(",", sendable.Select(x => x.ResourceName).ToArray());
                if (sig != sendSignature)
                {
                    sendSignature = null;
                    BuildSend(sendable);
                    sendSignature = sig;
                    changed = true;
                }
                var carried = r.GetResources().Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
                var onWay = r.OnWay.All;
                string csig = routeKey + "|" + string.Join(",", carried.Select(c => c + onWay.Count(o => o.Resource == c)).ToArray());
                // an order that came while the player types how much to take off: its lines wait — a new field would lose the keyboard, and the digits would go to the game
                bool typing = carriedRoute == routeKey && takeOff.Values.Any(x => x.Focused) && takeOff.Keys.All(carried.Contains);
                if (csig != carriedSignature && !typing)
                {
                    carriedSignature = null;
                    BuildCarried(carried);
                    carriedSignature = csig;
                    changed = true;
                }
                state.Add("route: " + routeKey);
                foreach (var a in sendRefreshers) a();
                foreach (var a in carriedRefreshers) a();

                bool hasPick = picked != null;
                if (pickedBlock.gameObject.activeSelf != hasPick)
                {
                    HsUi.Show(pickedBlock, hasPick);
                    changed = true;
                }
                if (hasPick)
                {
                    var o = sendable.First(x => x.ResourceName == picked);
                    var d = r.DestinationDepot?.GetResources().FirstOrDefault(x => x.ResourceName == picked);
                    HsUi.Set(pickedName, picked);
                    HsUi.Set(originFree, HomesteadUnits.Format(o.Available));
                    HsUi.Set(destinationFree, $"{HomesteadUnits.Format(d?.Available ?? 0)} / {HomesteadUnits.Format(d?.Incoming ?? 0)}");
                    state.Add($"picked {picked}: origin free {o.Available}, destination {d?.Available ?? 0} / {d?.Incoming ?? 0}");
                }
                string when = hasPick ? ComesText(r) : "";
                if (comes.text != when)
                {
                    HsUi.Set(comes, when);
                    HsUi.Show(comes, when.Length > 0);
                    changed = true;   // one line or two
                }
                if (when.Length > 0) state.Add("comes: " + when);
                double free = r.FreeKg;
                HsUi.Set(freeCapacity, Colonies.Units.Tonnes(free));
                HsUi.Set(wholeCapacity, Colonies.Units.Tonnes(r.WholeKg));
                state.Add($"capacity free {Colonies.Units.Tonnes(free)} of {Colonies.Units.Tonnes(r.WholeKg)}");
                Homestead.Roads.Core.NetPath better = null;
                double saves = r is RoadHaul haul ? RoadHauls.Saves(haul, out better) : 0;
                if (better != null)
                {
                    relead.SetText(RoadBuilds.L("Relead", RoadBuilds.N(better.Km), RoadBuilds.N(Math.Floor(saves))));
                    state.Add($"relead: {better.Km:0.#} km, saves {saves:0.#} t·km");
                }
                if (releadRow.gameObject.activeSelf != (better != null))
                {
                    HsUi.Show(releadRow, better != null);
                    changed = true;
                }
                if (failedLine.gameObject.activeSelf)
                {
                    HsUi.Show(failedLine, false);
                    changed = true;
                }
                if (changed) window.FitHeight();
                refreshFailed = null;
            }
            catch (Exception e)
            {
                // the window keeps what it showed under an Ember line (a half built list must not read as «nothing to send»);
                // KSP.log and the screen once a kind — its place too: two NullReference of two routes differ by the stack
                string error = e.ToString();
                if (refreshFailed != error)
                {
                    refreshFailed = error;
                    Debug.LogError($"[Homestead] transfers window: {routeKey} not refreshed: {e}");
                    Messenger.DisplayMessage(L("TransfersStale"));
                }
                if (!failedLine.gameObject.activeSelf)
                {
                    HsUi.Show(failedLine, true);
                    window.FitHeight();
                }
                state.Add("ERROR: " + e.Message);
            }
        }

        /// <summary>When the amount typed in (nothing typed — the least one) would come to the destination; "" — at once, or it does not fit. Over the roads — by what way, too, or why it does not go.</summary>
        string ComesText(ICargoWay r)
        {
            string text = GroupedInput.Digits(amount.Text);
            int n = text.Length == 0 ? 1 : int.TryParse(text, out int typed) ? typed : 0;
            return n <= 0 ? "" : r.PlanText(picked, n, Finance.FinanceScenario.Now());
        }

        static void Clear(RectTransform list)
        {
            for (int i = list.childCount - 1; i >= 0; i--)
            {
                var child = list.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
        }

        void BuildSend(List<IResourceStream> sendable)
        {
            sendRefreshers.Clear();
            Clear(sendList);
            if (sendable.Count == 0)
                new HsRow(sendList, false).Label(Gui("NONE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            for (int i = 0; i < sendable.Count; i++)
            {
                string name = sendable[i].ResourceName;
                bool isPicked = name == picked;
                var row = new HsRow(sendList, i % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                row.Label(name, -1, HsStyle.SizeTable, isPicked ? HsStyle.Wheat : HsStyle.Birch);
                var free = row.Number(NumberWidth);
                HsButton.Create(row.T, L("Pick"), () =>
                {
                    picked = name;
                    Refresh();
                }, false, ButtonWidth).SetEnabled(!isPicked, L("Picked"));
                sendRefreshers.Add(() =>
                {
                    var s = shown?.OriginDepot?.GetResources().FirstOrDefault(x => x.ResourceName == name);
                    HsUi.Set(free, HomesteadUnits.Format(s?.Available ?? 0));
                    state.Add($"send {name}: {s?.Available ?? 0}{(isPicked ? " (picked)" : "")}");
                });
            }
        }

        void BuildCarried(List<string> carried)
        {
            carriedRefreshers.Clear();
            // what the player typed survives an order coming, not another route
            var typed = carriedRoute == routeKey ? takeOff.ToDictionary(p => p.Key, p => p.Value.Text) : new Dictionary<string, string>();
            carriedRoute = routeKey;
            takeOff.Clear();
            Clear(carriedList);
            if (carried.Count == 0)
                new HsRow(carriedList, false).Label(Gui("NONE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            for (int i = 0; i < carried.Count; i++)
            {
                string name = carried[i];
                var row = new HsRow(carriedList, i % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                row.Label(name, -1);
                var qty = row.Number(NumberWidth);
                bool waste = Waste.WasteSites.IsWaste(name);
                if (waste) HsUi.Layout(HsUi.Node(row.T, "noField"), OffWidth);
                else
                {
                    var field = takeOff[name] = HsField.Create(row.T, OffWidth);
                    if (typed.TryGetValue(name, out string was)) field.Text = was;
                    HsUi.Tooltip(field, L("HowMuchTip"));
                }
                var remove = HsButton.Create(row.T, L("Remove"), () => Remove(name), false, ButtonWidth);
                // Е4 (20.4): the waste of stations on a route stays while they work
                remove.SetEnabled(!waste, Localizer.Format("#LOC_Homestead_WASTE_ROUTE_LOCKED_MESSAGE", name));
                carriedRefreshers.Add(() =>
                {
                    int v = shown != null && shown.GetResources().TryGetValue(name, out int q) ? q : 0;
                    HsUi.Set(qty, HomesteadUnits.Format(v));
                    state.Add($"carried {name}: {v}{(waste ? " (waste)" : "")}");
                });
                BuildOnWay(name, i % 2 == 1);
            }
        }

        /// <summary>Under a resource of the route: «пришло N, в пути M — date», and a line for every further order.</summary>
        void BuildOnWay(string name, bool stripe)
        {
            List<Homestead.Routes.Core.CargoOrder> Orders() => shown?.OnWay.All.Where(o => o.Resource == name).ToList() ?? new List<Homestead.Routes.Core.CargoOrder>();
            int count = Orders().Count;
            for (int k = 0; k < count; k++)
            {
                int index = k;
                var line = new HsRow(carriedList, stripe).FlushRight().Label("", -1, HsStyle.SizeLabel, HsStyle.Lichen);
                carriedRefreshers.Add(() =>
                {
                    var orders = Orders();
                    if (index >= orders.Count)
                    {
                        HsUi.Set(line, "");   // it came while the player types: the list is made anew after that
                        return;
                    }
                    int all = shown != null && shown.GetResources().TryGetValue(name, out int q) ? q : 0;
                    string said = index > 0 ? Homestead.Routes.CargoArrivals.Text(orders[index])
                        : L("CargoRow", HomesteadUnits.Format(all - orders.Sum(o => o.Steps)), HomesteadUnits.Format(orders[0].Steps), KSPUtil.PrintDate(orders[0].ArrivesUT, false));
                    HsUi.Set(line, "  " + said);
                    state.Add("  " + said);
                });
            }
        }

        // ------------------------------------------------------------------ actions

        /// <summary>«Перевезти»: null — added, else what the player was told.</summary>
        string Go()
        {
            var reg = Registry();
            var r = reg == null ? null : Current(reg, out _);
            if (r == null || picked == null) return "no route or resource picked";
            string text = GroupedInput.Digits(amount.Text);
            if (!int.TryParse(text, out int n) || n <= 0)
            {
                amount.SetInvalid(true);
                return Say(L("AmountWhole"));
            }
            amount.SetInvalid(false);
            var o = Sendable(reg, r).FirstOrDefault(x => x.ResourceName == picked);
            if (o == null) return Say(L("GoneSend", picked));
            var kg = Colonies.Units.Table.MassKg(picked, n);
            // the roads tell themselves what they lack (RoadRefusedNegotiationResult)
            if (kg == null || r is Route ship && kg.Value > ship.GetAvailablePayload() + 1e-6)
                return Say(Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_INSUFFICIENT_PAYLOAD_MESSAGE"));
            if (n > o.Available)
                return Say(Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_INSUFFICIENT_ORIGIN_RESOURCES_MESSAGE"));
            string said;
            try
            {
                var result = r.AddResource(picked, n);
                // ТК15: the capacity held by the parcels on the way — said to the player, nothing changed
                if (result is ParcelsHoldNegotiationResult held) said = Say(held.Message);
                else if (result is RoadRefusedNegotiationResult no) said = Say(no.Message);
                else if (result is FailedNegotiationResult failedResult)
                {
                    // it should not fail here (the checks above): a bug somewhere
                    Debug.LogError($"[Homestead] transfers window: {routeKey} {picked} {n}: the origin depot refused: " +
                                   string.Join(", ", failedResult.MissingResources.Select(m => m.Key + " " + m.Value).ToArray()));
                    said = Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                }
                else if (result is InsufficientPayloadNegotiationResult over)
                {
                    Debug.LogError($"[Homestead] transfers window: {routeKey} {picked} {n}: payload short by {over.MissingPayload}");
                    said = Say(Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_INSUFFICIENT_PAYLOAD_MESSAGE"));
                }
                else if (result is BrokenNegotiationResult broken)
                {
                    // the route refuses that cargo (closed, the yard's limit or a department's stream, no step): Sendable keeps
                    // such resources out, so this is a bug somewhere — said, not swallowed
                    Debug.LogError($"[Homestead] transfers window: {routeKey} {picked} {n}: the route refused " +
                                   string.Join(", ", broken.BrokenDependencies.ToArray()));
                    said = Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                }
                else if (!(result is OkNegotiationResult))
                {
                    Debug.LogError($"[Homestead] transfers window: {routeKey} {picked} {n}: unexpected answer {result?.GetType().Name ?? "null"}");
                    said = Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                }
                else
                {
                    said = null;
                    // the first cargo of a pair made its haul, or this one went by another way: the window goes with it
                    var made = (r as RoadOffer)?.Made ?? (r as RoadHaul)?.Made;
                    if (made != null) routeKey = made.Key;
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] transfers window: adding {n} {picked} to {routeKey} failed: {e}");
                said = Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            Refresh();
            return said;
        }

        /// <summary>«Убрать»: as much as its field says, nothing there — all of it; null — removed, else what the player was told.</summary>
        string Remove(string name)
        {
            var reg = Registry();
            var r = reg == null ? null : Current(reg, out _);
            if (r == null) return "no route";
            if (Waste.WasteSites.IsWaste(name)) return Say(Localizer.Format("#LOC_Homestead_WASTE_ROUTE_LOCKED_MESSAGE", name));
            if (!r.GetResources().TryGetValue(name, out int q)) return Say(L("GoneCarried", name));
            takeOff.TryGetValue(name, out var field);
            string typed = field == null ? "" : GroupedInput.Digits(field.Text);
            if (typed.Length > 0)
            {
                if (!int.TryParse(typed, out int n) || n <= 0 || n > q)
                {
                    field.SetInvalid(true);
                    return Say(L("HowMuchWrong", HomesteadUnits.Format(q)));
                }
                q = n;
            }
            field?.SetInvalid(false);
            string said = null;
            try
            {
                var result = r.RemoveResource(name, q);
                if (result is BrokenNegotiationResult broken)
                {
                    string format = Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_CANNOT_CANCEL_TRANSFER_MESSAGE");
                    foreach (var b in broken.BrokenDependencies) said = Say(string.Format(format, b));
                }
                else if (result is RoadRefusedNegotiationResult no) said = Say(no.Message);
                else if (result is FailedNegotiationResult failedResult)
                {
                    foreach (var m in failedResult.MissingResources)
                        said = Say(Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_RETURN_FAILED", m.Key));
                }
                if (said == null && field != null) field.Text = "";
                // the last cargo of a road haul: the window stays on its pair
                if (said == null && r is RoadHaul h && h.Resources.Count == 0)
                    routeKey = RoadsScenario.Hauls.FirstOrDefault(x => x.Body == h.Body && x.From == h.From && x.To == h.To)?.Key ?? RoadOffer.KeyOf(h.Body, h.From, h.To);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] transfers window: removing {name} from {routeKey} failed: {e}");
                said = Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            Refresh();
            return said;
        }

        /// <summary>«Пересчитать путь»: the haul by the network of now.</summary>
        string Relead()
        {
            var reg = Registry();
            if (!((reg == null ? null : Current(reg, out _)) is RoadHaul h)) return "no road haul";
            string said;
            try
            {
                said = Say(RoadHauls.Relead(h, out var now));
                routeKey = now.Key;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] transfers window: leading {routeKey} anew failed: {e}");
                said = Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            Refresh();
            return said;
        }

        static string Say(string text)
        {
            Messenger.DisplayMessage(text);
            return text;
        }

        // ------------------------------------------------------------------ MCP

        /// <summary>Test (MCP): what the window shows («closed» when it is not open).</summary>
        public static string McpState()
        {
            if (instance == null) return "no transfers window in this scene";
            if (instance.window == null || !instance.window.Visible) return "closed";
            instance.Refresh();
            return string.Join("\n", instance.state.ToArray());
        }

        /// <summary>Test (MCP): «open» route (as McpState names it, «» — the last one), «close», «route» route, «prev», «next»,
        /// «pick» resource, «amount» digits, «go», «remove» resource[=steps], «relead». The window's state after it, with what the player was told.</summary>
        public static string McpPress(string what, string arg)
        {
            var w = instance;
            if (w == null) return "no transfers window in this scene";
            string said = null;
            switch (what)
            {
                case "open":
                    said = w.Open(string.IsNullOrEmpty(arg) ? null : arg);
                    break;
                case "close":
                    w.window?.Close();
                    return "closed";
                default:
                    if (w.window == null || !w.window.Visible) return "closed";
                    switch (what)
                    {
                        case "route": w.routeKey = arg; w.picked = null; break;
                        case "prev": w.Step(-1); break;
                        case "next": w.Step(1); break;
                        case "pick": w.picked = arg; break;
                        case "amount": w.amount.Text = arg; break;
                        case "go": said = w.Go(); break;
                        case "relead": said = w.Relead(); break;
                        case "remove":
                            int e = arg.IndexOf('=');
                            string off = e < 0 ? arg : arg.Substring(0, e);
                            if (w.takeOff.TryGetValue(off, out var field)) field.Text = e < 0 ? "" : arg.Substring(e + 1);
                            said = w.Remove(off);
                            break;
                        default: return "no such word «" + what + "» (open, close, route, prev, next, pick, amount, go, remove, relead)";
                    }
                    break;
            }
            return (said != null ? "SAID: " + said + "\n" : "") + McpState();
        }
    }
}
