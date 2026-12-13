using System.Globalization;

namespace SurveyedLanding
{
    /// <summary>Numbers from GameData/SurveyedLanding/Settings.cfg (node SURVEYED_LANDING), read once after loading.</summary>
    internal static class Settings
    {
        /// <summary>The ban and «land somewhere» picking a surveyed spot. Off: the window still lists the spots.</summary>
        public static bool Enabled = true;

        /// <summary>A target is surveyed when every SCANsat cell this far around it has the high-resolution altimetry, km.</summary>
        public static double MarginKm = 1.0;

        /// <summary>Spots listed per biome and the least distance between two of them, km.</summary>
        public static int SpotsPerBiome = 5;
        public static double SpotSpacingKm = 5.0;

        /// <summary>At most this many surveyed 1° cells of a biome are checked for flat ground.</summary>
        public static int MaxSpotCells = 400;

        /// <summary>Slope is measured over this distance and over 4x of it, m (the worse of the two counts).</summary>
        public static double SlopeBaseMetres = 25.0;

        /// <summary>The roughness of a spot is the worst slope within this distance around it, m (room for a miss).</summary>
        public static double RoughRadiusMetres = 300.0;

        /// <summary>«Land somewhere» takes only a spot this flat or flatter, degrees.</summary>
        public static double MaxSlope = 10.0;

        /// <summary>«Land somewhere» on a suborbital path: no spot farther than this from the impact point, km.</summary>
        public static double MaxDivertKm = 20.0;

        /// <summary>«Land somewhere» from orbit looks for a spot under this many orbits of the ground track ahead.</summary>
        public static double TrackOrbits = 2.0;

        /// <summary>Margin added to the Δv of a suborbital divert before comparing it with the vessel's, %.</summary>
        public static double DvReserve = 10.0;

        /// <summary>The tech tree node of the part telling about the window and the ban (Parts/Feature.cfg); "" — no part.</summary>
        public static string FeatureTech = "unmannedTech";

        private static bool _loaded;

        public static void Load()
        {
            if (_loaded)
                return;
            _loaded = true;
            ConfigNode[] nodes = GameDatabase.Instance.GetConfigNodes("SURVEYED_LANDING");
            if (nodes == null || nodes.Length == 0)
            {
                Log.Warning("no SURVEYED_LANDING node (Settings.cfg): the defaults");
                return;
            }
            ConfigNode node = nodes[0];
            string enabled = node.GetValue("Enabled");
            if (enabled != null)
            {
                if (bool.TryParse(enabled, out bool on))
                    Enabled = on;
                else
                    Log.Warning($"Settings.cfg: Enabled = {enabled} is not true or false, kept {Enabled}");
            }
            Read(node, "MarginKm", ref MarginKm);
            Read(node, "SpotsPerBiome", ref SpotsPerBiome);
            Read(node, "SpotSpacingKm", ref SpotSpacingKm);
            Read(node, "MaxSpotCells", ref MaxSpotCells);
            Read(node, "SlopeBaseMetres", ref SlopeBaseMetres, true);
            Read(node, "RoughRadiusMetres", ref RoughRadiusMetres, true);
            Read(node, "MaxSlope", ref MaxSlope);
            Read(node, "MaxDivertKm", ref MaxDivertKm);
            Read(node, "TrackOrbits", ref TrackOrbits, true);
            Read(node, "DvReserve", ref DvReserve);
            FeatureTech = (node.GetValue("FeatureTech") ?? FeatureTech).Trim();
            Log.Info($"settings: ban {Enabled}, margin {MarginKm} km, {SpotsPerBiome} spots {SpotSpacingKm} km apart, {MaxSpotCells} cells, " +
                     $"slope base {SlopeBaseMetres} m, rough {RoughRadiusMetres} m, land somewhere: slope {MaxSlope}°, divert {MaxDivertKm} km, " +
                     $"track {TrackOrbits} orbits, Δv reserve {DvReserve}%");
        }

        /// <summary>A number of 0 or more (above 0 if positive: a slope over a zero base is 0/0); else a warning and the default.</summary>
        private static void Read(ConfigNode node, string name, ref double value, bool positive = false)
        {
            string s = node.GetValue(name);
            if (s == null)
                return;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && (positive ? v > 0.0 : v >= 0.0))
                value = v;
            else
                Log.Warning($"Settings.cfg: {name} = {s} is not a number {(positive ? "above 0" : "of 0 or more")} (a dot for decimals), kept {value}");
        }

        private static void Read(ConfigNode node, string name, ref int value)
        {
            string s = node.GetValue(name);
            if (s == null)
                return;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0)
                value = v;
            else
                Log.Warning($"Settings.cfg: {name} = {s} is not a whole number above 0, kept {value}");
        }
    }
}
