using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Construction
{
    /// <summary>
    /// The window «Посылки» (todo/pieces-tz.md П7, ПК18; skill homestead-ui): opened from the «Склад» tab — «Отправить» on a place
    /// (the place to send) or «Посылки» at the node (its parcels only). The node; the place — its mass, K and whose it is, the
    /// smallest container that takes it; every depot a cargo fleet of the node reaches — the term, the arrival and «Отправить», grey
    /// with why (<see cref="Parcels.SendRefusal"/>, the same check «Отправить» itself makes; a module on Kerbin's surface that may
    /// not leave it or finds no container — «build it on a low orbit and send it from there»; a heavy item that pulls the whole place
    /// into large containers — «take it out», with the terms whole and apart, Parcels.SplitHint); then the parcels on their way from
    /// and to the node — where, the days left, «Отозвать» (asked first). Refreshed twice a second while open; rebuilt when the place,
    /// the depots or the parcels change. Shown in the Space Center, the tracking station and flight (where the tab is).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class ParcelWindow : MonoBehaviour
    {
        const float Width = 740, NodeWidth = 230, DaysWidth = 70, DateWidth = 150, ButtonWidth = 100, TitleWidth = 200, LeftWidth = 100,
                    WideButton = 180, ManyWidth = 80;
        static ParcelWindow instance;

        HsWindow window;
        TextMeshProUGUI nodeLine, placeTitle, placeNote, noPlace, waysHead, noWays, noParcels;
        HsRow waysColumns, parcelsColumns;
        /// <summary>«build it on a low orbit» and its button (ModuleBuildWindow at the home world's orbit).</summary>
        VerticalLayoutGroup orbitHint;
        RectTransform ways, parcels;
        /// <summary>«Подряд»: the places of the warehouse to mark for the roads, the queue; the base they go to (null — not asked), what is marked.</summary>
        RectTransform many;
        string manyTo;
        readonly List<int> marked = new List<int>();
        const string ByRoad = "|road";
        string body, biome;
        /// <summary>The place to send (the warehouse's id); 0 — none (the node's parcels only).</summary>
        int placeId;
        string signature;
        float refreshedAt;
        readonly List<Action> refreshers = new List<Action>();
        /// <summary>Each destination's «Отправить» now: null — on, else why not (for McpState).</summary>
        readonly Dictionary<string, string> sendWhy = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Each destination's hint «take the heavy module out», or null (for McpState).</summary>
        readonly Dictionary<string, string> splitHint = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>The last refresh's failure, said in KSP.log once until a refresh goes through.</summary>
        string failed;
        /// <summary>The rows' check failures said in KSP.log (a destination and the error, once while the window is open).</summary>
        readonly HashSet<string> said = new HashSet<string>(StringComparer.Ordinal);
        PopupDialog dialog;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_ParcelW_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string Node(string b, string bi) => $"{b}:{bi}";

        static bool SceneHasWindow =>
            HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.FLIGHT
            || HighLogic.LoadedScene == GameScenes.TRACKSTATION;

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
            CloseDialog();
            window?.Destroy();
            window = null;
            if (instance == this) instance = null;
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        // ------------------------------------------------------------------ opening

        /// <summary>The window for place <paramref name="id"/> of a warehouse. Null — open; else why not (for the player).</summary>
        internal static string Show(int id)
        {
            var place = ConstructionScenario.Find(id);
            if (place == null) return L("PlaceGone");
            return Open(place.Body, place.Biome, id);
        }

        /// <summary>The window at the node body:biome — its parcels on the way. Null — open; else why not.</summary>
        internal static string Show(string b, string bi) => Open(b, bi, 0);

        static string Open(string b, string bi, int id)
        {
            if (instance == null)
            {
                Debug.LogError($"[Homestead] parcels window: {b}:{bi} — the window's object is not in this scene");
                return L("Failed");
            }
            try
            {
                return instance.OpenHere(b, bi, id);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] parcels window: {b}:{bi} did not open: {e}");
                // half built: made anew at the next open
                instance.CloseDialog();
                instance.window?.Destroy();
                instance.window = null;
                instance.signature = null;
                return L("Failed");
            }
        }

        string OpenHere(string b, string bi, int id)
        {
            if (HsCanvas.Get() == null)
            {
                Debug.LogError($"[Homestead] parcels window: {b}:{bi} — the UI canvas is not up");
                return L("Failed");
            }
            if (window == null) Build();
            if (b != body || bi != biome) CloseDialog();   // a question of the other node must not recall here
            body = b;
            biome = bi;
            placeId = id;
            manyTo = null;
            marked.Clear();
            signature = null;
            failed = null;
            said.Clear();
            window.Visible = true;
            Refresh();
            return null;
        }

        void CloseDialog()
        {
            if (dialog != null) dialog.Dismiss();
            dialog = null;
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("parcels", L("Title"), icon, Width, false);
            window.Closed += CloseDialog;
            var root = HsUi.Vertical(window.Body, "parcels", 0);
            HsUi.Layout(root, -1, -1, 1);
            var t = root.transform;
            nodeLine = HsUi.Text(t, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Gap(t, HsStyle.GroupGap);

            placeTitle = HsUi.Text(t, "", HsStyle.SizeTable, HsStyle.Birch, true);
            placeNote = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            noPlace = HsUi.Text(t, L("NoPlace"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.Step * 2);
            waysHead = HsUi.Text(t, L("WaysHead"), HsStyle.SizeLabel, HsStyle.Lichen);
            waysColumns = new HsRow(t, false).FlushRight();
            waysColumns.Label(L("ColTo"), NodeWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            waysColumns.Number(DaysWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColDays");
            waysColumns.Label(L("ColArrives"), DateWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            waysColumns.Label("", ButtonWidth);
            waysColumns.Label("", ManyWidth);
            ways = (RectTransform)HsUi.Vertical(t, "ways", 0).transform;
            noWays = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            many = (RectTransform)HsUi.Vertical(t, "many", 0).transform;
            orbitHint = HsUi.Vertical(t, "orbit", HsStyle.Step);
            HsUi.Text(orbitHint.transform, L("OrbitHint"), HsStyle.SizeLabel, HsStyle.Birch);
            var buildRow = new HsRow(orbitHint.transform, false, HsStyle.ButtonHeight).FlushRight();
            buildRow.Label("", -1);
            HsButton.Create(buildRow.T, L("BuildInOrbit"), BuildInOrbit, false, WideButton).SetTip(L("BuildInOrbitTip"));

            HsUi.Gap(t, HsStyle.SectionGap);
            HsUi.Text(t, L("OnWayHead"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Gap(t, HsStyle.Step);
            parcelsColumns = new HsRow(t, false).FlushRight();
            parcelsColumns.Label(L("ColParcel"), TitleWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            parcelsColumns.Label(L("ColWay"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            parcelsColumns.Number(LeftWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColLeft");
            parcelsColumns.Label("", ButtonWidth);
            parcels = (RectTransform)HsUi.Vertical(t, "onway", 0).transform;
            noParcels = HsUi.Text(t, L("NoParcels"), HsStyle.SizeLabel, HsStyle.Lichen);
        }

        // ------------------------------------------------------------------ refresh

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                if (!ConstructionScenario.IsLoaded)
                {
                    Debug.LogWarning($"[Homestead] parcels window: {body}:{biome} closed — the construction scenario is not loaded");
                    CloseDialog();
                    window.Visible = false;
                    return;
                }
                // the place went (loaded, destroyed, sent, moved by the MCP bridge): the node's parcels stay shown
                var place = placeId != 0 ? ConstructionScenario.Find(placeId) : null;
                if (place != null && (place.Body != body || place.Biome != biome)) place = null;
                if (place == null) placeId = 0;
                var dests = place != null ? Parcels.Destinations(body, biome) : new List<KeyValuePair<string, string>>();
                var roads = place != null ? Roads.RoadParcels.Destinations(body, biome) : new List<string>();
                if (manyTo != null && !roads.Contains(manyTo)) manyTo = null;
                var queue = Roads.RoadsScenario.Queue.Where(q => q.Body == body && q.From == biome).ToList();
                var stock = manyTo == null ? new List<Place>() : ConstructionScenario.PlacesOf(body, biome);
                marked.RemoveAll(id => stock.All(p => p.Id != id));
                var onWay = Parcels.Of(body, biome);
                bool routes = Routes.Fleets.Registry != null;
                string sig = $"{body}:{biome}|{placeId}|{routes}|" + string.Join("#", dests.Select(d => Node(d.Key, d.Value)).ToArray())
                             + "|" + string.Join("#", roads.ToArray()) + "|" + manyTo + "|" + string.Join("#", stock.Select(p => p.Id + "x" + p.Quantity).ToArray())
                             + "|" + string.Join("#", queue.Select(q => q.Place + ">" + q.To).ToArray())
                             + "|" + string.Join("#", onWay.Select(p => p.Id.ToString(CultureInfo.InvariantCulture)).ToArray());
                if (sig != signature)
                {
                    // the signature only after a rebuild that went through: a failed one is tried again at the next refresh
                    signature = null;
                    Rebuild(place, dests, roads, onWay, routes);
                    BuildMany(stock, queue);
                    signature = sig;
                    window.FitHeight();
                }
                foreach (var r in refreshers) r();
                // a refresh went through after a failure: the header says the node again
                if (failed != null) HsUi.Set(nodeLine, L("Node", Node(body, biome)), HsStyle.Birch);
                failed = null;
            }
            catch (Exception e)
            {
                // the window stays open and says so; KSP.log once until a refresh goes through
                if (failed != e.Message)
                {
                    failed = e.Message;
                    Debug.LogError($"[Homestead] parcels window: {body}:{biome} not refreshed: {e}");
                }
                HsUi.Set(nodeLine, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), HsStyle.Ember);
            }
        }

        static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
        }

        void Rebuild(Place place, List<KeyValuePair<string, string>> dests, List<string> roads, List<ParcelRecord> onWay, bool routes)
        {
            refreshers.Clear();
            sendWhy.Clear();
            splitHint.Clear();
            Clear(ways);
            Clear(parcels);
            HsUi.Set(nodeLine, L("Node", Node(body, biome)), HsStyle.Birch);
            bool any = place != null, some = dests.Count + roads.Count > 0;
            HsUi.Show(placeTitle, any);
            HsUi.Show(placeNote, any);
            HsUi.Show(noPlace, !any);
            HsUi.Show(waysHead, any && some);
            HsUi.Show(waysColumns.Group, any && some);
            HsUi.Show(ways, any && some);
            HsUi.Show(noWays, any && !some);
            HsUi.Show(orbitHint, false);
            if (any)
            {
                int id = placeId;
                // the place may change under its id («Вложить вещь», «Вынуть»): its mass and K read anew at every refresh
                refreshers.Add(() =>
                {
                    var now = ConstructionScenario.Find(id);
                    if (now == null) return;   // gone: the next refresh rebuilds without it
                    var facts = PlaceReader.Read(now.Part, now.Quantity);
                    HsUi.Set(placeTitle, L("Place", WarehouseActions.Named(facts.Title, now.Quantity)));
                    HsUi.Set(placeNote, L("PlaceMass", Colonies.Units.Tonnes(Math.Round(facts.TotalT * 1000))) + "\n" + PlacePieces.Line(now));
                });
                HsUi.Set(noWays, routes ? L("NoWays", Node(body, biome)) : L("NoRoutes"));
                var orbit = new bool[dests.Count];
                for (int i = 0; i < dests.Count; i++)
                {
                    int at = i;
                    WayRow(dests[i].Key, dests[i].Value, false, i % 2 == 1, b => orbit[at] = b);
                }
                for (int i = 0; i < roads.Count; i++)
                    WayRow(body, roads[i], true, (dests.Count + i) % 2 == 1, b => { });
                refreshers.Add(() => HsUi.Show(orbitHint, orbit.Any(b => b)));
            }
            for (int i = 0; i < onWay.Count; i++)
                ParcelRow(onWay[i], i % 2 == 1);
            HsUi.Show(parcelsColumns.Group, onWay.Count > 0);
            HsUi.Show(parcels, onWay.Count > 0);
            HsUi.Show(noParcels, onWay.Count == 0);
        }

        /// <summary>A depot the place may go to: the term, the arrival, «Отправить» — grey with why, the why as a line under it.</summary>
        void WayRow(string toBody, string toBiome, bool road, bool stripe, Action<bool> orbit)
        {
            string key = Node(toBody, toBiome) + (road ? ByRoad : "");
            var row = new HsRow(ways, stripe, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            row.Label(road ? Roads.RoadParcels.To(body, biome, toBiome) : key, NodeWidth);
            var days = row.Number(DaysWidth);
            var date = row.Label("", DateWidth);
            var send = HsButton.Create(row.T, L("Send"), () => Send(toBody, toBiome, road), true, ButtonWidth);
            if (road)
                HsButton.Create(row.T, Roads.RoadBuilds.L("Many"), () => AskMany(toBiome), false, ManyWidth).SetTip(Roads.RoadBuilds.L("ManyTip"));
            else
                row.Label("", ManyWidth);
            var why = HsUi.Text(ways, "", HsStyle.SizeLabel, HsStyle.Lichen);
            var split = HsUi.Text(ways, "", HsStyle.SizeLabel, HsStyle.Birch);
            refreshers.Add(() =>
            {
                var place = ConstructionScenario.Find(placeId);
                if (place == null) return;   // gone: the next refresh rebuilds without it
                string refusal, hint = null;
                ParcelPlan plan;
                bool inOrbit;
                try
                {
                    inOrbit = false;
                    refusal = road ? Roads.RoadParcels.Refusal(place, toBiome, out plan, out _, out _, out _)
                        : Parcels.SendRefusal(place, toBody, toBiome, out plan, out _, out _, out inOrbit);
                    // П7: a heavy module that pulls the whole place into large containers — apart it goes sooner
                    if (refusal == null && !road) hint = Parcels.SplitHint(place, toBody, toBiome, plan);
                }
                catch (Exception e)
                {
                    // this destination only: the others and the parcels on the way are refreshed still
                    if (said.Add(key + "|" + e.Message))
                        Debug.LogError($"[Homestead] parcels window: the check of place {placeId} to {key} failed (logged once): {e}");
                    refusal = L("CheckFailed");
                    plan = null;
                    inOrbit = false;
                }
                orbit(inOrbit);
                sendWhy[key] = refusal;
                bool goes = refusal == null && plan != null;
                HsUi.Set(days, goes ? UI.Core.NumberFormat.Number(plan.Days, 1, Ru) : L("None"), goes ? HsStyle.Birch : HsStyle.Mist);
                HsUi.Set(date, goes ? KSPUtil.PrintDate(Planetarium.GetUniversalTime() + plan.Days * Routes.Fleets.DaySeconds, false) : "",
                         HsStyle.Birch);
                send.SetEnabled(goes, refusal);
                if (goes) send.SetTip(L("SendTip", UI.Core.NumberFormat.Number(plan.F, plan.F < 1 ? 3 : 2, Ru)));
                HsUi.Set(why, refusal == null ? "" : UI.Core.TextLayout.Indented("  " + refusal));
                HsUi.Show(why, refusal != null);
                splitHint[key] = hint;
                HsUi.Set(split, hint == null ? "" : UI.Core.TextLayout.Indented("  " + hint));
                HsUi.Show(split, hint != null);
            });
        }

        void AskMany(string to)
        {
            manyTo = manyTo == to ? null : to;
            marked.Clear();
            if (manyTo != null && placeId != 0) marked.Add(placeId);
            Refresh();
        }

        /// <summary>ТС30 «подряд»: the warehouse's places with a mark each and «Отправить подряд»; then those that wait for their turn.</summary>
        void BuildMany(List<Place> stock, List<Roads.RoadQueued> queue)
        {
            Clear(many);
            HsUi.Show(many, manyTo != null || queue.Count > 0);
            if (manyTo != null)
            {
                HsUi.Gap(many, HsStyle.Step * 2);
                HsUi.Text(many, Roads.RoadBuilds.L("ManyHead", Node(body, manyTo)), HsStyle.SizeLabel, HsStyle.Lichen);
                foreach (var p in stock)
                {
                    int id = p.Id;
                    HsToggle.Create(many, Roads.RoadParcels.Title(p) + MassOf(p), () => marked.Contains(id), on =>
                    {
                        marked.Remove(id);
                        if (on) marked.Add(id);
                    });
                }
                var row = new HsRow(many, false, HsStyle.ButtonHeight).FlushRight();
                row.Label("", -1);
                HsButton.Create(row.T, Roads.RoadBuilds.L("ManySend"), SendMany, true, WideButton);
            }
            if (queue.Count == 0) return;
            HsUi.Gap(many, HsStyle.Step * 2);
            HsUi.Text(many, Roads.RoadBuilds.L("QueueHead"), HsStyle.SizeLabel, HsStyle.Lichen);
            for (int i = 0; i < queue.Count; i++)
            {
                var q = queue[i];
                var row = new HsRow(many, i % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
                var place = ConstructionScenario.Find(q.Place);
                row.Label(place == null ? "?" : Roads.RoadParcels.Title(place), NodeWidth);
                row.Label(L("To", Node(q.Body, q.To)), -1);
                HsButton.Create(row.T, Roads.RoadBuilds.L("QueueOff"), () =>
                {
                    Roads.RoadsScenario.Remove(q);
                    Refresh();
                }, false, ButtonWidth);
                // the first of a destination says what it waits for
                if (queue.Take(i).Any(x => x.To == q.To)) continue;
                var waits = HsUi.Text(many, "", HsStyle.SizeLabel, HsStyle.Lichen);
                refreshers.Add(() =>
                {
                    var now = ConstructionScenario.Find(q.Place);
                    string why = now == null ? null : Roads.RoadParcels.Refusal(now, q.To, out _, out _, out _, out _);
                    HsUi.Set(waits, UI.Core.TextLayout.Indented("  " + (why ?? Roads.RoadBuilds.L("QueueSoon"))));
                });
            }
        }

        static string MassOf(Place p)
        {
            try
            {
                return ", " + Colonies.Units.Tonnes(Math.Round(PlaceReader.Read(p.Part, p.Quantity).TotalT * 1000));
            }
            catch (Exception)
            {
                return "";   // the warehouse's tab says what is wrong with it
            }
        }

        void SendMany()
        {
            if (manyTo == null) return;
            string said = Roads.RoadParcels.Enqueue(body, biome, manyTo, marked.ToList());
            if (marked.Count > 0) manyTo = null;
            marked.Clear();
            Messenger.DisplayMessage(said);
            Refresh();
        }

        /// <summary>A parcel on its way from or to the node: whose, where, the days left (the arrival in its tooltip), «Отозвать».</summary>
        void ParcelRow(ParcelRecord p, bool stripe)
        {
            int id = p.Id;
            bool outgoing = p.FromBody == body && p.FromBiome == biome;
            var row = new HsRow(parcels, stripe, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            row.Label(Parcels.TitleOf(p), TitleWidth);
            var way = row.Label(outgoing ? L("To", p.To) : L("From", p.From), -1);
            var left = row.Number(LeftWidth);
            HsButton.Create(row.T, L("Recall"), () => AskRecall(id), false, ButtonWidth)
                .SetTip(L("RecallTip", p.From));
            HsUi.Tooltip(way, L("WayTip", KSPUtil.PrintDate(p.DepartUT, false), KSPUtil.PrintDate(p.ArriveUT, false),
                UI.Core.NumberFormat.Number(p.F, p.F < 1 ? 3 : 2, Ru)));
            way.raycastTarget = true;
            refreshers.Add(() =>
            {
                double d = (p.ArriveUT - Planetarium.GetUniversalTime()) / Routes.Fleets.DaySeconds;
                HsUi.Set(left, UI.Core.NumberFormat.Number(Math.Max(0, d), 1, Ru));
            });
        }

        // ------------------------------------------------------------------ actions

        /// <summary>«Построить на орбите»: the module build window at the home world's low orbit (D-8); why not — on the screen.</summary>
        void BuildInOrbit()
        {
            string home = FlightGlobals.GetHomeBodyName();
            string why = Departments.ModuleBuildWindow.Show(home, "Orbit");
            if (why != null) Messenger.DisplayMessage(why);
        }

        void Send(string toBody, string toBiome, bool road)
        {
            int id = placeId;
            if (id == 0) return;
            try
            {
                Messenger.DisplayMessage(Parcels.Send(id, toBody, toBiome, road));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] parcels window: «Отправить» of place {id} to {toBody}:{toBiome} failed: {e}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            Refresh();
        }

        /// <summary>ПК13: «Отозвать» loses the way travelled — asked first.</summary>
        void AskRecall(int id)
        {
            var p = ConstructionScenario.Parcel(id);
            if (p == null)
            {
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Parcel_Gone"));
                Refresh();
                return;
            }
            CloseDialog();
            double done = Math.Max(0, Planetarium.GetUniversalTime() - p.DepartUT) / Routes.Fleets.DaySeconds;
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadParcelRecall",
                    L("RecallText", Parcels.TitleOf(p), p.To, p.From, UI.Core.NumberFormat.Number(done, 1, Ru)),
                    L("RecallTitle"), HighLogic.UISkin,
                    new DialogGUIButton(L("Recall"), () =>
                    {
                        // called by the dialog's button: nothing above it would catch or say a failure
                        try
                        {
                            Messenger.DisplayMessage(Parcels.Recall(id));
                        }
                        catch (Exception e)
                        {
                            Debug.LogError($"[Homestead] parcels window: «Отозвать» of parcel {id} failed: {e}");
                            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                        }
                        dialog = null;
                        Refresh();
                    }),
                    new DialogGUIButton(L("Keep"), () => dialog = null)),
                false, HighLogic.UISkin);
        }

        // ------------------------------------------------------------------ MCP

        /// <summary>Test (MCP): the window for place <paramref name="id"/>, and what it shows.</summary>
        public static string McpShow(int id) => Show(id) ?? McpState();

        /// <summary>Test (MCP): the window at body:biome (its parcels), and what it shows.</summary>
        public static string McpShowNode(string b, string bi) => Show(b, bi) ?? McpState();

        /// <summary>Test (MCP): «Отправить» of the destination body:biome (by road — «biome|road») as its button does it (nothing when it is grey).</summary>
        public static string McpSend(string toBody, string toBiome)
        {
            if (instance == null || instance.window == null || !instance.window.Visible) return "the window is not open";
            if (!instance.sendWhy.TryGetValue(Node(toBody, toBiome), out string why)) return $"no row {toBody}:{toBiome}";
            if (why != null) return "grey: " + why;
            bool road = toBiome.EndsWith(ByRoad, StringComparison.Ordinal);
            instance.Send(toBody, road ? toBiome.Substring(0, toBiome.Length - ByRoad.Length) : toBiome, road);
            return McpState();
        }

        /// <summary>Test (MCP): «Подряд» of a base over the roads with these places marked («1,2,3»), then «Отправить подряд»; no places — the list only.</summary>
        public static string McpMany(string to, string places)
        {
            if (instance == null || instance.window == null || !instance.window.Visible) return "the window is not open";
            if (instance.manyTo != to) instance.AskMany(to);
            if (string.IsNullOrEmpty(places)) return McpState();
            instance.marked.Clear();
            instance.marked.AddRange(places.Split(',').Select(p => int.Parse(p.Trim(), CultureInfo.InvariantCulture)));
            instance.SendMany();
            return McpState();
        }

        /// <summary>Test (MCP): «Отозвать» of parcel <paramref name="id"/> — the question it asks (answer it with dialog_choose).</summary>
        public static string McpRecall(int id)
        {
            if (instance == null || instance.window == null || !instance.window.Visible) return "the window is not open";
            instance.AskRecall(id);
            return instance.dialog != null ? "asked" : "not asked";
        }

        /// <summary>Test (MCP): what the window shows, one line each.</summary>
        public static string McpState()
        {
            if (instance == null) return "no window object in this scene";
            var w = instance;
            if (w.window == null || !w.window.Visible) return "closed";
            var lines = new List<string> { w.nodeLine.text, w.placeTitle.gameObject.activeSelf ? w.placeTitle.text : "(no place)" };
            if (w.placeNote.gameObject.activeSelf) lines.Add(w.placeNote.text);
            foreach (var p in w.sendWhy)
            {
                lines.Add($"  -> {p.Key}: {(p.Value == null ? "on" : "grey: " + p.Value)}");
                if (w.splitHint.TryGetValue(p.Key, out string hint) && hint != null) lines.Add("     hint: " + hint);
            }
            if (w.noWays.gameObject.activeSelf) lines.Add(w.noWays.text);
            if (w.many.gameObject.activeSelf) lines.Add($"many to {w.manyTo ?? "-"}, marked [{string.Join(",", w.marked.Select(i => i.ToString()).ToArray())}]; {Roads.RoadParcels.McpQueue()}");
            if (w.orbitHint.gameObject.activeSelf) lines.Add("orbit hint with «" + L("BuildInOrbit") + "»");
            var onWay = Parcels.Of(w.body, w.biome);
            lines.Add($"on the way: {onWay.Count}");
            lines.AddRange(onWay.Select(p => $"  {p.Id} {Parcels.TitleOf(p)} {p.From} -> {p.To}, arrives {KSPUtil.PrintDate(p.ArriveUT, false)}"));
            if (w.failed != null) lines.Add("failed: " + w.failed);
            return string.Join("\n", lines.ToArray());
        }
    }
}
