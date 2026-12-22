using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The window «Перевозки по маршруту» (the old window's Homestead_GuiManageTransfers), opened by «Перевозки» of the routes
    /// tab: a route picked from all (a list, or «&lt;» / «&gt;» to the one before or after); the resources its origin depot can
    /// send — not veins, not crew, not the registry's blacklist, not waste (Е4: only its station puts waste on a route), only those
    /// with a step (7д: a route carries mass) — with what is free there and «Выбрать». The resource picked: free at the origin,
    /// free and incoming at the destination, «Сколько везти» and «Перевезти» — refused with a message past the free capacity of
    /// the route (kg, the parcels on the way hold their share, ТК15) or past what is free at the origin. Below — what the route
    /// carries now with «Убрать» (the waste of a station stays: the route is permanent while it works, Е4), and the route's free
    /// and whole capacity. Refreshed twice a second while open; the lists are rebuilt when their resources change.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class TransfersWindow : MonoBehaviour
    {
        // the widest row (the route's) must fit inside: a row wider than the body widens every row and the window clips them
        const float Width = 560, ArrowWidth = 30, RouteWidth = 340, LabelWidth = 80, NumberWidth = 110, ButtonWidth = 90,
            FieldWidth = 110, GoWidth = 140;

        static TransfersWindow instance;

        HsWindow window;
        HsButton routeButton, prev, next, go;
        TextMeshProUGUI none, pickedName, originFree, destinationFree, freeCapacity, wholeCapacity;
        RectTransform sendList, carriedList, pickedBlock, routeBlock;
        HsField amount;
        string routeKey, picked;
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

        static string Key(IRoute r) => $"{r.OriginBody}:{r.OriginBiome}>{r.DestinationBody}:{r.DestinationBiome}";
        static string Title(IRoute r) => $"{r.OriginBody}:{r.OriginBiome}  >  {r.DestinationBody}:{r.DestinationBiome}";

        static List<IRoute> Routes(IRegistryCollection reg) =>
            (reg?.GetRoutes() ?? new List<IRoute>())
            .OrderBy(r => r.OriginBody, StringComparer.Ordinal).ThenBy(r => r.OriginBiome, StringComparer.Ordinal)
            .ThenBy(r => r.DestinationBody, StringComparer.Ordinal).ThenBy(r => r.DestinationBiome, StringComparer.Ordinal)
            .ToList();

        IRoute Current(IRegistryCollection reg, out List<IRoute> all)
        {
            all = Routes(reg);
            var r = all.FirstOrDefault(x => Key(x) == routeKey) ?? all.FirstOrDefault();
            if (r != null && Key(r) != routeKey)
            {
                routeKey = Key(r);
                picked = null;
            }
            return r;
        }

        /// <summary>What the origin depot may send on a route (the old window's GetAvailableResources).</summary>
        static List<IResourceStream> Sendable(IRegistryCollection reg, IRoute r) =>
            r.OriginDepot.GetResources()
                .Where(x => !x.ResourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX)
                    && !x.ResourceName.EndsWith(Homestead_CrewModule.CREW_RESOURCE_SUFFIX)
                    && !reg.TransferResourceBlacklist.Contains(x.ResourceName)
                    && !Waste.WasteSites.IsWaste(x.ResourceName)
                    && Colonies.Units.Table.TryGet(x.ResourceName, out _))
                .OrderBy(x => x.ResourceName, StringComparer.Ordinal)
                .ToList();

        /// <summary>Kg a new transfer may take: the route's free capacity, less the share the parcels on the way hold (ТК15).</summary>
        static double FreeKg(IRoute r)
        {
            double free = r.GetAvailablePayload();
            return r is Route held ? Math.Min(free, Construction.Parcels.FreeForFlowsKg(held)) : free;
        }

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

            HsUi.Gap(rt, HsStyle.GroupGap);
            var head2 = new HsRow(rt, false).FlushRight();
            head2.Label(Gui("COL_RESOURCE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            head2.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Gui("ROUTES_QUANTITY");
            head2.Label("", ButtonWidth);
            carriedList = (RectTransform)HsUi.Vertical(rt, "carried", 0).transform;

            HsUi.Gap(rt, HsStyle.GroupGap);
            freeCapacity = Pair(rt, Gui("TRANSFERS_FREE_PAYLOAD"));
            wholeCapacity = Pair(rt, Gui("TRANSFERS_TOTAL_PAYLOAD"));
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
            var all = Routes(Registry());
            if (all.Count == 0) return;
            HsDropdown.Open((RectTransform)routeButton.transform, all.Select(r => new HsDropdown.Item
            {
                Text = Title(r), Note = Colonies.Units.Tonnes(r.Payload), Current = Key(r) == routeKey,
            }).ToList(), i =>
            {
                routeKey = Key(all[i]);
                picked = null;
                Refresh();
            });
        }

        void Step(int by)
        {
            var all = Routes(Registry());
            if (all.Count == 0) return;
            int i = all.FindIndex(r => Key(r) == routeKey);
            i = ((i < 0 ? 0 : i + by) % all.Count + all.Count) % all.Count;
            routeKey = Key(all[i]);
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
                var r = reg == null ? null : Current(reg, out var all);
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
                routeButton.SetText(Title(r));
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
                string csig = routeKey + "|" + string.Join(",", carried.ToArray());
                if (csig != carriedSignature)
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
                    var d = r.DestinationDepot.GetResources().FirstOrDefault(x => x.ResourceName == picked);
                    HsUi.Set(pickedName, picked);
                    HsUi.Set(originFree, HomesteadUnits.Format(o.Available));
                    HsUi.Set(destinationFree, $"{HomesteadUnits.Format(d?.Available ?? 0)} / {HomesteadUnits.Format(d?.Incoming ?? 0)}");
                    state.Add($"picked {picked}: origin free {o.Available}, destination {d?.Available ?? 0} / {d?.Incoming ?? 0}");
                }
                double free = FreeKg(r);
                HsUi.Set(freeCapacity, Colonies.Units.Tonnes(free));
                HsUi.Set(wholeCapacity, Colonies.Units.Tonnes(r.Payload));
                state.Add($"capacity free {Colonies.Units.Tonnes(free)} of {Colonies.Units.Tonnes(r.Payload)}");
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
                    var reg = Registry();
                    var r = reg == null ? null : Current(reg, out _);
                    var s = r?.OriginDepot.GetResources().FirstOrDefault(x => x.ResourceName == name);
                    HsUi.Set(free, HomesteadUnits.Format(s?.Available ?? 0));
                    state.Add($"send {name}: {s?.Available ?? 0}{(isPicked ? " (picked)" : "")}");
                });
            }
        }

        void BuildCarried(List<string> carried)
        {
            carriedRefreshers.Clear();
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
                var remove = HsButton.Create(row.T, L("Remove"), () => Remove(name), false, ButtonWidth);
                // Е4 (20.4): the waste of stations on a route stays while they work
                remove.SetEnabled(!waste, Localizer.Format("#LOC_Homestead_WASTE_ROUTE_LOCKED_MESSAGE", name));
                carriedRefreshers.Add(() =>
                {
                    var reg = Registry();
                    var r = reg == null ? null : Current(reg, out _);
                    int v = r != null && r.GetResources().TryGetValue(name, out int q) ? q : 0;
                    HsUi.Set(qty, HomesteadUnits.Format(v));
                    state.Add($"carried {name}: {v}{(waste ? " (waste)" : "")}");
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
            if (kg == null || kg.Value > r.GetAvailablePayload() + 1e-6)
                return Say(Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_INSUFFICIENT_PAYLOAD_MESSAGE"));
            if (n > o.Available)
                return Say(Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_INSUFFICIENT_ORIGIN_RESOURCES_MESSAGE"));
            string said;
            try
            {
                var result = r.AddResource(picked, n);
                // ТК15: the capacity held by the parcels on the way — said to the player, nothing changed
                if (result is ParcelsHoldNegotiationResult held) said = Say(held.Message);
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
                else said = null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] transfers window: adding {n} {picked} to {routeKey} failed: {e}");
                said = Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            Refresh();
            return said;
        }

        /// <summary>«Убрать»: null — removed, else what the player was told.</summary>
        string Remove(string name)
        {
            var reg = Registry();
            var r = reg == null ? null : Current(reg, out _);
            if (r == null) return "no route";
            if (Waste.WasteSites.IsWaste(name)) return Say(Localizer.Format("#LOC_Homestead_WASTE_ROUTE_LOCKED_MESSAGE", name));
            if (!r.GetResources().TryGetValue(name, out int q)) return Say(L("GoneCarried", name));
            string said = null;
            try
            {
                var result = r.RemoveResource(name, q);
                if (result is BrokenNegotiationResult broken)
                {
                    string format = Localizer.Format("#LOC_Homestead_TRANSPORTER_UI_CANNOT_CANCEL_TRANSFER_MESSAGE");
                    foreach (var b in broken.BrokenDependencies) said = Say(string.Format(format, b));
                }
                else if (result is FailedNegotiationResult failedResult)
                {
                    foreach (var m in failedResult.MissingResources)
                        said = Say(Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_RETURN_FAILED", m.Key));
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] transfers window: removing {name} from {routeKey} failed: {e}");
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
        /// «pick» resource, «amount» digits, «go», «remove» resource. The window's state after it, with what the player was told.</summary>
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
                        case "remove": said = w.Remove(arg); break;
                        default: return "no such word «" + what + "» (open, close, route, prev, next, pick, amount, go, remove)";
                    }
                    break;
            }
            return (said != null ? "SAID: " + said + "\n" : "") + McpState();
        }
    }
}
