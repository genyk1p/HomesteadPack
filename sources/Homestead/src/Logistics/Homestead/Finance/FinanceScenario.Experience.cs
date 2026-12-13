using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// Experience of parts (step 3, todo/finance-module-tz.md Ф-15; rules ФН32–ФН34, ФН68): how many pieces of each part have
    /// flown — a fractional counter by the game's part name, by part + recipe for a module of a colony
    /// (<see cref="Core.Experience.Key"/>). It grows once per copy at the first confirmed liftoff of its ship
    /// (Ships.ShipCopies.MarkFlown, called by LaunchFeeModule) and is never taken back: a revert loads the scenario as it was
    /// (T4). The price module reads it in the editor (Homestead_PartRecord).
    /// </summary>
    public partial class FinanceScenario
    {
        readonly Dictionary<string, double> pieces = new Dictionary<string, double>();
        /// <summary>The saved EXPERIENCE node when it could not be read: written back as it was, never replaced by an empty one.</summary>
        ConfigNode unreadExperience;

        /// <summary>Pieces of a part flown so far (0 for a part never flown).</summary>
        public double Pieces(string key) => key != null && pieces.TryGetValue(key, out double n) ? n : 0;

        /// <summary>Adds flown pieces (ФН33): a ship's copies at its liftoff; later a module the construction department put up
        /// on Kerbin (ФН42), when it is ready.</summary>
        public void AddPieces(IEnumerable<KeyValuePair<string, double>> flown)
        {
            foreach (var kv in flown)
                if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0 && !double.IsInfinity(kv.Value))
                    pieces[kv.Key] = Pieces(kv.Key) + kv.Value;
        }

        /// <summary>All counters, for the log and the tests through MCP.</summary>
        public IEnumerable<KeyValuePair<string, double>> AllPieces => pieces;

        void LoadExperience(ConfigNode node)
        {
            pieces.Clear();
            unreadExperience = null;
            var en = node.GetNode("EXPERIENCE");
            if (en == null) return;
            try
            {
                foreach (var pn in en.GetNodes("PART"))
                {
                    string key = pn.GetValue("name");
                    double n = Saved(pn, "pieces", 0);
                    if (string.IsNullOrEmpty(key) || !(n > 0)) continue;
                    key = Ships.ShipCopies.KeyNow(key);
                    pieces[key] = Pieces(key) + n;
                }
            }
            catch (Exception e)
            {
                pieces.Clear();
                unreadExperience = en.CreateCopy();
                Debug.LogError($"[Homestead] experience: the counters of parts not read — the saved ones are kept as they are, the " +
                               $"prices in the editor are first prices until the game is loaded again: {e}");
            }
        }

        void SaveExperience(ConfigNode node)
        {
            if (unreadExperience != null)
            {
                node.AddNode("EXPERIENCE", unreadExperience.CreateCopy());
                return;
            }
            var en = node.AddNode("EXPERIENCE");
            foreach (var kv in pieces.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var pn = en.AddNode("PART");
                pn.AddValue("name", kv.Key);
                pn.AddValue("pieces", kv.Value.ToString("R", CultureInfo.InvariantCulture));
            }
        }
    }
}
