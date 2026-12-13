using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// One piece of experience as measured (Д-fin-11, ФН34, Ф7): GameData/Homestead/Finance/PieceDry.cfg, node HOMESTEAD_PIECE_DRY.
    /// «piece = part,dry,hash» — a part whose copy as the VAB places it from its list has a dry price other than the config's
    /// (ShipCopies.ConfigDry): B9 tanks whose fuel the switch puts on a copy only, parts a price module makes dearer. «same =
    /// part,hash» — a part whose copy was measured equal to its config. Written by the measurement in the game
    /// (ShipCopies.McpPieceSweep, into PluginData; copied into the mod by hand). A part not in the table (a new mod), or whose
    /// config changed since (<see cref="Hash"/>: what decides its price — a mod update), counts by its config, with one warning
    /// each: the measurement is to be run again.
    /// </summary>
    internal static class PieceTable
    {
        public const string NodeName = "HOMESTEAD_PIECE_DRY";

        /// <summary>By part name: the measured dry price (NaN for «same» — the config's) and the hash of the config it was measured on.</summary>
        static Dictionary<string, (double dry, string hash)> table;
        static readonly HashSet<string> warned = new HashSet<string>();

        static void Load()
        {
            table = new Dictionary<string, (double, string)>();
            try
            {
                var nodes = GameDatabase.Instance?.GetConfigNodes(NodeName);
                if (nodes == null || nodes.Length == 0)
                {
                    Debug.LogWarning($"[Homestead] experience: no {NodeName} (Finance/PieceDry.cfg) — every part counts its piece by its config");
                    return;
                }
                int pieces = 0, same = 0;
                foreach (var n in nodes)
                {
                    foreach (string v in n.GetValues("piece"))
                    {
                        var p = v.Split(',');
                        if (p.Length != 3 || p[2].Trim().Length == 0 || p[0].Trim().Length == 0
                            || !double.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double dry))
                        {
                            Debug.LogWarning($"[Homestead] experience: {NodeName}: «piece = {v}» not read (part,dry,hash) — that part counts by its config");
                            continue;
                        }
                        table[p[0].Trim()] = (dry, p[2].Trim());
                        pieces++;
                    }
                    foreach (string v in n.GetValues("same"))
                    {
                        var p = v.Split(',');
                        if (p.Length != 2 || p[0].Trim().Length == 0 || p[1].Trim().Length == 0)
                        {
                            Debug.LogWarning($"[Homestead] experience: {NodeName}: «same = {v}» not read (part,hash)");
                            continue;
                        }
                        table[p[0].Trim()] = (double.NaN, p[1].Trim());
                        same++;
                    }
                }
                Debug.Log($"[Homestead] experience: measured pieces read: {pieces} other than the config's, {same} as the config's");
            }
            catch (Exception e)
            {
                table.Clear();
                Debug.LogError($"[Homestead] experience: {NodeName} not read — every part counts its piece by its config: {e}");
            }
        }

        /// <summary>The measured dry price of one piece of the part, if the table has one other than the config's for the part's
        /// config as it is now. False — count by the config (warned once when the part was not measured on this config).</summary>
        public static bool TryGet(AvailablePart info, out double dry)
        {
            dry = 0;
            if (table == null) Load();
            if (info == null) return false;
            if (!table.TryGetValue(info.name, out var e))
            {
                if (table.Count > 0 && warned.Add(info.name))
                    Debug.LogWarning($"[Homestead] experience: {info.name} was not measured — its piece counts by its config until the " +
                                     "measurement is run again (MCP: ShipCopies.McpPieceSweep, Finance/PieceDry.cfg)");
                return false;
            }
            string now;
            try
            {
                now = Hash(info);
            }
            catch (Exception ex)
            {
                if (warned.Add(info.name))
                    Debug.LogWarning($"[Homestead] experience: {info.name}: its config could not be hashed — counted by its config: {ex.Message}");
                return false;
            }
            if (now != e.hash)
            {
                if (warned.Add(info.name))
                    Debug.LogWarning($"[Homestead] experience: {info.name} changed since its piece was measured — counted by its config " +
                                     "until the measurement is run again (MCP: ShipCopies.McpPieceSweep, Finance/PieceDry.cfg)");
                return false;
            }
            if (double.IsNaN(e.dry)) return false;   // measured: as its config
            dry = e.dry;
            return true;
        }

        /// <summary>
        /// What decides a copy's dry price in the part's config, the same in any language: its cost and, in its MODULE and
        /// RESOURCE nodes at any depth, the node names, the «name» values and the values that are numbers or yes/no (lists of
        /// them too, «0.5,1;2»). Free text is left out: the game puts the current language's text into every «#LOC_…» value when
        /// it loads the configs (a converter's name, a B9 subtype's title), and GameData/zzz_RuDescriptions patches B9 subtype
        /// titles inside MODULE nodes — a hash over them would call the part «changed» in another language or after a
        /// retranslation. 16 hex digits of MD5.
        /// </summary>
        public static string Hash(AvailablePart info)
        {
            var c = info.partConfig;
            var sb = new StringBuilder(c?.GetValue("cost") ?? info.cost.ToString(CultureInfo.InvariantCulture));
            if (c != null)
                foreach (ConfigNode n in c.nodes)
                    if (n.name == "MODULE" || n.name == "RESOURCE")
                        Append(sb, n);
            using (var md5 = MD5.Create())
            {
                var h = md5.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                var hex = new StringBuilder(16);
                for (int i = 0; i < 8; i++) hex.Append(h[i].ToString("x2"));
                return hex.ToString();
            }
        }

        static void Append(StringBuilder sb, ConfigNode n)
        {
            sb.Append('\n').Append(n.name).Append('{');
            foreach (ConfigNode.Value v in n.values)
                if (v.name == "name" || NumbersOrFlags(v.value))
                    sb.Append('\n').Append(v.name).Append('=').Append(v.value);
            foreach (ConfigNode child in n.nodes)
                Append(sb, child);
            sb.Append('}');
        }

        static readonly char[] ListSeparators = { ',', ';', ' ', '\t' };

        /// <summary>The value is a number, yes/no, or a list of them — nothing a language changes.</summary>
        static bool NumbersOrFlags(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            var tokens = value.Split(ListSeparators, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) return false;
            foreach (var t in tokens)
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out _) && !bool.TryParse(t, out _))
                    return false;
            return true;
        }
    }
}
