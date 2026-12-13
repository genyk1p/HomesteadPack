using System.Globalization;

namespace FlightSheet
{
    /// <summary>Numbers from GameData/FlightSheet/Settings.cfg (node FLIGHTSHEET), read once after loading.</summary>
    internal static class Settings
    {
        /// <summary>Landing biomes and spots are shown only when SCANsat's biome scan of the body is at least this (%).</summary>
        public static double MinBiomeCoverage = 90.0;

        /// <summary>How many orbits and landing biomes the window lists.</summary>
        public static int TopOrbits = 3;
        public static int TopBiomes = 3;

        /// <summary>Ground track sampling of an orbit: points along the orbit x longitude shifts (body rotation).</summary>
        public static int TrackPointsAlong = 72;
        public static int TrackPointsAcross = 48;

        /// <summary>Landing spot search: at most this many scanned 1° cells of a biome are checked.</summary>
        public static int MaxSpotCells = 400;

        /// <summary>Slope is measured over this distance, m, and over 4x of it (small bumps and the wider area).</summary>
        public static double SlopeBaseMetres = 25.0;

        /// <summary>A spot shown after another one is at least this far from all spots shown before, km.</summary>
        public static double SpotSpacingKm = 5.0;

        /// <summary>Section «Orbit science» in Kerbalism's vessel panel.</summary>
        public static bool KerbalismPanel = true;

        /// <summary>Advise a new orbit only if it gives at least this much science the current orbit does not.</summary>
        public static double MinGain = 1.0;

        /// <summary>Margin added to the transfer Δv before it is compared with the vessel's, %.</summary>
        public static double DvReserve = 10.0;

        private static bool _loaded;

        public static void Load()
        {
            if (_loaded)
                return;
            _loaded = true;
            ConfigNode[] nodes = GameDatabase.Instance.GetConfigNodes("FLIGHTSHEET");
            if (nodes == null || nodes.Length == 0)
                return;
            ConfigNode node = nodes[0];
            Read(node, "MinBiomeCoverage", ref MinBiomeCoverage);
            Read(node, "TopOrbits", ref TopOrbits);
            Read(node, "TopBiomes", ref TopBiomes);
            Read(node, "TrackPointsAlong", ref TrackPointsAlong);
            Read(node, "TrackPointsAcross", ref TrackPointsAcross);
            Read(node, "MaxSpotCells", ref MaxSpotCells);
            Read(node, "SlopeBaseMetres", ref SlopeBaseMetres);
            Read(node, "SpotSpacingKm", ref SpotSpacingKm);
            Read(node, "MinGain", ref MinGain);
            Read(node, "DvReserve", ref DvReserve);
            string panel = node.GetValue("KerbalismPanel");
            if (panel != null && bool.TryParse(panel, out bool on))
                KerbalismPanel = on;
            Log.Info($"settings: coverage {MinBiomeCoverage}%, top {TopOrbits} orbits / {TopBiomes} biomes, track {TrackPointsAlong}x{TrackPointsAcross}, spots {MaxSpotCells}, Kerbalism panel {KerbalismPanel}, min gain {MinGain}, Δv reserve {DvReserve}%");
        }

        private static void Read(ConfigNode node, string name, ref double value)
        {
            string s = node.GetValue(name);
            if (s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                value = v;
        }

        private static void Read(ConfigNode node, string name, ref int value)
        {
            string s = node.GetValue(name);
            if (s != null && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0)
                value = v;
        }
    }
}
