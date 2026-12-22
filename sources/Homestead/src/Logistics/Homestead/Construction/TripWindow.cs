using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Passengers.Core;
using Homestead.Radiation;
using Homestead.Radiation.Core;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Construction
{
    /// <summary>
    /// The window «Доза и стресс бригады» (этап 8.6, И8, И23; rules_radiation.txt РД11, РД14, РД37; skill homestead-ui): opened from the
    /// part's window of a brigade's module, in the VAB and in flight. The player picks the node, the days of work (the node's queue by
    /// default) and of the way (Hohmann's by default); the window says the dose of the worst kerbal of the whole trip and what it is
    /// made of, what the walls do at work, how many brigades it takes at once or in turns with rests at the node (with its free places),
    /// or how thick a wall the module with drones needs, and the stress with the ship of the way. Nothing is saved but the window's
    /// place; the picks live till the game is closed. Counted by Radiation/BrigadeTrips and Core/BrigadeTrip.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class TripWindow : MonoBehaviour
    {
        const float Width = 540, LabelWidth = 210, FieldWidth = 70, NumberWidth = 90;
        static TripWindow instance;

        HsWindow window;
        HsButton pick;
        HsField work, way;
        TextMeshProUGUI placeNote, workNote, wayNote, main, mainNote, atWork, plan, rest, stress, notes, failedLine;
        TextMeshProUGUI restHead;
        LayoutElement restGap;
        HsToggle tanks, shield;
        readonly List<(HsRow Row, TextMeshProUGUI Label, TextMeshProUGUI Number)> rows = new List<(HsRow, TextMeshProUGUI, TextMeshProUGUI)>();
        float refreshedAt;
        string failed, shown;
        /// <summary>The texts the window itself wrote into the two fields: another one is the player's, read even when the focus is gone.</summary>
        string workWritten, wayWritten;

        Homestead_ModuleBrigade module;
        // the picks: kept while the game runs
        static string _place;
        static double? _work, _way;
        static bool _tanks = true, _shield = true;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Trip_" + key, args);
        static bool Comma => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string N(double v, int decimals) => NumberFormat.Number(v, decimals, Comma);
        /// <summary>A dose or days: whole from 100, a decimal below, two below 1.</summary>
        static string D(double v) => N(v, v >= 99.95 || v < 0.005 ? 0 : v >= 0.995 ? 1 : 2);

        void Start()
        {
            if (!HighLogic.LoadedSceneIsEditor && !HighLogic.LoadedSceneIsFlight)
            {
                Destroy(this);
                return;
            }
            instance = this;
        }

        void OnDestroy()
        {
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

        /// <summary>The window for the brigade of <paramref name="m"/>. Null — open; else why not (for the player).</summary>
        internal static string Show(Homestead_ModuleBrigade m)
        {
            if (instance == null)
            {
                Debug.LogError("[Homestead] brigade's window: its object is not in this scene");
                return L("Failed");
            }
            if (!KerbalismRadiation.Available(out _)) return L("NoRadiation");
            try
            {
                return instance.Open(m);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] brigade's window did not open: {e}");
                instance.window?.Destroy();
                instance.window = null;
                return L("Failed");
            }
        }

        string Open(Homestead_ModuleBrigade m)
        {
            if (HsCanvas.Get() == null)
            {
                Debug.LogError("[Homestead] brigade's window: the UI canvas is not up");
                return L("Failed");
            }
            module = m;
            BrigadeTrips.Forget();
            if (window == null) Build();
            // in flight — the node it works at
            var node = m.part == null ? null : ConstructionScenario.BrigadeOf(m.part.persistentId)?.Node;
            if (node != null && node != _place) Pick(node);
            failed = null;
            shown = null;
            window.Visible = true;
            Refresh();
            return null;
        }

        static void Pick(string place)
        {
            _place = place;
            _work = _way = null;   // another node: its own queue, its own way
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            workWritten = wayWritten = null;
            window = new HsWindow("trip", L("Title"), icon, Width, false);
            var root = HsUi.Vertical(window.Body, "trip", 0);
            HsUi.Layout(root, -1, -1, 1);
            var t = root.transform;
            failedLine = HsUi.Text(t, "", HsStyle.SizeTable, HsStyle.Ember);

            var row = new HsRow(t, false, HsStyle.ButtonHeight + HsStyle.Step);
            row.Label(L("Place"), LabelWidth, HsStyle.SizeTable, HsStyle.Lichen);
            pick = HsButton.Create(row.T, "", PickPlace, false, Width - LabelWidth - HsStyle.Pad * 2 - HsStyle.ColGap);
            placeNote = Note(t);
            row = new HsRow(t, false, HsStyle.FieldHeight + HsStyle.Step);
            row.Label(L("Work"), LabelWidth, HsStyle.SizeTable, HsStyle.Lichen);
            work = HsField.Create(row.T, FieldWidth).AsDecimal();
            workNote = row.Label("", -1, HsStyle.SizeLabel, HsStyle.Lichen);
            row = new HsRow(t, false, HsStyle.FieldHeight + HsStyle.Step);
            row.Label(L("Way"), LabelWidth, HsStyle.SizeTable, HsStyle.Lichen);
            way = HsField.Create(row.T, FieldWidth).AsDecimal();
            wayNote = row.Label("", -1, HsStyle.SizeLabel, HsStyle.Lichen);
            tanks = HsToggle.Create(t, L("Tanks"), () => _tanks, b =>
            {
                _tanks = b;
                Refresh();
            });
            shield = HsToggle.Create(t, L("Shield"), () => _shield, b =>
            {
                _shield = b;
                Refresh();
            });

            HsUi.Gap(t, HsStyle.GroupGap);
            main = HsUi.Text(t, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            mainNote = Note(t);
            HsUi.Gap(t, HsStyle.Step);
            for (int i = 0; i < 6; i++)
            {
                var r = new HsRow(t, i % 2 == 1);
                var label = r.Label("", -1);
                rows.Add((r, label, r.Number(NumberWidth)));
            }
            HsUi.Gap(t, HsStyle.Step);
            atWork = Para(t);

            HsUi.Gap(t, HsStyle.GroupGap);
            HsUi.Text(t, L("PlanHead"), HsStyle.SizeHeader, HsStyle.Birch, true);
            plan = Para(t);
            restGap = HsUi.Layout(HsUi.Node(t, "gap"), -1, HsStyle.GroupGap);
            restHead = HsUi.Text(t, L("RestHead"), HsStyle.SizeHeader, HsStyle.Birch, true);
            rest = Para(t);
            HsUi.Gap(t, HsStyle.GroupGap);
            HsUi.Text(t, L("StressHead"), HsStyle.SizeHeader, HsStyle.Birch, true);
            stress = Para(t);
            HsUi.Gap(t, HsStyle.Step * 2);
            notes = Note(t);
        }

        static TextMeshProUGUI Note(Transform t)
        {
            var x = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            x.enableWordWrapping = true;
            return x;
        }

        static TextMeshProUGUI Para(Transform t)
        {
            var x = HsUi.Text(t, "", HsStyle.SizeTable, HsStyle.Birch);
            x.enableWordWrapping = true;
            return x;
        }

        void PickPlace()
        {
            var places = BrigadeTrips.Places();
            if (places.Count == 0) return;
            HsDropdown.Open((RectTransform)pick.transform, places.Select(p => new HsDropdown.Item
            {
                Text = p.Key + ":" + p.Value, Note = LevelText(BermSites.LevelOf(p.Key, p.Value)), Current = p.Key + ":" + p.Value == _place,
            }).ToList(), i =>
            {
                Pick(places[i].Key + ":" + places[i].Value);
                shown = null;
                Refresh();
            });
        }

        static string LevelText(SiteRadiation r) =>
            L("Class_" + SiteRadiation.ClassKey(r.Class)) + ", " + L("PerHour", N(r.Total, r.Total < 0.1 ? 3 : 2));

        /// <summary>The player's number of a field; an empty one or the default as it was written — null (the default).</summary>
        static double? Typed(HsField f, double auto)
        {
            string s = (f.Text ?? "").Replace(',', '.').Trim();
            if (s.Length == 0 || s == AutoText(auto).Replace(',', '.')) return null;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0 && v < 1e5 ? v : (double?)null;
        }

        /// <summary>The field's number to <paramref name="value"/> (null — the default) and back. The focus may be gone before the window
        /// looks (Enter, a click aside): a text that is not the window's own is the player's.</summary>
        static void Exchange(HsField f, ref string written, ref double? value, double auto)
        {
            if (f.Focused || (written != null && f.Text != written)) value = Typed(f, auto);
            if (f.Focused) return;
            f.Text = AutoText(value ?? auto);
            written = f.Text;
        }

        static string AutoText(double v) => v.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', Comma ? ',' : '.');

        // ------------------------------------------------------------------ counting

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                if (module == null || module.part == null)
                {
                    window.Visible = false;   // the part is gone (thrown away in the VAB, out of the physics' range)
                    return;
                }
                string error = Count(out var lines);
                HsUi.Show(failedLine, error != null);
                if (error != null) HsUi.Set(failedLine, error);
                failed = null;
                if (lines != shown)
                {
                    shown = lines;
                    window.FitHeight();
                }
            }
            catch (Exception e)
            {
                if (failed != e.Message)
                {
                    failed = e.Message;
                    Debug.LogError($"[Homestead] brigade's window: not refreshed: {e}");
                }
                HsUi.Show(failedLine, true);
                HsUi.Set(failedLine, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        /// <summary>Fills the window; the player's word why there is nothing to count, or null. <paramref name="text"/> — all it says (its
        /// height follows; MCP).</summary>
        string Count(out string text)
        {
            text = "";
            var places = BrigadeTrips.Places();
            if (places.Count == 0)
            {
                HsUi.Set(pick.Label, L("NoPlace"), HsStyle.Lichen);
                return L("NoPlaceWhy");
            }
            if (places.All(p => p.Key + ":" + p.Value != _place))
                Pick(places.OrderByDescending(p => BermSites.LevelOf(p.Key, p.Value).Shieldable).Select(p => p.Key + ":" + p.Value).First());
            int colon = _place.IndexOf(':');
            string body = _place.Substring(0, colon), biome = _place.Substring(colon + 1);
            var level = BermSites.LevelOf(body, biome);
            var to = BrigadeTrips.WayTo(body, biome) ?? throw new InvalidOperationException("no way to " + _place);
            var ship = BrigadeTrips.Read(module);
            var node = BrigadeTrips.WorkAt(body, biome);
            HsUi.Set(pick.Label, _place, HsStyle.Birch);
            HsUi.Set(placeNote, LevelText(level));

            // the two numbers the player may type
            double autoWork = node.CpDays / Math.Max(1, module.points);
            Exchange(work, ref workWritten, ref _work, autoWork);
            Exchange(way, ref wayWritten, ref _way, to.HohmannDays);
            HsUi.Set(workNote, node.CpDays > 0 ? L("WorkQueue", D(autoWork)) : L("WorkNoQueue"));
            HsUi.Set(wayNote, to.OtherStar ? L("WayOther") : to.HohmannDays > 0 ? L("WayHohmann", D(to.HohmannDays)) : L("WayNone"));
            HsUi.Show(shield, ship.ActiveShield > 0);
            double workDays = _work ?? autoWork, wayDays = _way ?? to.HohmannDays;

            KerbalismRules.Radiation(out double worst, out double danger);
            bool there = ship.Body == body;
            // fresh — a brigade from home, not the one of this ship
            BrigadeTrip Trip(WallShare walls, bool drones, double days, bool fresh) => new BrigadeTrip
            {
                Place = level, LowOrbit = to.LowOrbit, WorkDays = days, DayHours = BrigadeTrips.DaySeconds / 3600, WayDays = wayDays,
                Way = BrigadeTrips.Space(to, to.HohmannDays > 0 && wayDays < 0.9 * to.HohmannDays), HomeBelts = to.HomeBelts, PlaceBelts = to.Belts,
                Shielding = ship.Shielding, Walls = walls, Drones = drones, ActiveShield = _shield ? ship.ActiveShield : 0, TanksToSun = _tanks,
                Worst = worst, Danger = danger, Had = fresh ? 0 : ship.Dose, There = there && !fresh,
            };
            bool mixed = ship.OrdinaryAboard && (ship.DronesAboard || ship.CabAboard);
            // X20 A: with an ordinary brigade aboard the drones' module works without walls too
            bool behind = module.drones && !ship.OrdinaryAboard;
            var trip = Trip(ship.Walls, behind, workDays, false);
            // a moon inside its planet's belt a part of its orbit (Vall, Aden): the days till the danger also all the time inside (М5).
            // Only a moon (its base or node): a node round the belt's own planet crosses the belt every revolution of its own.
            var allIn = level.AllInBelt();
            BrigadeTrip inBelt = null;
            var cb = allIn != null ? FlightGlobals.GetBodyByName(body) : null;
            if (cb?.referenceBody != null && cb.referenceBody != cb && !KerbalismRadiation.IsSun(cb.referenceBody))
            {
                inBelt = Trip(ship.Walls, behind, workDays, false);
                inBelt.Place = allIn;
            }

            double whole = trip.WholeWorst;
            bool bad = whole >= danger;
            HsUi.Set(main, L("Rad", D(whole)), bad ? HsStyle.Ember : HsStyle.Wheat);
            HsUi.Set(mainNote, L(bad ? "MainBad" : "MainGood", D(danger)));
            string ways = L(there ? "Back" : "BothWays");
            double times = trip.Ways * worst;
            var table = new List<KeyValuePair<string, double>>
            {
                new KeyValuePair<string, double>(L("RowHome", ways), times * trip.WayHome), new KeyValuePair<string, double>(L("RowWay", ways), times * trip.WayDose),
                new KeyValuePair<string, double>(L("RowBelts", to.PlanetName, ways), times * trip.WayBelts), new KeyValuePair<string, double>(L("RowLow", ways), times * trip.WayLow),
                new KeyValuePair<string, double>(L("RowWork", D(workDays)), worst * trip.WorkPerDay * workDays), new KeyValuePair<string, double>(L("RowHad"), ship.Dose),
            };
            for (int i = 0; i < rows.Count; i++)
            {
                bool on = table[i].Value >= 0.005;
                HsUi.Show(rows[i].Row.Group, on);
                if (!on) continue;
                HsUi.Set(rows[i].Label, table[i].Key);
                HsUi.Set(rows[i].Number, L("Rad", D(table[i].Value)));
            }

            HsUi.Set(atWork, AtWork(trip, inBelt, body, ship, worst, behind));
            double beforeRest = (node.RestBerms + node.RestTerminal) / Math.Max(1, module.points);
            var shifts = trip.Shifts(beforeRest, GuestRules.RestDays);
            string planText = behind ? DronesPlan(Trip, ship, danger, workDays) : OrdinaryPlan(Trip, trip, shifts, beforeRest, danger, workDays);
            if (to.InclinedBelts > 0 && trip.WayBelts * worst >= 0.5)
                planText += "\n" + L("Inclined", N(BeltApproach.InclinedDeg, 0), D(worst * trip.WayBelts * to.InclinedBelts / to.Belts), D(worst * trip.WayBelts),
                                     N(to.InclinedCost, 0));
            HsUi.Set(plan, planText);
            // the rest on the spot: where the shifts need it (an ordinary brigade), where the stress may (both)
            bool rests = !behind && workDays > 0 && shifts.Rests > 0 && shifts.FirstVisit > 0 && shifts.AtOnce != 1;
            string stressText = Stress(ship, biome, workDays, wayDays, trip.Ways, out bool stressRests);
            bool showRest = rests || (stressRests && workDays > 0);
            HsUi.Show(restGap, showRest);
            HsUi.Show(restHead, showRest);
            HsUi.Show(rest, showRest);
            if (showRest) HsUi.Set(rest, Rest(node, ship));
            HsUi.Set(stress, stressText);
            var extra = new List<string>();
            if (ship.Shielding < 0.5 && level.Class != RadClass.Quiet) extra.Add(L("Shielding", N(ship.Shielding * 100, 0), N(KerbalismRules.ShieldingEfficiency(1) * 100, 0)));
            if (mixed) extra.Add(L("Mixed"));
            if (HighLogic.LoadedSceneIsEditor && ship.Walls.Covered > 0) extra.Add(L("Planner"));
            if (to.Belts > 0 && ship.Walls.Covered > 0) extra.Add(L("MotherOff"));
            if (HighLogic.LoadedSceneIsEditor) extra.Add(L("Editor", ship.Crew));
            if (ship.Empty) extra.Add(L("Empty", ship.Crew));
            if (!there && ship.Dose >= 0.5 && ship.Body != null && !(ship.Landed && ship.Body == FlightGlobals.GetHomeBodyName())) extra.Add(L("OnTheWay"));
            HsUi.Set(notes, string.Join("\n", extra.ToArray()));
            HsUi.Show(notes, extra.Count > 0);

            text = string.Join("\n", new[]
            {
                $"{_place} [{LevelText(level)}] work {AutoText(workDays)} ({workNote.text}) way {AutoText(wayDays)} ({wayNote.text})",
                main.text + " — " + mainNote.text, string.Join("\n", table.Where(r => r.Value >= 0.005).Select(r => "  " + r.Key + " = " + D(r.Value)).ToArray()),
                atWork.text, plan.text, showRest ? rest.text : "", stress.text, string.Join("\n", extra.ToArray()),
            });
            return null;
        }

        /// <summary>The doses of a day: at work — with the walls or without them (В4-1 A), waiting. <paramref name="inBelt"/> — the same
        /// trip all the time inside the belt (a moon inside it a part of its orbit), or null.</summary>
        static string AtWork(BrigadeTrip trip, BrigadeTrip inBelt, string body, BrigadeTrips.Ship ship, double worst, bool behind)
        {
            double day = worst * trip.WorkPerDay;
            string days = DaysText(trip, inBelt, body);
            bool walls = ship.Walls.Covered > 0;
            if (behind)
            {
                string s = L("WorkBehind", D(day)) + days;
                if (!walls) return s + "\n" + L("NoWall");
                return ship.Walls.Covered < 0.995 ? s + "\n" + L("Diluted", N(ship.Walls.Covered * 100, 0), N(ship.BareSurface, 0)) : s;
            }
            string t = L(walls ? "WorkOutsideWalls" : "WorkOutside", D(day)) + days;
            return walls ? t + "\n" + L("WaitBehind", D(worst * trip.WaitPerDay)) : t;
        }

        /// <summary>«; до опасной дозы N сут.» (empty — no danger near); with <paramref name="inBelt"/> fewer days — the second number, all
        /// the time inside the belt (М5, решение игрока 2026-12-17: only the text, not the moon's way from the day of arrival).</summary>
        static string DaysText(BrigadeTrip trip, BrigadeTrip inBelt, string body)
        {
            double left = trip.DaysLeft;
            if (double.IsInfinity(left) || left > 9999) return "";
            if (!(left > 0)) return "; " + L("DaysNone");
            double bad = inBelt?.DaysLeft ?? double.NaN;   // NaN: no second number
            return "; " + (bad < 0.98 * left ? L("DaysLeftBelt", D(left), body, D(bad)) : L("DaysLeft", D(left)));
        }

        /// <summary>An ordinary brigade: one is enough; so many at once; in turns; or the module with drones.</summary>
        static string OrdinaryPlan(Func<WallShare, bool, double, bool, BrigadeTrip> make, BrigadeTrip trip, ShiftPlan p, double beforeRest, double danger,
                                   double work)
        {
            if (!(work > 0)) return L("NoWork");
            if (p.AtOnce == 1) return L("OneIsEnough");
            var s = new List<string>();
            if (p.AtOnce > 1) s.Add(L("AtOnce", p.AtOnce, D(p.AtOnceDays)));
            else s.Add(L("NotAtOnce"));
            if (p.FirstVisit > 0)
            {
                s.Add(p.FirstVisit == 1 ? L("InTurnsOne", N(GuestRules.RestDays, 0), D(p.CalendarDays), p.Rests)
                    : L("InTurns", p.FirstVisit, N(GuestRules.RestDays, 0), D(p.CalendarDays), p.Rests));
                var more = trip.Shifts(beforeRest, GuestRules.RestDays, p.FirstVisit + 1);
                if (more.FirstVisit == p.FirstVisit + 1 && more.CalendarDays < p.CalendarDays - 0.5)
                    s.Add(L("InTurnsMore", more.FirstVisit, D(more.CalendarDays)));
            }
            else
                s.Add(L("NotInTurns"));
            var least = WallMath.LeastSigma(x => make(Behind(x), true, work, true).WholeWorst, danger);
            s.Add(least != null ? L("OrDrones", N(Math.Ceiling(least.Value), 0)) : L("OrDronesMany"));
            return string.Join("\n", s.ToArray());
        }

        /// <summary>A module with drones whose wall covers all the cabins of its ship.</summary>
        static WallShare Behind(double sigma) =>
            WallShare.Of(new[] { new WallCabin { Weight = 1, Sigma = sigma } }, 1, 1, Walls.Math ?? throw new InvalidOperationException("no numbers of the walls"));

        static string DronesPlan(Func<WallShare, bool, double, bool, BrigadeTrip> make, BrigadeTrips.Ship ship, double danger, double work)
        {
            if (!(work > 0)) return L("NoWork");
            for (int n = 1; n <= 20; n++)
            {
                double share = work / n;
                // this ship's brigade and, when there are more, one from home
                var least = WallMath.LeastSigma(x => Math.Max(make(Behind(x), true, share, false).WholeWorst, n > 1 ? make(Behind(x), true, share, true).WholeWorst : 0), danger);
                if (least == null) continue;
                string sigma = N(Math.Ceiling(least.Value), 0);
                string s = n == 1 && !(least > 0) ? L("LeastNone") : n == 1 ? L("Least", sigma, N(ship.OwnSigma, 0)) : L("LeastMany", n, sigma, D(work / n), N(ship.OwnSigma, 0));
                return ship.Walls.Covered < 0.995 && ship.BareSurface > 0 ? s + "\n" + L("LeastAll") : s;
            }
            return L("NotEven");
        }

        /// <summary>The places the resting brigade needs at the node (РД14, P5 A): a bed and life support for each, and a terminal.</summary>
        static string Rest(BrigadeTrips.NodeWork node, BrigadeTrips.Ship ship)
        {
            var s = new List<string>();
            if (node.Bare > 0) s.Add(node.RestBerms > 0 ? L("RestBerms", node.Bare, D(node.RestBerms / Math.Max(1, ship.Module.points))) : L("RestBermsWater", node.Bare));
            bool few = node.FreeBeds < ship.Crew || node.FreeSupport < ship.Crew;
            s.Add(L(few ? "RestFew" : "RestEnough", node.FreeBeds, node.FreeSupport, ship.Crew));
            if (node.HasTerminal == false) s.Add(L("RestNoTerminal"));
            if (node.PeopleToCome > 0) s.Add(L("RestPeople", node.PeopleToCome));
            return string.Join("\n", s.ToArray());
        }

        /// <summary>The stress of the worst kerbal: at work in this module on top of what he has, and the ship of the way it leaves room for
        /// (РД42). <paramref name="ways"/> — the ways still ahead.</summary>
        static string Stress(BrigadeTrips.Ship ship, string biome, double work, double wayDays, int ways, out bool rests)
        {
            rests = false;
            var k = KerbalismRules.Stress();
            double day = BrigadeTrips.DaySeconds;
            bool ground = !biome.StartsWith("Orbit", StringComparison.Ordinal);
            int crew = Math.Max(1, ship.Crew);
            double perDay = k.PerDay(ship.Volume / crew, k.Comfort(ground, crew == 1, false), ship.Stars, day), after = ship.Stress + perDay * work;
            var s = new List<string>
            {
                work > 0 ? L(after >= k.Danger ? "StressWorkBad" : "StressWork", D(ship.Volume / crew), D(work), N(after, 2), N(k.Danger, 2))
                    : L("StressIdle", D(ship.Volume / crew)),
            };
            if (ship.Stress >= 0.005) s.Add(L("StressHad", N(ship.Stress, 2)));
            if (after >= k.Danger)
            {
                // the work alone is too long for one crew in this module: no ship of the way helps
                s.Add(ship.Stress < k.Danger ? L("StressSplit", D((k.Danger - ship.Stress) / perDay)) : L("StressRestNow"));
                rests = true;
                return string.Join("\n", s.ToArray());
            }
            if (!(wayDays > 0)) return s[0];
            double with = k.Comfort(false, crew == 1, true), without = k.Comfort(false, crew == 1, false);
            double? big = k.SpaceNeeded(k.Danger - after, ways * wayDays, with, ship.Stars, day), bigBare = k.SpaceNeeded(k.Danger - after, ways * wayDays, without, ship.Stars, day);
            string Space(double v) => v > 0 ? L("Space", D(v)) : L("SpaceAny");
            if (bigBare == 0) s.Add(L("MotherAny"));
            else if (big != null) s.Add(bigBare != null ? L("Mother", Space(big.Value), Space(bigBare.Value)) : L("MotherExercise", Space(big.Value)));
            double? there = ways > 1 ? k.SpaceNeeded(k.Danger - after, wayDays, with, ship.Stars, day) : 0, back = k.SpaceNeeded(k.Danger, wayDays, with, ship.Stars, day);
            if (there != null && back != null && (big == null || big.Value > 4))
            {
                rests = true;
                s.Add(L(big == null ? "MotherRestOnly" : "MotherRest", Space(Math.Max(there.Value, back.Value)), N(GuestRules.RestDays, 0)));
            }
            else if (big == null)
                s.Add(L("MotherNone"));
            return string.Join("\n", s.ToArray());
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): opens the window for the brigade's module of the part <paramref name="partId"/> (0 — the first of the ship) and
        /// tells all it says. <paramref name="place"/> — «body:biome» ("" — as it is), <paramref name="workDays"/>, <paramref name="wayDays"/> below 0 — the
        /// defaults.</summary>
        public static string McpShow(uint partId, string place, double workDays, double wayDays, bool tanksToSun, bool activeShield)
        {
            var parts = HighLogic.LoadedSceneIsEditor ? EditorLogic.fetch?.ship?.parts : FlightGlobals.ActiveVessel?.parts;
            var m = parts?.Where(p => p != null && (partId == 0 || p.persistentId == partId)).Select(p => p.FindModuleImplementing<Homestead_ModuleBrigade>())
                .FirstOrDefault(x => x != null);
            if (m == null) return "no brigade's module";
            string why = Show(m);
            if (why != null) return "not open: " + why;
            if (!string.IsNullOrEmpty(place)) Pick(place);
            _work = workDays >= 0 ? workDays : (double?)null;
            _way = wayDays >= 0 ? wayDays : (double?)null;
            _tanks = tanksToSun;
            _shield = activeShield;
            instance.tanks.Refresh();
            instance.shield.Refresh();
            string error = instance.Count(out string text);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            instance.Refresh();
            return (error ?? text) + $"\nrefreshed in {watch.Elapsed.TotalMilliseconds:0.0} ms";
        }
    }
}
