using System;

namespace Homestead.Finance.Core
{
    /// <summary>
    /// Kerbals' money and terms (rules_finance.txt ФН23, ФН30; todo/finance-module-tz.md, Ф-7), as Bureaucracy 1.8.14 counted
    /// them (CrewMember, CrewManager; Bureaucracy.decompiled.cs:1200-1345, 1380-1410, 5539-5558; MIT, Finance/NOTICE.txt).
    /// Times in seconds; a year and a day are the home body's (orbit period, solar day).
    /// </summary>
    public static class CrewRules
    {
        /// <summary>
        /// Long-flight bonus paid on the next payday after the kerbal is back (ФН30): a flight of a year or more pays whole
        /// years × BonusPerYear, a shorter one whole days × BonusPerDay (Bureaucracy's ConvertUtToRealTime: the count drops the
        /// rest, «more than», so exactly one day gives 0 days).
        /// </summary>
        public static double LongFlightBonus(FinanceModel m, double flightSeconds, double yearSeconds, double daySeconds)
        {
            if (!(flightSeconds > 0) || yearSeconds <= 0 || daySeconds <= 0) return 0;
            int years = 0;
            double t = flightSeconds;
            while (t > yearSeconds && years < 100000) { years++; t -= yearSeconds; }
            if (years > 0) return years * m.BonusPerYear;
            int days = 0;
            while (t > daySeconds && days < 1000000) { days++; t -= daySeconds; }
            return days * m.BonusPerDay;
        }

        /// <summary>Service term of a newly hired kerbal, whole years between RetireTermMinYears (inclusive) and
        /// RetireTermMaxYears (exclusive), as System.Random.Next(min, max) of Bureaucracy; <paramref name="random01"/> in [0, 1).</summary>
        public static int TermYears(FinanceModel m, double random01)
        {
            int min = (int)m.RetireTermMinYears, max = (int)m.RetireTermMaxYears;
            if (max <= min) return min;
            int n = min + (int)Math.Floor(Math.Max(0, Math.Min(0.999999999, random01)) * (max - min));
            return Math.Min(max - 1, n);
        }

        /// <summary>A flight extends the term by RetireExtension × the flight's time (ФН30).</summary>
        public static double TermExtension(FinanceModel m, double flightSeconds) =>
            Math.Max(0, flightSeconds) * m.RetireExtension;

        /// <summary>Penalty for a dead kerbal (ФН23): DeadKerbalRepPercent of the reputation now, through the stock
        /// AddReputation (its curve applies, 25.0 % at 100 points, up to 29 % at 666).</summary>
        public static double DeathPenalty(FinanceModel m, double reputation) =>
            Math.Max(0, reputation) * m.DeadKerbalRepPercent / 100.0;
    }
}
