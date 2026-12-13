using System;

namespace Homestead.Colonies.Core
{
    /// <summary>
    /// The orbital node's band (ECONOMY.md section 8 «Орбитальная нода», Б16): an orbital depot is founded only on a low
    /// equatorial orbit — eccentricity ≤ <see cref="FoundMaxEccentricity"/>, inclination ≤ <see cref="MaxInclinationDeg"/>
    /// (prograde: a retrograde orbit is about 180°); its orbit's radius is remembered (the anchor). Samples, hoppers, the node's
    /// modules and kerbals connect to it only from the band: the whole orbit within ±<see cref="Share"/> of the anchor's
    /// radius, the inclination ≤ 1° (without the band all of low space gave up to 626 m/s for free). A depot of an old save has
    /// no anchor: the founding conditions stand in until the first connection from a suitable orbit gives it one. «Low space»
    /// itself is checked apart (the biome «Orbit» without «Too High»); a band is never made reaching above it. Pure: compiled
    /// into Homestead.Tests too.
    /// </summary>
    public static class OrbitBand
    {
        public const double Share = 0.02;
        public const double MaxInclinationDeg = 1.0;
        public const double FoundMaxEccentricity = 0.01;

        /// <summary>Suffixes of the biome «Orbit» (Homestead_AbstractPartModule.GetVesselBiome): every module refuses an
        /// «Orbit:…» biome, so all of them keep the band without code of their own.</summary>
        public const string OutOfBand = "Out of band";
        public const string NotEquatorial = "Not circular equatorial";
        /// <summary>No anchor yet, and the band of this orbit (its top, +2 %) would reach above low space: a hopper in the band
        /// would lose its node at apoapsis (the biome turns «Too High» there).</summary>
        public const string BandTooHigh = "Band above low space";
        /// <summary>The band could not be checked (no registry, an exception): refused like any «Orbit:…», but a connected
        /// hopper keeps its node (no definite answer).</summary>
        public const string Unknown = "Band unknown";

        /// <summary>A node may be founded (or an old one anchored) on this orbit.</summary>
        public static bool CanFound(double eccentricity, double inclinationDeg) =>
            eccentricity <= FoundMaxEccentricity && Math.Abs(inclinationDeg) <= MaxInclinationDeg;

        /// <summary>The whole orbit (periapsis and apoapsis radius, m) within the band of <paramref name="anchorR"/>.</summary>
        public static bool InBand(double anchorR, double peR, double apR, double inclinationDeg) =>
            anchorR > 0 && peR >= Low(anchorR) && apR <= High(anchorR) && Math.Abs(inclinationDeg) <= MaxInclinationDeg;

        public static double Low(double anchorR) => anchorR * (1 - Share);
        public static double High(double anchorR) => anchorR * (1 + Share);

        /// <summary>The suffix for this orbit: "" — fine; <see cref="OutOfBand"/> — the node has an anchor and the orbit is
        /// outside its band; <see cref="NotEquatorial"/> — no anchor yet (no node, or one of an old save) and the orbit could not
        /// found one; <see cref="BandTooHigh"/> — no anchor yet and a band at this orbit (<paramref name="smaR"/>) would reach
        /// above <paramref name="lowSpaceTopR"/> (the radius where high space begins).</summary>
        public static string Check(double anchorR, double peR, double apR, double eccentricity, double inclinationDeg, double smaR,
                                   double lowSpaceTopR)
        {
            if (anchorR > 0)
                return InBand(anchorR, peR, apR, inclinationDeg) ? "" : OutOfBand;
            if (!CanFound(eccentricity, inclinationDeg))
                return NotEquatorial;
            return High(smaR) <= lowSpaceTopR ? "" : BandTooHigh;
        }
    }
}
