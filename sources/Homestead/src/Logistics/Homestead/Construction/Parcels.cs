using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Routes;
using Homestead.Routes.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// A place of a warehouse as a parcel by a cargo route (todo/pieces-tz.md П5, П6; 7.4): the game's side of
    /// <see cref="ParcelMath"/> — the route's fleet (П5: its ships' containers as their samples recorded them, Payload kg; their
    /// cycles; the leg from the place's node), the route's flows that way, K counted anew from the place's snapshot (ПК8) and the
    /// mass of the whole place; «Отправить» (the place into a PARCEL), «Отозвать», the arrival by UT (ParcelRecord); the check by
    /// the row when a ship is taken out or the intensity lowered (HoldState / WorseRefusal — a change that makes the parcels worse is
    /// refused, the parcels to recall named)
    /// and the parcels of a closed route back home (RouteClosed) — ПК10, ПК13. The window — ParcelWindow (П7).
    /// </summary>
    internal static class Parcels
    {
        /// <summary>Why <see cref="Plan"/> gave no plan: the piece not counted (no list of pieces, a snapshot that does not read —
        /// KSP.log says why); the row of route containers not read.</summary>
        internal const string NoList = "the piece not counted (no list of pieces, or the snapshot does not read)", NoRow = "the row of route containers was not read";

        /// <summary>The fleet's ships as a parcel from body:biome sees them: their cycle, the leg that way (from a ship's home A -> B,
        /// else B -> A) with the wait for its launch window before it (ГМ11), the payloads of their containers, t.</summary>
        internal static List<ParcelShip> Ships(RouteFleet fleet, string fromBody, string fromBiome)
        {
            var list = new List<ParcelShip>();
            if (fleet == null) return list;
            double day = Fleets.DaySeconds, now = Finance.FinanceScenario.Now();
            bool waits = Bases.BasesOptions.CargoOnWayOn;
            foreach (var s in fleet.Ships)
            {
                if (s == null || s.HasSeats) continue;
                var ship = new ParcelShip
                {
                    CycleDays = s.CycleDays,
                    LegDays = s.LegDays(ShipWindow.Outbound(s, fromBody, fromBiome), day) + (waits ? CargoCarriers.WaitDays(s, fromBody, fromBiome, now) : 0),
                };
                ship.ContainersT.AddRange(s.Containers.Where(c => c.Kg > 0).Select(c => c.Kg / 1000.0));
                list.Add(ship);
            }
            return list;
        }

        /// <summary>
        /// The plan of <paramref name="place"/> as a parcel to body:biome by the cargo fleet of the pair; null with
        /// <paramref name="why"/> — no route, no fleet registry, no list of pieces (П1: a parcel refuses then, nothing counted
        /// indivisible). <paramref name="k"/>, <paramref name="massT"/> — what it was planned with.
        /// </summary>
        internal static ParcelPlan Plan(Place place, string toBody, string toBiome, out double k, out double massT, out string why,
                                        IList<ParcelOnWay> onWay = null)
        {
            k = massT = double.NaN;
            why = null;
            var reg = Fleets.Registry;
            if (reg == null)
            {
                why = "no route registry in this scene";
                return null;
            }
            var lead = reg.FleetRoute(place.Body, place.Biome, toBody, toBiome);
            if (lead == null)
            {
                why = $"no cargo fleet between {place.Body}:{place.Biome} and {toBody}:{toBiome}";
                return null;
            }
            k = PlacePieces.PieceOf(place.Part, $"a parcel of place {place.Id}");
            if (!PieceRules.IsPiece(k) && !(k == 0))
            {
                why = NoList;
                return null;
            }
            massT = PlaceReader.Read(place.Part, place.Quantity).TotalT;
            var row = PlacePieces.ContainerRow();
            if (row.Count == 0)
            {
                why = NoRow;
                return null;
            }
            var way = reg.GetRoute(place.Body, place.Biome, toBody, toBiome) as Route;
            double flowsT = FleetFlowsT(way);
            var fleet = lead.Fleet;
            return ParcelMath.Plan(k, massT, row, Ships(fleet, place.Body, place.Biome), fleet.Share,
                                   onWay ?? new List<ParcelOnWay>(), flowsT);
        }

        static string L(string key, params object[] args) => KSP.Localization.Localizer.Format("#LOC_Homestead_Parcel_" + key, args);

        static string T(double t) => t > 0 && t < 0.01 ? Colonies.Units.Tonnes(Math.Round(t * 1000)) : FrameCargo.Tonnes(t);

        static string Node(string body, string biome) => $"{body}:{biome}";

        /// <summary>The parcels by ship on their way from body:biome to body:biome, in the order they left — as ParcelMath sees them.</summary>
        internal static List<ParcelOnWay> OnWay(string fromBody, string fromBiome, string toBody, string toBiome) =>
            ConstructionScenario.AllParcels.Where(p => !p.Road && p.FromBody == fromBody && p.FromBiome == fromBiome && p.ToBody == toBody && p.ToBiome == toBiome)
                .Select(p => new ParcelOnWay { K = p.K, F = p.F, ArriveUT = p.ArriveUT }).ToList();

        /// <summary>П7: the depots a parcel may go to from body:biome — the other end of every cargo fleet's pair there, by name.</summary>
        internal static List<KeyValuePair<string, string>> Destinations(string body, string biome)
        {
            var list = new List<KeyValuePair<string, string>>();
            var reg = Fleets.Registry;
            if (reg == null) return list;
            foreach (var r in reg.GetRoutes().OfType<Route>())
            {
                if (r.Fleet == null) continue;
                KeyValuePair<string, string> to;
                if (r.OriginBody == body && r.OriginBiome == biome) to = new KeyValuePair<string, string>(r.DestinationBody, r.DestinationBiome);
                else if (r.DestinationBody == body && r.DestinationBiome == biome) to = new KeyValuePair<string, string>(r.OriginBody, r.OriginBiome);
                else continue;
                if (!list.Contains(to)) list.Add(to);
            }
            return list.OrderBy(d => Node(d.Key, d.Value), StringComparer.Ordinal).ToList();
        }

        /// <summary>П7: the parcels on their way from or to body:biome, the nearest arrival first.</summary>
        internal static List<ParcelRecord> Of(string body, string biome) =>
            ConstructionScenario.AllParcels.Where(p => p.FromBody == body && p.FromBiome == biome || p.ToBody == body && p.ToBiome == biome)
                .OrderBy(p => p.ArriveUT).ToList();

        /// <summary>The parcels on their way along <paramref name="way"/> (its direction), in the order they left, and what
        /// ParcelMath measures them by: the row, the fleet's ships seen from the origin, its intensity, the route's flows. False —
        /// none on the way, or the row of containers was not read (nothing to measure by: said once).</summary>
        static bool Measure(Route way, out List<ParcelRecord> onWay, out List<double> row, out List<ParcelShip> ships, out double share,
                            out List<ParcelOnWay> parcels, out double flowsT)
        {
            onWay = ConstructionScenario.AllParcels.Where(p => !p.Road && p.FromBody == way.OriginBody && p.FromBiome == way.OriginBiome
                                                                && p.ToBody == way.DestinationBody && p.ToBiome == way.DestinationBiome).ToList();
            row = null;
            ships = null;
            share = flowsT = 0;
            parcels = null;
            if (onWay.Count == 0) return false;
            row = PlacePieces.ContainerRow();
            if (row.Count == 0)
            {
                if (_said.Add("hold row"))
                    Debug.LogWarning("[Homestead] parcels: the row of route containers was not read — the parcels on the way are not checked " +
                                     "when a fleet changes, nor a route's cargo and the stations' waste against them (ТК15)");
                return false;
            }
            var fleet = Fleets.Registry?.FleetRoute(way.OriginBody, way.OriginBiome, way.DestinationBody, way.DestinationBiome)?.Fleet;
            ships = Ships(fleet, way.OriginBody, way.OriginBiome);
            share = fleet?.Share ?? 0;
            parcels = onWay.Select(p => new ParcelOnWay { K = p.K, F = p.F, ArriveUT = p.ArriveUT }).ToList();
            flowsT = FleetFlowsT(way);
            return true;
        }

        /// <summary>
        /// ПК10, ПК13: how far the parcels on their way along <paramref name="way"/> are from holding by the row now
        /// (ParcelMath.Deficit); null — none on the way (or nothing to measure them by). Taken by the routes' registry before a
        /// change of the fleets (ScenarioPersister.ParcelsState); never throws — a failure leaves the route unchecked (logged once).
        /// </summary>
        internal static double[] HoldState(Route way)
        {
            try
            {
                if (way == null || !Measure(way, out _, out var row, out var ships, out double share, out var parcels, out double flowsT)) return null;
                return ParcelMath.Deficit(row, ships, share, parcels, flowsT);
            }
            catch (Exception e)
            {
                if (_said.Add("hold " + e.Message))
                    Debug.LogError($"[Homestead] parcels: the check of the parcels on {way?.OriginBody}:{way?.OriginBiome} -> {way?.DestinationBody}:" +
                                   $"{way?.DestinationBiome} failed — the fleet's change goes unchecked for them (logged once): {e}");
                return null;
            }
        }

        /// <summary>
        /// ПК10, ПК13 (правка C3): after a change of the fleets (a ship taken out, the intensity lowered), whether it made the parcels
        /// on their way along <paramref name="way"/> worse than <paramref name="before"/> (<see cref="HoldState"/> taken before it): a
        /// size of the row shorter of capacity, a parcel left without a container of its size. Null — not worse; else the refusal
        /// for the player with the parcels to recall so that the rest holds (by K from the larger, the equal ones the later sent
        /// first; all of them when even that is not enough — with none on the way nothing is checked). Never throws (logged once).
        /// </summary>
        internal static string WorseRefusal(Route way, double[] before)
        {
            try
            {
                if (way == null || !Measure(way, out var onWay, out var row, out var ships, out double share, out var parcels, out double flowsT)) return null;
                if (!ParcelMath.Worse(before, ParcelMath.Deficit(row, ships, share, parcels, flowsT))) return null;
                var back = ParcelMath.ToRecall(row, ships, share, parcels, flowsT, out _);
                if (back.Count == 0) back = Enumerable.Range(0, onWay.Count).ToList();
                return L("Hold", Node(way.OriginBody, way.OriginBiome), Node(way.DestinationBody, way.DestinationBiome),
                         string.Join(", ", back.Select(i => "«" + Title(onWay[i]) + "»").ToArray()));
            }
            catch (Exception e)
            {
                if (_said.Add("worse " + e.Message))
                    Debug.LogError($"[Homestead] parcels: the check of the parcels on {way?.OriginBody}:{way?.OriginBiome} -> {way?.DestinationBody}:" +
                                   $"{way?.DestinationBiome} failed — the fleet's change goes unchecked for them (logged once): {e}");
                return null;
            }
        }

        /// <summary>The route's flows on the fleet's containers, t a day (ПК11: on the smallest size of the row): its cargo past the
        /// capacity of a route opened before fleets (Route.LegacyPayload — not containers, no parcel goes by it, so it carries the
        /// cargo first; решено разработчиком 2026-12-10). 0 — no route.</summary>
        internal static double FleetFlowsT(Route way) => way == null ? 0 : Math.Max(0, way.CargoKg - way.LegacyPayload) / 1000.0;

        /// <summary>
        /// ТК15: kg a day a new flow of the route's cargo may still take with the parcels on their way along <paramref name="way"/>
        /// (ParcelMath.FreeForFlows); PositiveInfinity — none on the way or nothing to measure by: only the route's payload limits it.
        /// Never throws: a failure leaves the cargo unchecked (logged once).
        /// </summary>
        internal static double FreeForFlowsKg(Route way)
        {
            try
            {
                if (way == null || !Measure(way, out _, out var row, out var ships, out double share, out var parcels, out double flowsT))
                    return double.PositiveInfinity;
                // the capacity of a route opened before fleets is not the fleet's containers: what it has left is free besides
                return Math.Max(0, way.LegacyPayload - way.CargoKg) + ParcelMath.FreeForFlows(row, ships, share, parcels, flowsT) * 1000.0;
            }
            catch (Exception e)
            {
                if (_said.Add("flows " + e.Message))
                    Debug.LogError($"[Homestead] parcels: the free capacity for the cargo of {way?.OriginBody}:{way?.OriginBiome} -> " +
                                   $"{way?.DestinationBody}:{way?.DestinationBiome} not counted — its cargo goes unchecked for the parcels (logged once): {e}");
                return double.PositiveInfinity;
            }
        }

        /// <summary>
        /// ТК15 (Route.AddResource): the cargo of <paramref name="way"/> growing to <paramref name="afterKg"/> a day takes only what the
        /// parcels on the way leave free (<see cref="FreeForFlowsKg"/>); null — it fits (or the cargo does not grow), else the refusal
        /// for the player: the capacity is taken by parcels till the nearest arrival among them. The parcels are never recalled for
        /// it (no cascade). Never throws.
        /// </summary>
        internal static string CargoRefusal(Route way, double afterKg)
        {
            if (way == null) return null;
            double add = afterKg - way.CargoKg;
            if (!(add > 1e-6)) return null;
            double free = FreeForFlowsKg(way);
            if (add <= free + 1e-6) return null;
            Debug.Log($"[Homestead] parcels: the cargo of {way.OriginBody}:{way.OriginBiome} -> {way.DestinationBody}:{way.DestinationBiome} " +
                      $"refused (ТК15): +{add:0.###} kg a day, {free:0.###} kg free with the parcels on the way");
            return HeldText(way, free);
        }

        /// <summary>ТК15: the refusal «the capacity of the fleet A -> B is taken by parcels on their way till <the nearest arrival
        /// among them>: <paramref name="freeKg"/> a day is free…» — for a route's cargo and for the stations' waste. Never throws:
        /// the text failing, a plain one (the refusal stands).</summary>
        internal static string HeldText(Route way, double freeKg)
        {
            try
            {
                double till = ConstructionScenario.AllParcels.Where(p => !p.Road && p.FromBody == way.OriginBody && p.FromBiome == way.OriginBiome
                                                                         && p.ToBody == way.DestinationBody && p.ToBiome == way.DestinationBiome)
                    .Select(p => p.ArriveUT).DefaultIfEmpty(double.NaN).Min();
                return L("CargoHeld", Node(way.OriginBody, way.OriginBiome), Node(way.DestinationBody, way.DestinationBiome),
                         double.IsNaN(till) ? "?" : KSPUtil.PrintDate(till, false), Colonies.Units.Tonnes(freeKg));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] parcels: the refusal of the cargo of {way?.OriginBody}:{way?.OriginBiome} -> " +
                               $"{way?.DestinationBody}:{way?.DestinationBiome} not written: {e}");
                return $"Capacity taken by parcels on the way: {way?.OriginBody}:{way?.OriginBiome} -> {way?.DestinationBody}:{way?.DestinationBiome}";
            }
        }

        /// <summary>ПК13: a cargo route cancelled (Fleets.Cancel, once its ships are out — or stopped halfway) or closed (its last ship
        /// gone, nothing left on it) — its parcels on the way back on the warehouse they left, at once, without experience; a message
        /// each; true — none is left on the way. Called through ScenarioPersister.RouteClosed.</summary>
        internal static bool RouteClosed(Route way)
        {
            if (way == null) return true;
            bool all = true;
            var gone = ConstructionScenario.AllParcels.Where(p => !p.Road && p.FromBody == way.OriginBody && p.FromBiome == way.OriginBiome
                                                                  && p.ToBody == way.DestinationBody && p.ToBiome == way.DestinationBiome).ToList();
            foreach (var p in gone)
            {
                // each on its own: one that fails stays on its way, the others go back
                try
                {
                    if (Back(p, "sent back: its route closed"))
                        Messenger.DisplayMessage(L("RouteClosed", Title(p), p.From, p.To));
                    else
                        all = false;
                }
                catch (Exception e)
                {
                    all = false;
                    Debug.LogError($"[Homestead] parcels: parcel {p.Id} of the closed route {way.OriginBody}:{way.OriginBiome} -> " +
                                   $"{way.DestinationBody}:{way.DestinationBiome} not sent back — it stays on its way: {e}");
                }
            }
            return all;
        }

        /// <summary>The scenario has (re)loaded: the arrivals are looked at again at once.</summary>
        internal static void Loaded() => _said.Clear();

        static readonly HashSet<string> _said = new HashSet<string>();

        /// <summary>
        /// «Отправить» (7.4, ПК8–ПК11; ИГР-2): place <paramref name="placeId"/> as a parcel to body:biome by the cargo fleet of
        /// the pair — K counted anew, the plan by the row with the parcels on the way; from Kerbin's surface its cargo checked by
        /// KerbinNuclearBan (mandatory: without it no parcel leaves); never down to Kerbin's surface. The place leaves the
        /// warehouse into the parcel. With <paramref name="road"/> — over the roads instead (ТС30, Roads/RoadParcels). The message for the player.
        /// </summary>
        public static string Send(int placeId, string toBody, string toBiome, bool road = false)
        {
            var place = ConstructionScenario.Find(placeId);
            if (place == null) return L("No", "?", L("WhyGone"));
            string title = PartLoader.getPartInfoByName(place.PartName ?? "")?.title ?? place.PartName;
            ParcelPlan plan;
            double k, m;
            Roads.Core.NetPath way = null;
            string why = !road ? SendRefusal(place, toBody, toBiome, out plan, out k, out m, out _)
                : place.Body != toBody || place.Biome == toBiome ? NoneByRoad(out plan, out k, out m) : Roads.RoadParcels.Refusal(place, toBiome, out plan, out way, out k, out m);
            if (why != null) return L("No", title, why.TrimEnd('.'));   // the roads' reasons are sentences of their own
            PlacePieces.Count(place);   // ПК8: the kept K too, as it left
            double now = Planetarium.GetUniversalTime(), day = Fleets.DaySeconds;
            var parcel = new ParcelRecord
            {
                FromBody = place.Body, FromBiome = place.Biome, ToBody = toBody, ToBiome = toBiome, K = k, PieceOf = place.PieceOf ?? "",
                M = m, F = plan.F, DepartUT = now, ArriveUT = now + plan.Days * day, Place = place,
                Road = road, Way = way?.Way ?? new List<Roads.Core.NetStep>(), Km = way?.Km ?? 0,
            };
            if (!ConstructionScenario.Remove(place.Id)) return L("No", title, L("WhyGone"));
            if (!ConstructionScenario.AddParcel(parcel))
            {
                ConstructionScenario.Restore(place);
                return L("No", title, L("WhyGone"));
            }
            Debug.Log($"[Homestead] parcels: parcel {parcel.Id}: place {place.Id} {place.PartName} {parcel.From} -> {parcel.To}, K {k:0.###} t, M {m:0.###} t, " +
                      $"f {plan.F:0.#####} t/d, {plan.Days:0.##} d, arrives at UT {parcel.ArriveUT:0}" + (road ? $", over the roads by {Roads.Core.NetStep.Write(way.Way)}, {way.Km:0.#} km" : ""));
            return L("Sent", WarehouseActions.Named(title, place.Quantity), parcel.From, parcel.To, UI.Core.NumberFormat.Number(plan.Days, 1, Ru),
                     KSPUtil.PrintDate(parcel.ArriveUT, false));
        }

        static string NoneByRoad(out ParcelPlan plan, out double k, out double m)
        {
            plan = null;
            k = m = double.NaN;
            return L("WhySame");
        }

        static bool Ru => KSP.Localization.Localizer.CurrentLanguage != null && KSP.Localization.Localizer.CurrentLanguage.StartsWith("ru");

        /// <summary>Why the place may not go as a parcel to body:biome now (the player's words), or null with its plan.
        /// <paramref name="buildInOrbit"/> — a module of a colony on Kerbin's surface that may not leave it (radioactive) or finds
        /// no container big enough: the window says «build it on a low orbit and send it from there» (П7).</summary>
        internal static string SendRefusal(Place place, string toBody, string toBiome, out ParcelPlan plan, out double k, out double m,
                                           out bool buildInOrbit)
        {
            plan = null;
            k = m = double.NaN;
            buildInOrbit = false;
            if (place.Body == toBody && place.Biome == toBiome) return L("WhySame");
            if (Colonies.Places.IsHomeSurfaceDepot(toBody, toBiome)) return L("WhyToKerbin");
            var reg = Fleets.Registry;
            if (reg == null || reg.FleetRoute(place.Body, place.Biome, toBody, toBiome) == null)
                return L("WhyNoRoute", Node(place.Body, place.Biome), Node(toBody, toBiome));
            // Р37: an advanced module lands at a surface base off Kerbin only with a landing pad — as a parcel too, not only at an unloading. New parcels only:
            // what is on its way or lies in a warehouse stays. The rest of WarehouseRules.Check (weight, science, crew) is the unloading's.
            var site = Unloading.Site(FlightGlobals.GetBodyByName(toBody), toBiome, 0, false);
            if (site.PadLock && !site.HasPad)
            {
                var facts = PlaceReader.Read(place.Part, place.Quantity);
                if (!string.IsNullOrEmpty(facts.Advanced)) return L(facts.AdvancedIsPlace ? "WhyPadPlace" : "WhyPad", facts.Advanced, Node(toBody, toBiome), site.NoPad ?? "");
            }
            bool home = Colonies.Places.IsHomeSurfaceDepot(place.Body, place.Biome);
            if (home)
            {
                // ИГР-2: the whole place, its items at any depth — checked, else it does not leave
                string blocking = Homestead.Ships.NuclearCargo.OfSnapshot(place.Part, place.Quantity, out bool missing, out bool failed);
                if (missing) return L("WhyKnbMissing");
                if (failed) return L("WhyKnbFailed");
                if (blocking != null)
                {
                    buildInOrbit = CampDeploy.IsModule(place.Part);
                    return L("WhyNuclear", blocking.Replace("\n", "; "));
                }
            }
            plan = Plan(place, toBody, toBiome, out k, out m, out string why, OnWay(place.Body, place.Biome, toBody, toBiome));
            if (plan == null)
                return why == NoList ? L("WhyNoList") : why == NoRow ? L("WhyNoRow") : L("WhyNoRoute", Node(place.Body, place.Biome), Node(toBody, toBiome));
            string whose = Whose(place);
            switch (plan.Verdict)
            {
                case ParcelVerdict.Goes: return null;
                case ParcelVerdict.NoFleet: return L("WhyNoFleet");
                case ParcelVerdict.NoRow: return L("WhyNoRow");
                case ParcelVerdict.TooBig: return L("WhyTooBig", T(k), whose);
                case ParcelVerdict.NoContainer:
                    buildInOrbit = home && CampDeploy.IsModule(place.Part);
                    return L("WhyNoContainer", T(k), whose, T(plan.SizeT), T(plan.BiggestT));
                default:
                    return double.IsNaN(plan.FreeUT) ? L("WhyFull") : L("WhyFullTill", KSPUtil.PrintDate(plan.FreeUT, false));
            }
        }

        /// <summary>
        /// П7 (ПК18): the hint «take the heavy module out» for a place that goes to body:biome by <paramref name="whole"/>: its K is
        /// an item of its inventory (as «Вынуть» takes it) whose size of the row is larger than the rest's, and apart — the item,
        /// then the rest as a second parcel with the first on its way — both arrive sooner than the place whole. The hint with the
        /// terms of both ways; null — no gain (a stack, K the root's own, no list of pieces, not sooner).
        /// </summary>
        internal static string SplitHint(Place place, string toBody, string toBiome, ParcelPlan whole)
        {
            if (whole == null || whole.Verdict != ParcelVerdict.Goes || place.Quantity > 1 || PieceList.Table == null) return null;
            var split = PieceRules.Split(PlacePieces.FromNode(place.Part, place.Quantity), PieceList.Table);
            if (split == null) return null;
            var reg = Fleets.Registry;
            var fleet = reg?.FleetRoute(place.Body, place.Biome, toBody, toBiome)?.Fleet;
            if (fleet == null) return null;
            var row = PlacePieces.ContainerRow();
            var ships = Ships(fleet, place.Body, place.Biome);
            double flowsT = FleetFlowsT(reg.GetRoute(place.Body, place.Biome, toBody, toBiome) as Route);
            double massT = PlaceReader.Read(place.Part, place.Quantity).TotalT;
            double itemT = Math.Min(split.ItemT, massT), restT = Math.Max(0, massT - itemT);
            var apart = ParcelMath.Apart(split.ItemK, itemT, split.RestK, restT, row, ships, fleet.Share,
                                         OnWay(place.Body, place.Biome, toBody, toBiome), flowsT, whole.Days);
            if (apart == null) return null;
            return L("SplitHint", Whose(place), T(ParcelMath.SizeOf(split.ItemK, row)), Days(whole.Days), Days(apart[0].Days), Days(apart[1].Days));
        }

        static string Days(double d) => UI.Core.NumberFormat.Number(d, d < 10 ? 1 : 0, Ru);

        /// <summary>A size of the row in the routes window (П7, ПК18): the capacity for pieces of that size and larger at the
        /// intensity, and what takes it each way (the parcels whose K falls in it or larger, the flows on the smallest), t a day.</summary>
        internal sealed class SizeRow
        {
            public double Size, Capacity, TakenOut, TakenBack;
        }

        /// <summary>
        /// П7 (ПК18): the capacity for pieces of the pair's cargo fleet (<paramref name="ab"/> A -> B, <paramref name="ba"/> back,
        /// either may be null) — every size of the row up to the fleet's largest container; <paramref name="outCount"/>,
        /// <paramref name="backCount"/> — the parcels on their way each way. Empty — no fleet, no containers, the row not read.
        /// </summary>
        internal static List<SizeRow> Sizes(Route ab, Route ba, out int outCount, out int backCount)
        {
            outCount = backCount = 0;
            var rows = new List<SizeRow>();
            var any = ab ?? ba;
            if (any == null) return rows;
            string aBody = any == ab ? ab.OriginBody : ba.DestinationBody, aBiome = any == ab ? ab.OriginBiome : ba.DestinationBiome;
            string bBody = any == ab ? ab.DestinationBody : ba.OriginBody, bBiome = any == ab ? ab.DestinationBiome : ba.OriginBiome;
            var fleet = Fleets.Registry?.FleetRoute(aBody, aBiome, bBody, bBiome)?.Fleet;
            if (fleet == null) return rows;
            var row = PlacePieces.ContainerRow();
            var ships = Ships(fleet, aBody, aBiome);
            double biggest = ParcelMath.Biggest(ships);
            var outWay = OnWay(aBody, aBiome, bBody, bBiome);
            var backWay = OnWay(bBody, bBiome, aBody, aBiome);
            outCount = outWay.Count;
            backCount = backWay.Count;
            double outFlows = FleetFlowsT(ab), backFlows = FleetFlowsT(ba);
            foreach (var s in row)
            {
                if (!PieceRules.Fits(s, biggest)) break;
                rows.Add(new SizeRow
                {
                    Size = s,
                    Capacity = ParcelMath.Capacity(s, ships, fleet.Share),
                    TakenOut = ParcelMath.Taken(s, row, outWay, outFlows),
                    TakenBack = ParcelMath.Taken(s, row, backWay, backFlows),
                });
            }
            return rows;
        }

        /// <summary>П7: a parcel's title for the player — the place's part (its stack).</summary>
        internal static string TitleOf(ParcelRecord p) => Title(p);

        internal static string Whose(Place place)
        {
            string part = place.PieceOf;
            if (string.IsNullOrEmpty(part)) return PartLoader.getPartInfoByName(place.PartName ?? "")?.title ?? place.PartName;
            var info = PartLoader.getPartInfoByName(part);
            return info?.title ?? part;
        }

        /// <summary>«Отозвать» (ПК13): the whole place back on the warehouse it left, at once; no experience. The message.</summary>
        public static string Recall(int parcelId)
        {
            var p = ConstructionScenario.Parcel(parcelId);
            if (p == null) return L("Gone");
            return Back(p, "recalled") ? L("Recalled", Title(p), p.From) : L("BackFailed", Title(p));
        }

        static string Title(ParcelRecord p) =>
            WarehouseActions.Named(PartLoader.getPartInfoByName(p.Place?.PartName ?? "")?.title ?? p.Place?.PartName ?? "?", p.Place?.Quantity ?? 1);

        /// <summary>The parcel's place back on the warehouse it left (recall, a route cancelled, a ship gone — ПК10, ПК13).</summary>
        internal static bool Back(ParcelRecord p, string why)
        {
            if (!ConstructionScenario.RemoveParcel(p)) return false;
            p.Place.Body = p.FromBody;
            p.Place.Biome = p.FromBiome;
            ConstructionScenario.Restore(p.Place);
            Debug.Log($"[Homestead] parcels: parcel {p.Id} ({p.Place.PartName}) {why}: place {p.Place.Id} back on {p.From}");
            return true;
        }

        /// <summary>
        /// The parcels whose time has come (ПК12): the whole place on the warehouse it went to, at once — one method, so a save made
        /// before the arrival repeats it honestly. From Kerbin's surface (the space center's warehouse) — experience for what it
        /// holds, by the same count as a launch, once (D-5а: «посчитано», «летал»). Every frame: a handful of parcels.
        /// </summary>
        internal static void Tick()
        {
            var all = ConstructionScenario.AllParcels;
            if (all.Count == 0) return;
            double now = Planetarium.GetUniversalTime();
            foreach (var p in all.Where(x => x.ArriveUT <= now).ToList())
                Arrive(p);
        }

        static void Arrive(ParcelRecord p)
        {
            bool fromHome = !p.Road && Colonies.Places.IsHomeSurfaceDepot(p.FromBody, p.FromBiome);   // over the roads nothing flies
            if (fromHome && Finance.FinanceScenario.Instance == null) return;   // its experience waits for the finance scenario
            var tally = new Homestead.Ships.ShipCopies.PieceTally();
            if (fromHome)
            {
                try
                {
                    Homestead.Ships.ShipCopies.MarkFlown(p.Place.Part, p.Place.Quantity, tally);
                    p.Place.Flown = true;
                }
                catch (Exception e)
                {
                    // what was marked before the failure is in the tally (as a launch keeps it): those copies count now
                    if (_said.Add("mark " + p.Id))
                        Debug.LogError($"[Homestead] parcels: parcel {p.Id} ({p.Place.PartName}) arrived, but its experience was counted only in part: {e}");
                }
            }
            if (!ConstructionScenario.RemoveParcel(p)) return;
            p.Place.Body = p.ToBody;
            p.Place.Biome = p.ToBiome;
            ConstructionScenario.Restore(p.Place);
            Debug.Log($"[Homestead] parcels: parcel {p.Id} ({p.Place.PartName}) arrived: place {p.Place.Id} on {p.To}" +
                      (tally.Pieces.Count > 0 ? $", experience +{tally.Total:0.###} pieces" : ""));
            if (tally.Pieces.Count > 0)
                try
                {
                    Finance.FinanceScenario.Instance.AddPieces(tally.Pieces);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] parcels: the experience of parcel {p.Id} not added: {e}");
                }
            Messenger.DisplayMessage(L("Arrived", Title(p), p.To));
            if (p.Road) Roads.RoadsScenario.Poke();   // the next of the queue
        }

        /// <summary>Test (MCP): «Отправить» place <paramref name="placeId"/> to body:biome.</summary>
        public static string McpSend(int placeId, string toBody, string toBiome) => Send(placeId, toBody, toBiome);

        /// <summary>Test (MCP): the same over the roads.</summary>
        public static string McpSendByRoad(int placeId, string toBody, string toBiome) => Send(placeId, toBody, toBiome, true);

        /// <summary>Test (MCP): «Отозвать» parcel <paramref name="parcelId"/>.</summary>
        public static string McpRecall(int parcelId) => Recall(parcelId);

        /// <summary>Test (MCP): the parcels on their way, one line each.</summary>
        public static string McpParcels()
        {
            var inv = CultureInfo.InvariantCulture;
            double now = Planetarium.GetUniversalTime();
            var all = ConstructionScenario.AllParcels;
            return $"{all.Count} parcels\n" + string.Join("\n", all.Select(p =>
                $"{p.Id} place {p.Place?.Id} {p.Place?.PartName} {p.From} -> {p.To} K {p.K.ToString("0.###", inv)} M {p.M.ToString("0.###", inv)} " +
                $"f {p.F.ToString("0.#####", inv)} arrives in {((p.ArriveUT - now) / Fleets.DaySeconds).ToString("0.##", inv)} d" + (p.Road ? $" over the roads {Roads.Core.NetStep.Write(p.Way)}" : "")).ToArray());
        }

        /// <summary>Test (MCP): the plan of place <paramref name="placeId"/> as a parcel to body:biome — nothing is sent.</summary>
        public static string McpPlan(int placeId, string toBody, string toBiome)
        {
            var place = ConstructionScenario.Find(placeId);
            if (place == null) return "no place " + placeId;
            var p = Plan(place, toBody, toBiome, out double k, out double m, out string why);
            if (p == null) return $"place {placeId} {place.PartName}: no plan — {why}";
            var inv = CultureInfo.InvariantCulture;
            return $"place {placeId} {place.PartName} {place.Body}:{place.Biome} -> {toBody}:{toBiome}: K {k.ToString("0.###", inv)} t, M " +
                   $"{m.ToString("0.###", inv)} t; {p.Verdict}: size {p.SizeT.ToString("0.###", inv)} t, biggest {p.BiggestT.ToString("0.###", inv)} t, " +
                   $"f {p.F.ToString("0.#####", inv)} t/d, leg {p.LegDays.ToString("0.###", inv)} d, T {p.Days.ToString("0.###", inv)} d" +
                   (double.IsNaN(p.FreeUT) ? "" : $", free at UT {p.FreeUT.ToString("0", inv)}");
        }
    }
}
