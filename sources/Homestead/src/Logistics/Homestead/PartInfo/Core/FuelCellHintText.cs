using System;
using System.Collections.Generic;
using Homestead.UI.Core;

namespace Homestead.PartInfo.Core
{
    /// <summary>
    /// Круг «engmono» (todo/engmono-tz.md Б-1; rules_engmono.txt МТ8, ЕМ4, ЕМ5): under a Kerbalism process mode of a fuel cell that
    /// takes Oxygen (H2 + O2, liquid H2 + O2, monopropellant + O2 — FuelCell, FuelCellArray and the emergency cells of pods; the
    /// caller, ConfigureRates.IsFuelCell, picks the modes: oxygen and a fuel in, electric charge out), what
    /// it uses at full power and how long the pod's oxygen lasts; under the monopropellant mode also how to keep it running (the
    /// water valve: the cell stops when its water has nowhere to go). Groups under bold titles, lines indented
    /// (ProcessRates.Indent), an empty line between the groups and before the last line (the homestead-ui skill). Pure: compiled
    /// into Homestead.Tests too.
    /// </summary>
    public static class FuelCellHintText
    {
        /// <summary>Below an hour of oxygen the time is in whole minutes, from an hour in hours with one decimal.</summary>
        public const double HourSeconds = 3600;

        /// <summary>
        /// The groups for a mode giving <paramref name="kW"/> of electric charge at full power (EC/s = kW) and taking
        /// <paramref name="oxygenPerSecond"/> units (litres) of Oxygen a second (above 0; else null — not a mode with oxygen).
        /// <paramref name="podOxygen"/> — the oxygen Kerbalism puts in a pod for each seat (Supply Oxygen on_pod; 0 or less —
        /// the line without the time). <paramref name="day"/> — the game's day, s. <paramref name="monoPerSecond"/> — the
        /// mode's MonoPropellant a second (0 — not the monopropellant mode: no valve group, no monopropellant line);
        /// <paramref name="monoStock"/> — units of MonoPropellant at hand, of this part when <paramref name="ofThisPart"/>, else of
        /// the Mk1 pod (0 or less — the line without the stock). <paramref name="text"/> gives the line of a key with its
        /// arguments (Localizer.Format in the game; keys without the prefix #LOC_Homestead_PartRates_).
        /// </summary>
        public static string Build(double kW, double oxygenPerSecond, double podOxygen, double day, double monoPerSecond,
                                   double monoStock, bool ofThisPart, bool comma, Func<string, object[], string> text)
        {
            if (!(oxygenPerSecond > 0) || double.IsInfinity(oxygenPerSecond) || !(day > 0) || text == null) return null;
            string T(string key, params object[] args) => text(key, args);
            string Sub(string key, params object[] args) => ProcessRates.Indent(ProcessRates.GroupIndent, T(key, args));
            string N(double v, int decimals) => NumberFormat.Number(v, decimals, comma);

            var groups = new List<string>();
            bool mono = monoPerSecond > 0 && !double.IsInfinity(monoPerSecond);
            if (mono)
                groups.Add(T("FcValveHead") + "\n" + Sub("FcValve") + "\n" + Sub("FcValveWhy"));

            var use = new List<string> { T("FcUseHead", N(Math.Max(0, kW), kW < 10 ? 1 : 0)) };
            if (mono)
            {
                double perDay = monoPerSecond * day;
                string where = T(ofThisPart ? "FcWhereThis" : "FcWhereMk1");
                use.Add(monoStock > 0
                    ? Sub("FcMono", N(perDay, 2), where, N(monoStock, monoStock < 10 ? 1 : 0), N(Math.Floor(monoStock / perDay), 0))
                    : Sub("FcMonoNoStock", N(perDay, 2)));
            }
            double oxygenPerDay = oxygenPerSecond * day;
            use.Add(podOxygen > 0
                ? Sub("FcOxygen", N(oxygenPerDay, 0), Duration(podOxygen / oxygenPerSecond, comma, text))
                : Sub("FcOxygenNoPod", N(oxygenPerDay, 0)));
            use.Add(Sub("FcShared"));
            groups.Add(string.Join("\n", use));
            groups.Add(T("FcLoad"));
            return string.Join("\n\n", groups);
        }

        /// <summary>«1,4 ч» from an hour, else «6 мин» (whole minutes, at least 1).</summary>
        public static string Duration(double seconds, bool comma, Func<string, object[], string> text)
        {
            if (seconds >= HourSeconds)
                return text("FcHours", new object[] { NumberFormat.Number(seconds / HourSeconds, 1, comma) });
            return text("FcMinutes", new object[] { NumberFormat.Number(Math.Max(1, Math.Round(seconds / 60)), 0, comma) });
        }
    }
}
