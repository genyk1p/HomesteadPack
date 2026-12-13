using System;
using System.Globalization;

namespace CryoCooling
{
    /// <summary>GameData/CryoCooling/Settings.cfg, node CRYOCOOLING. Read once at the main menu.</summary>
    internal static class Settings
    {
        /// <summary>
        /// Test build: saving is refused outside test saves (folders mcp_*). The patch changes every cryo tank and
        /// radiator; a career loaded with it and saved before the save migration (todo/cooling-unification.md, step 2)
        /// would lose its SystemHeat tanks' state. Set false only when the player installs the mod for good.
        /// </summary>
        public static bool TestBuild = true;

        /// <summary>Charge of the whole vessel at or below which cooling switches itself off (0..1).</summary>
        public static double OffFraction = Core.GuardLogic.OffFraction;

        /// <summary>Charge at or above which cooling the guard switched off comes back, while charging (0..1).</summary>
        public static double OnFraction = Core.GuardLogic.OnFraction;

        private static bool _loaded;

        /// <summary>
        /// Reads the settings once. Called from the main menu (Loader) and from GetInfo, which runs earlier, while parts
        /// are compiled on the loading screen — GameDatabase already holds Settings.cfg then.
        /// </summary>
        public static void Load()
        {
            if (_loaded || GameDatabase.Instance == null)
                return;
            _loaded = true;
            ConfigNode node = null;
            foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("CRYOCOOLING"))
                node = n;
            if (node == null)
            {
                Log.Warning("Settings.cfg (CRYOCOOLING) not found, defaults used: test build, off at 25 %, on at 60 %");
                return;
            }
            if (bool.TryParse(node.GetValue("TestBuild"), out bool test))
                TestBuild = test;
            OffFraction = Percent(node, "OffPercent", OffFraction);
            OnFraction = Percent(node, "OnPercent", OnFraction);
            if (OnFraction <= OffFraction)
            {
                Log.Warning($"OnPercent ({OnFraction * 100:F0}) must be above OffPercent ({OffFraction * 100:F0}); defaults 25/60 used");
                OffFraction = Core.GuardLogic.OffFraction;
                OnFraction = Core.GuardLogic.OnFraction;
            }
            Log.Info($"settings: test build {TestBuild}, cooling off at {OffFraction * 100:F0} %, back on at {OnFraction * 100:F0} %");
        }

        private static double Percent(ConfigNode node, string key, double fallback)
        {
            string text = node.GetValue(key);
            if (text == null)
                return fallback;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value > 0 && value < 100)
                return value / 100.0;
            Log.Warning($"{key} = {text} is not a percentage between 0 and 100, {fallback * 100:F0} used");
            return fallback;
        }

        public static bool IsTestFolder(string folder) =>
            folder != null && folder.StartsWith("mcp_", StringComparison.OrdinalIgnoreCase);
    }
}
