using System;
using Homestead.Routes.Core;

namespace Homestead.Colonies.Core
{
    /// <summary>
    /// Has the vessel of a connected hopper left its depot (Б16 for a node; todo/route-bugs-2026-12-22.md п. 2 for a depot on the ground: a
    /// vessel that took off kept the depot's stream in its tanks until it was loaded again). One look; the hopper disconnects at two in a row,
    /// so that a frame of a wrong situation (undocking, a staging) does not count. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class HopperPlace
    {
        /// <param name="depotBiome">The depot's «biome»: «Orbit» — a node, else a base's name or a plain biome.</param>
        /// <param name="otherBody">The vessel is at another body than the depot.</param>
        /// <param name="biome">Homestead_AbstractPartModule.GetVesselBiome now: empty — in the air or on a suborbital path.</param>
        /// <param name="onGround">Landed, splashed or prelaunch.</param>
        /// <param name="heightM">Its height over the ground.</param>
        public static bool Left(string depotBiome, bool otherBody, string biome, bool onGround, double heightM)
        {
            if (otherBody)
                return true;
            biome = biome ?? "";
            if (depotBiome == "Orbit")   // the band could not be told — no answer
                return biome != "Orbit" && !biome.EndsWith(OrbitBand.Unknown, StringComparison.Ordinal);
            // the ground: a hop below the height a take-off begins at (SampleFlight.LeftGroundM, the same for a route's sample) is none
            return biome.Length > 0 ? biome != depotBiome : !onGround && heightM > SampleFlight.LeftGroundM;
        }
    }
}
