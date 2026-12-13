using System.Collections.Generic;
using Homestead.Ships.Core;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// The open edit of a ship of the store (todo/refit-tz.md Р6; rules РЕД1, РЕД2): one at a time, not saved — leaving the
    /// editor (to the Space Center, the menu, a loaded save) ends it and the ship of the store stays as it was. «Load» of
    /// another craft and a switch VAB <-> SPH keep it (they happen in the same scene). While it is open its ship is locked:
    /// no rollout, maintenance, scrap or second edit (refit-C3-r2), else a rollout in the editor would change the craft of the
    /// store the edit counts from.
    /// </summary>
    internal static class RefitSession
    {
        /// <summary>The ship of the store being edited, null — no edit.</summary>
        public static string ShipId { get; private set; }
        public static string Name { get; private set; }
        /// <summary>The building the edit was opened in.</summary>
        public static bool Sph { get; private set; }
        /// <summary>A copy of the craft of the store when the edit was opened, before any top-up: the base of the records,
        /// wear and resources of the old copies (РЕД4, refit-B3).</summary>
        public static ConfigNode Store { get; private set; }
        /// <summary>The craft of the store then, as text: «Строить правку» is refused if the store has another one now (a
        /// rollout's top-up, another edit). Text, not the node: the scenario reads its crafts again at every scene.</summary>
        public static string StoreText { get; private set; }
        /// <summary>The ship's record then (a rollout, a maintenance or a top-up since — refused too).</summary>
        public static bool Flown { get; private set; }
        public static bool Serviced { get; private set; }
        public static double TopUpPrice { get; private set; }

        /// <summary>The craft the editor opened, as text («no changes», РЕД2 а), and the old copies, taken once a session.</summary>
        public static string OpenedText;
        public static List<RefitCopy> Old;
        public static List<ConfigNode> OldNodes;
        public static bool Taken;
        /// <summary>The switches «Заменить новой» of the window: numbers of old copies (РЕД17).</summary>
        public static readonly HashSet<uint> Replace = new HashSet<uint>();

        public static bool Active => ShipId != null;

        /// <summary>
        /// Our mod BatteryAging gives every part loaded into the editor a new battery (a craft file must not pass a flown
        /// battery to a new ship); in an edit the old copies keep theirs: its static hook
        /// ModuleBatteryAging.KeepWearInEditor is set to <see cref="Active"/>, by name (the mod may be missing). A new copy
        /// of the edit gets a new battery from ShipCopies.ResetPart.
        /// </summary>
        public static void LinkBatteryAging()
        {
            var t = HarmonyLib.AccessTools.TypeByName("BatteryAging.ModuleBatteryAging");
            if (t == null) return;   // the mod is not installed
            var f = HarmonyLib.AccessTools.Field(t, "KeepWearInEditor");
            if (f == null || !f.IsStatic || f.FieldType != typeof(System.Func<bool>))
            {
                Debug.LogWarning("[Homestead] refit: BatteryAging has no static KeepWearInEditor — an edit in the editor shows the old copies' batteries as new (they keep theirs in the store)");
                return;
            }
            f.SetValue(null, (System.Func<bool>)(() => Active));
        }
        /// <summary>Real time of <see cref="Begin"/> (an edit whose editor never came ends, FinanceScenario.Update).</summary>
        public static float BegunAt { get; private set; }

        public static void Begin(ShipEntry s, ConfigNode store)
        {
            ShipId = s.Id;
            Name = s.Name;
            BegunAt = Time.realtimeSinceStartup;
            Sph = s.Sph;
            Store = store.CreateCopy();
            StoreText = ShipCopies.Flat(store);
            Flown = s.Flown;
            Serviced = s.Serviced;
            TopUpPrice = s.TopUpPrice;
            OpenedText = null;
            Old = null;
            OldNodes = null;
            Taken = false;
            Replace.Clear();
            Debug.Log($"[Homestead] refit: the edit of «{s.Name}» opens ({(s.Sph ? "SPH" : "VAB")})");
        }

        public static void End(string why)
        {
            if (!Active) return;
            Debug.Log($"[Homestead] refit: the edit of «{Name}» ends: {why}");
            ShipId = null;
            Name = null;
            Store = null;
            StoreText = null;
            OpenedText = null;
            Old = null;
            OldNodes = null;
            Taken = false;
            Replace.Clear();
        }

        /// <summary>The old copies with the window's switches «Заменить новой» set.</summary>
        public static List<RefitCopy> OldWithSwitches()
        {
            var list = new List<RefitCopy>();
            if (Old == null) return list;
            foreach (var c in Old)
            {
                c.Replace = Replace.Contains(c.Id) && c.Id != 0;
                list.Add(c);
            }
            return list;
        }
    }
}
