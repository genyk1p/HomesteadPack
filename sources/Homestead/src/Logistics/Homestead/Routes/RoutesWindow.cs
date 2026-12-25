using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Routes.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// The routes window (ТЗ этап 4, порция 4-2г; П5 of todo/pieces-tz.md): every pair of depots with routes — what it carries a day
    /// each way (the fleet at its intensity plus an old route's capacity), the cargo given each way, the intensity («Задать»), what
    /// the depots give the fleet a day, its capacity for pieces of each size and what the parcels and the cargo take of it (П7), its
    /// ships (class, cycle, containers) with «Снять», and «Отменить маршрут». Opened from the
    /// colonies window's routes tab; shown in the Space Center, the tracking station and flight. Refreshed twice a second while
    /// open, rebuilt when the set of pairs or ships changes.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class RoutesWindow : MonoBehaviour
    {
        const float NameWidth = 230, NumberWidth = 90, ButtonWidth = 110, FieldWidth = 60;
        static RoutesWindow instance;

        HsWindow window;
        RectTransform list;
        TextMeshProUGUI empty;
        string signature;
        float refreshedAt;
        ScenarioPersister reg;
        readonly List<Action> refreshers = new List<Action>();

        static bool SceneHasWindow => HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.TRACKSTATION
                                      || HighLogic.LoadedScene == GameScenes.FLIGHT;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Routes_" + key, args);

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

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
            window?.Destroy();
            window = null;
            try
            {
                // Unity's own null: a dialog that closed itself is destroyed, not null to «?.»
                if (pickDialog != null)
                    pickDialog.Dismiss();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] routes window: the pick dialog not closed: {e.Message}");
            }
        }

        /// <summary>Open the window (from the colonies window, which closes then).</summary>
        public static void Show() => instance?.Open();

        /// <summary>Open the window, or close it when it is open.</summary>
        public static void Toggle()
        {
            if (instance == null) return;
            if (instance.window != null && instance.window.Visible)
                instance.window.Visible = false;
            else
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
                Debug.LogError($"[Homestead] routes window failed to open: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
                window?.Destroy();
                window = null;
            }
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("routes", L("Title"), icon, HsStyle.FinanceWidth, false);
            var body = HsUi.Vertical(window.Body, "routes", 0);
            HsUi.Layout(body, -1, -1, 1);
            list = (RectTransform)HsUi.Vertical(body.transform, "pairs", 0).transform;
            empty = HsUi.Text(body.transform, UI.HsText.Format("#LOC_Homestead_Routes_Empty"), HsStyle.SizeTable, HsStyle.Lichen);
            empty.enableWordWrapping = true;
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        /// <summary>A pair of depots: its two routes (either may be missing) and the fleet's route. A passenger pair (<see cref="Seats"/>,
        /// порция 5-3) has one route, its fleet's: <see cref="Ab"/> = <see cref="Lead"/>, no cargo either way.</summary>
        sealed class Pair
        {
            public Route Ab, Ba, Lead;
            public string A, B;   // depot keys, the lead's origin first
            public bool Seats;
            /// <summary>A one-way route (stage 4 of the serial launcher): its fleet's route, A -> B only.</summary>
            public bool OneWay;
            public string Key => A + "|" + B + (Seats ? "|seats" : OneWay ? "|oneway" : "");
        }

        static List<Pair> Pairs(ScenarioPersister reg)
        {
            var pairs = new List<Pair>();
            var seen = new HashSet<Route>();
            foreach (var r in reg.GetRoutes().OfType<Route>().OrderBy(r => r.Fleet == null).ThenBy(r => r.OriginBody).ThenBy(r => r.OriginBiome)
                         .ThenBy(r => r.DestinationBody).ThenBy(r => r.DestinationBiome))
            {
                if (seen.Contains(r)) continue;
                var back = reg.GetRoute(r.DestinationBody, r.DestinationBiome, r.OriginBody, r.OriginBiome) as Route;
                seen.Add(r);
                if (back != null) seen.Add(back);
                pairs.Add(new Pair
                {
                    Ab = r, Ba = back, Lead = r.Fleet != null ? r : back?.Fleet != null ? back : null,
                    A = FleetMath.Key(r.OriginBody, r.OriginBiome), B = FleetMath.Key(r.DestinationBody, r.DestinationBiome),
                });
            }
            foreach (var r in reg.OneWayRoutes.Where(r => r.Fleet != null))
                pairs.Add(new Pair
                {
                    Ab = r, Lead = r, OneWay = true,
                    A = FleetMath.Key(r.OriginBody, r.OriginBiome), B = FleetMath.Key(r.DestinationBody, r.DestinationBiome),
                });
            foreach (var r in reg.SeatRoutes.Where(r => r.Fleet != null).OrderBy(r => r.OriginBody).ThenBy(r => r.OriginBiome)
                         .ThenBy(r => r.DestinationBody).ThenBy(r => r.DestinationBiome))
                pairs.Add(new Pair
                {
                    Ab = r, Lead = r, Seats = true,
                    A = FleetMath.Key(r.OriginBody, r.OriginBiome), B = FleetMath.Key(r.DestinationBody, r.DestinationBiome),
                });
            return pairs;
        }

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                reg = Fleets.Registry;   // once a refresh: the refreshers use it (FindObjectOfType)
                var pairs = reg == null ? new List<Pair>() : Pairs(reg);
                string sig = string.Join("#", pairs.Select(p => p.Key + ":" + (p.Ba != null) + ":"
                                                             + string.Join(",", p.Lead?.Fleet.Ships.Select(s => s.Id) ?? Enumerable.Empty<string>())));
                if (sig != signature)
                {
                    signature = sig;
                    Rebuild(reg, pairs);
                    window.FitHeight();
                }
                foreach (var r in refreshers) r();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes window: refresh failed: {e}");
                window.Visible = false;
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
        }

        static void Divider(Transform parent)
        {
            HsUi.Gap(parent, HsStyle.GroupGap);
            HsUi.Box(parent, "divider", HsStyle.Mist, -1, 1);
            HsUi.Gap(parent, HsStyle.GroupGap);
        }

        static void Say(string s)
        {
            if (!string.IsNullOrEmpty(s)) ScreenMessages.PostScreenMessage(s, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        void Rebuild(ScenarioPersister reg, List<Pair> pairs)
        {
            refreshers.Clear();
            Clear(list);
            for (int i = 0; i < pairs.Count; i++)
            {
                if (i > 0) Divider(list);
                PairBlock(reg, pairs[i]);
            }
            HsUi.Show(list, pairs.Count > 0);
            HsUi.Show(empty, pairs.Count == 0);
        }

        static string T(double kg) => Colonies.Units.Tonnes(kg);

        void PairBlock(ScenarioPersister reg, Pair p)
        {
            var box = HsUi.Vertical(list, "pair", HsStyle.Step / 2);
            var title = HsUi.Text(box.transform, L(p.Seats ? "PairSeats" : p.OneWay ? "PairOneWay" : "Pair", p.A, p.B), HsStyle.SizeHeader, HsStyle.Birch, true);
            title.enableWordWrapping = true;
            HsUi.Gap(box.transform, HsStyle.Step);
            if (p.Seats)
            {
                SeatPairMain(p, box.transform);
                FleetPart(reg, p, box.transform);
                CancelButton(reg, p, box.transform);
                return;
            }
            if (p.OneWay)
            {
                OneWayMain(p, box.transform);
                FleetPart(reg, p, box.transform);
                CancelButton(reg, p, box.transform);
                return;
            }

            // the main number: what the pair carries a day each way now
            var main = HsUi.Text(box.transform, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            var mainNote = HsUi.Text(box.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            mainNote.enableWordWrapping = true;
            HsUi.Gap(box.transform, HsStyle.Step * 2);

            var outRow = new HsRow(box.transform, false);
            var outLabel = outRow.Label(L("CargoOut", p.A, p.B), NameWidth + NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Layout(outLabel, NameWidth, flexWidth: 1);   // the free width: long depot names end in «...» only at the very end
            var outKg = outRow.Number(NumberWidth);
            // an old route may go one way only: then there is no way back to give cargo to
            TextMeshProUGUI backKg = null;
            if (p.Ba != null)
            {
                var backRow = new HsRow(box.transform, true);
                var backLabel = backRow.Label(L("CargoBack", p.B, p.A), NameWidth + NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                HsUi.Layout(backLabel, NameWidth, flexWidth: 1);
                backKg = backRow.Number(NumberWidth);
            }

            refreshers.Add(() =>
            {
                // the main number is the way out; an old route may carry a different amount back (old capacity per direction)
                int cap = p.Ab?.Payload ?? 0;
                HsUi.Set(main, L("PerDay", T(cap)));
                var fleet = p.Lead?.Fleet;
                int oldOut = p.Ab?.LegacyPayload ?? 0, oldBack = p.Ba?.LegacyPayload ?? 0;
                string note = fleet == null ? L(reg.FedByOneWay(p.Ab) ? "FedByOneWay" : p.Ba == null ? "NoFleetOneWay" : "NoFleet")
                    : L("ShareNote", UI.Core.NumberFormat.Whole(fleet.Share * 100, Ru), T(MaxKg(fleet)));
                if (p.Ba != null && p.Ba.Payload != cap)
                    note += "\n" + L("BackDiffers", T(p.Ba.Payload));
                if (fleet != null && (oldOut > 0 || oldBack > 0))
                    note += "\n" + (oldOut == oldBack ? L("OldCapacity", T(oldOut)) : L("OldCapacityBoth", T(oldOut), T(oldBack)));
                HsUi.Set(mainNote, note);
                double outCargo = p.Ab?.CargoKg ?? 0;
                HsUi.Set(outKg, T(outCargo), outCargo > (p.Ab?.Payload ?? 0) + 1e-6 ? HsStyle.Ember : HsStyle.Birch);
                if (backKg != null)
                {
                    double backCargo = p.Ba.CargoKg;
                    HsUi.Set(backKg, T(backCargo), backCargo > p.Ba.Payload + 1e-6 ? HsStyle.Ember : HsStyle.Birch);
                }
            });

            if (p.Lead != null)
                FleetPart(reg, p, box.transform);

            CancelButton(reg, p, box.transform);
        }

        /// <summary>«Отменить маршрут»: every ship comes back, then the routes go (a passenger route goes with its last ship).</summary>
        void CancelButton(ScenarioPersister reg, Pair p, Transform box)
        {
            HsUi.Gap(box, HsStyle.Step * 2);
            var buttons = new HsRow(box, false, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            buttons.Group.childAlignment = TextAnchor.MiddleRight;
            string aBody = p.Ab.OriginBody, aBiome = p.Ab.OriginBiome, bBody = p.Ab.DestinationBody, bBiome = p.Ab.DestinationBiome;
            bool hadShips = p.Lead != null, seats = p.Seats, oneWay = p.OneWay;
            var lead = p.Lead;
            var cancel = HsButton.Create(buttons.T, L("Cancel"), () =>
            {
                string why = oneWay ? Fleets.CancelOneWay(Fleets.Registry, lead) : Fleets.Cancel(Fleets.Registry, aBody, aBiome, bBody, bBiome, seats);
                Say(why ?? L(oneWay ? "CancelledOneWay" : hadShips ? "CancelledShips" : "Cancelled", p.A, p.B));
                Refresh();
            }, false, ButtonWidth * 1.4f);
            refreshers.Add(() =>
            {
                string why = oneWay ? Fleets.CancelOneWayRefusal(reg, lead) : Fleets.CancelRefusal(reg, aBody, aBiome, bBody, bBiome, seats);
                cancel.SetEnabled(why == null, why);
                if (why == null)
                    cancel.SetTip(L(oneWay ? "CancelTipOneWay" : hadShips ? "CancelTipShips" : "CancelTip"));
            });
        }

        /// <summary>A passenger pair's main number (порция 5-3): the seats its fleet flies a month each way at its intensity; the
        /// flights themselves come with «Пуск» (порция 5-4).</summary>
        void SeatPairMain(Pair p, Transform box)
        {
            var main = HsUi.Text(box, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            var note = HsUi.Text(box, "", HsStyle.SizeLabel, HsStyle.Lichen);
            note.enableWordWrapping = true;
            refreshers.Add(() =>
            {
                var fleet = p.Lead?.Fleet;
                if (fleet == null) return;
                double month = Finance.FinanceScenario.MonthSeconds / Fleets.DaySeconds;
                var full = new RouteFleet { Share = FleetMath.MaxShare };
                full.Ships.AddRange(fleet.Ships);
                HsUi.Set(main, L("SeatsPerMonth", UI.Core.NumberFormat.Number(FleetMath.SeatsPerDay(fleet) * month, 1, Ru)));
                HsUi.Set(note, L("SeatsNote", UI.Core.NumberFormat.Whole(fleet.Share * 100, Ru),
                    UI.Core.NumberFormat.Number(FleetMath.SeatsPerDay(full) * month, 1, Ru),
                    UI.Core.NumberFormat.Number(FleetMath.FlightsPerDay(fleet) * month, 1, Ru)));
            });

            // П14, П26: the plane change a leg pays, a surface node and its own orbital node (порция 5-5в; the sample pays it itself)
            string plane = p.Lead == null ? null
                : Passengers.PlaneNote.Of(p.Lead.OriginBody, p.Lead.OriginBiome, p.Lead.DestinationBody, p.Lead.DestinationBiome);
            if (plane != null)
                HsUi.Text(box, plane, HsStyle.SizeLabel, HsStyle.Lichen).enableWordWrapping = true;

            // П31: the paid flights accrued, the flights on the way; «Пуск» of each leg sends the guests waiting at its node
            // (decided by the developer: first come first, as many as a flight takes — by name in the «Пассажиры» tab, 5-5б);
            // from the Space Center the player picks the kerbals of the Astronaut Complex (порция 5-4б). A leg with a launch window
            // says when it is open (П35)
            HsUi.Gap(box, HsStyle.Step);
            var paid = HsUi.Text(box, "", HsStyle.SizeLabel, HsStyle.Lichen);
            paid.enableWordWrapping = true;
            refreshers.Add(() =>
            {
                var fleet = p.Lead?.Fleet;
                if (fleet == null) return;
                Fleets.Registry?.AccrueSeatFlights(Finance.FinanceScenario.Now());
                double perDay = FleetMath.FlightsPerDay(fleet);
                string line;
                if (!(perDay > 0))
                    // П50: at intensity 0 the route does not fly — an accrued flight waits too (the «Пуск» says so)
                    line = L("PaidNever", UI.Core.NumberFormat.Number(fleet.Paid[0], 1, Ru), UI.Core.NumberFormat.Number(fleet.Paid[1], 1, Ru));
                else
                {
                    var ways = new List<string>();
                    for (int way = 0; way < 2; way++)
                    {
                        double next = Passengers.Core.TripRules.DaysToNext(fleet.Paid[way], perDay);
                        string from = way == 0 ? p.A : p.B, to = way == 0 ? p.B : p.A, paidNow = UI.Core.NumberFormat.Number(fleet.Paid[way], 1, Ru);
                        string window = way == 0 ? Passengers.Trips.WindowNote(p.Lead, p.Lead.OriginBody, p.Lead.OriginBiome)
                            : Passengers.Trips.WindowNote(p.Lead, p.Lead.DestinationBody, p.Lead.DestinationBiome);
                        ways.Add((next <= 0 ? L("PaidWayReady", from, to, paidNow, fleet.Ships.Count)
                            : L("PaidWay", from, to, paidNow, fleet.Ships.Count, Days(next))) + (window != null ? "; " + window : ""));
                    }
                    line = string.Join("\n", ways);
                }
                var trips = Passengers.Trips.Between(p.Ab.OriginBody, p.Ab.OriginBiome, p.Ab.DestinationBody, p.Ab.DestinationBiome);
                if (trips.Count > 0)
                {
                    double now = Planetarium.GetUniversalTime();
                    line += "\n" + L("InFlight", trips.Sum(t => t.Kerbals.Count), Days(Math.Max(0, (trips.Min(t => t.ArriveUT) - now) / Fleets.DaySeconds)));
                }
                HsUi.Set(paid, line);
            });
            var buttons = new HsRow(box, false, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            buttons.Group.childAlignment = TextAnchor.MiddleRight;
            LaunchButton(p, buttons, p.Ab.OriginBody, p.Ab.OriginBiome, p.B);
            LaunchButton(p, buttons, p.Ab.DestinationBody, p.Ab.DestinationBiome, p.A);
        }

        /// <summary>«Пуск» from one end: the guests waiting there leave by a flight (Passengers.Trips); from the Space Center —
        /// the kerbals of the Astronaut Complex the player picks (<see cref="PickAtSpaceCenter"/>). Grey with the reason.</summary>
        void LaunchButton(Pair p, HsRow row, string fromBody, string fromBiome, string to)
        {
            string from = FleetMath.Key(fromBody, fromBiome);
            var button = HsButton.Create(row.T, L("Launch", from, to), () => LaunchClick(p.Lead, fromBody, fromBiome, from, to),
                false, ButtonWidth * 2.2f);
            refreshers.Add(() =>
            {
                if (p.Lead?.Fleet == null) return;
                var plan = Passengers.Trips.Prepare(p.Lead, fromBody, fromBiome, null);
                button.SetEnabled(plan.Refusal == null, plan.Refusal);
                if (plan.Refusal == null)
                    button.SetTip((plan.FromHome ? L("LaunchTipKsc", plan.Free, plan.Max, Days(plan.Days))
                        : L("LaunchTip", plan.Guests.Count, plan.Max, Days(plan.Days)))
                        + (plan.Skipped.Count > 0 ? "\n" + L("LaunchTipSkipped", string.Join(", ", plan.Skipped.ToArray())) : ""));
            });
        }

        /// <summary>A click on «Пуск»: from the Space Center the pick dialog, else the flight leaves (or why not).</summary>
        void LaunchClick(Route lead, string fromBody, string fromBiome, string from, string to)
        {
            var plan = Passengers.Trips.Prepare(lead, fromBody, fromBiome, null);
            if (plan.PickNeeded && plan.Refusal == null)
            {
                PickAtSpaceCenter(lead, fromBody, fromBiome, from, to, plan.Max);
                return;
            }
            string why = Passengers.Trips.Launch(plan);
            if (why != null) Say(why);
            Refresh();
        }

        /// <summary>Tests (MCP): a click on «Пуск» of the passenger pair from this end (the window need not be open). «ok».</summary>
        public static string McpLaunchClick(string aBody, string aBiome, string bBody, string bBiome, string fromBody, string fromBiome)
        {
            var lead = Fleets.Registry?.SeatRoute(aBody, aBiome, bBody, bBiome);
            if (instance == null || lead?.Fleet == null)
                return "no routes window or passenger fleet";
            bool fromA = lead.OriginBody == fromBody && lead.OriginBiome == fromBiome;
            instance.LaunchClick(lead, fromBody, fromBiome, FleetMath.Key(fromBody, fromBiome),
                fromA ? FleetMath.Key(lead.DestinationBody, lead.DestinationBiome) : FleetMath.Key(lead.OriginBody, lead.OriginBiome));
            return "ok";
        }

        PopupDialog pickDialog;

        /// <summary>
        /// «Пуск» from the Space Center (П18, П46 for one leg): the free crew kerbals of the Astronaut Complex with ticks, at most
        /// <paramref name="max"/> a flight; «Пуск» sends those ticked (the flight is checked again then). A stock dialog, a list
        /// that scrolls past eight (decided by the developer: the windows of the passenger routes come with порция 5-5).
        /// </summary>
        void PickAtSpaceCenter(Route lead, string fromBody, string fromBiome, string from, string to, int max)
        {
            var kerbals = Passengers.Trips.AtSpaceCenter();
            var ticked = new HashSet<string>();
            var items = new List<DialogGUIBase>();
            foreach (var k in kerbals)
            {
                string name = k.name;
                // no «★»: the dialog's font has none
                items.Add(new DialogGUIToggle(false, Localizer.Format("#LOC_Homestead_PAX_CREW_ITEM", k.displayName, k.experienceTrait?.Title ?? k.trait,
                    k.experienceLevel), on =>
                {
                    if (on) ticked.Add(name);
                    else ticked.Remove(name);
                }, 360f));
            }
            var options = new List<DialogGUIBase>();
            if (items.Count > 8)
            {
                // the sizer makes the list as tall as its toggles, so it scrolls
                items.Insert(0, new DialogGUIContentSizer(UnityEngine.UI.ContentSizeFitter.FitMode.Unconstrained,
                    UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize, true));
                options.Add(new DialogGUIScrollList(new Vector2(380f, 240f), false, true,
                    new DialogGUIVerticalLayout(360f, 0f, 2f, new RectOffset(4, 4, 4, 4), TextAnchor.UpperLeft, items.ToArray())));
            }
            else
                options.AddRange(items);
            options.Add(new DialogGUIButton(L("Launch", from, to), () =>
            {
                try
                {
                    // in the order of the list: the order they were ticked in is not kept
                    var names = kerbals.Select(k => k.name).Where(ticked.Contains).ToList();
                    string why = names.Count == 0 ? L("PickNone")
                        : Passengers.Trips.Launch(Passengers.Trips.Prepare(lead, fromBody, fromBiome, names));
                    if (why != null) Say(why);
                    Refresh();
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] routes window: «Пуск» from the Space Center failed: {e}");
                    Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                }
                pickDialog = null;
            }, true));
            options.Add(new DialogGUIButton(Localizer.Format("#LOC_Homestead_PAX_CREW_CANCEL"), () => { pickDialog = null; }, true));
            try
            {
                if (pickDialog != null)
                    pickDialog.Dismiss();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] routes window: the old pick dialog not closed: {e.Message}");
            }
            pickDialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadPickAtKsc", L("PickKsc", from, to, max), L("PickKscTitle"), HighLogic.UISkin, 420,
                    options.ToArray()), false, HighLogic.UISkin);
        }

        /// <summary>The most the fleet carries: every ship once a cycle (intensity 100 %), kg a day.</summary>
        static double MaxKg(RouteFleet f)
        {
            var full = new RouteFleet { Share = FleetMath.MaxShare };
            full.Ships.AddRange(f.Ships);
            return FleetMath.KgPerDay(full);
        }

        /// <summary>A one-way route (СЕР19, СЕР21): what it carries a day, its trips a month, the price and the reserve.</summary>
        void OneWayMain(Pair p, Transform box)
        {
            var main = HsUi.Text(box, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            var note = HsUi.Text(box, "", HsStyle.SizeLabel, HsStyle.Lichen);
            note.enableWordWrapping = true;
            var lead = p.Lead;
            refreshers.Add(() =>
            {
                if (lead.Fleet == null) return;
                HsUi.Set(main, L("PerDayOneWay", T(FleetMath.CapacityKg(lead.Fleet))));
                double month = Finance.FinanceScenario.MonthSeconds / Fleets.DaySeconds;
                var r = Fleets.Registry;
                double cost = r == null ? 0 : Routes.Core.OneWayMath.CostPerDay(lead.Fleet, k => r.OneWayMultiplier(k), r.OneWaySeries) * month;
                double reserve = r == null ? 0 : Routes.Core.OneWayMath.Reserve(lead.Fleet, r.OneWaySeries);
                string text = L("OneWayNote", UI.Core.NumberFormat.Number(ScenarioPersister.TripsPerMonth(lead.Fleet), 2, Ru),
                    UI.Core.NumberFormat.Number(Routes.Core.OneWayMath.MaxTripsPerDay(lead.Fleet) * month, 2, Ru),
                    Fleets.Funds(cost), UI.Core.NumberFormat.Number(reserve, 2, Ru));
                if (!Finance.Finances.Enabled) text += "\n" + L("OneWayOff");
                HsUi.Set(note, text);
            });
        }

        void FleetPart(ScenarioPersister reg, Pair p, Transform box)
        {
            var lead = p.Lead;
            HsUi.Gap(box, HsStyle.Step * 2);
            if (p.OneWay)
            {
                OneWayIntensity(lead, box);
                ShipsPart(p, box);
                return;
            }

            // the intensity
            var shareRow = new HsRow(box, false, HsStyle.FieldHeight + HsStyle.Step / 2);
            HsHint.On(shareRow.Label(L("Share"), NameWidth), "Routes_Share");
            var field = HsField.Create(shareRow.T, FieldWidth);
            // what the window last wrote into the field and for which intensity: a different text is the player's (the field loses
            // its focus on Enter and on the press of «Задать», before the click — Focused alone would let a refresh wipe it)
            string written = null;
            double writtenShare = double.NaN;
            HsButton.Create(shareRow.T, L("Set"), () =>
            {
                if (!int.TryParse(UI.Core.GroupedInput.Digits(field.Text), out int percent))
                {
                    field.SetInvalid(true);
                    return;
                }
                field.SetInvalid(false);
                double share = Math.Min(100, Math.Max(0, percent)) / 100d;
                var r = Fleets.Registry;
                string failure = null;
                if (r == null || !r.SetShare(lead, share, out failure))
                    Say(failure ?? Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                else if (lead.Seats)
                    Say(L("ShareSetSeats", UI.Core.NumberFormat.Whole(share * 100, Ru),
                        UI.Core.NumberFormat.Number(FleetMath.SeatsPerDay(lead.Fleet) * Finance.FinanceScenario.MonthSeconds / Fleets.DaySeconds, 1, Ru)));
                else
                    Say(L("ShareSet", UI.Core.NumberFormat.Whole(share * 100, Ru), T(lead.Payload)));
                field.Text = UI.Core.NumberFormat.Whole(lead.Fleet != null ? lead.Fleet.Share * 100 : 0, Ru);
                written = field.Text;
                writtenShare = lead.Fleet?.Share ?? 0;
                Refresh();
            }, true, ButtonWidth);
            field.Text = UI.Core.NumberFormat.Whole(lead.Fleet.Share * 100, Ru);
            written = field.Text;
            writtenShare = lead.Fleet.Share;
            // the intensity may change elsewhere (a ship joined, a save loaded): the field follows it unless the player is typing or
            // has typed another number for the intensity it shows
            refreshers.Add(() =>
            {
                if (lead.Fleet != null && !field.Focused && (field.Text == written || lead.Fleet.Share != writtenShare))
                {
                    field.Text = UI.Core.NumberFormat.Whole(lead.Fleet.Share * 100, Ru);
                    written = field.Text;
                    writtenShare = lead.Fleet.Share;
                }
            });

            // the money (В1, Б9): only a fleet whose samples took off from Kerbin's surface costs launch fees
            // and one with an end on it — maintenance (ГМ14): a line each
            MoneyLine(lead, box, "Fee", FleetMath.Fee, FleetMath.LaunchPerDay);
            MoneyLine(lead, box, "Service", FleetMath.ServiceFee, FleetMath.ServicePerDay);

            // what the depots give this fleet a day
            HsUi.Gap(box, HsStyle.Step * 2);
            HsHint.On(HsUi.Text(box, L("Needs"), HsStyle.SizeTable, HsStyle.Birch, true), "Routes_Needs");
            var needs = HsUi.Text(box, "", HsStyle.SizeLabel, HsStyle.Lichen);
            needs.enableWordWrapping = true;
            refreshers.Add(() =>
            {
                if (lead.Fleet == null) return;
                var r = FleetMath.Reserves(new[] { lead.Fleet }, Fleets.StepKg);
                if (r.Count == 0)
                {
                    HsUi.Set(needs, UI.Core.TextLayout.Indented("  " + L("NeedsNothing")));
                    return;
                }
                var lines = new List<string>();
                foreach (var depot in r.OrderBy(d => d.Key, StringComparer.Ordinal))
                    lines.Add(UI.Core.TextLayout.Indented("  " + L("NeedsDepot", depot.Key, string.Join(", ",
                        depot.Value.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => Fleets.Title(x.Key) + " " + Fleets.Amount(x.Key, x.Value))))));
                HsUi.Set(needs, string.Join("\n", lines));
            });

            // П7 (ПК18): the capacity for pieces of each size, and what the parcels and the cargo take of it each way
            if (!lead.Seats)
                PiecesPart(p, box);
            ShipsPart(p, box);
        }

        /// <summary>A line of the fleet's money: <paramref name="key"/> with «Zero» at the intensity 0 (what it would be at 100 %) and «Off» while the finances are
        /// off; none if no flight of it costs any (<paramref name="ofShip"/>).</summary>
        void MoneyLine(Route lead, Transform box, string key, Func<FleetShip, double> ofShip, Func<RouteFleet, double> perDay)
        {
            if (!lead.Fleet.Ships.Any(s => ofShip(s) > 0)) return;
            var line = HsUi.Text(box, "", HsStyle.SizeLabel, HsStyle.Lichen);
            line.enableWordWrapping = true;
            refreshers.Add(() =>
            {
                if (lead.Fleet == null) return;
                double month = Finance.FinanceScenario.MonthSeconds / Fleets.DaySeconds;
                var max = new RouteFleet { Share = FleetMath.MaxShare };
                max.Ships.AddRange(lead.Fleet.Ships);
                // rewritten by the refresh: HsHint.Set keeps the «?» mark and the hint
                string text = lead.Fleet.Share <= 0 ? L(key + "Zero", Fleets.Funds(perDay(max) * month))
                    : L(Finance.Finances.Enabled ? key : key + "Off", Fleets.Funds(perDay(lead.Fleet) * month));   // the routes cost nothing while the finances are off
                HsHint.Set(line, UI.Core.TextLayout.Indented("  " + text), "Routes_Fee");
            });
        }

        /// <summary>СЕР21 (Cr2-4): the intensity of a one-way fleet in trips a month, a fraction (step 0.01).</summary>
        void OneWayIntensity(Route lead, Transform box)
        {
            var row = new HsRow(box, false, HsStyle.FieldHeight + HsStyle.Step / 2);
            HsHint.On(row.Label(L("Trips"), NameWidth), "Routes_Trips");
            var field = HsField.Create(row.T, FieldWidth).AsDecimal();
            string written = null;
            double writtenTrips = double.NaN;
            string Shown() => UI.Core.NumberFormat.Number(ScenarioPersister.TripsPerMonth(lead.Fleet), 2, Ru);
            HsButton.Create(row.T, L("Set"), () =>
            {
                string text = (field.Text ?? "").Replace('\u00A0', ' ').Replace(" ", "").Replace(',', '.');
                if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double trips)
                    || double.IsNaN(trips) || double.IsInfinity(trips) || trips < 0)
                {
                    field.SetInvalid(true);
                    return;
                }
                field.SetInvalid(false);
                var r = Fleets.Registry;
                string failure = null;
                if (r == null || !r.SetTripsPerMonth(lead, trips, out failure))
                    Say(failure ?? Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                else
                    Say(L("TripsSet", Shown(), T(FleetMath.CapacityKg(lead.Fleet))));
                if (lead.Fleet != null)
                {
                    field.Text = Shown();
                    written = field.Text;
                    writtenTrips = lead.Fleet.Share;
                }
                Refresh();
            }, true, ButtonWidth);
            field.Text = Shown();
            written = field.Text;
            writtenTrips = lead.Fleet.Share;
            refreshers.Add(() =>
            {
                if (lead.Fleet != null && !field.Focused && (field.Text == written || lead.Fleet.Share != writtenTrips))
                {
                    field.Text = Shown();
                    written = field.Text;
                    writtenTrips = lead.Fleet.Share;
                }
            });
        }

        void ShipsPart(Pair p, Transform box)
        {
            var lead = p.Lead;
            // the ships
            HsUi.Gap(box, HsStyle.Step * 2);
            HsUi.Text(box, L("Ships", lead.Fleet.Ships.Count), HsStyle.SizeTable, HsStyle.Birch, true);
            var ships = lead.Fleet.Ships.ToList();
            for (int i = 0; i < ships.Count; i++)
                ShipRow(p, ships[i], i, box);
        }

        /// <summary>
        /// П7 (ПК18, todo/pieces-tz.md): the fleet's capacity for pieces — a row for every size of the container row up to the
        /// fleet's largest: the capacity of containers of that size and larger a day at the intensity, and what takes it each way
        /// (the parcels on their way whose piece needs such containers; the route's cargo goes in any — on the smallest). Taken
        /// above the capacity — Ember; a note with the parcels on the way. The rows are the fleet's (rebuilt with its ships).
        /// </summary>
        void PiecesPart(Pair p, Transform box)
        {
            HsUi.Gap(box, HsStyle.Step * 2);
            HsUi.Text(box, L("Pieces"), HsStyle.SizeTable, HsStyle.Birch, true);
            var sizes = Construction.Parcels.Sizes(p.Ab, p.Ba, out _, out _);
            var note = HsUi.Text(box, "", HsStyle.SizeLabel, HsStyle.Lichen);
            note.enableWordWrapping = true;
            if (sizes.Count == 0)
            {
                HsUi.Set(note, UI.Core.TextLayout.Indented("  " + L("PiecesNone")));
                return;
            }
            var head = new HsRow(box, false);
            head.Label(L("PiecesSize"), NameWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("PiecesCap");
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("PiecesOut");
            if (p.Ba != null) head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("PiecesBack");
            var cells = new List<TextMeshProUGUI[]>();
            for (int i = 0; i < sizes.Count; i++)
            {
                var row = new HsRow(box, i % 2 == 1);
                row.Label(L("PiecesFrom", T(sizes[i].Size * 1000)), NameWidth);
                cells.Add(new[] { row.Number(NumberWidth), row.Number(NumberWidth), p.Ba != null ? row.Number(NumberWidth) : null });
            }
            note.transform.SetAsLastSibling();
            string smallest = T(sizes[0].Size * 1000);
            refreshers.Add(() =>
            {
                var now = Construction.Parcels.Sizes(p.Ab, p.Ba, out int outN, out int backN);
                for (int i = 0; i < cells.Count && i < now.Count; i++)
                {
                    var r = now[i];
                    HsUi.Set(cells[i][0], T(r.Capacity * 1000));
                    HsUi.Set(cells[i][1], T(r.TakenOut * 1000), r.TakenOut > r.Capacity + 1e-9 ? HsStyle.Ember : HsStyle.Birch);
                    if (cells[i][2] != null)
                        HsUi.Set(cells[i][2], T(r.TakenBack * 1000), r.TakenBack > r.Capacity + 1e-9 ? HsStyle.Ember : HsStyle.Birch);
                }
                HsUi.Set(note, UI.Core.TextLayout.Indented("  " + L("PiecesNote", outN, backN, smallest)));
            });
        }

        void ShipRow(Pair p, FleetShip ship, int i, Transform box)
        {
            var lead = p.Lead;
            var top = new HsRow(box, i % 2 == 1);
            top.Label(ship.Name, NameWidth, bold: true);
            top.Label(Localizer.Format("#LOC_Homestead_ROUTE_CLASS_" + ship.Class), NumberWidth * 1.4f, HsStyle.SizeLabel, HsStyle.Lichen);
            top.Number(NumberWidth).text = ship.HasSeats ? L("Seats", ship.Seats) : T(ship.ContainersKg);
            // a text of its own, wrapping (an HsRow's label is one line of fixed height and ends in «...»)
            string info = ship.HasSeats ? L("ShipInfoSeats", Days(ship.CycleDays), Days(ship.ServiceDays), ship.Seats, ship.Home)
                : ship.Disposable ? L("ShipInfoOneWay", UI.Core.NumberFormat.Number(ship.CycleDays * Fleets.DaySeconds / 3600, 1, Ru),
                    Containers(ship), Finance.FinanceScenario.Instance?.SeriesLauncher(ship.Trip?.LauncherKey)?.Name ?? ship.Trip?.LauncherKey ?? "?")
                : L("ShipInfo", Days(ship.CycleDays), Days(ship.ServiceDays), Containers(ship), ship.Home);
            // its launch window (8.4) or «без окон» (Б4: leaves any day, fuel of the mean day)
            if (ship.NoWindow)
                info += "; " + L("ShipNoWindow");
            else if (!string.IsNullOrEmpty(ship.WindowA) && ship.SynodicDays > 0)
                info += "; " + L("ShipWindow", BodyTitle(ship.WindowA), BodyTitle(ship.WindowB), Days(ship.SynodicDays));
            if (ship.HomePaysAll)
                info += "; " + L("ShipHomePays", ship.Home);
            if (FleetMath.Fee(ship) > 0)
                info += "; " + L("ShipFee", Fleets.Funds(FleetMath.Fee(ship)));
            if (FleetMath.ServiceFee(ship) > 0)
                info += "; " + L("ShipService", Fleets.Funds(FleetMath.ServiceFee(ship)));
            // the crew on assignment with the ship (4-3б); its life support — LifeSupport of depot A
            if (ship.CrewNames.Count > 0)
                info += "; " + L("ShipCrew", string.Join(", ", ship.CrewNames), ship.Home);
            var infoText = HsUi.Text(box, UI.Core.TextLayout.Indented("  " + info), HsStyle.SizeLabel, HsStyle.Lichen);
            infoText.enableWordWrapping = true;
            infoText.overflowMode = TextOverflowModes.Overflow;
            var buttons = new HsRow(box, i % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            buttons.Group.childAlignment = TextAnchor.MiddleRight;
            var withdraw = HsButton.Create(buttons.T, L("Withdraw"), () =>
            {
                string to = ship.Disposable ? "" : Fleets.BackTo(Fleets.Registry, ship);   // asked before: gone from the fleet after
                string why = Fleets.Withdraw(Fleets.Registry, ship);
                Say(why ?? L("Withdrawn" + to, ship.Name, ship.Home));
                Refresh();
            }, false, ButtonWidth);
            refreshers.Add(() =>
            {
                if (lead.Fleet == null || !lead.Fleet.Ships.Contains(ship)) return;
                string why = Fleets.WithdrawRefusal(reg, ship);
                if (why != null)
                {
                    withdraw.SetEnabled(false, why);
                    return;
                }
                // each way as the registry checks it: the rest of the fleet plus that direction's old capacity
                int rest = FleetMath.CapacityKgWithout(lead.Fleet, ship);
                foreach (var r in new[] { p.Ab, p.Ba })
                {
                    if (r == null || r.CargoKg <= rest + r.LegacyPayload + 1e-6) continue;
                    bool helps = lead.Fleet.Ships.Count > 1 && lead.Fleet.Share < FleetMath.MaxShare;   // more intensity can carry it
                    withdraw.SetEnabled(false, L(helps ? "WithdrawNoFit" : "WithdrawNoFitCargo", T(rest + r.LegacyPayload), T(r.CargoKg)));
                    return;
                }
                withdraw.SetEnabled(true);
                withdraw.SetTip(L(ship.Disposable ? "WithdrawTipOneWay" : "WithdrawTip" + Fleets.BackTo(reg, ship), ship.Home));
            });
        }

        static string Days(double d) => L("Days", UI.Core.NumberFormat.Number(d, d < 10 ? 1 : 0, Ru));

        /// <summary>The body's name for the player (its display name without the gender mark), else the internal one.</summary>
        static string BodyTitle(string bodyName)
        {
            var b = FlightGlobals.GetBodyByName(bodyName);
            return b == null || string.IsNullOrEmpty(b.displayName) ? bodyName : Localizer.Format("<<1>>", b.displayName);
        }

        /// <summary>The ship's containers: «2 × 1 т, 1 × 15 т».</summary>
        static string Containers(FleetShip s)
        {
            if (s.Containers.Count == 0)
                return T(s.ContainersKg);
            return string.Join(", ", s.Containers.GroupBy(c => c.Kg).OrderBy(g => g.Key).Select(g => g.Count() + " × " + T(g.Key)));
        }
    }
}
