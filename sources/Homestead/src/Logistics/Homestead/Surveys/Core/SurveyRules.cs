using System;
using Homestead.Construction.Core;

namespace Homestead.Surveys.Core
{
    /// <summary>A biome survey's state (todo/survey-timed-tz.md п. 2), saved as a word in the module's surveyState.</summary>
    public enum SurveyState
    {
        /// <summary>No survey: nothing done, no place.</summary>
        Idle,
        /// <summary>Running: draws its power, counts its time while in place.</summary>
        Running,
        /// <summary>Stopped by the player: what is done is kept while the vessel stays in place; the button goes on.</summary>
        Stopped,
    }

    /// <summary>Where the vessel is against the place its survey started at.</summary>
    public enum SurveyPlaceCheck
    {
        /// <summary>In place: the survey counts.</summary>
        Here,
        /// <summary>Not counting now, nothing lost: on the surface off the ground (a bounce, a hop inside the tolerance); in
        /// orbit, the node's band not known this step.</summary>
        Paused,
        /// <summary>Gone: another body, another kind of place, off the surface spot by more than the tolerance, out of the orbit
        /// a survey may run in. The survey is broken off and what it did is dropped.</summary>
        Moved,
    }

    /// <summary>
    /// The rules of a biome survey that takes time and power (todo/survey-timed-tz.md, п. 1–2, 6), without KSP: the state
    /// words of the save, the place check, the share done. The KSP side — Surveys/BiomeSurvey.cs, the module —
    /// Homestead_SurveyModule.
    /// </summary>
    public static class SurveyRules
    {
        /// <summary>How far a surface survey's vessel may stand from the spot it started at, m (п. 2: «небольшой допуск —
        /// решает разработчик»): a lander settling on its legs and a rover's slide after a load stay in, a drive away does not.</summary>
        public const double ToleranceM = 50;

        public const string IdleWord = "", RunningWord = "run", StoppedWord = "stop";

        public static string Word(SurveyState s) => s == SurveyState.Running ? RunningWord : s == SurveyState.Stopped ? StoppedWord : IdleWord;

        /// <summary>The state of a saved word; false — not one of the words (then Idle: an unknown word starts nothing).</summary>
        public static bool TryParse(string word, out SurveyState s)
        {
            string w = word?.Trim() ?? "";
            s = w == RunningWord ? SurveyState.Running : w == StoppedWord ? SurveyState.Stopped : SurveyState.Idle;
            return w == RunningWord || w == StoppedWord || w == IdleWord;
        }

        /// <summary>The seconds a survey of <paramref name="hours"/> takes; 0 — the number does not make sense (then no survey
        /// starts).</summary>
        public static double Seconds(double hours) => hours > 0 && !double.IsInfinity(hours) ? hours * 3600 : 0;

        /// <summary>
        /// The vessel now against the survey's place. <paramref name="startBody"/>, <paramref name="startOrbit"/>,
        /// <paramref name="startLat"/>, <paramref name="startLon"/> — where it started; <paramref name="body"/> — the body now.
        /// In orbit <paramref name="orbitBiome"/> is what GetVesselBiome says now («Orbit» — the orbit a depot or survey may be
        /// made in; «Orbit:Band unknown» — not checked this step; anything else — gone). On the surface
        /// <paramref name="onGround"/> — landed or splashed now, <paramref name="lat"/>, <paramref name="lon"/> — the vessel now.
        /// </summary>
        public static SurveyPlaceCheck Check(string startBody, bool startOrbit, double startLat, double startLon,
                                             string body, string orbitBiome, bool onGround, double lat, double lon,
                                             double bodyRadius, string bandUnknown)
        {
            if (string.IsNullOrEmpty(startBody) || startBody != body)
                return SurveyPlaceCheck.Moved;
            if (startOrbit)
            {
                if (orbitBiome == "Orbit") return SurveyPlaceCheck.Here;
                if (!string.IsNullOrEmpty(bandUnknown) && orbitBiome == "Orbit:" + bandUnknown) return SurveyPlaceCheck.Paused;
                return SurveyPlaceCheck.Moved;
            }
            // a surface survey: an orbit now is gone, whatever the distance below says
            if (orbitBiome != null && orbitBiome.StartsWith("Orbit", StringComparison.Ordinal))
                return SurveyPlaceCheck.Moved;
            double d = Distance(startLat, startLon, lat, lon, bodyRadius);
            if (double.IsNaN(d) || d > ToleranceM)
                return SurveyPlaceCheck.Moved;
            return onGround ? SurveyPlaceCheck.Here : SurveyPlaceCheck.Paused;
        }

        /// <summary>The great-circle distance between two points of a body's surface, m (haversine; the same as the bases').</summary>
        public static double Distance(double lat1, double lon1, double lat2, double lon2, double bodyRadius)
        {
            const double Deg = Math.PI / 180;
            double dLat = (lat2 - lat1) * Deg, dLon = (lon2 - lon1) * Deg;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(lat1 * Deg) * Math.Cos(lat2 * Deg) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * bodyRadius * Math.Asin(Math.Min(1, Math.Sqrt(Math.Max(0, a))));
        }

        /// <summary>The share done, 0..1 (a total that does not make sense — 0).</summary>
        public static double Share(double doneS, double totalS) =>
            totalS > 0 && doneS > 0 ? Math.Min(1, doneS / totalS) : 0;

        /// <summary>Whole percent for the part's window, never 100 before the end (99,6 % done shows 99).</summary>
        public static int Percent(double doneS, double totalS)
        {
            double share = Share(doneS, totalS);
            return share >= 1 ? 100 : (int)Math.Floor(share * 100);
        }

        /// <summary>The seconds left, never below 0.</summary>
        public static double LeftS(double doneS, double totalS) => Math.Max(0, totalS - Math.Max(0, doneS));

        /// <summary>The survey's time is all counted (the end comes next).</summary>
        public static bool Done(double doneS, double totalS) => totalS > 0 && doneS >= totalS;

        /// <summary>
        /// One Kerbalism step of a running or stopped survey that is not gone from its place (п. 2, 3; the brigades' rule,
        /// <see cref="BrigadeEnergy"/>): the step asked before is credited if the vessel's EC is above 0 now
        /// (<paramref name="ecOk"/>); this step's EC is asked (<paramref name="ask"/>) while the survey runs, in place, its
        /// scanner works and its time is not all counted. Returns the seconds done after the step (never above the total).
        /// </summary>
        public static double Advance(BrigadeStep step, SurveyState state, SurveyPlaceCheck place, bool working, double totalS,
                                     double ecRate, double doneS, bool ecOk, double elapsed, out bool ask)
        {
            bool run = state == SurveyState.Running && place == SurveyPlaceCheck.Here && working && totalS > 0 && ecRate > 0 &&
                       !Done(doneS, totalS);
            double credited = BrigadeEnergy.Advance(step, run, ecOk, true, elapsed, out ask);
            double done = credited > 0 ? Math.Min(totalS, doneS + credited) : doneS;
            if (ask && Done(done, totalS))
            {
                // the credit just counted the last of the time: this step has nothing to pay for
                ask = false;
                step.PendingS = 0;
            }
            return done;
        }

        /// <summary>
        /// The survey ends now (п. 4; the KSP side adds: in the flight scene, with the registry of depots there): all its time
        /// counted, running, in place and its scanner working. A step asked before is credited even while the place is
        /// «paused» or the scanner is off (<see cref="Advance"/>), so 100 % can come there — then it waits: the end checks
        /// the place again, and a bounce or an unchecked band would refuse it and lose the whole survey.
        /// </summary>
        public static bool Finishes(SurveyState state, SurveyPlaceCheck place, bool working, double doneS, double totalS) =>
            state == SurveyState.Running && place == SurveyPlaceCheck.Here && working && Done(doneS, totalS);

        /// <summary>A saved number of seconds done: not a number, negative or infinite reads as 0 (logged by the caller).</summary>
        public static double CleanDone(double doneS, out bool bad)
        {
            bad = double.IsNaN(doneS) || double.IsInfinity(doneS) || doneS < 0;
            return bad ? 0 : doneS;
        }
    }
}
