using System;
using System.Collections.Generic;
using Homestead.Bases.Core;
using UnityEngine;
using Homestead;

namespace Homestead.Bases
{
    /// <summary>
    /// "Sites" tab of the Homestead window in flight (roadmap item 3): biomes of the current body with their SCANsat
    /// coverage, the flattest sites of a chosen biome and a button that gives MechJeb a landing target.
    /// </summary>
    public class SitesTab
    {
        private Vector2 _scroll = Vector2.zero;
        private string _bodyName;
        private List<string> _biomes;
        private readonly Dictionary<string, string> _coverage = new Dictionary<string, string>();
        private string _biome;
        private List<SiteCandidate> _sites;
        /// <summary>The radiation of each site found (И3 «класс и засыпка до закладки»): counted once a search, a quick look.</summary>
        private readonly List<string> _radiation = new List<string>();
        private string _message = string.Empty;
        /// <summary>«Искать» was pressed (or asked by MCP): the search runs at the next layout pass, not inside the button's event —
        /// the rows it makes must not change between IMGUI's layout and repaint.</summary>
        private bool _searchRequested;

        public void Draw()
        {
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Width(680), GUILayout.Height(760));
            GUILayout.BeginVertical();
            try
            {
                var vessel = FlightGlobals.ActiveVessel;
                var body = vessel?.mainBody;
                if (body == null || !BasesOptions.IsOn)
                {
                    GUILayout.Label(Loc.T(BasesOptions.IsOn ? "#LOC_Homestead_Sites_NoVessel" : "#LOC_Homestead_Sites_Off"), UIHelper.whiteLabelStyle);
                    return;
                }
                if (_bodyName != body.name)
                {
                    _bodyName = body.name;
                    _biomes = ScanGate.Biomes(body);
                    _coverage.Clear();
                    _biome = null;
                    _sites = null;
                    _radiation.Clear();
                    _searchRequested = false;
                    _message = string.Empty;
                }

                if (_searchRequested && _biome != null && Event.current.type == EventType.Layout)
                {
                    _searchRequested = false;
                    Search(body);
                }

                GUILayout.Label(Loc.T("#LOC_Homestead_Sites_Header", body.displayName.LocalizeRemoveGender(),
                    BasesOptions.MaxSlope.ToString("0"), BasesOptions.Radius.ToString("N0")), UIHelper.whiteLabelStyle);
                if (!string.IsNullOrEmpty(_message))
                    GUILayout.Label(_message, UIHelper.yellowLabelStyle);

                DrawBiomes(body);
                if (_biome != null)
                    DrawSites(vessel, body);
            }
            finally
            {
                GUILayout.EndVertical();
                GUILayout.EndScrollView();
            }
        }

        private void DrawBiomes(CelestialBody body)
        {
            GUILayout.Label(Loc.T("#LOC_Homestead_Sites_Biomes"), UIHelper.labelStyle);
            foreach (var biome in _biomes)
            {
                GUILayout.BeginHorizontal();
                var selected = biome == _biome;
                var title = ScienceUtil.GetBiomedisplayName(body, biome);
                if (GUILayout.Button(selected ? "► " + title : title, UIHelper.buttonStyle, GUILayout.Width(250)))
                {
                    _biome = biome;
                    _sites = null;
                    _message = string.Empty;
                }
                GUILayout.Label(Coverage(body, biome), UIHelper.yellowLabelStyle);
                GUILayout.EndHorizontal();
            }
        }

        private string Coverage(CelestialBody body, string biome)
        {
            if (!_coverage.TryGetValue(biome, out var text))
            {
                ScanGate.Coverage(body, biome, 0, 0, out var altimetry, out var biomes);
                var threshold = BasesOptions.ScanThreshold;
                var ok = !BasesOptions.RequireScanOn || (altimetry >= threshold && biomes >= threshold);
                text = Loc.T(ok ? "#LOC_Homestead_Sites_ScanOk" : "#LOC_Homestead_Sites_ScanLow",
                    ScanGate.Percent(altimetry), ScanGate.Percent(biomes));
                _coverage[biome] = text;
            }
            return text;
        }

        private void DrawSites(Vessel vessel, CelestialBody body)
        {
            GUILayout.Space(10);
            if (GUILayout.Button(Loc.T("#LOC_Homestead_Sites_Search", ScienceUtil.GetBiomedisplayName(body, _biome)), UIHelper.buttonStyle, GUILayout.Width(300)))
                _searchRequested = true;
            if (_sites == null)
                return;

            GUILayout.BeginHorizontal();
            GUILayout.Label("#", UIHelper.labelStyle, GUILayout.Width(25));
            GUILayout.Label(Loc.T("#LOC_Homestead_Sites_Coords"), UIHelper.labelStyle, GUILayout.Width(130));
            GUILayout.Label(Loc.T("#LOC_Homestead_Sites_Flat"), UIHelper.labelStyle, GUILayout.Width(90));
            GUILayout.Label(Loc.T("#LOC_Homestead_Sites_Slope"), UIHelper.labelStyle, GUILayout.Width(60));
            GUILayout.Label(Loc.T("#LOC_Homestead_Sites_Altitude"), UIHelper.labelStyle, GUILayout.Width(80));
            GUILayout.Label(Loc.T("#LOC_Homestead_Sites_Radiation"), UIHelper.labelStyle, GUILayout.Width(150));
            GUILayout.EndHorizontal();

            for (var i = 0; i < _sites.Count; i++)
            {
                var site = _sites[i];
                var radius = Math.Max(BasesOptions.MinRadius, Math.Min(BasesOptions.Radius, site.FlatRadius));
                var overlap = BasesScenario.Catalog.Overlapping(body.name, site.Latitude, site.Longitude, radius, body.Radius);
                GUILayout.BeginHorizontal();
                GUILayout.Label((i + 1).ToString(), UIHelper.whiteLabelStyle, GUILayout.Width(25));
                GUILayout.Label($"{site.Latitude:F3}, {site.Longitude:F3}", UIHelper.whiteLabelStyle, GUILayout.Width(130));
                GUILayout.Label(site.FlatRadius.ToString("N0") + " m", UIHelper.yellowLabelStyle, GUILayout.Width(90));
                GUILayout.Label(site.Slope.ToString("0.0") + "°", UIHelper.yellowLabelStyle, GUILayout.Width(60));
                GUILayout.Label(site.Altitude.ToString("N0") + " m", UIHelper.yellowLabelStyle, GUILayout.Width(80));
                GUILayout.Label(i < _radiation.Count ? _radiation[i] : "", UIHelper.yellowLabelStyle, GUILayout.Width(150));
                if (overlap != null)
                {
                    GUILayout.Label(Loc.T("#LOC_Homestead_Sites_Overlaps", overlap.Name), UIHelper.redLabelStyle);
                }
                else if (GUILayout.Button(Loc.T("#LOC_Homestead_Sites_Target"), UIHelper.buttonStyle, GUILayout.Width(120)))
                {
                    _message = MechJebBridge.SetLandingTarget(vessel, body, site.Latitude, site.Longitude)
                        ?? Loc.T("#LOC_Homestead_Sites_TargetSet", i + 1, site.Latitude.ToString("F3"), site.Longitude.ToString("F3"));
                }
                GUILayout.EndHorizontal();
            }
        }

        /// <summary>The flat sites of the chosen biome and the radiation of each (И3: «класс и засыпка до закладки»).</summary>
        private void Search(CelestialBody body)
        {
            try
            {
                var started = Time.realtimeSinceStartup;
                // Only places with some flat ground around them: a point on a slope is no base site.
                _sites = FlatSites.Find(ScanGate.Cells(body, _biome), Terrain.Height(body), Terrain.Usable(body, _biome),
                    body.Radius, BasesOptions.MaxSlope, BasesOptions.Radius);
                _sites.RemoveAll(site => site.FlatRadius < FlatSites.Rings[0]);
                Debug.Log($"[Homestead] bases: {_sites.Count} sites in {body.name}:{_biome}, {Time.realtimeSinceStartup - started:F1} s");
                _message = _sites.Count > 0 ? string.Empty : Loc.T("#LOC_Homestead_Sites_NoneFound");
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] bases: site search failed: " + e);
                _message = Loc.T("#LOC_Homestead_Sites_NoneFound");
                _sites = new List<SiteCandidate>();
                _radiation.Clear();
                return;
            }
            // the sites stay found if their radiation fails: «?» on each (its own failure is in KSP.log)
            _radiation.Clear();
            var at = Time.realtimeSinceStartup;
            foreach (var site in _sites)
            {
                string text;
                try
                {
                    // 8.5 (РД8): no base in the zone of a neighbour's reactor
                    text = Homestead.Construction.BaseZones.FoundingRefusal(body, site.Latitude, site.Longitude, BasesOptions.Radius) != null
                        ? Loc.T("#LOC_Homestead_Zone_Site") : Radiation(body, site);
                }
                catch (Exception e)
                {
                    Debug.LogError("[Homestead] bases: radiation of a site not shown: " + e);
                    text = Loc.T("#LOC_Homestead_Rad_Failed");
                }
                _radiation.Add(text);
            }
            Debug.Log($"[Homestead] bases: radiation of {_sites.Count} sites, {Time.realtimeSinceStartup - at:F1} s");
        }

        /// <summary>MCP: choose a biome of the active vessel's body and ask for its search (as the biome's button and «Искать»;
        /// the search runs at the window's next layout).</summary>
        public string McpSearch(string biome)
        {
            _biome = biome;
            _sites = null;
            _radiation.Clear();
            _message = string.Empty;
            _searchRequested = true;
            return "asked: " + biome;
        }

        /// <summary>MCP: the rows found — coordinates, flat radius, radiation.</summary>
        public string McpRows()
        {
            if (_sites == null)
                return "no search yet";
            var rows = new List<string>();
            for (int i = 0; i < _sites.Count; i++)
                rows.Add($"{_sites[i].Latitude:F3},{_sites[i].Longitude:F3} r{_sites[i].FlatRadius:F0} alt{_sites[i].Altitude:F0}: " +
                         (i < _radiation.Count ? _radiation[i] : "?"));
            return rows.Count == 0 ? "none: " + _message : string.Join("; ", rows.ToArray());
        }

        /// <summary>«открытое: засыпка 0,29 м» — the class of the site and the regolith on a building (РД2, РД3, РД5); «нет данных»
        /// without Kerbalism's radiation; «ошибка, см. KSP.log» when the count failed (never «quiet» by a failure).</summary>
        private static string Radiation(CelestialBody body, SiteCandidate site)
        {
            var r = Homestead.Radiation.RadiationSites.ForSurface(body, site.Latitude, site.Longitude, site.Altitude,
                Homestead.Radiation.RadiationSites.PreviewSamples);
            if (r == null)
                return Loc.T("#LOC_Homestead_Rad_Failed");
            if (!r.Ok)
                return Loc.T("#LOC_Homestead_Rad_None");
            if (r.Class == Homestead.Radiation.Core.RadClass.Quiet)
                return Loc.T("#LOC_Homestead_Rad_Quiet");
            Homestead.Radiation.Core.SiteLevel.BermTons(r.SigmaRegolith, 1.5, false, out double metres);
            bool ru = KSP.Localization.Localizer.CurrentLanguage != null && KSP.Localization.Localizer.CurrentLanguage.StartsWith("ru");
            string m = Homestead.UI.Core.NumberFormat.Number(metres, 2, ru);
            return Loc.T(r.Class == Homestead.Radiation.Core.RadClass.Belt ? "#LOC_Homestead_Rad_Belt" : "#LOC_Homestead_Rad_Open", m);
        }
    }
}
