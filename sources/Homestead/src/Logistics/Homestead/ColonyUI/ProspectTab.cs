using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Bases;
using Homestead.Prospect;
using Homestead.Prospect.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Разведка» of the colonies window, in flight and in the tracking station (todo/homestead-scan-deposits.md): every
    /// biome of a found body with what is known of its veins. Before a survey a biome's vein depends on where the survey stands, so
    /// the truth is its spread over the biome (Prospect/VeinMaps); SCANsat's resource scan shows a range around it — wide by the
    /// M700 (low resolution), narrow by the narrow-band scanner, its ends drawn by chance but fixed (Core/ProspectRange); a
    /// biome surveyed or with a base shows its vein as the depot has it. The home world, no SCANsat or the scan admission off —
    /// the narrow range, no scan needed (Э3, Э4). The veins of the whole body (air, regolith gases) — a line of their own, exact.
    /// The count of a body takes seconds: it runs a few milliseconds a frame while the tab shows the body (Tick), «считаю…» meanwhile.
    /// The house rule (homestead-ui): one table, numbers right, the state in words, colour for nothing here.
    /// </summary>
    public class ProspectTab : ColonyTab
    {
        const float LabelWidth = 50, PickWidth = 240, BiomeWidth = 270, StateWidth = 170, RangeWidth = 220, Indent = 16;
        /// <summary>The scan's shares are read again this often while shown (a scanner in orbit adds to them slowly; a read asks
        /// SCANsat 2 × 64 800 cells — about 17 ms on the Mun, a hitch not to repeat often).</summary>
        const float CoverageSeconds = 30;

        static string L(string key, params object[] args) => Loc.T("#LOC_Homestead_Prospect_" + key, args);
        static bool Ru => ColonyWindow.Ru;
        static string Num(int n) => UI.Core.NumberFormat.Whole(n, Ru);

        TextMeshProUGUI none, whole, note;
        HsButton bodyButton, resourceButton;
        RectTransform top, content;
        /// <summary>The body the player picked (null — the active vessel's, the one the map looks at); the resource (null — all).</summary>
        string pickedBody, resource;
        string signature;
        string coverageOf;
        float coverageAt = -100;
        Dictionary<string, double> lo, hi;
        /// <summary>The biomes of <see cref="coverageOf"/>'s grid (a walk over 64 800 cells — not at every refresh).</summary>
        List<string> gridBiomes;
        string gridBiomesOf;
        /// <summary>The last «point» asked by MCP: the veins a survey there would measure.</summary>
        string pointLine;
        readonly List<string> state = new List<string>();

        public override string Id => "prospect";
        public override string Name => L("Tab");

        // ------------------------------------------------------------------ what is shown

        enum Kind { Scan, Range, Known, Surveyed, Base }

        sealed class Row
        {
            public string Biome, Title, State;
            public Kind Kind;
            /// <summary>By resource: the text shown and, for MCP, the spread under it.</summary>
            public List<KeyValuePair<string, string>> Values = new List<KeyValuePair<string, string>>();
            public List<string> Raw = new List<string>();
        }

        /// <summary>Bodies the tab offers: found (Discovery), not a star, with ground to stand on.</summary>
        static List<CelestialBody> Bodies() =>
            (FlightGlobals.Bodies ?? new List<CelestialBody>())
            .Where(b => b != null && !b.isStar && b.hasSolidSurface && !Discovery.Discoveries.Hidden(b)).ToList();

        static bool Offered(CelestialBody b) => b != null && !b.isStar && b.hasSolidSurface && !Discovery.Discoveries.Hidden(b);

        /// <summary>The body shown: the player's pick, else the active vessel's (flight) or the one the map looks at (tracking
        /// station), else the home world.</summary>
        CelestialBody Body()
        {
            if (pickedBody != null)
            {
                var b = FlightGlobals.GetBodyByName(pickedBody);
                if (Offered(b)) return b;
                pickedBody = null;
            }
            CelestialBody near = null;
            if (HighLogic.LoadedScene == GameScenes.FLIGHT)
                near = FlightGlobals.ActiveVessel?.mainBody;
            else if (PlanetariumCamera.fetch != null && PlanetariumCamera.fetch.target != null)
            {
                var target = PlanetariumCamera.fetch.target;
                near = target.celestialBody ?? target.vessel?.mainBody;
            }
            return Offered(near) ? near : FlightGlobals.GetHomeBody();
        }

        /// <summary>A resource's name for the player: the vein's own (Units.VeinTitle), else the game's without the gender mark of the
        /// Russian localisation («Руда^F»), else the name.</summary>
        static string ResourceTitle(string resource) =>
            Colonies.Units.VeinTitle(resource + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX)
            ?? PartResourceLibrary.Instance?.GetDefinition(resource)?.displayName?.LocalizeRemoveGender()
            ?? resource;

        static string BiomeTitle(CelestialBody body, string biome) => ScienceUtil.GetBiomedisplayName(body, biome).LocalizeRemoveGender();

        static string Range(VeinRange r) => Num(r.Low) + " – " + Num(r.High);

        // ------------------------------------------------------------------ building

        public override void Build(Transform body)
        {
            var t = Section(body);
            var pick = new HsRow(t, false, HsStyle.ButtonHeight);
            top = (RectTransform)pick.T;
            pick.Label(L("Body"), LabelWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            bodyButton = HsButton.Create(pick.T, "", PickBody, false, PickWidth);
            pick.Label("", HsStyle.Pad);
            pick.Label(L("Resource"), LabelWidth + 16, HsStyle.SizeLabel, HsStyle.Lichen);
            resourceButton = HsButton.Create(pick.T, "", PickResource, false, PickWidth);
            pick.Label("", -1);
            HsUi.Gap(t, HsStyle.Step);
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            whole = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Birch);
            note = HsUi.Text(t, L("Note"), HsStyle.SizeNote, HsStyle.Lichen);
            content = (RectTransform)HsUi.Vertical(t, "prospect", 0).transform;
            HsUi.Layout(content, -1, -1, 1);
        }

        void PickBody()
        {
            var bodies = Bodies();
            var now = Body();
            var items = bodies.Select(b => new HsDropdown.Item
            {
                Text = b.displayName.LocalizeRemoveGender(),
                Note = b.referenceBody != null && !b.referenceBody.isStar ? b.referenceBody.displayName.LocalizeRemoveGender() : "",
                Current = b == now,
            }).ToList();
            HsDropdown.Open((RectTransform)bodyButton.transform, items, i =>
            {
                pickedBody = bodies[i].name;
                VeinMaps.Retry(bodies[i]);   // picked again after a failed count: count it again
                signature = null;
                Window?.FitHeight();
            });
        }

        void PickResource()
        {
            var body = Body();
            var map = body != null ? VeinMaps.Of(body) : null;
            if (map == null || !map.Done) return;
            var resources = Resources(body, map);
            var items = new List<HsDropdown.Item> { new HsDropdown.Item { Text = L("AllResources"), Current = resource == null } };
            items.AddRange(resources.Select(r => new HsDropdown.Item { Text = ResourceTitle(r), Current = r == resource }));
            HsDropdown.Open((RectTransform)resourceButton.transform, items, i =>
            {
                resource = i == 0 ? null : resources[i - 1];
                signature = null;
            });
        }

        /// <summary>A step of the body's count, every frame while shown.</summary>
        public override void Tick()
        {
            if (!BasesOptions.ProspectingOn) return;
            var body = Body();
            if (body == null) return;
            var map = VeinMaps.Of(body);
            if (!map.Done && map.Error == null) map.Step(VeinMaps.Settings.FrameMs);
        }

        // ------------------------------------------------------------------ refresh

        public override bool Refresh()
        {
            state.Clear();
            var body = Body();
            string why = null;
            VeinMap map = null;
            if (!BasesOptions.ProspectingOn) why = L("Off");
            else if (body == null) why = L("NoBody");
            else
            {
                map = VeinMaps.Of(body);
                if (map.Error != null) why = L("Failed", BodyTitle(body), map.Error);
                else if (!map.Done) why = L("Counting", BodyTitle(body), Math.Floor(map.Progress * 100).ToString(CultureInfo.InvariantCulture));
                else if (!map.Spread.Biomes.Any() && Surveyed(body).Count == 0) why = L("NoBiomes", BodyTitle(body));
            }
            bodyButton.SetText(body != null ? BodyTitle(body) : "");
            resourceButton.SetText(resource == null ? L("AllResources") : ResourceTitle(resource));
            resourceButton.SetEnabled(map != null && map.Done, L(map?.Error != null ? "PickAgain" : "CountingFirst"));
            state.Add("body: " + (body?.name ?? "-") + ", resource: " + (resource ?? "all"));
            if (pointLine != null) state.Add(pointLine);

            bool changed = false;
            if (why != null)
            {
                state.Add("none: " + why);
                if (none.text != why || !none.gameObject.activeSelf || content.gameObject.activeSelf)
                {
                    HsUi.Set(none, why);
                    HsUi.Show(none, true);
                    HsUi.Show(whole, false);
                    HsUi.Show(note, false);
                    HsUi.Show(content, false);
                    signature = null;
                    changed = true;
                }
                return changed;
            }

            var rows = Rows(body, map, out string wholeText);
            foreach (var r in rows)
                state.Add(r.Biome + " [" + r.Kind + "] " + r.State + ": " +
                          string.Join("; ", r.Values.Select((v, k) => v.Key + " " + v.Value + (k < r.Raw.Count ? " " + r.Raw[k] : "")).ToArray()));
            if (wholeText != null) state.Add("whole: " + wholeText);
            string sig = body.name + "|" + resource + "|" + wholeText + "|" +
                         string.Join("\n", rows.Select(r => r.Biome + r.State + string.Join(",", r.Values.Select(v => v.Key + v.Value).ToArray())).ToArray());
            if (sig == signature) return false;
            // ЗК15: what the meteoric metal is for — with it chosen, or on a body that has it
            var veinNotes = Resources(body, map).Where(r => resource == null || r == resource).Select(Exports.ExportFacts.VeinNote).Where(s => s != null).Distinct().ToArray();
            signature = sig;
            HsUi.Show(none, false);
            HsUi.Set(whole, wholeText ?? "");
            HsUi.Show(whole, wholeText != null);
            HsUi.Set(note, L("Note") + (veinNotes.Length > 0 ? "\n" + string.Join("\n", veinNotes) : ""));
            HsUi.Show(note, true);
            HsUi.Show(content, true);
            Rebuild(rows);
            return true;
        }

        static string BodyTitle(CelestialBody body) => body.displayName.LocalizeRemoveGender();

        /// <summary>The map resources of the body: found by the count anywhere on it or in a surveyed depot; by their titles.</summary>
        static List<string> Resources(CelestialBody body, VeinMap map)
        {
            var set = new HashSet<string>(map.Spread.Resources.Select(Bare));
            foreach (var d in Surveyed(body))
                foreach (var r in d.Value.Depot.GetResources())
                    // a survey writes every vein it looked for, zeros too: a zero adds no resource the body does not have
                    if (r.Incoming > 0 && r.ResourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX)
                        && !map.Whole.ContainsKey(r.ResourceName))
                        set.Add(Bare(r.ResourceName));
            return set.OrderBy(ResourceTitle, StringComparer.CurrentCulture).ToList();
        }

        static string Bare(string vein) => vein.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX)
            ? vein.Substring(0, vein.Length - Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX.Length)
            : vein;

        sealed class Pool
        {
            public IDepot Depot;
            public bool Base;
        }

        /// <summary>The biomes of the body whose veins a survey measured (А3: one pool a real biome, «body|biome»), with the depot
        /// that holds them and whether a depot there is founded.</summary>
        static Dictionary<string, Pool> Surveyed(CelestialBody body)
        {
            var pools = new Dictionary<string, Pool>(StringComparer.Ordinal);
            var reg = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
            // not «no survey anywhere»: the biomes surveyed would show ranges instead of their veins
            if (reg == null || !reg.IsLoaded) throw new InvalidOperationException("the colonies are not loaded — the surveyed biomes are unknown");
            string prefix = body.name + "|";
            foreach (var d in reg.GetDepots() ?? new List<IDepot>())
            {
                if (d == null || !d.IsSurveyed || d.VeinKey == null || !d.VeinKey.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var biome = d.VeinKey.Substring(prefix.Length);
                // an orbital node's veins are the orbit's, no surface biome (and no SCANsat scan)
                if (biome.StartsWith("Orbit", StringComparison.Ordinal)) continue;
                if (!pools.TryGetValue(biome, out var p)) pools[biome] = p = new Pool { Depot = d };
                p.Base |= d.IsEstablished;
            }
            return pools;
        }

        List<Row> Rows(CelestialBody body, VeinMap map, out string wholeText)
        {
            var resources = Resources(body, map);
            if (resource != null && !resources.Contains(resource)) resource = null;
            var shown = resource == null ? resources : new List<string> { resource };
            var surveyed = Surveyed(body);
            // Э4: no SCANsat or no admission — known roughly; SCANsat there but its coverage not readable (another version) is not
            // «no SCANsat»: no numbers then, not the narrow range for free
            bool known = !ScanGate.Needed(body) || !ScanGate.Installed;
            bool unreadable = !known && !ScanGate.Present;
            if (!known && !unreadable && (coverageOf != body.name || Time.realtimeSinceStartup - coverageAt >= CoverageSeconds))
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                lo = ScanGate.Shares(body, ScanGate.RESOURCE_LORES);
                hi = ScanGate.Shares(body, ScanGate.RESOURCE_HIRES);
                if (lo == null || hi == null) throw new InvalidOperationException("SCANsat's coverage of " + body.name + " not read");
                // 2 × 64 800 cells asked of SCANsat every few seconds: said once per body how long it takes (a hitch to watch for)
                if (coverageOf != body.name)
                    Debug.Log($"[Homestead] prospecting: SCANsat coverage of {body.name} read in {clock.Elapsed.TotalMilliseconds:F0} ms");
                coverageOf = body.name;
                coverageAt = Time.realtimeSinceStartup;
            }
            double threshold = BasesOptions.ScanThreshold;
            int seed = HighLogic.CurrentGame?.Seed ?? 0;
            var settings = VeinMaps.Settings;

            if (gridBiomesOf != body.name)
            {
                gridBiomes = ScanGate.Biomes(body);
                gridBiomesOf = body.name;
            }
            var biomes = new List<string>(gridBiomes);
            foreach (var b in surveyed.Keys)
                if (!biomes.Contains(b)) biomes.Add(b);
            var rows = new List<Row>();
            foreach (var biome in biomes.OrderBy(b => BiomeTitle(body, b), StringComparer.CurrentCulture))
            {
                var row = new Row { Biome = biome, Title = BiomeTitle(body, biome) };
                ScanLevel level;
                if (surveyed.TryGetValue(biome, out var pool))
                {
                    row.Kind = pool.Base ? Kind.Base : Kind.Surveyed;
                    row.State = L(pool.Base ? "StateBase" : "StateSurveyed");
                    var veins = pool.Depot.GetResources();
                    foreach (var r in shown)
                    {
                        var vein = r + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
                        int have = veins.FirstOrDefault(s => s.ResourceName == vein)?.Incoming ?? 0;
                        // the map's part only, as the ranges (a resource that is also a vein of the whole body has that part in
                        // the line «на всём теле»; none is both now, Economy/Units.cfg)
                        map.Whole.TryGetValue(vein, out int everywhere);
                        row.Values.Add(new KeyValuePair<string, string>(r, Num(Math.Max(0, have - everywhere))));
                        row.Raw.Add("(depot)");
                    }
                    rows.Add(row);
                    continue;
                }
                if (known)
                {
                    level = ScanLevel.Hi;
                    row.Kind = Kind.Known;
                    row.State = L("StateKnown");
                }
                else if (unreadable)
                {
                    level = ScanLevel.None;
                    row.Kind = Kind.Scan;
                    row.State = L("StateUnreadable");
                }
                else
                {
                    double l = lo != null && lo.TryGetValue(biome, out var x) ? x : 0;
                    double h = hi != null && hi.TryGetValue(biome, out var y) ? y : 0;
                    level = h >= threshold ? ScanLevel.Hi : l >= threshold ? ScanLevel.Lo : ScanLevel.None;
                    row.Kind = level == ScanLevel.None ? Kind.Scan : Kind.Range;
                    row.State = level == ScanLevel.Hi ? L("StateHi") : level == ScanLevel.Lo ? L("StateLo")
                        : L("StateScan", ScanGate.Percent(Math.Max(l, h)));
                }
                if (level != ScanLevel.None)
                {
                    foreach (var r in shown)
                    {
                        // a biome of the grid the count missed would read as «0 – a little»: an error instead
                        if (!map.Spread.TryGet(biome, r + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX, out int min, out int max))
                            throw new InvalidOperationException($"biome {biome} of {body.name} not in the count");
                        var range = ProspectRange.Of(min, max, map.Spread.BodyMax(r + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX),
                            level, settings, seed, body.name, biome, r);
                        row.Values.Add(new KeyValuePair<string, string>(r, Range(range)));
                        row.Raw.Add("(spread " + min + ".." + max + ")");
                    }
                }
                rows.Add(row);
            }
            wholeText = map.Whole.Count == 0 ? null
                : L("Whole", string.Join(", ", map.Whole.OrderBy(kv => ResourceTitle(Bare(kv.Key)), StringComparer.CurrentCulture)
                    .Select(kv => ResourceTitle(Bare(kv.Key)) + " " + Num(kv.Value)).ToArray()));
            return rows;
        }

        void Rebuild(List<Row> rows)
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
            var t = content.transform;
            HsUi.Gap(t, HsStyle.Step * 2);
            var cols = new HsRow(t, false).FlushRight();
            cols.Label(L("ColBiome"), BiomeWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            cols.Label(L("ColState"), StateWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            if (resource != null) cols.Number(RangeWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColVein");
            cols.Label("", -1);
            int n = 0;
            foreach (var r in rows)
            {
                bool stripe = n++ % 2 == 1;
                var row = new HsRow(t, stripe).FlushRight();
                row.Label(r.Title, BiomeWidth);
                row.Label(r.State, StateWidth, HsStyle.SizeTable, HsStyle.Lichen);
                if (resource != null)
                {
                    row.Number(RangeWidth).text = r.Values.Count > 0 ? r.Values[0].Value : "";
                    row.Label("", -1);
                    continue;
                }
                row.Label("", -1);
                foreach (var v in r.Values)
                {
                    var line = new HsRow(t, stripe).FlushRight();
                    line.Label("", Indent);
                    line.Label(ResourceTitle(v.Key), BiomeWidth - Indent - HsStyle.ColGap, HsStyle.SizeTable, HsStyle.Birch);
                    line.Label("", StateWidth);
                    line.Number(RangeWidth).text = v.Value;
                    line.Label("", -1);
                }
            }
        }

        public override string McpState() => string.Join("\n", state.ToArray());

        /// <summary>
        /// «body» name; «resource» name (bare, «Ore»; «» — all); «count» — finish the body's count now (a test does not wait);
        /// «fill» «type share» — SCANsat's coverage of the body (ScanGate.McpFill: 128 or 256, share of the longitudes, 0 takes it
        /// away); «point» «lat lon» — the veins a survey standing there would measure (Homestead_DepotModule's count, dry ground).
        /// </summary>
        public override string McpPress(string what, string arg)
        {
            var body = Body();
            switch (what)
            {
                case "body":
                    var b = FlightGlobals.GetBodyByName(arg);
                    if (!Offered(b)) return "no such body offered: «" + arg + "»";
                    pickedBody = b.name;
                    VeinMaps.Retry(b);
                    signature = null;
                    return null;
                case "resource":
                    resource = string.IsNullOrEmpty(arg) ? null : arg;
                    signature = null;
                    return null;
                case "count":
                    if (body == null) return "no body";
                    var map = VeinMaps.Of(body);
                    // a step that cannot start (the scene not up yet) returns at once: not for ever
                    for (int i = 0; i < 1000 && !map.Step(1000); i++) { }
                    signature = null;
                    return map.Error ?? (map.Done ? null : "not counted yet (the scene is not up?)");
                case "fill":
                {
                    var parts = (arg ?? "").Split(' ');
                    if (body == null || parts.Length != 2 || !int.TryParse(parts[0], out int type)
                        || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double share))
                        return "fill wants «type share», e.g. «128 0.4»";
                    coverageAt = -100;
                    signature = null;
                    return ScanGate.McpFill(body.name, type, share);
                }
                case "point":
                {
                    var parts = (arg ?? "").Split(' ');
                    if (body == null || parts.Length != 2
                        || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
                        || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
                        return "point wants «lat lon»";
                    var scenario = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>();
                    var veins = Homestead_DepotModule.CalculateAbundance(body, body.TerrainAltitude(lat, lon, true), lat, lon, scenario?.Configuration);
                    pointLine = $"point {lat.ToString(CultureInfo.InvariantCulture)},{lon.ToString(CultureInfo.InvariantCulture)} " +
                                $"{ScienceUtil.GetExperimentBiome(body, lat, lon)}: " +
                                string.Join(", ", veins.OrderBy(kv => kv.Key).Select(kv => kv.Key + " " + kv.Value).ToArray());
                    return null;
                }
                case "check":
                    return Check(body, arg);
            }
            return "no such word «" + what + "» (body, resource, count, fill, point, check)";
        }

        /// <summary>
        /// Test (MCP), «check» «N»: N random points of the counted body (uniform by area, not cell centres; the sea splashed), the veins
        /// a survey there would measure (ResourceManager, as Homestead_DepotModule) against the Lo and the Hi range of the point's biome — how
        /// many fall out (the spread is of the cell centres: a point between them may), the worst ones in the line «check».
        /// </summary>
        string Check(CelestialBody body, string arg)
        {
            if (body == null) return "no body";
            var map = VeinMaps.Of(body);
            if (!map.Done) return "count the body first («count»)";
            if (!int.TryParse(arg, out int n) || n < 1) n = 200;
            var scenario = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>();
            var rnd = new System.Random(n);
            int seed = HighLogic.CurrentGame?.Seed ?? 0;
            int points = 0, seaPoints = 0, values = 0, outLo = 0, outHi = 0;
            var worst = new List<string>();
            for (int i = 0; i < n * 3 && points < n; i++)
            {
                double lat = Math.Asin(2 * rnd.NextDouble() - 1) * 180 / Math.PI, lon = rnd.NextDouble() * 360 - 180;
                double height = body.TerrainAltitude(lat, lon, true);
                bool sea = body.ocean && height < 0;
                var biome = ScienceUtil.GetExperimentBiome(body, lat, lon);
                if (map.Spread.CellsOf(biome) == 0) continue;
                points++;
                if (sea) seaPoints++;
                // as a survey there: landed on dry ground, splashed at sea level on the sea
                var veins = ResourceManager.GetResourceAbundance(body.flightGlobalsIndex, sea ? 0 : height, lat, lon,
                    sea ? VeinMap.Sea : VeinMap.Land, scenario?.Configuration, body.isHomeWorld, null, true);
                foreach (var r in map.Spread.Resources)
                {
                    veins.TryGetValue(r, out int have);
                    map.Whole.TryGetValue(r, out int everywhere);
                    have = Math.Max(0, have - everywhere);
                    map.Spread.TryGet(biome, r, out int min, out int max);
                    var bare = Bare(r);
                    var lo = ProspectRange.Of(min, max, map.Spread.BodyMax(r), ScanLevel.Lo, VeinMaps.Settings, seed, body.name, biome, bare);
                    var hi = ProspectRange.Of(min, max, map.Spread.BodyMax(r), ScanLevel.Hi, VeinMaps.Settings, seed, body.name, biome, bare);
                    values++;
                    if (!lo.Contains(have)) outLo++;
                    if (!hi.Contains(have))
                    {
                        outHi++;
                        if (worst.Count < 8) worst.Add($"{biome} {lat:F2},{lon:F2} {bare} {have} not in hi {hi} (spread {min}..{max}, lo {lo})");
                    }
                }
            }
            pointLine = $"check {body.name}: {points} points ({seaPoints} at sea), {values} veins; out of Lo {outLo}, out of Hi {outHi}" +
                        (worst.Count > 0 ? "\n  " + string.Join("\n  ", worst.ToArray()) : "");
            Debug.Log("[Homestead] prospecting: " + pointLine);
            return null;
        }
    }
}
