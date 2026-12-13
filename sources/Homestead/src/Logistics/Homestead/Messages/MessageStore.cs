using System;
using System.Globalization;
using System.IO;
using Homestead.Messages.Core;
using UnityEngine;

namespace Homestead.Messages
{
    /// <summary>
    /// The hidden kinds of messages, per saved game, in GameData/Homestead/PluginData/MessageFilter.cfg (not in the save:
    /// written at the click, so neither a quit without saving nor a quickload brings a hidden message back; ModuleManager
    /// skips PluginData). A node SAVE { folder = the save's folder; seed = the game's seed; HIDE { kind, loose, vessel,
    /// vesselName, text } ... } a game. A new game in the folder of an old one (another seed) does not take its list. The
    /// log of the session belongs to one game: another game loaded empties it. A file that cannot be read is never written
    /// over (the other games' lists are in it): the window says so (<see cref="Failed"/>), hidden kinds hold only while this game
    /// stays loaded (another game or the main menu forgets them).
    /// </summary>
    public static class MessageStore
    {
        static string FilePath => Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "Homestead", "PluginData", "MessageFilter.cfg");

        static ConfigNode root;
        static bool readFailed;
        /// <summary>The game followed: its save folder ("" in the main menu; null before the first call) and seed.</summary>
        static string folder, seed;
        /// <summary>This game's list could not be read: writing would lose it.</summary>
        static bool blocked;

        /// <summary>The hidden kinds of the game now loaded (empty before a game is loaded).</summary>
        public static MessageFilter Filter { get; } = new MessageFilter();

        /// <summary>The file could not be read or written: what is hidden now comes back once this game is left.</summary>
        public static bool Failed { get; private set; }

        /// <summary>Follow the loaded game: another one — its hidden kinds read, the log emptied.</summary>
        public static void Follow()
        {
            var game = HighLogic.CurrentGame;
            var now = game != null ? HighLogic.SaveFolder ?? "" : "";
            var nowSeed = game != null ? game.Seed.ToString(CultureInfo.InvariantCulture) : "";
            if (now == folder && nowSeed == seed) return;
            folder = now;
            seed = nowSeed;
            blocked = false;
            MessageHub.Log.Clear();
            Filter.Clear();
            if (folder.Length == 0) return;
            try
            {
                Read();
            }
            catch (Exception e)
            {
                blocked = true;
                Failed = true;
                Filter.Clear();
                Debug.LogError($"[Homestead] messages: hidden kinds of save «{folder}» not read from {FilePath}; none hidden, the file " +
                               $"is not written in this game session: {e}");
            }
        }

        static void Read()
        {
            if (readFailed)
            {
                blocked = true;
                return;
            }
            var save = SaveNode(false);
            if (save == null) return;
            var savedSeed = save.GetValue("seed");
            if (!string.IsNullOrEmpty(savedSeed) && savedSeed != seed)
            {
                // a new game in the folder of an old one: the old list is not its own (rewritten at its first hide)
                Debug.LogWarning($"[Homestead] messages: save folder «{folder}» holds another game now (seed {seed}, the list was " +
                                 $"made in {savedSeed}): its {save.GetNodes("HIDE").Length} hidden kinds are dropped");
                Root.RemoveNode(save);
                return;
            }
            int bad = 0;
            foreach (var n in save.GetNodes("HIDE"))
            {
                var kind = n.GetValue("kind");
                uint vessel = 0;
                var v = n.GetValue("vessel");
                if (string.IsNullOrEmpty(kind) || v != null && !uint.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out vessel))
                {
                    bad++;
                    continue;
                }
                Filter.Hide(kind, n.GetValue("loose"), vessel, n.GetValue("vesselName") ?? "", n.GetValue("text") ?? "");
            }
            if (bad > 0)
                Debug.LogError($"[Homestead] messages: {bad} hidden kinds of save «{folder}» in {FilePath} unreadable (no kind or a " +
                               "bad vessel id), skipped: those messages show again");
        }

        /// <summary>Write the hidden kinds of the loaded game (the other games' nodes kept). False — not written (logged,
        /// <see cref="Failed"/> set: the window says so).</summary>
        public static bool Save()
        {
            Follow();
            if (string.IsNullOrEmpty(folder)) return true;
            if (readFailed || blocked)
            {
                Failed = true;
                Debug.LogError($"[Homestead] messages: {FilePath} could not be read, not written over (it holds the other games' " +
                               "lists); what is hidden now comes back once this game is left — fix or delete the file");
                return false;
            }
            try
            {
                var save = SaveNode(true);
                save.SetValue("seed", seed, true);
                save.RemoveNodes("HIDE");
                foreach (var h in Filter.All)
                {
                    var n = save.AddNode("HIDE");
                    n.AddValue("kind", h.Kind);
                    if (!string.IsNullOrEmpty(h.Loose)) n.AddValue("loose", h.Loose);
                    n.AddValue("vessel", h.Vessel.ToString(CultureInfo.InvariantCulture));
                    n.AddValue("vesselName", h.VesselName ?? "");
                    n.AddValue("text", h.Text ?? "");
                }
                if (save.CountNodes == 0) Root.RemoveNode(save);
                if (Root.CountNodes == 0 && Root.CountValues == 0)
                {
                    // nothing hidden in any game: no file (KSP does not load an empty one back)
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                }
                else
                {
                    // written beside, then copied over: a crash while writing leaves the old file whole
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    var tmp = FilePath + ".tmp";
                    if (!Root.Save(tmp)) throw new IOException("ConfigNode.Save refused " + tmp);
                    File.Copy(tmp, FilePath, true);
                    File.Delete(tmp);
                }
                Failed = false;
                return true;
            }
            catch (Exception e)
            {
                Failed = true;
                Debug.LogError($"[Homestead] messages: hidden kinds not saved ({FilePath}), they hold only while this game stays loaded: {e}");
                return false;
            }
        }

        static ConfigNode Root
        {
            get
            {
                if (root != null) return root;
                root = new ConfigNode();
                if (!File.Exists(FilePath)) return root;
                try
                {
                    if (Blank(File.ReadAllLines(FilePath))) return root;   // an empty file: nothing hidden
                    var loaded = ConfigNode.Load(FilePath);
                    if (loaded != null) root = loaded;
                    else
                    {
                        readFailed = Failed = true;
                        Debug.LogError($"[Homestead] messages: {FilePath} unreadable: no message is hidden, the file is left as it is");
                    }
                }
                catch (Exception e)
                {
                    readFailed = Failed = true;
                    Debug.LogError($"[Homestead] messages: hidden kinds not read ({FilePath}), the file is left as it is: {e}");
                }
                return root;
            }
        }

        static bool Blank(string[] lines)
        {
            foreach (var l in lines)
            {
                var t = l.Trim();
                if (t.Length > 0 && !t.StartsWith("//")) return false;
            }
            return true;
        }

        static ConfigNode SaveNode(bool create)
        {
            foreach (var n in Root.GetNodes("SAVE"))
                if (n.GetValue("folder") == folder) return n;
            if (!create) return null;
            var node = Root.AddNode("SAVE");
            node.AddValue("folder", folder);
            return node;
        }
    }
}
