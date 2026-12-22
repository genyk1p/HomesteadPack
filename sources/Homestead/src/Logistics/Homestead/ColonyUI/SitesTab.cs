using System;
using System.Collections.Generic;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.UI;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Площадки» of the colonies window in flight (the old window's Bases.SitesTab; roadmap item 3): the biomes of the active
    /// vessel's body with their SCANsat coverage (enough or not for a base), a biome picked, «Искать» — its flattest sites: where,
    /// how wide the flat ground, the slope, the height, the radiation (class and the regolith a building needs; И3, 8.5: a site in
    /// the zone of a neighbour's reactor says so) — and «Цель» giving MechJeb the landing target, or the base it overlaps (Ember).
    /// The search runs on the click (a second or two); a new body clears it. The answer of the last button is the Wheat line.
    /// </summary>
    public class SitesTab : ColonyTab
    {
        // a site's row must fit the window's 720 (inside 690 with the paddings): a wider row widens every row and the window clips them
        const float BiomeWidth = 250, NumWidth = 24, CoordsWidth = 116, FlatWidth = 96, SlopeWidth = 56, AltWidth = 70, RadWidth = 140,
            TargetWidth = 100;

        static string Metres(double m) => UI.Core.NumberFormat.Whole(m, ColonyWindow.Ru) + (ColonyWindow.Ru ? " м" : " m");

        /// <summary>A biome's name without the gender mark of the Russian localisation («полюса^pm»).</summary>
        static string BiomeTitle(CelestialBody body, string biome) => ScienceUtil.GetBiomedisplayName(body, biome).LocalizeRemoveGender();

        TextMeshProUGUI head, message, none;
        RectTransform content;
        string bodyName, biome, signature;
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
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            head = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            message = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Wheat);
            HsUi.Show(message, false);
            content = (RectTransform)HsUi.Vertical(t, "sites", 0).transform;
            HsUi.Layout(content, -1, -1, 1);
        }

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
            bool changed = false;
            if (none.gameObject.activeSelf != off)
            {
                HsUi.Show(none, off);
                HsUi.Show(head, !off);
                HsUi.Show(content, !off);
                if (off) HsUi.Show(message, false);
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
                Say(null);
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

        void Rebuild(Vessel vessel, CelestialBody body)
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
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

        /// <summary>«biome» name — its button; «search» — «Искать» (runs now); «target» number — the site's «Цель».</summary>
        public override string McpPress(string what, string arg)
        {
            var vessel = FlightGlobals.ActiveVessel;
            var body = vessel?.mainBody;
            if (body == null || !BasesOptions.IsOn) return "no sites here (no vessel or bases off)";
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
