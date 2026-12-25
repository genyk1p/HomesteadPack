using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction;
using Homestead.UI;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Площадки» of the colonies window in flight. Above — «Куда сесть» (todo/pad-tz.md З6; rules_pad.txt ПЛ17): the bases and the places of
    /// view of the active vessel's body, their landing pads and marks, free or taken, «Цель посадки» of each, and at the base the vessel stands at — the
    /// marks set, places offered, a pad of concrete ordered (Construction/LandingPlaces). It is there whatever the switches; with the bases with
    /// coordinates off — the pads alone. Below — «Ровные места для новой базы» (the old window's Bases.SitesTab; roadmap item 3): the biomes of the
    /// body with their SCANsat coverage (enough or not for a base), a biome picked, «Искать» — its flattest sites: where,
    /// how wide the flat ground, the slope, the height, the radiation (class and the regolith a building needs; И3, 8.5: a site in
    /// the zone of a neighbour's reactor says so) — and «Цель» giving MechJeb the landing target, or the base it overlaps (Ember).
    /// The search runs on the click (a second or two); a new body clears it. The answer of the last button is the Wheat line.
    /// </summary>
    public class SitesTab : ColonyTab
    {
        // a site's row must fit the window's 720 (inside 690 with the paddings): a wider row widens every row and the window clips them
        const float BiomeWidth = 250, NumWidth = 24, CoordsWidth = 116, FlatWidth = 96, SlopeWidth = 56, AltWidth = 70, RadWidth = 140,
            TargetWidth = 100;
        /// <summary>The columns of «Куда сесть»: the place, how far the people are, «Отнести» or «Снять».</summary>
        const float PlaceWidth = 150, PeopleWidth = 165, ActWidth = 84;
        /// <summary>So many places are offered for marks.</summary>
        const int Offered = 3;

        static string Metres(double m) => UI.Core.NumberFormat.Whole(m, ColonyWindow.Ru) + (ColonyWindow.Ru ? " м" : " m");

        /// <summary>A biome's name without the gender mark of the Russian localisation («полюса^pm»).</summary>
        static string BiomeTitle(CelestialBody body, string biome) => ScienceUtil.GetBiomedisplayName(body, biome).LocalizeRemoveGender();

        TextMeshProUGUI head, message, none, home;
        RectTransform content, places;
        string bodyName, biome, signature, placesSignature;
        List<BasePlaces> bases = new List<BasePlaces>();
        /// <summary>The places offered for marks at a base (its name).</summary>
        List<PadSpot> offers;
        string offersAt;
        List<string> biomes;
        readonly Dictionary<string, string> coverage = new Dictionary<string, string>();
        List<SiteCandidate> sites;
        readonly List<string> radiation = new List<string>();
        readonly List<string> state = new List<string>();

        public override string Id => "sites";
        public override string Name => Loc.T("#LOC_Homestead_Sites_Tab");

        public override void Build(Transform body)
        {
            var t = Section(body);
            HsUi.Text(t, Pad("ListHead"), HsStyle.SizeHeader, HsStyle.Birch, true);
            message = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Wheat);
            HsUi.Show(message, false);
            home = HsUi.Text(t, Pad("ListHome"), HsStyle.SizeLabel, HsStyle.Lichen);
            places = (RectTransform)HsUi.Vertical(t, "places", 0).transform;
            HsUi.Layout(places, -1, -1, 1);
            HsUi.Gap(t, HsStyle.SectionGap);
            HsUi.Text(t, Pad("ListSites"), HsStyle.SizeHeader, HsStyle.Birch, true);
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            head = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            content = (RectTransform)HsUi.Vertical(t, "sites", 0).transform;
            HsUi.Layout(content, -1, -1, 1);
        }

        static string Pad(string key, params object[] args) => KSP.Localization.Localizer.Format("#LOC_Homestead_Pad_" + key, args);

        void Say(string text)
        {
            HsUi.Set(message, text ?? "");
            HsUi.Show(message, !string.IsNullOrEmpty(text));
        }

        public override bool Refresh()
        {
            state.Clear();
            var vessel = FlightGlobals.ActiveVessel;
            var body = vessel?.mainBody;
            bool off = body == null || !BasesOptions.IsOn;
            bool changed = RefreshPlaces(vessel, body);
            if (none.gameObject.activeSelf != off)
            {
                HsUi.Show(none, off);
                HsUi.Show(head, !off);
                HsUi.Show(content, !off);
                changed = true;
            }
            if (off)
            {
                HsUi.Set(none, Loc.T(BasesOptions.IsOn ? "#LOC_Homestead_Sites_NoVessel" : "#LOC_Homestead_Sites_Off"));
                state.Add("none: " + none.text);
                return changed;
            }
            if (bodyName != body.name)
            {
                // the name only after its biomes are read: a failure here is tried again, not left over the last body's biomes
                biomes = ScanGate.Biomes(body);
                bodyName = body.name;
                coverage.Clear();
                biome = null;
                sites = null;
                radiation.Clear();
            }
            HsUi.Set(head, Loc.T("#LOC_Homestead_Sites_Header", body.displayName.LocalizeRemoveGender(),
                BasesOptions.MaxSlope.ToString("0"), UI.Core.NumberFormat.Whole(BasesOptions.Radius, ColonyWindow.Ru)));
            state.Add("head: " + head.text);
            if (message.gameObject.activeSelf) state.Add("message: " + message.text);
            // the bases of the body in it too: a base founded or taken away while the tab is open changes what a site overlaps
            string sig = bodyName + "|" + biome + "|" + (sites == null ? "-" : sites.Count.ToString()) + "|" + BasesScenario.Catalog.Bases.Count + "|" + BasesScenario.Catalog.Fields.Count;
            if (sig != signature)
            {
                signature = null;
                Rebuild(vessel, body);
                signature = sig;
                changed = true;
            }
            if (sites != null)
                for (int i = 0; i < sites.Count; i++)
                    state.Add($"site {i + 1}: {sites[i].Latitude:F3},{sites[i].Longitude:F3} r{sites[i].FlatRadius:F0} alt{sites[i].Altitude:F0}: " +
                              (i < radiation.Count ? radiation[i] : "?"));
            return changed;
        }

        // ------------------------------------------------------------------ «Куда сесть»

        string placesBody;

        bool RefreshPlaces(Vessel vessel, CelestialBody body)
        {
            if (placesBody != body?.name)
            {
                placesBody = body?.name;
                offers = null;
                Say(null);
            }
            bases = body == null ? new List<BasePlaces>() : LandingPlaces.Of(body, vessel);
            if (offers != null && !bases.Any(b => b.Here && b.Biome == offersAt)) offers = null;
            bool atHome = body != null && body.isHomeWorld;
            if (home.gameObject.activeSelf != atHome) HsUi.Show(home, atHome);
            // all that is written in the rows: the window is made anew only when something of it changes
            var text = new System.Text.StringBuilder(placesBody);
            foreach (var b in bases)
            {
                text.Append('\n').Append(b.Biome).Append(b.Depot).Append(b.Here).Append(b.Brigade).Append(b.InYard);
                // the reasons of the grey buttons too
                if (b.Here && b.Depot) text.Append(Jobs.PadRefusal(b.Body, b.Biome));
                foreach (var r in b.Rows)
                {
                    text.Append('|').Append(r.Pad?.Id ?? r.Mark.Id).Append(r.Name).Append(r.State).Append(r.Why).Append(Math.Floor(r.PeopleM)).Append(r.On?.Id);
                    if (r.On != null && b.Brigade) text.Append(Jobs.CarryRefusal(b.Body, b.Biome, r.On, out _));
                    state.Add($"place {b.Biome}: {r.Name}: {r.State}{(r.Why == null ? "" : " (" + r.Why + ")")}, {(double.IsNaN(r.PeopleM) ? "" : People(r))}{(r.On == null ? "" : ", on it «" + r.On.Name + "»")}");
                }
            }
            if (offers != null) text.Append('\n').Append(string.Join(";", offers.Select(o => o.Cell.ToString()).ToArray()));
            string sig = text.ToString();
            if (sig == placesSignature) return false;
            placesSignature = null;
            RebuildPlaces(vessel, body);
            placesSignature = sig;
            return true;
        }

        static string People(PlaceRow r) => PadTexts.People(new PadSpot { PeopleM = r.PeopleM, Yard = r.Yard });

        static void Clear(RectTransform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var child = t.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }

        void RebuildPlaces(Vessel vessel, CelestialBody body)
        {
            Clear(places);
            if (body == null) return;
            var t = places.transform;
            if (bases.Count == 0)
            {
                HsUi.Text(t, Pad(BasesOptions.IsOn ? "ListNone" : "ListNoPads"), HsStyle.SizeLabel, HsStyle.Lichen);
                return;
            }
            foreach (var b in bases)
            {
                var of = b;
                HsUi.Gap(t, HsStyle.Step * 2);
                var row = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
                string name = Solar.SolarFields.TitleOf(b.Body, b.Biome);
                row.Label(b.Site == null ? name : Pad(b.Depot ? "ListBase" : "ListView", name, UI.Core.NumberFormat.Whole(b.Site.Radius, ColonyWindow.Ru)), -1, HsStyle.SizeTable, HsStyle.Birch, true);
                HsButton.Create(row.T, Loc.T("#LOC_Homestead_Sites_Target"), () => Say(Aimed(of, null)), true, TargetWidth).SetTip(Pad("AimTip"));
                bool stripe = true;
                foreach (var r in b.Rows)
                {
                    PlaceLine(t, of, r, stripe);
                    stripe = !stripe;
                }
                if (b.Rows.Count == 0) HsUi.Text(Indent(t), Pad("ListNoPlaces"), HsStyle.SizeLabel, HsStyle.Lichen);
                if (b.Here) HereRow(t, of);
            }
        }

        /// <summary>A line of its own under a row, in from the edge.</summary>
        static Transform Indent(Transform t)
        {
            var box = HsUi.Vertical(t, "under", 0, new RectOffset(HsStyle.Step * 4, 0, 0, 0));
            HsUi.Layout(box, -1, -1, 1);
            return box.transform;
        }

        void PlaceLine(Transform t, BasePlaces b, PlaceRow r, bool stripe)
        {
            var row = new HsRow(t, stripe, HsStyle.ButtonHeight).FlushRight();
            row.Label("", HsStyle.Step);
            row.Label(r.Name, PlaceWidth);
            row.Label(r.State, -1, HsStyle.SizeLabel, r.Bad ? HsStyle.Ember : HsStyle.Birch);
            if (!double.IsNaN(r.PeopleM))
            {
                var far = row.Number(PeopleWidth, HsStyle.SizeLabel, r.PeopleM < (CampSites.Pads?.AdviceM ?? 0) ? HsStyle.Ember : HsStyle.Lichen);
                far.text = People(r);
            }
            // ПЛ16: a vessel nobody is aboard is carried off by the brigade of the base
            if (r.On != null && b.Brigade)
            {
                var on = r.On;
                string why = Jobs.CarryRefusal(b.Body, b.Biome, on, out _);
                var carry = HsButton.Create(row.T, Loc.T("#LOC_Homestead_Carry_Button"), () => Say(string.Join(" ", Jobs.Carry(b.Body, b.Biome, on.Id, 0).ToArray())), false, ActWidth);
                carry.SetEnabled(why == null, why);
                carry.SetTip(KSP.Localization.Localizer.Format("#LOC_Homestead_Carry_ButtonTip", on.Name));
            }
            if (r.Mark != null) HsButton.Create(row.T, Pad("MarkRemove"), () => Say(LandingPlaces.Unmark(r.Mark)), false, ActWidth);
            HsButton.Create(row.T, Loc.T("#LOC_Homestead_Sites_Target"), () => Say(Aimed(b, r)), false, TargetWidth);
            if (r.Why != null) HsUi.Text(Indent(t), r.Why, HsStyle.SizeLabel, HsStyle.Ember);
        }

        /// <summary>The base the vessel stands at: a mark here, places offered, a pad of concrete.</summary>
        void HereRow(Transform t, BasePlaces b)
        {
            HsUi.Gap(t, HsStyle.Step);
            var row = HsUi.Horizontal(t, "here", HsStyle.Step, new RectOffset(HsStyle.Step * 4, 0, 0, 0));
            HsButton.Create(row.transform, Pad("MarkHere"), () => Say(LandingPlaces.MarkHere(FlightGlobals.ActiveVessel))).SetTip(Pad("MarkHereTip"));
            HsButton.Create(row.transform, Pad("Propose"), () => Say(Propose(b))).SetTip(Pad("ProposeTip"));
            if (b.Depot && !(FlightGlobals.ActiveVessel?.mainBody.isHomeWorld ?? true))
            {
                string why = Jobs.PadRefusal(b.Body, b.Biome);
                var build = HsButton.Create(row.transform, Pad("OrderOpen"), () => Say(BasePlanWindow.OrderPad(b.Body, b.Biome)));
                build.SetEnabled(why == null, why);
            }
            if (offers == null || offersAt != b.Biome) return;
            HsUi.Gap(t, HsStyle.Step);
            for (int i = 0; i < offers.Count; i++)
            {
                var o = offers[i];
                var line = new HsRow(t, i % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                line.Label("", HsStyle.Step);
                line.Label(Pad("Offer", i + 1, PadTexts.Way((0, 0), o.At), PadTexts.Num(o.DropM), PadTexts.People(o)), -1, HsStyle.SizeLabel);
                HsButton.Create(line.T, Pad("MarkSetHere"), () =>
                {
                    int marks = Passengers.PassengersScenario.AllMarks.Count;
                    Say(LandingPlaces.Mark(FlightGlobals.GetBodyByName(b.Body), b.Biome, o.Lat, o.Lon, null));
                    if (Passengers.PassengersScenario.AllMarks.Count == marks) return;
                    offers?.Remove(o);
                    if (offers?.Count == 0) offers = null;
                }, false, TargetWidth);
            }
        }

        string Propose(BasePlaces b)
        {
            offers = LandingPlaces.Propose(b.Body, b.Biome, Offered, out string why);
            offersAt = b.Biome;
            if (offers.Count == 0) offers = null;
            return why;
        }

        /// <summary>«Цель посадки» of a place, or of the base (null): the vessel of the click, not of the rebuild.</summary>
        string Aimed(BasePlaces b, PlaceRow r)
        {
            var vessel = FlightGlobals.ActiveVessel;
            if (vessel == null || vessel.mainBody == null || vessel.mainBody.name != b.Body) return Loc.T("#LOC_Homestead_Sites_NoVessel");
            // as things are now, not half a second ago
            var now = LandingPlaces.Of(vessel.mainBody, vessel).FirstOrDefault(x => x.Biome == b.Biome);
            if (now == null) return Loc.T("#LOC_Homestead_Sites_NoVessel");
            if (r == null) return LandingPlaces.Aim(vessel, vessel.mainBody, now);
            var place = now.Rows.FirstOrDefault(x => x.Pad == r.Pad && x.Mark == r.Mark);
            return place == null ? Pad("MarkGone") : LandingPlaces.AimAt(vessel, now, place);
        }

        // ------------------------------------------------------------------ level places for a new base

        void Rebuild(Vessel vessel, CelestialBody body)
        {
            Clear(content);
            var t = content.transform;
            HsUi.Gap(t, HsStyle.GroupGap);
            new HsRow(t, false).Label(Loc.T("#LOC_Homestead_Sites_Biomes"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            int n = 0;
            foreach (var b in biomes)
            {
                string id = b;
                var row = new HsRow(t, n++ % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                // the biome picked is the main (Wheat) button
                HsButton.Create(row.T, BiomeTitle(body, b), () => Pick(id), b == biome, BiomeWidth);
                row.Label(Coverage(body, b), -1, HsStyle.SizeLabel, HsStyle.Birch);
            }
            if (biome == null) return;

            HsUi.Gap(t, HsStyle.GroupGap);
            var search = new HsRow(t, false, HsStyle.ButtonHeight);
            HsButton.Create(search.T, Loc.T("#LOC_Homestead_Sites_Search", BiomeTitle(body, biome)), () => Search(body), true, 300);
            search.Label("", -1);
            if (sites == null || sites.Count == 0) return;

            HsUi.Gap(t, HsStyle.Step * 2);
            var cols = new HsRow(t, false).FlushRight();
            cols.Label("#", NumWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            cols.Label(Loc.T("#LOC_Homestead_Sites_Coords"), CoordsWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            cols.Number(FlatWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Loc.T("#LOC_Homestead_Sites_Flat");
            cols.Number(SlopeWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Loc.T("#LOC_Homestead_Sites_Slope");
            cols.Number(AltWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Loc.T("#LOC_Homestead_Sites_Altitude");
            cols.Label(Loc.T("#LOC_Homestead_Sites_Radiation"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            for (int i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                int number = i + 1;
                var radius = Math.Max(BasesOptions.MinRadius, Math.Min(BasesOptions.Radius, site.FlatRadius));
                var overlap = BasesScenario.Catalog.Overlapping(body.name, site.Latitude, site.Longitude, radius, body.Radius);
                var row = new HsRow(t, i % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                row.Label(number.ToString(), NumWidth);
                row.Label($"{site.Latitude:F3}, {site.Longitude:F3}", CoordsWidth);
                row.Number(FlatWidth).text = Metres(site.FlatRadius);
                row.Number(SlopeWidth).text = UI.Core.NumberFormat.Number(site.Slope, 1, ColonyWindow.Ru) + "°";
                row.Number(AltWidth).text = Metres(site.Altitude);
                row.Label(i < radiation.Count ? radiation[i] : "", -1, HsStyle.SizeLabel);
                if (overlap != null)
                {
                    // the base it overlaps, Ember, on a wrapped line of its own under the row (a long name must not be cut)
                    var why = HsUi.Vertical(t, "overlap", 0, new RectOffset((int)(NumWidth + HsStyle.ColGap + HsStyle.Step), 0, 0, 0));
                    HsUi.Layout(why, -1, -1, 1);
                    HsUi.Text(why.transform, Loc.T("#LOC_Homestead_Sites_Overlaps", Solar.SolarFields.TitleOf(body.name, overlap.Name)),
                        HsStyle.SizeLabel, HsStyle.Ember);
                }
                else
                    // the vessel of the click, not of the rebuild: after a switch or an undocking the target goes to the active one
                    HsButton.Create(row.T, Loc.T("#LOC_Homestead_Sites_Target"), () => Say(Target(number, site)), false, TargetWidth);
            }
        }

        /// <summary>«Цель посадки»: the site as MechJeb's landing target of the active vessel (on this body); the answer for the
        /// Wheat line.</summary>
        string Target(int number, SiteCandidate site)
        {
            var vessel = FlightGlobals.ActiveVessel;
            if (vessel == null || vessel.mainBody == null || vessel.mainBody.name != bodyName) return Loc.T("#LOC_Homestead_Sites_NoVessel");
            return MechJebBridge.SetLandingTarget(vessel, vessel.mainBody, site.Latitude, site.Longitude)
                ?? Loc.T("#LOC_Homestead_Sites_TargetSet", number, site.Latitude.ToString("F3"), site.Longitude.ToString("F3"));
        }

        void Pick(string b)
        {
            biome = b;
            sites = null;
            radiation.Clear();
            Say(null);
            signature = null;
        }

        string Coverage(CelestialBody body, string b)
        {
            if (!coverage.TryGetValue(b, out var text))
            {
                ScanGate.Coverage(body, b, 0, 0, out var altimetry, out var biomesCov);
                var threshold = BasesOptions.ScanThreshold;
                var ok = !ScanGate.Needed(body) || (altimetry >= threshold && biomesCov >= threshold);
                text = Loc.T(ok ? "#LOC_Homestead_Sites_ScanOk" : "#LOC_Homestead_Sites_ScanLow", ScanGate.Percent(altimetry), ScanGate.Percent(biomesCov));
                coverage[b] = text;
            }
            return text;
        }

        /// <summary>The flat sites of the biome picked and the radiation of each (И3: «класс и засыпка до закладки»); the old tab's Search.</summary>
        void Search(CelestialBody body)
        {
            if (biome == null) return;
            signature = null;
            try
            {
                var started = Time.realtimeSinceStartup;
                // only places with some flat ground around them: a point on a slope is no base site
                sites = FlatSites.Find(ScanGate.Cells(body, biome), Terrain.Height(body), Terrain.Usable(body, biome),
                    body.Radius, BasesOptions.MaxSlope, BasesOptions.Radius);
                sites.RemoveAll(site => site.FlatRadius < FlatSites.Rings[0]);
                Debug.Log($"[Homestead] bases: {sites.Count} sites in {body.name}:{biome}, {Time.realtimeSinceStartup - started:F1} s");
                Say(sites.Count > 0 ? null : Loc.T("#LOC_Homestead_Sites_NoneFound"));
            }
            catch (Exception e)
            {
                // a failed search is not «no flat places»: the player must not give the biome up
                Debug.LogError("[Homestead] bases: site search failed: " + e);
                Say(ColonyWindow.L("SearchFailed"));
                sites = new List<SiteCandidate>();
                radiation.Clear();
                return;
            }
            // the sites stay found if their radiation fails: its line says so on each (its own failure is in KSP.log)
            radiation.Clear();
            var at = Time.realtimeSinceStartup;
            Exception first = null;
            int failed = 0;
            foreach (var site in sites)
            {
                string text;
                try
                {
                    // 8.5 (РД8): no base in the zone of a neighbour's reactor
                    text = Construction.BaseZones.FoundingRefusal(body, site.Latitude, site.Longitude, BasesOptions.Radius) != null
                        ? Loc.T("#LOC_Homestead_Zone_Site") : Radiation(body, site);
                }
                catch (Exception e)
                {
                    first = first ?? e;
                    failed++;
                    text = Loc.T("#LOC_Homestead_Rad_Failed");
                }
                radiation.Add(text);
            }
            // one line a search, not one a site: the same error would come 10-20 times
            if (first != null)
                Debug.LogError($"[Homestead] bases: radiation of {failed} of {sites.Count} sites not shown, the first: {first}");
            Debug.Log($"[Homestead] bases: radiation of {sites.Count} sites, {Time.realtimeSinceStartup - at:F1} s");
        }

        /// <summary>«открытое: засыпка 0,29 м» — the class of the site and the regolith on a building (РД2, РД3, РД5); «нет данных»
        /// without Kerbalism's radiation; «ошибка, см. KSP.log» when the count failed (never «quiet» by a failure).</summary>
        static string Radiation(CelestialBody body, SiteCandidate site)
        {
            var r = Homestead.Radiation.RadiationSites.ForSurface(body, site.Latitude, site.Longitude, site.Altitude,
                Homestead.Radiation.RadiationSites.PreviewSamples);
            if (r == null) return Loc.T("#LOC_Homestead_Rad_Failed");
            if (!r.Ok) return Loc.T("#LOC_Homestead_Rad_None");
            if (r.Class == Homestead.Radiation.Core.RadClass.Quiet) return Loc.T("#LOC_Homestead_Rad_Quiet");
            Homestead.Radiation.Core.SiteLevel.BermTons(r.SigmaRegolith, 1.5, false, out double metres);
            string m = UI.Core.NumberFormat.Number(metres, 2, ColonyWindow.Ru);
            return Loc.T(r.Class == Homestead.Radiation.Core.RadClass.Belt ? "#LOC_Homestead_Rad_Belt" : "#LOC_Homestead_Rad_Open", m);
        }

        public override string McpState() => string.Join("\n", state.ToArray());

        /// <summary>«biome» name — its button; «search» — «Искать» (runs now); «target» number — the site's «Цель». «Куда сесть»: «aim» base or base|row (from
        /// 1), «mark» — here, «propose» base, «take» number — the offer marked, «unmark» base|row, «carry» base|row, «build» base.</summary>
        public override string McpPress(string what, string arg)
        {
            var vessel = FlightGlobals.ActiveVessel;
            var body = vessel?.mainBody;
            if (body == null) return "no vessel";
            if (what == "aim" || what == "mark" || what == "propose" || what == "take" || what == "unmark" || what == "carry" || what == "build")
            {
                bases = LandingPlaces.Of(body, vessel);
                var parts = (arg ?? "").Split('|');
                var b = bases.FirstOrDefault(x => x.Biome == parts[0]);
                var r = b != null && parts.Length > 1 && int.TryParse(parts[1], out int at) && at >= 1 && at <= b.Rows.Count ? b.Rows[at - 1] : null;
                string said = null;
                if (what == "mark") said = LandingPlaces.MarkHere(vessel);
                else if (what == "take") said = offers == null || !int.TryParse(arg, out int k) || k < 1 || k > offers.Count ? "no offer " + arg
                    : LandingPlaces.Mark(body, offersAt, offers[k - 1].Lat, offers[k - 1].Lon, null);
                else if (b == null) said = "no base " + parts[0];
                else if (what == "aim") said = Aimed(b, r);
                else if (what == "propose") said = Propose(b) ?? string.Join("; ", offers.Select((o, i) => $"{i + 1}: {PadTexts.Way((0, 0), o.At)} drop {o.DropM:0.00} {PadTexts.People(o)}").ToArray());
                else if (what == "build") said = BasePlanWindow.OrderPad(b.Body, b.Biome) ?? "open";
                else if (r == null) said = "no row " + arg;
                else if (what == "unmark") said = LandingPlaces.Unmark(r.Mark);
                else said = r.On == null ? "nobody there" : string.Join(" ", Jobs.Carry(b.Body, b.Biome, r.On.Id, 0).ToArray());
                Say(said);
                return said;
            }
            if (!BasesOptions.IsOn) return "no sites here (bases off)";
            switch (what)
            {
                case "biome":
                    if (biomes == null || !biomes.Contains(arg)) return "no biome «" + arg + "» of " + body.name;
                    Pick(arg);
                    return null;
                case "search":
                    if (biome == null) return "pick a biome first";
                    Search(body);
                    return null;
                case "target":
                    if (sites == null || !int.TryParse(arg, out int n) || n < 1 || n > sites.Count) return "no site «" + arg + "»";
                    Say(Target(n, sites[n - 1]));
                    return null;
            }
            return "no such word «" + what + "» (biome, search, target)";
        }
    }
}
