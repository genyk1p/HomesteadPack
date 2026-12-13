using System;

namespace Homestead.Finance.Core
{
    /// <summary>Why the builders of a department cannot go to space now (ФН26: the button is grey «по лимиту, выработке и
    /// деньгам»).</summary>
    public enum TransferRefusal
    {
        None,
        /// <summary>Only the ship department and the construction department send builders (ФН26).</summary>
        NotThisDepartment,
        /// <summary>The department's real output is below the points a brigade takes (ЧД6: the grown output, not the paid
        /// maximum of a sum just raised).</summary>
        Output,
        /// <summary>The paid output left would be below the routes' reserve (СЕР29: «перевод забрал бы очки маршрута»).</summary>
        Reserve,
        /// <summary>The Astronaut Complex has no room for the whole brigade (ФН26: «лимита Комплекса нет — кнопка серая»).</summary>
        Complex,
        /// <summary>Funds + WOLF debt are below the severance (ФН26).</summary>
        Money,
    }

    /// <summary>The answer to «перевести в космос» for one department (ФН26).</summary>
    public sealed class TransferResult
    {
        public bool Allowed => Refusal == TransferRefusal.None;
        public TransferRefusal Refusal;
        /// <summary>Real output (DeptState.Paid, without the duty shift) before and right after: less by PointsLost.</summary>
        public double PaidBefore, PaidAfter;
        /// <summary>The sum before and after: it falls by the same share as the output (ФН26), whole funds.</summary>
        public double SumBefore, SumAfter;
        /// <summary>The severance, charged at once: PointsLost × point price × TransferSeveranceMonths (ФН26, 240 000 ф);
        /// it replaces the usual severance of the cut sum (ФН11), there is no other charge.</summary>
        public double Severance;
        /// <summary>Funds + WOLF debt now: the severance must fit in it.</summary>
        public double Room;
        /// <summary>Free places in the Astronaut Complex now.</summary>
        public int ComplexRoom;
    }

    /// <summary>
    /// The transfer of builders to space (ФН26; todo/finance-module-tz.md Ф-13): the ship or construction department loses
    /// TransferPointsLost points of its real output, its sum falls by the same share, and the Astronaut Complex gets a
    /// zero-level brigade — <see cref="Brigade"/>, seven kerbals 0★. The severance is the price; the brigade's ship and
    /// module are built apart, wages and the crew limit as usual. Pure: the caller hires the kerbals and moves the money.
    /// </summary>
    public static class Transfers
    {
        /// <summary>The brigade by trait (ФН26: «механики 2, техники 2, инженер, интендант, пилот»; balance.toml
        /// finance_transfer: 5 colonists and 2 of the core crew).</summary>
        public static readonly string[] Brigade =
            { "Mechanic", "Mechanic", "Technician", "Technician", "Engineer", "Quartermaster", "Pilot" };

        public static bool Sends(Dept d) => d == Dept.Ship || d == Dept.Construction;

        public static double Severance(FinanceModel m, Dept d) =>
            m.TransferPointsLost * m[d].PointPrice * m.TransferSeveranceMonths;

        /// <summary>
        /// What the transfer would do now and whether it may. <paramref name="complexRoom"/> — free places in the Astronaut
        /// Complex (limit − active crew); <paramref name="reserve"/> — the routes' reserve of the department, points (СЕР29;
        /// the ship department only). The checks in the order the player can fix them: department, output, the reserve, the
        /// Complex, money.
        /// </summary>
        public static TransferResult Check(FinanceModel m, DeptState s, int complexRoom, double funds, double wolfDebt,
                                           double reserve = 0)
        {
            var r = new TransferResult
            {
                PaidBefore = s.Paid,
                SumBefore = s.Sum,
                ComplexRoom = complexRoom,
                Room = funds + Payday.Debt(funds, wolfDebt),
            };
            if (!Sends(s.Kind))
            {
                r.Refusal = TransferRefusal.NotThisDepartment;
                return r;
            }
            r.Severance = Severance(m, s.Kind);
            r.PaidAfter = Math.Max(0, s.Paid - m.TransferPointsLost);
            r.SumAfter = s.Paid > 0 ? Math.Round(s.Sum * r.PaidAfter / s.Paid) : s.Sum;
            if (s.Paid < m.TransferPointsLost - 1e-9) r.Refusal = TransferRefusal.Output;
            else if (Homestead.Finance.Core.Reserve.TransferBlocked(s.Paid, m.TransferPointsLost, reserve)) r.Refusal = TransferRefusal.Reserve;
            else if (complexRoom < Brigade.Length) r.Refusal = TransferRefusal.Complex;
            else if (r.Room < r.Severance - 1e-6) r.Refusal = TransferRefusal.Money;
            return r;
        }
    }
}
