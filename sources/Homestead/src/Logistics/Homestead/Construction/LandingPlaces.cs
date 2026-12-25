using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>A landing place of a base as the list «Куда сесть» shows it.</summary>
    internal sealed class PlaceRow
    {
        /// <summary>One of the two.</summary>
        public Pad Pad;
        public PadMark Mark;
        public string Name;
        /// <summary>The same without what it is made of.</summary>
        public string Short => Pad != null ? PassengersScenario.NameOf(Pad) : Name;
        /// <summary>«свободна», «занята: …», «твердеет …»; <see cref="Why"/> — a longer word under it; Bad — nobody should land there.</summary>
        public string State, Why;
        public bool Bad;
        /// <summary>The vessel in its square; null — free.</summary>
        public BasePlan.PlanVessel On;
        /// <summary>To the people nearest to it, m; NaN — the node has no plan.</summary>
        public double PeopleM = double.NaN;
        public bool Yard;
        public AimPlace Aim;

        public double Lat => Pad?.Latitude ?? Mark.Latitude;
        public double Lon => Pad?.Longitude ?? Mark.Longitude;
    }

    /// <summary>A base (or a place of view with no depot) of the body and its landing places.</summary>
    internal sealed class BasePlaces
    {
        public string Body, Biome;
        /// <summary>Null — the bases with coordinates are off: a node with pads, no plan.</summary>
        public BaseSite Site;
        public bool Depot;
        /// <summary>The active vessel is in its circle, on the ground.</summary>
        public bool Here;
        /// <summary>A brigade is connected to it.</summary>
        public bool Brigade;
        /// <summary>Who stands in the middle of the yard (of the circle).</summary>
        public string InYard;
        public List<PlaceRow> Rows = new List<PlaceRow>();
    }

    /// <summary>
    /// Where to land at the bases of a body (todo/pad-tz.md З6, З7; rules_pad.txt ПЛ14, ПЛ16, ПЛ17): the pads and the marks, free or taken, the target of
    /// MechJeb on one of them or on the best of a base, the marks set and taken off. The window — ColonyUI/SitesTab.
    /// </summary>
    internal static class LandingPlaces
    {
        static string P(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Pad_" + key, args);

        /// <summary>The bases and the places of view of the body with their landing places, the nearest to the vessel first; the bases with coordinates off
        /// — the nodes that have pads.</summary>
        internal static List<BasePlaces> Of(CelestialBody b, Vessel active)
        {
            var list = new List<BasePlaces>();
            var reg = Routes.Fleets.Registry;
            if (BasesOptions.IsOn)
                foreach (var site in BasesScenario.Catalog.Bases.Where(s => s.Body == b.name))
                {
                    BaseZones.Places(site, out var people, out _);
                    var o = new BasePlaces
                    {
                        Body = b.name, Biome = site.Name, Site = site, Depot = reg?.HasEstablishedDepot(b.name, site.Name) == true, Brigade = Jobs.BrigadeAt(b.name, site.Name),
                        Here = active != null && active.LandedOrSplashed && BaseGeometry.SurfaceDistance(active.latitude, active.longitude, site.Latitude, site.Longitude, b.Radius) <= site.Radius,
                    };
                    var vessels = BasePlan.VesselsOn(b, site);
                    o.InYard = vessels.Where(v => v.Takes(b, site.Latitude, site.Longitude)).Select(v => v.Name).FirstOrDefault();
                    Rows(o, b, vessels, people);
                    list.Add(o);
                }
            else
                foreach (string biome in PassengersScenario.AllPads.Where(p => p.Body == b.name).Select(p => p.Biome).Distinct())
                {
                    var o = new BasePlaces { Body = b.name, Biome = biome, Depot = reg?.HasEstablishedDepot(b.name, biome) == true };
                    Rows(o, b, null, null);
                    list.Add(o);
                }
            if (active == null) return list;
            double Far(BasePlaces o) => o.Site == null ? 0 : BaseGeometry.SurfaceDistance(active.latitude, active.longitude, o.Site.Latitude, o.Site.Longitude, b.Radius);
            return list.OrderBy(Far).ToList();
        }

        static void Rows(BasePlaces o, CelestialBody b, List<BasePlan.PlanVessel> vessels, List<(double E, double N)> people)
        {
            double now = Planetarium.GetUniversalTime();
            void Add(PlaceRow r)
            {
                // no plan: the vessels round the very place
                var near = vessels ?? BasePlan.VesselsOn(b, new BaseSite { Body = b.name, Name = "", Latitude = r.Lat, Longitude = r.Lon, Radius = 50 });
                r.On = near.FirstOrDefault(v => v.Takes(b, r.Lat, r.Lon));
                if (o.Site != null)
                {
                    var at = PlanGrid.Local(o.Site.Latitude, o.Site.Longitude, r.Lat, r.Lon, b.Radius);
                    (r.Aim.East, r.Aim.North) = at;
                    r.PeopleM = PadPlaces.PeopleM(at, people);
                    r.Yard = r.PeopleM >= PadPlaces.EdgeM(at, 0, 0) - 1e-6;
                }
                r.Aim.Taken = r.On != null;
                r.Aim.IsPad = r.Pad != null;
                r.Aim.Fit = !r.Bad;
                r.State = r.State ?? (r.On != null ? P(r.Pad != null ? "ListTaken" : "ListMarkTaken", r.On.Name) : P(r.Pad != null ? "ListFree" : "ListMarkFree"));
                o.Rows.Add(r);
            }
            foreach (var p in PassengersScenario.PadsOf(o.Body, o.Biome))
            {
                var r = new PlaceRow { Pad = p, Name = P(p.Kind == PadKind.Concrete ? "ListConcrete" : "ListKit", PassengersScenario.NameOf(p)) };
                switch (SitePads.WhyNot(p, out string who))
                {
                    case SitePads.NotHard.Steep:
                        (r.State, r.Why, r.Bad) = (P("ListNotHard"), P("ListSteep"), true);
                        break;
                    case SitePads.NotHard.Occupied:
                        (r.State, r.Why, r.Bad) = (P("ListNotHard"), P("ListOnGround", who), true);
                        break;
                    case SitePads.NotHard.Failed:
                        (r.State, r.Why, r.Bad) = (P("ListNotHard"), P("ListFailed"), true);
                        break;
                    default:
                        if (p.Kind == PadKind.Concrete && p.CuredUT > now)
                            // hard to the touch, but not ready (ПЛ13): the target passes it by
                            (r.State, r.Bad) = (P("ListSetting", Jobs.Days(Math.Ceiling((p.CuredUT - now) / KSPUtil.dateTimeFormatter.Day))), true);
                        else if (!p.Ready(now))
                            (r.State, r.Why, r.Bad) = (P("ListNotChecked"), P("ListNotCheckedWhy"), true);
                        break;
                }
                Add(r);
            }
            // a mark is a place of a base with coordinates
            foreach (var m in o.Site == null ? new List<PadMark>() : PassengersScenario.MarksOf(o.Body, o.Biome)) Add(new PlaceRow { Mark = m, Name = PassengersScenario.NameOf(m) });
        }

        // ------------------------------------------------------------------ the target

        /// <summary>«Цель посадки» of a place of the list: the answer for the player.</summary>
        internal static string AimAt(Vessel v, BasePlaces o, PlaceRow r)
        {
            string what = P(r.On != null ? "AimTaken" : "AimPlace", r.Short, o.Biome, r.On?.Name ?? "");
            if (r.Bad) what += " " + P("AimBad", r.Why ?? r.State + ".");
            return Set(v, o, r.Lat, r.Lon, what + MarkNote(o, r));
        }

        /// <summary>ПЛ18: with «прямо на площадку» a mark does not count for the terminal.</summary>
        static string MarkNote(BasePlaces o, PlaceRow r) =>
            r?.Mark != null && PassengerOptions.OnPadOnly && PassengersScenario.HasTerminal(o.Body, o.Biome) ? " " + P("AimMarkNote") : "";

        /// <summary>
        /// ПЛ17: «Цель посадки» of a base — its nearest to the depot free pad, then such a mark, then the middle of the yard (of a place of view — of its
        /// circle), and with somebody there a free place near: by rays when the ground is drawn, else the most level of the near ones by the
        /// formula of the ground. The answer says what it is and why.
        /// </summary>
        internal static string Aim(Vessel v, CelestialBody b, BasePlaces o)
        {
            var kind = PadPlaces.Aim(o.Rows.Select(r => r.Aim).ToList(), o.InYard != null, out int at);
            var full = o.Rows.Where(r => r.On != null).Select(r => P("AimWho", r.Short, r.On.Name)).ToList();
            string others = full.Count == 0 ? "" : " " + string.Join("; ", full.ToArray()) + ".";
            if (kind == Core.AimAt.Pad || kind == Core.AimAt.Mark) return Set(v, o, o.Rows[at].Lat, o.Rows[at].Lon, P("AimPlace", o.Rows[at].Short, o.Biome, "") + MarkNote(o, o.Rows[at]) + others);
            if (o.Site == null) return P("AimNone", o.Biome) + others;
            if (kind == Core.AimAt.Yard) return Set(v, o, o.Site.Latitude, o.Site.Longitude, P(o.Depot ? "AimYard" : "AimMiddle", o.Biome) + others);
            others += " " + P(o.Depot ? "AimInYard" : "AimInMiddle", o.InYard) + ".";
            var spare = PadFinder.Of(o.Body, o.Biome)?.Spare(o.Depot, out bool formula) is PadSpot s ? (s, formula) : ((PadSpot, bool)?)null;
            if (spare == null) return P("AimNoSpare", o.Biome) + others;
            string way = PadTexts.Way((0, 0), spare.Value.Item1.At);
            return Set(v, o, spare.Value.Item1.Lat, spare.Value.Item1.Lon, P(o.Depot ? "AimSpare" : "AimSpareView", o.Biome, way) + (spare.Value.Item2 ? " " + P("AimFormula") : "") + others);
        }

        static string Set(Vessel v, BasePlaces o, double lat, double lon, string what) => PadTarget.Set(v, o.Body, o.Biome, lat, lon, what);

        // ------------------------------------------------------------------ the marks

        /// <summary>«Отметить здесь»: a mark under the vessel, on any ground (ПЛ1). The answer: the drop and what will lie there.</summary>
        internal static string MarkHere(Vessel v)
        {
            var b = v?.mainBody;
            var site = b == null || !BasesOptions.IsOn ? null : BasesScenario.Catalog.FindAt(b.name, v.latitude, v.longitude, b.Radius);
            if (site == null || !v.LandedOrSplashed) return P("MarkNotHere");
            return Mark(b, site.Name, v.latitude, v.longitude, v.id);
        }

        /// <summary>A mark at a place of the base. The answer for the player.</summary>
        internal static string Mark(CelestialBody b, string biome, double lat, double lon, Guid? except)
        {
            var finder = PadFinder.Of(b.name, biome, except);
            if (finder == null) return Localizer.Format("#LOC_Homestead_Plan_NoPlan", $"{b.name}:{biome}");
            string refusal = finder.MarkRefusal(lat, lon);
            if (refusal != null) return P("MarkNo", refusal);
            var m = new PadMark { Body = b.name, Biome = biome, Latitude = lat, Longitude = lon };
            if (!PassengersScenario.AddMark(m)) return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            var n = CampSites.Pads;
            var shape = PadGround.Shape(b, lat, lon, PadKind.Kit, n);
            Debug.Log($"[Homestead] pads: mark {m.Id} set at {b.name}:{biome} ({lat:F6}, {lon:F6}), drop {shape.DropM:0.00} m");
            string lies = shape.Fault == PadFault.Unread ? P("MarkUnread")
                : shape.FaultOf(n.KitDropM) == PadFault.None ? P("MarkBoth", PadTexts.Num(shape.DropM))
                : shape.FaultOf(n.ConcreteDropM) == PadFault.None ? P("MarkConcrete", PadTexts.Num(shape.DropM))
                : P("MarkNone", PadTexts.Fault(shape.FaultOf(n.ConcreteDropM), shape, n.ConcreteDropM));
            return P("MarkSet", PassengersScenario.NameOf(m), biome) + " " + lies;
        }

        internal static string Unmark(PadMark m)
        {
            string name = PassengersScenario.NameOf(m);
            if (!PassengersScenario.RemoveMark(m)) return P("MarkGone");
            Debug.Log($"[Homestead] pads: mark {m.Id} of {m.Body}:{m.Biome} taken off");
            return P("MarkOff", name, m.Biome);
        }

        /// <summary>«Предложить место»: up to <paramref name="count"/> places for marks (ПЛ14) — the first the nearest to the depot, the next nearest to those
        /// there are; <paramref name="why"/> — none, and why.</summary>
        internal static List<PadSpot> Propose(string body, string biome, int count, out string why)
        {
            why = null;
            var list = new List<PadSpot>();
            var finder = PadFinder.Of(body, biome);
            if (finder == null)
            {
                why = Localizer.Format("#LOC_Homestead_Plan_NoPlan", $"{body}:{biome}");
                return list;
            }
            var places = finder.Places();
            while (list.Count < count)
            {
                var spot = finder.Find(null, places, PadKind.Kit, CampSites.Pads.ConcreteDropM) ?? finder.MostLevel(places);
                if (spot == null || double.IsNaN(spot.DropM)) break;
                list.Add(spot);
                places.Add(spot.At);
            }
            if (list.Count == 0) why = PadTexts.NoPlace(finder, CampSites.Pads);
            return list;
        }
    }
}
