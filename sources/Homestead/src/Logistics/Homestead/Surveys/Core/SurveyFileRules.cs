namespace Homestead.Surveys.Core
{
    /// <summary>What Kerbalism knows of the survey's subject at a place (todo/survey-timed-tz.md п. 8.5, 8.7). Not known — no
    /// subject: Kerbin's surface (8.2), no Kerbalism, the experiment not loaded.</summary>
    public struct SurveySubject
    {
        public bool Known;
        /// <summary>SubjectData.ScienceMaxValue: 11 × the career's science multiplier × the body's for the situation × the biome's.</summary>
        public double MaxValue;
        /// <summary>SubjectData.ScienceRemainingTotal: what is left counting the files on the drives in flight (МГ-К1).</summary>
        public double RemainingTotal;
        /// <summary>SubjectData.ScienceRetrievedInKSC.</summary>
        public double RetrievedInKsc;
        /// <summary>SubjectData.SciencePerMB.</summary>
        public double PerMB;
    }

    /// <summary>What a press of «Обследовать биом» does (п. 8.4, 8.7 а).</summary>
    public enum SurveyStart
    {
        /// <summary>The depot is not surveyed: the whole survey (base, veins, light), and its file in the end if the subject has
        /// some left.</summary>
        Full,
        /// <summary>As <see cref="Full"/>, but the private drive has no room for the file: it goes on with a warning — the base is
        /// founded, the file goes to another drive of the vessel if there is room (8.4).</summary>
        FullDriveFull,
        /// <summary>The depot is surveyed, the subject has some left: a repeat for the file only (МГВ6).</summary>
        FileOnly,
        /// <summary>Refused: surveyed and the subject collected at the space center (or no subject here) — «Биом уже обследован.»</summary>
        AlreadyDone,
        /// <summary>Refused: surveyed, the rest of the subject is in files on drives in flight — transmit them or bring them home.</summary>
        FileInFlight,
        /// <summary>Refused: a repeat for the file, but the private drive has no room for it — nothing to gain (8.4).</summary>
        DriveFull,
    }

    /// <summary>What the end of a survey does (п. 8.5, 8.7 б, в).</summary>
    public enum SurveyEnd
    {
        /// <summary>The whole survey, no file (the subject has nothing left or there is none).</summary>
        Full,
        /// <summary>The whole survey and its file.</summary>
        FullWithFile,
        /// <summary>The file only: the depot was surveyed (this vessel or another, meanwhile) or the base could not be founded for
        /// a base founded nearby meanwhile — no base, no veins, no rewards, no messages of a base.</summary>
        FileOnly,
        /// <summary>Refused: nothing to found or survey and nothing left of the subject — «Биом уже обследован».</summary>
        AlreadyDone,
    }

    /// <summary>
    /// The biome survey's science as a Kerbalism file (todo/survey-timed-tz.md п. 8; rules_midgame.txt МГ11–МГ16; ОБ1 = Б, МГВ3,
    /// МГВ6, МГ-К1, МГ-К2), without KSP: when a press goes, what the end does, how big the file is. The KSP side —
    /// Surveys/SurveyScience (Kerbalism by reflection) and Surveys/BiomeSurvey.
    /// </summary>
    public static class SurveyFileRules
    {
        /// <summary>Science left below which Kerbalism takes a subject as collected (Science.scienceLeftForSubjectCompleted).</summary>
        public const double Collected = 0.01;

        /// <summary>The noise of comparing room with a file, MB.</summary>
        const double EpsMB = 1e-9;

        /// <summary>The subject has science left, counting the files in flight (МГ-К1: ScienceRemainingTotal, not
        /// ScienceRemainingToRetrieve — a file on a living vessel does not open a repeat, a lost one does).</summary>
        public static bool HasLeft(SurveySubject s) => s.Known && s.RemainingTotal > Collected;

        /// <summary>The file a survey writes, MB: what is left ÷ science per MB, as Kerbalism's own experiments write (the first
        /// survey — the whole file, file_mb; a repeat — the rest). 0 — nothing left or no subject.</summary>
        public static double FileMB(SurveySubject s) => HasLeft(s) && s.PerMB > 0 ? s.RemainingTotal / s.PerMB : 0;

        /// <summary>A press (п. 8.4, 8.7 а): <paramref name="surveyed"/> — the place's depot is surveyed;
        /// <paramref name="privateFreeMB"/> — the room on the scanner's private drive; below 0 — no such drive known (not found or
        /// not readable, KSP.log says): nothing to warn or refuse about it, the end writes where it can.</summary>
        public static SurveyStart AtStart(bool surveyed, SurveySubject s, double privateFreeMB)
        {
            bool room = privateFreeMB < 0 || !(privateFreeMB + EpsMB < FileMB(s));
            if (!surveyed)
                return HasLeft(s) && !room ? SurveyStart.FullDriveFull : SurveyStart.Full;
            if (!HasLeft(s))
                return s.Known && s.MaxValue - s.RetrievedInKsc > Collected ? SurveyStart.FileInFlight : SurveyStart.AlreadyDone;
            return room ? SurveyStart.FileOnly : SurveyStart.DriveFull;
        }

        /// <summary>The end (п. 8.5, 8.7 б, в) after its checks passed or the founding was refused for a base founded nearby
        /// meanwhile (<paramref name="baseTooClose"/>; any other refusal refuses the end): <paramref name="surveyed"/> — the
        /// depot is surveyed by now.</summary>
        public static SurveyEnd AtEnd(bool surveyed, bool baseTooClose, SurveySubject s)
        {
            if (surveyed || baseTooClose)
                return HasLeft(s) ? SurveyEnd.FileOnly : SurveyEnd.AlreadyDone;
            return HasLeft(s) ? SurveyEnd.FullWithFile : SurveyEnd.Full;
        }
    }
}
