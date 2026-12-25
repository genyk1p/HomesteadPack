using System;
using System.Globalization;

namespace Homestead.Routes.Core
{
    /// <summary>
    /// A ship taken out of its route comes back with its nodes of the same calendar age as on the day its sample was scored (rule ГМ19,
    /// todo/route-bugs-2026-12-22.md п. 1): its snapshot keeps the time stamps of that day, and Kerbalism breaks a node as soon as its «next»
    /// is in the past — after half a node's life in the route all of them at once, though the route paid the maintenance. The stamps are moved
    /// by the time in the route, not set to zero: a ship scored and taken out at once would be a free maintenance. Broken stays broken, and the
    /// wear that does not count by the clock (ignitions, seconds of burn) stays. With them go the stamps by which other modules make up for the
    /// time they were not loaded (<see cref="CatchUp"/>): the ship was not idle in the route, it flew it — a KSPIE reactor would come back
    /// choked with the actinides of all that time, its AI core with the science of it for nothing. Which fields are stamps is here; the game's
    /// side is Fleets.AfterRoute. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class NodeTimes
    {
        static readonly string[] None = new string[0];
        static readonly string[] Failure = { "last", "next", "last_inspection" };
        static readonly string[] Battery = { "lastUT" };
        static readonly string[] Beam = { "lastWearTime" };
        static readonly string[] Telescope = { "lastMaintained", "helium_depleted_time" };

        /// <summary>The same in any module that has them: «worked till then» — at the load the module does the work of the time since. KSPIE's
        /// reactors, AI core and science labs; its telescope, refinery, antimatter and metallic hydrogen factories; its solar wind and regolith
        /// collectors; the stock converters and drills.</summary>
        public static readonly string[] CatchUp = { "last_active_time", "lastActiveTime", "dLastActiveTime", "lastUpdateTime" };

        /// <summary>The fields of a maintenance node that are moments of the game's time (besides <see cref="CatchUp"/>); none — not one.</summary>
        public static string[] Stamps(string module)
        {
            switch (module)
            {
                case "Reliability":         // Kerbalism
                case "EngineFailures":      // KerbalismEngineFailures
                    return Failure;
                case "ModuleBatteryAging":
                    return Battery;
                case "IntegratedBeamGenerator":
                case "BeamGeneratorModule":
                    return Beam;
                case "InterstellarTelescope":
                    return Telescope;
                default:
                    return None;
            }
        }

        /// <summary>The stamp <paramref name="seconds"/> later. False — left as it is: not a number, or zero and below («not yet»: the mod
        /// sets it at the next start), or no time went by.</summary>
        public static bool Move(string stamp, double seconds, out string moved)
        {
            moved = stamp;
            if (!(seconds > 0) || double.IsInfinity(seconds)
                || !double.TryParse(stamp, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !(v > 0) || double.IsInfinity(v))
                return false;
            moved = (v + seconds).ToString("R", CultureInfo.InvariantCulture);
            return true;
        }
    }
}
