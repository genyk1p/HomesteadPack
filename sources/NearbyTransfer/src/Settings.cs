using System;
using System.Collections.Generic;
using System.Linq;
using KSP.Localization;
using UnityEngine;

namespace NearbyTransfer
{
    /// <summary>The game's difficulty settings, page «Перелив ресурсов»: how far from the active vessel the transfer reaches
    /// (Konstruction's setting, 50–1000 m, 250 by default).</summary>
    public class TransferOptions : GameParameters.CustomParameterNode
    {
        public const int DefaultRadius = 250;

        public override string Title => Localizer.Format("#LOC_NearbyTransfer_Set_Title");
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        public override string Section => "NearbyTransfer";
        public override string DisplaySection => "#LOC_NearbyTransfer_Set_Section";
        public override int SectionOrder => 1;
        public override bool HasPresets => false;

        [GameParameters.CustomIntParameterUI("#LOC_NearbyTransfer_Set_Radius", minValue = 50, maxValue = 1000, stepSize = 50,
            toolTip = "#LOC_NearbyTransfer_Set_Radius_Tip")]
        public int radius = DefaultRadius;

        static bool radiusFailed;

        /// <summary>The radius of the loaded game, metres.</summary>
        public static int Radius
        {
            get
            {
                try
                {
                    return HighLogic.CurrentGame?.Parameters?.CustomParams<TransferOptions>()?.radius ?? DefaultRadius;
                }
                catch (Exception e)
                {
                    if (!radiusFailed)
                    {
                        radiusFailed = true;
                        Log.Error($"the range setting is not read, {DefaultRadius} m is used (logged once): {e}");
                    }
                    return DefaultRadius;
                }
            }
        }
    }

    /// <summary>GameData/NearbyTransfer/Settings.cfg, node NEARBY_TRANSFER: the part modules that make a vessel a shipyard —
    /// a shipyard's transfers need no docking ports. Empty in this build (no shipyard parts).</summary>
    internal static class Settings
    {
        public static HashSet<string> ShipyardModules = new HashSet<string>();
        static bool loaded;

        public static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                ConfigNode node = GameDatabase.Instance.GetConfigNodes("NEARBY_TRANSFER").FirstOrDefault();
                if (node == null)
                    Log.Warning("no NEARBY_TRANSFER node (GameData/NearbyTransfer/Settings.cfg missing?): no shipyard exemptions");
                string modules = node?.GetValue("ShipyardModules");
                if (modules != null)
                    ShipyardModules = new HashSet<string>(modules.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries));
                Log.Info($"shipyard modules: {(ShipyardModules.Count > 0 ? string.Join(", ", ShipyardModules) : "none")}");
            }
            catch (Exception e)
            {
                Log.Error($"Settings.cfg not read, no shipyard exemptions: {e}");
            }
        }
    }

    internal static class Log
    {
        public static void Info(string s) => Debug.Log("[NearbyTransfer] " + s);
        public static void Warning(string s) => Debug.LogWarning("[NearbyTransfer] " + s);
        public static void Error(string s) => Debug.LogError("[NearbyTransfer] " + s);
    }
}
