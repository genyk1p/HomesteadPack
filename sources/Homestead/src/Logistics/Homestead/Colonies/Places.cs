namespace Homestead.Colonies
{
    /// <summary>
    /// The definitions of the WOLF economy's places, one function each for the whole code (stage 1, А5; ECONOMY.md section 18
    /// А5, раздел 22 черновика): «Кербин» — the home world (mainBody.isHomeWorld), for rewards; «поверхность Кербина» — a vessel
    /// of the home world landed, splashed or on the launch site (a depot there: its biome is not Orbit), for the ban of hoppers
    /// (7а), and later the supply at the VAB price, the bans of fission and fusion, the small nuclear plant, the waste repository,
    /// the WOLF yard, the ban of bringing waste in. The launch fee has its own ground rule (Г1).
    /// </summary>
    public static class Places
    {
        public static bool IsHome(CelestialBody body) => body != null && body.isHomeWorld;

        public static bool IsHomeSurface(Vessel vessel)
        {
            if (vessel == null || !IsHome(vessel.mainBody)) return false;
            vessel.checkLanded();
            vessel.checkSplashed();
            return vessel.situation == Vessel.Situations.LANDED || vessel.situation == Vessel.Situations.SPLASHED
                || vessel.situation == Vessel.Situations.PRELAUNCH;
        }

        /// <summary>A depot on the home world's surface: its body is the home world and its "biome" is not an orbit (Е2, Д6 — the
        /// VAB planner names the recipes such a depot refuses, as connecting there does).</summary>
        public static bool IsHomeSurfaceDepot(string body, string biome) =>
            !string.IsNullOrEmpty(biome) && !biome.StartsWith("Orbit") && IsHome(FlightGlobals.GetBodyByName(body));
    }
}
