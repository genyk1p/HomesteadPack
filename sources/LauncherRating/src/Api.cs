using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KSP.Localization;
using LauncherRating.Core;
using LauncherRating.UI.Core;

namespace LauncherRating
{
    /// <summary>LauncherRating for other mods (since 0.2.0). Another mod binds these by name
    /// through reflection without a reference to this assembly (Delegate.CreateDelegate on the exact signature), so the
    /// signatures carry only types of the game and .NET: no out parameters, no LauncherRating types. Check
    /// <see cref="ApiVersion"/> first (a field missing — 0.1.x, no API). The listeners and checks of other mods are called
    /// inside try/catch: their exceptions go to KSP.log, the window and the save go on.</summary>
    public static class Api
    {
        /// <summary>1 — LauncherRating 0.2.0: everything below.</summary>
        public const int ApiVersion = 1;

        static string lastWhy = "";

        static string L(string key, params object[] args) => Localizer.Format("#LauncherRating_" + key, args);

        /// <summary>Why the last <see cref="RateCarried"/> or <see cref="WriteLauncher"/> refused, in the game's language;
        /// "" after one that did not.</summary>
        public static string LastWhy() => lastWhy;

        // ------------------------------------------------------------------ rating without the payload

        /// <summary>The tonnes the vessel in the editor puts on the window's circular orbit when the parts
        /// <paramref name="carried"/> are taken off it as its payload (their mass with resources out of every burn: the
        /// payload on top flies through all of them); −1 — refused, <see cref="LastWhy"/> says why: the stock Δv calculation
        /// off, its stages not counted yet for the vessel as it is (ask again a second later), a carried part dropped before
        /// the last burn (a decoupler under it fires before the last stage burns or with it), or the window's own refusals —
        /// it does not reach the orbit, lifts off too weak, lifts less than a tonne, no engines. The same count as the window
        /// (its burns, home world and settings).</summary>
        public static int RateCarried(ShipConstruct ship, ICollection<Part> carried)
        {
            try
            {
                lastWhy = "";
                if (ship?.parts == null || ship.parts.Count == 0) return Refuse(L("Empty"));
                // the stock stages and their freshness are of the editor's vessel only (a craft from a file has no simulation)
                if (EditorLogic.fetch == null || !ReferenceEquals(ship, EditorLogic.fetch.ship)) return Refuse(L("ApiNotEditor"));
                if (!GameSettings.DELTAV_CALCULATIONS_ENABLED || ship.vesselDeltaV != null && !ship.vesselDeltaV.DoStockSimulation)
                    return Refuse(L("NoStockDv"));
                var home = Stages.Home();
                if (home == null) return Refuse(L("Counting"));
                var burns = Stages.Read(ship, home, RatingWindow.SimFresh, out int skipped);
                if (burns == null) return Refuse(L("Counting"));
                string skippedNote = "";
                if (skipped > 0)
                {
                    skippedNote = " " + L("Skipped", skipped);
                    if (skippedLogged.Add(ship.shipName + "|" + skipped))
                        Log.Warning($"Api.RateCarried «{ship.shipName}»: {skipped} burn(s) with engines left out — the stock simulation gave them no thrust or Isp");
                }
                var cut = new List<Part>();
                if (carried != null)
                    foreach (var p in carried)
                    {
                        if ((object)p == null) continue;
                        if (p == null) return Refuse(L("ApiStale"));   // destroyed (an undo rebuilt the vessel): ask again with today's parts
                        if (!ship.parts.Contains(p)) return Refuse(L("ApiNotOnShip", Title(p)));
                        if (!cut.Contains(p)) cut.Add(p);
                    }
                double mass = 0;
                foreach (var p in cut) mass += p.mass + p.GetResourceMass();
                // the payload's own burns (a probe or a tug with its engine above the containers): not the launcher's — out, before
                // its last stage is found; their fuel is in the payload's mass the launcher's burns carry
                var payloadStages = PayloadStages(ship, cut);
                if (payloadStages.Count > 0) burns = burns.Where(b => !payloadStages.Contains(b.Stage)).ToList();
                if (burns.Count > 0 && cut.Count > 0)
                {
                    int last = burns.Min(b => b.Stage);
                    var dropper = DroppedBy(ship, cut, last);
                    if (dropper != null) return Refuse(L("ApiDropped", Title(dropper)) + skippedNote);
                }
                var lighter = new List<Burn>(burns.Count);
                foreach (var b in burns)
                {
                    if (b.EndMass - mass <= 0)
                    {
                        // heavier than what is left at the end of a burn: the carried parts are not all on it then (dropped by
                        // something not a decoupler, or fuel of theirs burnt)
                        Log.Warning($"Api.RateCarried «{ship.shipName}»: {cut.Count} carried part(s) of {mass:0.###} t, stage {b.Stage} ends at {b.EndMass:0.###} t");
                        return Refuse(L("ApiHeavier", NumberFormat.Number(mass, 1, Ru), b.Stage, NumberFormat.Number(b.EndMass, 1, Ru)) + skippedNote);
                    }
                    lighter.Add(new Burn
                    {
                        Stage = b.Stage,
                        StartMass = b.StartMass - mass,
                        EndMass = b.EndMass - mass,
                        ThrustVac = b.ThrustVac,
                        IspVac = b.IspVac,
                        IspAsl = b.IspAsl,
                    });
                }
                var settings = Stages.Settings();
                var r = Ascent.Rate(lighter, Stages.World(home), settings);
                bool comma = Ru;
                switch (r.Verdict)
                {
                    case Verdict.NoEngines: return Refuse(L("NoEngines") + skippedNote);
                    case Verdict.NoOrbit:
                        return Refuse(L("RefuseNoOrbit", NumberFormat.Whole(settings.OrbitAltitude / 1000, comma),
                            NumberFormat.Whole(r.EmptyDeltaV, comma), NumberFormat.Whole(r.Budget, comma)) + skippedNote);
                    case Verdict.WeakLiftoff:
                        return Refuse(L("RefuseWeak", NumberFormat.Number(r.EmptyLiftoffTwr, 2, comma), NumberFormat.Number(settings.MinLiftoffTwr, 1, comma)) + skippedNote);
                    case Verdict.UnderTonne: return Refuse(L("RefuseUnderTonne") + skippedNote);
                }
                return r.Tonnes;
            }
            catch (Exception e)
            {
                Log.Error($"Api.RateCarried failed: {e}");
                return Refuse(L("Failed"));
            }
        }

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static readonly HashSet<string> skippedLogged = new HashSet<string>();

        static int Refuse(string why)
        {
            lastWhy = why ?? "";
            return -1;
        }

        static string Title(Part p) => p == null ? "?" : p.partInfo?.title ?? p.name;

        /// <summary>The decoupler that parts a carried part from the engines of the last burn (stage <paramref name="last"/>)
        /// before that burn or as it starts: on the way through the vessel's tree between them, staged, firing in that stage
        /// or an earlier one (a larger number), and parting the way itself — the part on its explosive node is a neighbour on
        /// the way (or it is an omni decoupler); a staged docking port on the way too. Null — none: the carried parts ride
        /// through the last burn.</summary>
        static Part DroppedBy(ShipConstruct ship, List<Part> carried, int last)
        {
            var stage = ship.vesselDeltaV?.OperatingStageInfo?.FirstOrDefault(s => s != null && s.stage == last);
            var engines = stage?.enginesActiveInStage?.Select(e => e?.engine?.part).Where(p => p != null).Distinct().ToList();
            if (engines == null || engines.Count == 0) return null;
            var e0 = engines[0];
            foreach (var c in carried)
            {
                var ancestors = new List<Part>();
                for (var at = c; at != null && ancestors.Count <= ship.parts.Count; at = at.parent) ancestors.Add(at);
                var down = new List<Part>();
                Part meet = null;
                for (var at = e0; at != null && down.Count <= ship.parts.Count; at = at.parent)
                {
                    if (ancestors.Contains(at))
                    {
                        meet = at;
                        break;
                    }
                    down.Add(at);
                }
                if (meet == null) continue;   // not one tree: nothing sure
                // the way in order: the carried part up to where the two meet, then down to the engine
                var path = ancestors.TakeWhile(p => p != meet).Concat(new[] { meet }).Concat(Enumerable.Reverse(down)).ToList();
                for (int i = 0; i < path.Count - 1; i++)
                {
                    var p = path[i];
                    if (p.inverseStage < last) continue;
                    Part prev = i > 0 ? path[i - 1] : null, next = path[i + 1];
                    if (p.Modules.OfType<ModuleDockingNode>().Any(m => m.stagingEnabled)) return p;
                    foreach (var d in p.Modules.OfType<ModuleDecouplerBase>())
                    {
                        if (!d.staged || !d.stagingEnabled || d.isDecoupled) continue;
                        if (d.isOmniDecoupler) return p;
                        // it parts from the part on its explosive node only (an engine plate holds its engines on other nodes)
                        Part off = d.explosiveNodeID == "srf" ? p.srfAttachNode?.attachedPart : p.FindAttachNode(d.explosiveNodeID)?.attachedPart;
                        if (off == null && d.explosiveNodeID == "srf") off = p.parent;
                        if (off != null && (off == prev || off == next)) return p;
                    }
                }
            }
            return null;
        }

        /// <summary>Stages whose running engines are all carried parts: the payload's own burns.</summary>
        static HashSet<int> PayloadStages(ShipConstruct ship, List<Part> carried)
        {
            var r = new HashSet<int>();
            var infos = ship.vesselDeltaV?.OperatingStageInfo;
            if (infos == null || carried.Count == 0) return r;
            foreach (var st in infos)
            {
                var engines = st?.enginesActiveInStage?.Select(e => e?.engine?.part).Where(p => p != null).ToList();
                if (engines != null && engines.Count > 0 && engines.All(carried.Contains)) r.Add(st.stage);
            }
            return r;
        }

        // ------------------------------------------------------------------ checks of other mods before «Save launcher»

        static readonly List<KeyValuePair<string, Func<ShipConstruct, string>>> checks = new List<KeyValuePair<string, Func<ShipConstruct, string>>>();
        static readonly HashSet<string> checkErrors = new HashSet<string>();

        /// <summary>A check of <paramref name="owner"/> run by the window before it lets the vessel be saved as a launcher: a
        /// text — refused, the window shows «&lt;owner&gt;: &lt;text&gt;» and greys «Save launcher»; null or "" — fine. One
        /// check per owner: a second call replaces the first.</summary>
        public static void AddSaveCheck(string owner, Func<ShipConstruct, string> check)
        {
            if (string.IsNullOrEmpty(owner)) owner = "?";
            checks.RemoveAll(kv => kv.Key == owner);
            if (check != null) checks.Add(new KeyValuePair<string, Func<ShipConstruct, string>>(owner, check));
            Log.Info($"save check of {owner} {(check != null ? "added" : "removed")}");
        }

        /// <summary>The first refusal of the checks of other mods, «owner: text»; null — none refused. A check that throws
        /// refuses too (it may have been the one to find a payload), saying so; logged once until the vessel changes.</summary>
        internal static string RunSaveChecks(ShipConstruct ship)
        {
            foreach (var kv in checks)
            {
                string text;
                try
                {
                    text = kv.Value(ship);
                }
                catch (Exception e)
                {
                    if (checkErrors.Add(kv.Key + e.Message)) Log.Error($"save check of {kv.Key} failed — refusing the save for it: {e}");
                    return kv.Key + ": " + L("ApiCheckFailed");
                }
                if (!string.IsNullOrEmpty(text)) return kv.Key + ": " + text;
            }
            return null;
        }

        /// <summary>The vessel changed: a check failing again is logged again.</summary>
        internal static void ForgetCheckErrors() => checkErrors.Clear();

        // ------------------------------------------------------------------ the event of a saved launcher

        /// <summary>A launcher saved by «Save launcher»: the file path (written before the event), the vessel in the editor,
        /// the tonnes of its rating. Once per save.</summary>
        public static event Action<string, ShipConstruct, int> LauncherSaved;

        /// <summary>Calls the listeners; returns the assemblies of those that failed (logged), empty — none.</summary>
        internal static List<string> FireSaved(string path, ShipConstruct ship, int tonnes)
        {
            var failed = new List<string>();
            var list = LauncherSaved;
            if (list == null) return failed;
            foreach (var d in list.GetInvocationList())
                try
                {
                    ((Action<string, ShipConstruct, int>)d)(path, ship, tonnes);
                }
                catch (Exception e)
                {
                    Log.Error($"a listener of LauncherSaved ({d.Method.DeclaringType?.FullName}.{d.Method.Name}) failed on {path}: {e}");
                    string who = d.Method.DeclaringType?.Assembly.GetName().Name ?? "?";
                    if (!failed.Contains(who)) failed.Add(who);
                }
            return failed;
        }

        // ------------------------------------------------------------------ writing a launcher from a craft node

        /// <summary>Writes the craft <paramref name="craft"/> (a craft file's node, as ShipConstruct.SaveShip gives it, with
        /// the payload's parts already taken out of it — the references to them are dropped here) into
        /// saves/&lt;save&gt;/Ships/VAB/rocket as a launcher, in any scene: the root moved to the part of
        /// <paramref name="topPersistentId"/> (the top of the launcher's stack, which «Merge» holds it by), the name by the
        /// template for <paramref name="tonnes"/> and the folder's next free version, the description — <paramref name="extraLine"/>
        /// and the rating line with the game's date, as the window writes it. Returns the path, or null — not written,
        /// <see cref="LastWhy"/> says why. The node given is not changed.</summary>
        public static string WriteLauncher(ConfigNode craft, uint topPersistentId, int tonnes, string extraLine)
        {
            try
            {
                lastWhy = "";
                if (craft == null) return RefuseNull(L("ApiNoCraft"));
                if (tonnes < 1) return RefuseNull(L("RefuseUnderTonne"));
                var node = craft.CreateCopy();
                var partNodes = node.GetNodes("PART");
                var parts = partNodes.Select(n => new CraftPart(n.values.Cast<ConfigNode.Value>()
                    .Select(v => new KeyValuePair<string, string>(v.name, v.value)), n)).ToList();
                var order = CraftRoot.Reroot(parts, topPersistentId, out var why);
                if (order == null) return RefuseNull(L("ApiRoot" + why));
                foreach (var p in order)
                {
                    var n = (ConfigNode)p.Tag;
                    n.ClearValues();
                    foreach (var kv in p.Values) n.AddValue(kv.Key, kv.Value);
                }
                node.RemoveNodes("PART");
                foreach (var p in order) node.AddNode((ConfigNode)p.Tag);

                string dir = Folder();
                Directory.CreateDirectory(dir);
                var existing = Directory.GetFiles(dir, "*.craft").Select(Path.GetFileNameWithoutExtension);
                bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
                string name = Naming.Next(Naming.Base(tonnes, ru), existing);
                string ratingLine = L("DescLine", tonnes, NumberFormat.Whole(Stages.Settings().OrbitAltitude / 1000, ru),
                    RatingWindow.GameDate(Planetarium.GetUniversalTime()));
                string description = Naming.WithLine(extraLine, ratingLine).Replace('\n', Naming.FileLineBreak);
                Set(node, "ship", name);
                Set(node, "description", description);
                Set(node, "type", "VAB");
                string path = Path.Combine(dir, KSPUtil.SanitizeString(name, '_', true) + ".craft");
                if (File.Exists(path)) return RefuseNull(L("ApiExists", path));
                // written under a name the load window does not list, then moved: a write that fails halfway leaves no broken
                // craft there (ConfigNode.Save throws on an error, it does not return false)
                string tmp = Path.ChangeExtension(path, ".lr-writing");
                try
                {
                    node.Save(tmp);
                    File.Move(tmp, path);
                }
                catch (Exception e)
                {
                    Log.Error($"Api.WriteLauncher: {path} not written: {e}");
                    try
                    {
                        if (File.Exists(tmp)) File.Delete(tmp);
                    }
                    catch (Exception e2)
                    {
                        Log.Warning($"Api.WriteLauncher: {tmp} left in the folder: {e2.Message}");
                    }
                    return RefuseNull(L("NotSaved", e.Message));
                }
                Saver.WriteLoadmeta(path);
                Log.Info($"launcher written from a craft node: {path} ({tonnes} t, {order.Count} parts, root {order[0].Ref})");
                return path;
            }
            catch (Exception e)
            {
                Log.Error($"Api.WriteLauncher failed: {e}");
                return RefuseNull(L("NotSaved", e.Message));
            }
        }

        /// <summary>A refusal of <see cref="WriteLauncher"/>: logged (it runs once, in flight, and its caller's message may not
        /// stay on the screen).</summary>
        static string RefuseNull(string why)
        {
            lastWhy = why ?? "";
            Log.Warning("Api.WriteLauncher refused: " + lastWhy);
            return null;
        }

        static void Set(ConfigNode node, string name, string value)
        {
            if (node.HasValue(name)) node.SetValue(name, value);
            else node.AddValue(name, value);
        }

        // ------------------------------------------------------------------ reading

        /// <summary>The tonnes of the rating line in a launcher's description (either language; «¨» of a craft file read as a
        /// line break); −1 — no rating line.</summary>
        public static int TonnesOf(string description) => Naming.TonnesOf(description);

        /// <summary>saves/&lt;save&gt;/Ships/VAB/rocket of the game loaded now (whether there or not).</summary>
        public static string Folder() => Path.Combine(KSPUtil.ApplicationRootPath, "saves", HighLogic.SaveFolder, "Ships", "VAB", Saver.FolderName);
    }
}
