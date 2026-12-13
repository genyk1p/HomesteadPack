using System.Globalization;

namespace FlightSheet
{
    /// <summary>
    /// SurveyedLanding's ban, as its own settings say (node SURVEYED_LANDING of GameData/SurveyedLanding/Settings.cfg, read from
    /// the game database — no dependency on that mod): on — an autopilot does not land at a target without SCANsat's
    /// high-resolution altimetry <see cref="MarginKm"/> around it, so «Set target» takes spots only there. No such node
    /// (the mod is not installed) or Enabled = false — no limit.
    /// </summary>
    internal static class Ban
    {
        private static bool _loaded, _active;
        private static double _marginKm = 1.0;

        public static bool Active
        {
            get
            {
                Load();
                return _active;
            }
        }

        public static double MarginKm
        {
            get
            {
                Load();
                return _marginKm;
            }
        }

        private static void Load()
        {
            if (_loaded)
                return;
            _loaded = true;
            ConfigNode[] nodes = GameDatabase.Instance.GetConfigNodes("SURVEYED_LANDING");
            if (nodes == null || nodes.Length == 0)
            {
                Log.Info("no SurveyedLanding: landing spots in any biome-scanned ground");
                return;
            }
            ConfigNode node = nodes[0];
            string enabled = node.GetValue("Enabled");
            _active = enabled == null || !bool.TryParse(enabled, out bool on) || on;
            string margin = node.GetValue("MarginKm");
            if (margin != null)
            {
                if (double.TryParse(margin, NumberStyles.Float, CultureInfo.InvariantCulture, out double km) && km >= 0.0)
                    _marginKm = km;
                else
                    Log.Warning($"SurveyedLanding's MarginKm = {margin} is not a number of 0 or more, {_marginKm} km taken");
            }
            Log.Info(_active
                ? $"SurveyedLanding's ban is on: landing spots only with high-resolution altimetry {_marginKm} km around"
                : "SurveyedLanding's ban is off: landing spots in any biome-scanned ground");
        }
    }
}
