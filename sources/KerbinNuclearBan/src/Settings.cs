using System.Collections.Generic;
using System.Linq;

namespace KerbinNuclearBan
{
    /// <summary>What counts as forbidden cargo.</summary>
    public enum CargoKind
    {
        None = 0,
        /// <summary>Natural or depleted material (ore, thorium, depleted uranium): low specific activity.</summary>
        LowLevel = 1,
        Radioactive = 2,
        Antimatter = 3,
    }

    /// <summary>The KERBIN_NUCLEAR_BAN node of GameData/KerbinNuclearBan/Settings.cfg, read once at startup.</summary>
    public static class Settings
    {
        /// <summary>Resource name to its kind. Resources missing from the game are simply never found.</summary>
        public static readonly Dictionary<string, CargoKind> Resources = new Dictionary<string, CargoKind>();

        /// <summary>Less than this many units of a resource on a part does not count (rounding leftovers).</summary>
        public static double MinAmount = 1e-6;

        /// <summary>Low-level material may be launched from the home body; penalties still apply when it comes down.</summary>
        public static bool LowLevelBlocksLaunch = false;

        /// <summary>
        /// Sealed fuel (a part module's string field <see cref="SealedField"/>, «Resource,amount»: fuel built into a part, not a
        /// resource — it cannot be pumped out) may be launched from the home body; penalties apply as to that resource. Homestead's
        /// small fission plant (ECONOMY.md, Е2, r5-Q2 B: bought in the VAB sealed with its 165 kg of fresh fuel, only until it is
        /// deployed into a colony).
        /// </summary>
        public static bool SealedBlocksLaunch = false;

        /// <summary>The field another mod puts on a part module to declare sealed fuel (read by name: no reference to that mod).</summary>
        public const string SealedField = "sealedFuel";

        public static float LandingLowLevel = 0f;
        public static float CrashLowLevel = 30f;
        public static float LandingRadioactive = 100f;
        public static float LandingAntimatter = 300f;
        public static float CrashRadioactive = 300f;
        public static float CrashAntimatter = 1000f;

        /// <summary>Antimatter crash tiers: up to Key grams annihilated costs Value. Sorted by grams.</summary>
        public static readonly List<KeyValuePair<double, float>> AntimatterTiers = new List<KeyValuePair<double, float>>();

        /// <summary>Above the last tier: reputation to the game's minimum instead of subtracting CrashAntimatter.</summary>
        public static bool CrashAntimatterToMinimum = true;

        /// <summary>Seconds during which further explosions of the same vessel do not add another crash penalty.</summary>
        public static double CrashWindow = 30.0;

        public static bool Loaded { get; private set; }

        public static void Load()
        {
            if (Loaded)
                return;
            Loaded = true;
            Resources.Clear();
            ConfigNode[] nodes = GameDatabase.Instance.GetConfigNodes("KERBIN_NUCLEAR_BAN");
            if (nodes.Length == 0)
            {
                Log.Warning("no KERBIN_NUCLEAR_BAN node: nothing is forbidden");
                return;
            }
            ConfigNode node = nodes[0];
            node.TryGetValue("minAmount", ref MinAmount);
            node.TryGetValue("lowLevelBlocksLaunch", ref LowLevelBlocksLaunch);
            node.TryGetValue("sealedBlocksLaunch", ref SealedBlocksLaunch);
            node.TryGetValue("landingLowLevel", ref LandingLowLevel);
            node.TryGetValue("crashLowLevel", ref CrashLowLevel);
            node.TryGetValue("landingRadioactive", ref LandingRadioactive);
            node.TryGetValue("landingAntimatter", ref LandingAntimatter);
            node.TryGetValue("crashRadioactive", ref CrashRadioactive);
            node.TryGetValue("crashAntimatter", ref CrashAntimatter);
            node.TryGetValue("crashAntimatterToMinimum", ref CrashAntimatterToMinimum);
            node.TryGetValue("crashWindow", ref CrashWindow);
            AntimatterTiers.Clear();
            foreach (ConfigNode tier in node.GetNodes("ANTIMATTER_CRASH"))
            {
                double upTo = 0;
                float penalty = 0f;
                if (tier.TryGetValue("upToGrams", ref upTo) && tier.TryGetValue("penalty", ref penalty))
                    AntimatterTiers.Add(new KeyValuePair<double, float>(upTo, penalty));
            }
            AntimatterTiers.Sort((a, b) => a.Key.CompareTo(b.Key));
            AddResources(node, "LOW_LEVEL", CargoKind.LowLevel);
            AddResources(node, "RADIOACTIVE", CargoKind.Radioactive);
            AddResources(node, "ANTIMATTER", CargoKind.Antimatter);
            Log.Info($"{Resources.Count} listed resources; low-level blocks launch: {LowLevelBlocksLaunch}; sealed blocks launch: {SealedBlocksLaunch}; " +
                     $"landing -{LandingLowLevel}/-{LandingRadioactive}/-{LandingAntimatter}, " +
                     $"crash -{CrashLowLevel}/-{CrashRadioactive}, antimatter " +
                     string.Join(", ", AntimatterTiers.Select(x => $"up to {x.Key} g -{x.Value}")) +
                     $", above {(CrashAntimatterToMinimum ? "minimum" : "-" + CrashAntimatter)}");
        }

        /// <summary>Whether cargo of this kind keeps a vessel from launching off the home body.</summary>
        public static bool BlocksLaunch(CargoKind kind) =>
            kind >= CargoKind.Radioactive || kind == CargoKind.LowLevel && LowLevelBlocksLaunch;

        /// <summary>Penalty for this many grams annihilated: the first tier that holds it, else the top.</summary>
        public static void AntimatterCrashPenalty(double grams, out float penalty, out bool toMinimum)
        {
            foreach (KeyValuePair<double, float> tier in AntimatterTiers)
                if (grams <= tier.Key)
                {
                    penalty = tier.Value;
                    toMinimum = false;
                    return;
                }
            penalty = CrashAntimatter;
            toMinimum = CrashAntimatterToMinimum;
        }

        public static float LandingPenalty(CargoKind kind) =>
            kind == CargoKind.Antimatter ? LandingAntimatter : kind == CargoKind.Radioactive ? LandingRadioactive : LandingLowLevel;

        public static float CrashPenalty(CargoKind kind) =>
            kind == CargoKind.Antimatter ? CrashAntimatter : kind == CargoKind.Radioactive ? CrashRadioactive : CrashLowLevel;

        private static void AddResources(ConfigNode node, string listName, CargoKind kind)
        {
            foreach (ConfigNode list in node.GetNodes(listName))
                foreach (string name in list.GetValues("resource"))
                {
                    string n = name.Trim();
                    if (n.Length == 0)
                        continue;
                    // Antimatter wins when a resource is listed twice.
                    if (!Resources.TryGetValue(n, out CargoKind old) || old < kind)
                        Resources[n] = kind;
                }
        }
    }
}
