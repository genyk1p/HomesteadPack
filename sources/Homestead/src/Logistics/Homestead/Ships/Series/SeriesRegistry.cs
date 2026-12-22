using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.Ships.Core;
using Homestead.Ships.Series.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Ships.Series
{
    /// <summary>
    /// Launchers in the editor (круг «serial», todo/serial-tz.md stage 1: Н-4 … Н-7; rules СЕР1, СЕР7, СЕР8, СЕР9, СЕР10, СЕР11):
    /// <list type="bullet">
    /// <item>the registry of the rocket folder (saves/&lt;save&gt;/Ships/VAB/rocket), read when the editor starts: a file with
    /// LauncherRating's rating line and no sign of a payload is a launcher; its fingerprint finds its key in the series of the
    /// scenario, or a new one (k 0; an edit of a key its copies are marked with, when saved by the stock «Save» — СЕР1, Br2-2);</item>
    /// <item>marks of the copies: «Merge» of a craft that is a known launcher — its key and a new copy number; «Load» of a
    /// launcher's own craft — its key without a number; anything else keeps the marks it came with (a ship with launchers in it);
    /// one frame after the game's event, when B9PartSwitch, InterstellarFuelSwitch and Kerbalism have set the parts' price and mass;</item>
    /// <item>LauncherRating's «Save launcher»: a new fingerprint — a new key, k from the anchor of the key the copies were marked
    /// with (СЕР7: k' = k_anchor × max(0, 1 − 2s)); then every copy in the editor gets the key saved, without a number;</item>
    /// <item>СЕР9 in LauncherRating's window: no cabin, probe, seat, instrument, habitat, drill, antenna, Homestead module or
    /// container in a launcher.</item>
    /// </list>
    /// All of it only with the finance module on (the series is money: a launcher's copies are cheaper by it).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class SeriesRegistry : MonoBehaviour
    {
        /// <summary>A craft file of the rocket folder as the registry read it.</summary>
        public sealed class FileEntry
        {
            public string Path, Name;
            /// <summary>Tonnes of its rating line; −1 — none.</summary>
            public int Tonnes = -1;
            /// <summary>The key of the launcher it is; null — not a launcher (<see cref="NotLauncher"/>).</summary>
            public string Key;
            /// <summary>Why it is not a launcher, in the game's language; null — it is.</summary>
            public string NotLauncher;
            /// <summary>A launcher opened by «Load», changed and saved by the stock «Save»: its rating may be old.</summary>
            public bool ByStock;
            public DateTime Written;
        }

        static readonly Dictionary<string, FileEntry> files = new Dictionary<string, FileEntry>();
        static string filesSave;
        static bool listening;
        static string warnedGame, warnedUnread;
        /// <summary>Files LauncherRating's button saved in this session (its event came): never «saved by the stock button».</summary>
        static readonly HashSet<string> savedByButton = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Serial_" + key, args);

        /// <summary>The files of the folder read so far in this game (the window lists them).</summary>
        public static IEnumerable<FileEntry> Files => filesSave == HighLogic.SaveFolder ? files.Values : Enumerable.Empty<FileEntry>();

        static FinanceModel Model => Finances.Model;

        /// <summary>The series can be kept: the finance module on, its model and scenario there, the series read.</summary>
        internal static bool Ready => Finances.Enabled && Model != null && FinanceScenario.Instance != null && FinanceScenario.Instance.SeriesReadable;

        void Start()
        {
            if (!HighLogic.LoadedSceneIsEditor) return;
            GameEvents.onEditorLoad.Add(OnEditorLoad);
            GameEvents.onEditorShipModified.Add(OnShipModified);
            var sc0 = FinanceScenario.Instance;
            if (Finances.Enabled && sc0 != null && !sc0.SeriesReadable && warnedUnread != HighLogic.SaveFolder)
            {
                warnedUnread = HighLogic.SaveFolder;
                ScreenMessages.PostScreenMessage(L("Unread"), 10f, ScreenMessageStyle.UPPER_CENTER);
            }
            if (!Ready) return;
            if (LauncherApi.Available)
            {
                if (!listening)
                {
                    LauncherApi.ListenSaved(OnLauncherSaved);
                    LauncherApi.AddSaveCheck("Homestead", SaveCheck);
                    listening = true;
                }
            }
            else if (warnedGame != HighLogic.SaveFolder)
            {
                warnedGame = HighLogic.SaveFolder;
                ScreenMessages.PostScreenMessage(L("NoLauncherRating"), 10f, ScreenMessageStyle.UPPER_CENTER);
            }
            StartCoroutine(ReadFolderLater());
        }

        void OnDestroy()
        {
            GameEvents.onEditorLoad.Remove(OnEditorLoad);
            GameEvents.onEditorShipModified.Remove(OnShipModified);
            editorSeries.Clear();
        }

        void OnShipModified(ShipConstruct ship)
        {
            try
            {
                Refresh(ship);
            }
            catch (Exception e)
            {
                editorSeries.Clear();
                Debug.LogError($"[Homestead] series: the launcher pieces of the editor's vessel not counted — its launchers cost as other parts: {e}");
            }
        }

        IEnumerator ReadFolderLater()
        {
            yield return null;   // the scenario is loaded and the editor's first frame is drawn
            try
            {
                // the vessel the editor started with (a revert, a return to the VAB, an edit of the store): its parts have started
                // now — the cache the price module reads is counted again, the editor's prices with it
                var ship = EditorLogic.fetch?.ship;
                if (ship?.parts != null && ship.parts.Count > 0)
                {
                    Refresh(ship);
                    GameEvents.onEditorShipModified.Fire(ship);
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] series: the launcher pieces of the vessel the editor started with not counted: {e}");
            }
            try
            {
                ReadFolder();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] series: the rocket folder not read — launchers saved since the last read have no series yet: {e}");
            }
        }

        #region The registry of the folder
        /// <summary>Reads the files of the rocket folder new since the last read (by write time); known launchers get their name
        /// and tonnes, new ones a key.</summary>
        public static void ReadFolder()
        {
            if (!Ready || !LauncherApi.Available) return;
            if (filesSave != HighLogic.SaveFolder)
            {
                files.Clear();
                filesSave = HighLogic.SaveFolder;
            }
            string dir = LauncherApi.Folder();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (dir != null && Directory.Exists(dir))
                foreach (var path in Directory.GetFiles(dir, "*.craft"))
                {
                    seen.Add(path);
                    var written = File.GetLastWriteTimeUtc(path);
                    // a load of an earlier state of this save may have lost the key it was read with: read it again
                    if (files.TryGetValue(path, out var known) && known.Written == written
                        && (known.Key == null || FinanceScenario.Instance.SeriesLauncher(known.Key) != null)) continue;
                    files[path] = ReadFile(path, written);
                }
            foreach (var gone in files.Keys.Where(k => !seen.Contains(k)).ToList()) files.Remove(gone);
        }

        /// <summary>
        /// СЕР17: a file Homestead had LauncherRating write in flight (a one-way route's launcher) read at once into the series, as
        /// a file of the button (not «by the stock button»): a new launcher, an edit of the one its copies are marked with (Br2-3),
        /// or one known already. Null — not a launcher (<paramref name="why"/>).
        /// </summary>
        public static FinanceScenario.Launcher RegisterRouteFile(string path, out string why)
        {
            why = null;
            var sc = FinanceScenario.Instance;
            if (sc == null || Model == null || !sc.SeriesReadable)
            {
                why = "no series in this game";
                return null;
            }
            if (filesSave != HighLogic.SaveFolder)
            {
                files.Clear();
                filesSave = HighLogic.SaveFolder;
            }
            savedByButton.Add(path);
            var fe = ReadFile(path, System.IO.File.GetLastWriteTimeUtc(path));
            files[path] = fe;
            if (fe.Key == null) why = fe.NotLauncher ?? "?";
            return fe.Key == null ? null : sc.SeriesLauncher(fe.Key);
        }

        /// <summary>A file of <see cref="RegisterRouteFile"/> the series did not take: deleted with its .loadmeta (a failure — KSP.log).</summary>
        public static void ForgetRouteFile(string path)
        {
            files.Remove(path);
            savedByButton.Remove(path);
            foreach (var f in new[] { path, System.IO.Path.ChangeExtension(path, ".loadmeta") })
                try
                {
                    if (System.IO.File.Exists(f)) System.IO.File.Delete(f);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] series: {f} not removed — delete it by hand: {e.Message}");
                }
        }

        static FileEntry ReadFile(string path, DateTime written)
        {
            var fe = new FileEntry { Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path), Written = written };
            var sc = FinanceScenario.Instance;
            var m = Model;
            try
            {
                var craft = ConfigNode.Load(path);
                if (craft == null)
                {
                    fe.NotLauncher = L("FileUnread");
                    return fe;
                }
                fe.Tonnes = LauncherApi.TonnesOf(craft.GetValue("description") ?? "");
                if (fe.Tonnes < 0)
                {
                    fe.NotLauncher = L("NoRating");
                    return fe;
                }
                var piece = ShipCopies.SeriesOfCraft(craft, m, out var infos, out int unknown);
                if (unknown > 0)
                {
                    fe.NotLauncher = L("UnknownParts", unknown);
                    return fe;
                }
                foreach (var info in infos)
                {
                    string sign = ShipCopies.PayloadSign(info, m);
                    if (sign.Length > 0)
                    {
                        fe.NotLauncher = L("NotLauncher", info.title, ShipCopies.PayloadSignText(sign));
                        return fe;
                    }
                }
                var l = Find(sc, piece, m.SerialFpTol);
                if (l == null)
                {
                    string marked = Heaviest(craft.GetNodes("PART").Select(pn => new KeyValuePair<string, double>(
                        MarkOf(pn), ShipCopies.SeriesOf(pn, m)?.Work ?? 0)));
                    bool button = savedByButton.Contains(path);
                    l = Register(sc, piece, marked, fe.Tonnes, fe.Name, m);   // a file of the button carries the anchor's marks too (LR-4)
                    l.ByStock = !button && sc.SeriesLauncher(marked) != null;   // an edit of a known launcher, by the stock button
                }
                fe.ByStock = l.ByStock;
                l.Tonnes = fe.Tonnes;
                l.Name = fe.Name;
                fe.Key = l.Key;
            }
            catch (Exception e)
            {
                fe.NotLauncher = L("FileUnread");
                Debug.LogError($"[Homestead] series: {path} not read — not a launcher for now: {e}");
            }
            return fe;
        }

        /// <summary>The «launcher» mark of a craft's PART node; null — none.</summary>
        static string MarkOf(ConfigNode pn)
        {
            foreach (var mn in pn.GetNodes("MODULE"))
                if (mn.GetValue("name") == ShipCopies.ModuleName)
                {
                    string k = mn.GetValue("launcher");
                    return string.IsNullOrEmpty(k) ? null : k;
                }
            return null;
        }

        /// <summary>Of the keys copies are marked with, the one whose copies carry the most work (Н-7); null — none.</summary>
        static string Heaviest(IEnumerable<KeyValuePair<string, double>> markWork) =>
            markWork.Where(kv => kv.Key != null).GroupBy(kv => kv.Key).OrderByDescending(g => g.Sum(kv => kv.Value))
                .ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).FirstOrDefault();

        /// <summary>The launcher of the series this piece is (СЕР11): the same exact part, every copy's price and mass within the
        /// tolerance; null — none.</summary>
        public static FinanceScenario.Launcher Find(FinanceScenario sc, SeriesPiece piece, double tol)
        {
            if (sc == null || piece == null || piece.Copies.Count == 0) return null;
            string baseKey = Fingerprint.Key(piece);
            foreach (var l in sc.SeriesLaunchers)
                if (l.Key == baseKey || l.Key.StartsWith(baseKey + "-", StringComparison.Ordinal))
                {
                    Fingerprint.Match(piece.Copies, l.Copies, tol, out var a, out var b);
                    if (a.Count == 0 && b.Count == 0) return l;
                }
            return null;
        }

        /// <summary>
        /// A new launcher of the series (СЕР1, СЕР7): its key — the fingerprint's (with «-2», «-3»… when a launcher of the same exact
        /// part but other prices is known); its k — 0, or, as an edit of the launcher <paramref name="markedKey"/>, the k of that
        /// one's anchor × what the edit keeps of it (the changed share from the anchor); its anchor — the edited one's.
        /// </summary>
        static FinanceScenario.Launcher Register(FinanceScenario sc, SeriesPiece piece, string markedKey, int tonnes, string name, FinanceModel m)
        {
            string baseKey = Fingerprint.Key(piece), key = baseKey;
            for (int i = 2; sc.SeriesLauncher(key) != null; i++) key = baseKey + "-" + i.ToString(Inv);
            double k = 0;
            string anchor = key;
            var edited = sc.SeriesLauncher(markedKey);
            if (edited != null)
            {
                var from = sc.SeriesLauncher(edited.Anchor) ?? edited;
                foreach (var c in from.Copies) c.LaborShare = m.LaborShare(c.Part);
                double s = Fingerprint.ChangedShare(from.Copies, piece.Copies, m.SerialFpTol);
                double keep = Fingerprint.Keep(s, m.SerialResetPerShare);
                k = from.K * keep;
                anchor = from.Key;
                Debug.Log($"[Homestead] series: «{name}» is an edit of {edited.Key} (anchor {from.Key}, k {from.K:0.###}): changed share " +
                          $"{s:0.####}, keeps {keep:0.####} — new key {key}, k {k:0.###} (СЕР7)");
            }
            else
                Debug.Log($"[Homestead] series: new launcher «{name}» ({tonnes} t), key {key}, k 0");
            return sc.AddSeriesLauncher(key, k, anchor, tonnes, name, piece.Copies);
        }
        #endregion

        #region Marks of the copies in the editor
        void OnEditorLoad(ShipConstruct ship, KSP.UI.Screens.CraftBrowserDialog.LoadType type)
        {
            if (!Ready || ship?.parts == null) return;
            StartCoroutine(MarkLater(ship.parts.ToList(), type));
        }

        IEnumerator MarkLater(List<Part> loaded, KSP.UI.Screens.CraftBrowserDialog.LoadType type)
        {
            // one frame: the event comes right after the parts are spawned, before their Start, where B9PartSwitch,
            // InterstellarFuelSwitch and Kerbalism set their price and mass (Cr2-6)
            yield return null;
            try
            {
                Mark(loaded, type);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] series: the copies loaded ({type}) not marked as a launcher — they cost as other parts: {e}");
                ScreenMessages.PostScreenMessage(L("MarkFailed"), 8f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        static void Mark(List<Part> loaded, KSP.UI.Screens.CraftBrowserDialog.LoadType type)
        {
            var sc = FinanceScenario.Instance;
            var m = Model;
            var ship = EditorLogic.fetch?.ship;
            if (!Ready || ship == null) return;
            bool merge = type == KSP.UI.Screens.CraftBrowserDialog.LoadType.Merge;
            // Merge: the craft put in (its parts, alive and on the vessel or in the hand); Load: the whole vessel
            var parts = merge ? loaded.Where(p => p != null).ToList() : ship.parts.Where(p => p != null).ToList();
            if (parts.Count == 0) return;
            var l = Find(sc, ShipCopies.SeriesOfParts(parts, m), m.SerialFpTol);
            if (l == null)
            {
                // not a launcher: its copies keep the marks they came with (a ship with launchers in it); a craft wholly marked with
                // one key that is no launcher of the series is worth a line (an edit saved by the stock button outside the folder)
                var keys = parts.Select(p => Record(p)?.launcher ?? "").Distinct().ToList();
                if (merge && keys.Count == 1 && keys[0].Length > 0)
                    Debug.LogWarning($"[Homestead] series: a craft marked {keys[0]} merged, but it is no launcher of the series " +
                                     "(changed since, or saved outside the rocket folder) — its marks kept as they came");
                // a ship with a launcher in it: its series could not be counted in the frame of the load (the parts had not started),
                // and the editor's price label is drawn then — without the series, till the first change of the ship
                if (keys.Any(k => k.Length > 0))
                {
                    Refresh(ship);
                    GameEvents.onEditorShipModified.Fire(ship);
                }
                return;
            }
            int inst = 0;
            if (merge)
                inst = 1 + ship.parts.Concat(parts).Distinct().Where(p => p != null && !parts.Contains(p))
                    .Select(Record).Where(r => r != null && r.launcher == l.Key).Select(r => r.launcherInst).DefaultIfEmpty(0).Max();
            foreach (var p in parts)
            {
                var r = Record(p);
                if (r == null) continue;
                r.launcher = l.Key;
                r.launcherInst = inst;
            }
            Debug.Log(merge
                ? $"[Homestead] series: «{l.Name}» merged — {parts.Count} copies, key {l.Key}, copy {inst}, k {l.K:0.###} (СЕР10)"
                : $"[Homestead] series: «{l.Name}» loaded to be edited — {parts.Count} copies, key {l.Key} without a number (СЕР7, СЕР10)");
            GameEvents.onEditorShipModified.Fire(ship);   // its price changed: the editor's windows and our cache count it again
        }
        #endregion

        #region Pieces of a ship (stage 2: price, time, numbers)
        /// <summary>A copy of a launcher in a ship (Н-10).</summary>
        public sealed class Instance
        {
            public FinanceScenario.Launcher Launcher;
            public SeriesPiece2 Piece;
            /// <summary>S(k) of its launcher now.</summary>
            public double S;
            /// <summary>Its build work without the series, t (its copies' dry mass + a tonne a part, КЛВ1).</summary>
            public double Work;
        }

        /// <summary>The launcher pieces of a ship: copies of launchers (with their numbers) and pieces changed in the ship's craft.</summary>
        public sealed class Plan
        {
            public readonly List<Instance> Instances = new List<Instance>();
            public readonly List<SeriesPiece2> Changed = new List<SeriesPiece2>();
            /// <summary>The whole ship is one copy of a launcher (СЕР2: the queue refuses it).</summary>
            public bool WholeLauncher;

            public IEnumerable<KeyValuePair<double, double>> WorkAndSeries() =>
                Instances.Select(i => new KeyValuePair<double, double>(i.Work, i.S));

            public List<LauncherUse> Uses() => Instances.Count == 0 ? null
                : Instances.Select(i => new LauncherUse { Key = i.Launcher.Key, K = i.Launcher.K, Work = i.Work }).ToList();
        }

        /// <summary>The pieces of <paramref name="parts"/> (a ship's list, its order): marked copies cut into connected pieces of
        /// one key and number (СЕР10); a piece that is its launcher's fingerprint is a copy (renumbered: a second piece of a
        /// number and a piece without one get new numbers), else it was changed in the craft (СЕР12).</summary>
        public static Plan PlanOf(IList<Part> parts)
        {
            var plan = new Plan();
            var sc = FinanceScenario.Instance;
            var m = Model;
            if (!Ready || parts == null || parts.Count == 0) return plan;
            var marked = parts.Select(p =>
            {
                var r = Record(p);
                return new MarkedCopy { Parent = p?.parent != null ? parts.IndexOf(p.parent) : -1, Key = r?.launcher ?? "", Inst = r?.launcherInst ?? 0 };
            }).ToList();
            var pieces = LauncherPieces.Split(marked);
            if (pieces.Count == 0) return plan;
            var launcherOf = new Dictionary<SeriesPiece2, FinanceScenario.Launcher>();
            foreach (var pc in pieces)
            {
                var l = sc.SeriesLauncher(pc.Key);
                if (l == null) continue;
                var piece = ShipCopies.SeriesOfParts(pc.Copies.Select(i => parts[i]).ToList(), m);
                if (Fingerprint.Key(piece) != l.Key.Split('-')[0]) continue;
                Fingerprint.Match(piece.Copies, l.Copies, m.SerialFpTol, out var a, out var b);
                if (a.Count == 0 && b.Count == 0) launcherOf[pc] = l;
            }
            LauncherPieces.Renumber(pieces, pc => launcherOf.ContainsKey(pc));
            var rules = ShipRules.From(m);
            foreach (var pc in pieces)
            {
                if (!launcherOf.TryGetValue(pc, out var l))
                {
                    plan.Changed.Add(pc);
                    continue;
                }
                double dry = pc.Copies.Sum(i => (double)ShipCopies.SeriesOf(parts[i], m).Mass);
                plan.Instances.Add(new Instance
                {
                    Launcher = l, Piece = pc, S = Homestead.Finance.Core.Experience.Series(m, l.K), Work = rules.BuildWork(dry, pc.Copies.Count),
                });
            }
            plan.WholeLauncher = plan.Instances.Count == 1 && plan.Instances[0].Piece.Copies.Count == parts.Count;
            return plan;
        }

        /// <summary>S(k) of each copy of a launcher in the editor's vessel (the price module reads it, Н-11); counted again on
        /// every change of the vessel and after a «Merge» or «Load» marks its copies.</summary>
        static readonly Dictionary<Part, double> editorSeries = new Dictionary<Part, double>();

        /// <summary>The pieces of the editor's vessel <paramref name="ship"/> counted again into the cache of the price module.</summary>
        public static Plan Refresh(ShipConstruct ship)
        {
            editorSeries.Clear();
            if (ship?.parts == null || !HighLogic.LoadedSceneIsEditor) return new Plan();
            var plan = PlanOf(ship.parts);
            foreach (var i in plan.Instances)
                foreach (int c in i.Piece.Copies)
                    editorSeries[ship.parts[c]] = i.S;
            return plan;
        }

        /// <summary>The series of a part in the editor: S(k) of the launcher it is a copy of; false — not a launcher's copy.</summary>
        public static bool SeriesOf(Part p, out double s) => editorSeries.TryGetValue(p, out s);

        /// <summary>Rules СЕР10 (Cr2-8): the pieces' numbers into the craft of the list (its PART nodes are the ship's parts in
        /// order), changed pieces without marks — the liftoff counts by these.</summary>
        public static void WriteMarks(ConfigNode craft, IList<Part> parts, Plan plan)
        {
            if (craft == null || plan == null || plan.Instances.Count + plan.Changed.Count == 0) return;
            var nodes = craft.GetNodes("PART");
            if (nodes.Length != parts.Count)
            {
                Debug.LogWarning($"[Homestead] series: the craft has {nodes.Length} parts, the vessel {parts.Count} — the launcher marks not " +
                                 "written (its launchers give no series at the liftoff)");
                return;
            }
            void Set(int i, string key, int inst)
            {
                foreach (var mn in nodes[i].GetNodes("MODULE"))
                    if (mn.GetValue("name") == ShipCopies.ModuleName)
                    {
                        mn.SetValue("launcher", key, true);
                        mn.SetValue("launcherInst", inst.ToString(Inv), true);
                    }
            }
            foreach (var i in plan.Instances)
                foreach (int c in i.Piece.Copies) Set(c, i.Launcher.Key, i.Piece.NewInst);
            foreach (var pc in plan.Changed)
                foreach (int c in pc.Copies) Set(c, "", 0);
        }

        static Homestead_PartRecord Record(Part p) => p?.Modules.GetModule<Homestead_PartRecord>();
        #endregion

        #region LauncherRating
        /// <summary>LauncherRating saved the editor's vessel as a launcher (Н-7). Static: bound once a game session.</summary>
        static void OnLauncherSaved(string path, ShipConstruct ship, int tonnes)
        {
            savedByButton.Add(path);
            var sc0 = FinanceScenario.Instance;
            if (Finances.Enabled && Model != null && sc0 != null && !sc0.SeriesReadable)
                throw new InvalidOperationException("the launchers' series of this save could not be read (see the error at load): this launcher gets no series");
            if (!Ready || ship?.parts == null || ship.parts.Count == 0) return;
            var sc = FinanceScenario.Instance;
            var m = Model;
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            try
            {
                var piece = ShipCopies.SeriesOfParts(ship.parts, m);
                var l = Find(sc, piece, m.SerialFpTol);
                if (l == null)
                {
                    var works = piece.Copies.ToDictionary(c => c.Id, c => c.Work);
                    string marked = Heaviest(ship.parts.Select(p => new KeyValuePair<string, double>(
                        string.IsNullOrEmpty(Record(p)?.launcher) ? null : Record(p).launcher,
                        works.TryGetValue(p.persistentId.ToString(Inv), out double w) ? w : 0)));
                    l = Register(sc, piece, marked, tonnes, name, m);
                }
                l.Tonnes = tonnes;
                l.Name = name;
                l.ByStock = false;   // rated and saved by the button now
                // the file was written before this event, its marks are of the key opened before the edit: the editor's copies
                // take the key saved, so the next «Load» of it is this key (Cr2-7)
                foreach (var p in ship.parts)
                {
                    var r = Record(p);
                    if (r == null) continue;
                    r.launcher = l.Key;
                    r.launcherInst = 0;
                }
                if (filesSave == HighLogic.SaveFolder)
                    files[path] = new FileEntry { Path = path, Name = name, Tonnes = tonnes, Key = l.Key, Written = File.GetLastWriteTimeUtc(path) };
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] series: the launcher saved as {path} not taken into the series: {e}");
                throw;   // LauncherRating says it under its button
            }
        }

        /// <summary>СЕР9 in LauncherRating's window: the first part a launcher may not hold; null — none.</summary>
        static string SaveCheck(ShipConstruct ship)
        {
            if (!Ready || ship?.parts == null) return null;
            return ShipCopies.PayloadPart(ship.parts, Model);
        }
        #endregion

        #region MCP (tests)
        /// <summary>For tests: the marks of the editor's copies, one a line «index part launcher inst».</summary>
        public static string McpMarks()
        {
            var ship = EditorLogic.fetch?.ship;
            if (ship == null) return "no editor";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < ship.parts.Count; i++)
            {
                var r = Record(ship.parts[i]);
                sb.Append(i).Append(' ').Append(ship.parts[i].partInfo?.name).Append(' ').Append(r?.launcher ?? "-").Append(' ')
                  .Append(r?.launcherInst.ToString(Inv) ?? "-").Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>For tests: the files of the folder as read, one a line «name tonnes key | not a launcher | by stock».</summary>
        public static string McpFiles()
        {
            ReadFolder();
            return string.Join("\n", Files.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f =>
                $"{f.Name} {f.Tonnes} {f.Key ?? "-"} | {f.NotLauncher ?? ""} | {(f.ByStock ? "stock" : "")}"));
        }
        #endregion
    }
}
