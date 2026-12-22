using System;
using System.Collections.Generic;

namespace Homestead.Acceptance.Core
{
    /// <summary>
    /// The numbers of the acceptance of real ships (todo/accept-tz.md, Д8; the model's balance.toml [acceptance], written into
    /// Economy/Acceptance.cfg by tools/gen_economy.py) and the small constants of the rules' text.
    /// </summary>
    public sealed class AcceptNumbers
    {
        /// <summary>The counted days (ПМ-0: one), the levels the tanks are put at for the trial and for the day (ПМВ1), the hours of
        /// the trial, the minutes of the warm-up (ПМ5), the highest time warp (ПМ10).</summary>
        public double Days = 1, LevelProbe = 0.2, LevelDay = 0.05, ProbeHours = 1, WarmupMinutes = 10, WarpMax = 1000;
        /// <summary>ПМ2: how much the orbit may differ — the period (a share), the eccentricity, the inclination.</summary>
        public double GeoPeriodTol = 1e-4, GeoEccMax = 0.01, GeoIncMaxDeg = 1;

        /// <summary>ПМ4, ПМ8 е (Ar2-4): the reactor's fuel and the crew's supplies are asked for with this margin.</summary>
        public const double Margin = 1.2;
        /// <summary>The level of a tank the crew drinks from holds its drinks of so many seconds (four of Kerbalism's, two meals).</summary>
        public const double MealsHeld = 21600;
        /// <summary>ПМ-Ф15: KSPIE with Kerbalism fills the batteries only to this share, so a step may take no more.</summary>
        public const double EnergyFill = 0.5;
        /// <summary>ПМ3: the batteries may end lower by this share of their room (the rounding of a step).</summary>
        public const double EnergyEndTol = 0.005;
        /// <summary>ПМ5: the waste heat may end higher by this share of its scale; at this share the reactors are stopping.</summary>
        public const double HeatEndTol = 0.02, HeatTop = 0.98;
        /// <summary>ПМ11: a resource not of the node «falls» when a day takes more than this share of its tanks.</summary>
        public const double ReserveTol = 1e-4;

        public double ProbeSeconds => ProbeHours * 3600;
        public double WarmupSeconds => WarmupMinutes * 60;
        public double DaySeconds(double day) => Days * day;
        /// <summary>The whole measurement, game seconds.</summary>
        public double TotalSeconds(double day) => ProbeSeconds + WarmupSeconds + DaySeconds(day);

        /// <summary>ПМ10, ПМ-Ф15: the index of the time warp the mod sets: the highest rate not above <see cref="WarpMax"/> whose
        /// step (physicsStep × rate) takes no more than half of the batteries' room at <paramref name="netLoad"/> units a second
        /// — what the ship draws through Kerbalism over what it gives there. The game lowers it further near a body. At least 1:
        /// the lowest rate on rails (a load the batteries do not hold even there fails by ПМ3, said as such).</summary>
        public int WarpIndex(IList<float> rates, double netLoad, double room, double physicsStep)
        {
            int best = 1;
            for (int i = 1; i < rates.Count; i++)
            {
                if (rates[i] > WarpMax * (1 + 1e-9)) break;
                if (netLoad > 0 && netLoad * physicsStep * rates[i] > EnergyFill * room) break;
                best = i;
            }
            return best;
        }

        /// <summary>ПМ2: the orbit is the one the measurement began on.</summary>
        public bool SameOrbit(double period0, double ecc0, double inc0, double period, double ecc, double inc) =>
            Math.Abs(period - period0) <= GeoPeriodTol * Math.Abs(period0)
            && Math.Abs(ecc - ecc0) <= GeoEccMax && Math.Abs(inc - inc0) <= GeoIncMaxDeg;
    }
}
