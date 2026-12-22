using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The money side of the colonies (todo/finance-module-tz.md, Ф-10; stage 3 of todo/wolf-economy-implementation.md,
    /// В1–В4; rules ФН19, ФН20). WOLF code charges its money lines here as they run (В1: an integral of the intensity, what
    /// was charged stays when a route or a supply is cancelled) and asks before taking a new obligation (В3, В4). The payday
    /// pays the lines after everything, below zero too, into the WOLF debt (ФН2 step 5, ФН19); the debt never cuts the
    /// departments or closes buildings (the cuts count funds + WOLF debt). The routes' virtual launch fees (Б9, stage 4,
    /// portion 4-3) run through <see cref="WolfAccruals"/> and <see cref="WolfRateSources"/> (Routes.RouteMoney), the supplies
    /// by Kerbin (В7, stage 7, portion 7-6а) the same way (Supply.SupplyMoney), the residents' wages too (FinanceScenario.Wages.cs, with the planner's lines, В5); the debt valve (В6) is WOLF code.
    /// </summary>
    public partial class FinanceScenario
    {
        /// <summary>WOLF lines charged since the last payday: line -> funds (В1).</summary>
        public readonly Dictionary<string, double> WolfMonth = new Dictionary<string, double>();

        /// <summary>
        /// Obligations of the colonies now, funds per month (ФН20 «занято»): a WOLF part that takes obligations adds a function
        /// here (once, at its start) — the routes' launch fees (Routes.RouteMoney), the supplies (Supply.SupplyMoney) and the residents' wages (WagesMoney) do. A failing function makes «занято»
        /// unknown (see <see cref="WolfRate(out bool, bool)"/>).
        /// </summary>
        public static readonly List<Func<double>> WolfRateSources = new List<Func<double>>();
        string lastRateError;

        /// <summary>
        /// WOLF lines that run with time (В1: a route's virtual launch fees at its intensity — an integral, not a snapshot on
        /// payday). Each takes (upTo, book) and answers the funds it owes from its own clock to upTo; with book it charges them
        /// (<see cref="AccrueWolf"/>) and moves its clock to upTo. The payday books every line up to its own time before it
        /// pays; the switch of the module books them at its moment (<see cref="BookWolfAtSwitch"/>: the time off costs nothing).
        /// A WOLF part adds its function here once, at its start.
        /// </summary>
        public static readonly List<Func<double, bool, double>> WolfAccruals = new List<Func<double, bool, double>>();
        string lastForecastError;

        /// <summary>While set, <see cref="AccrueWolf"/> charges whatever the switch says (true) or charges nothing (false): the
        /// switch of the module is being turned, see <see cref="BookWolfAtSwitch"/>.</summary>
        bool? accrueOverride;

        /// <summary>Books every running WOLF line up to <paramref name="upTo"/> (<see cref="WolfAccruals"/>); without
        /// <paramref name="book"/> only answers what they owe since their last booking (the payday's forecast). A failure of a
        /// real booking is logged every time (they are rare: paydays and the switch); of a forecast — once per message.</summary>
        public double BookWolf(double upTo, bool book = true)
        {
            double sum = 0;
            foreach (var f in WolfAccruals)
            {
                try
                {
                    double v = f(upTo, book);
                    if (v > 0 && !double.IsInfinity(v)) sum += v;
                }
                catch (Exception e)
                {
                    if (book)
                        Debug.LogError($"[Homestead] finance: a running colony line failed to book up to UT {upTo:F0}, it is not charged now: {e}");
                    else if (lastForecastError != e.Message)
                        Debug.LogError($"[Homestead] finance: a running colony line failed to forecast up to UT {upTo:F0}: {e}");
                    if (!book) lastForecastError = e.Message;
                }
            }
            return sum;
        }

        /// <summary>
        /// The module was switched (the difficulty settings, the start window): the running lines are booked at this moment so
        /// that the switch does not change what they owe. Switched off — what ran while it was on is charged (paid on the next
        /// payday once it is on again, like any line of the month); switched on — the clocks move over the time it was off
        /// without money (the routes cost nothing while it is off).
        /// </summary>
        void BookWolfAtSwitch(double now, bool switchedOn)
        {
            accrueOverride = !switchedOn;
            try
            {
                BookWolf(now);
            }
            finally
            {
                accrueOverride = null;
            }
        }

        void LoadColonies(ConfigNode node)
        {
            WolfMonth.Clear();
            var wn = node.GetNode("WOLF_MONTH");
            if (wn != null)
                foreach (ConfigNode.Value v in wn.values)
                    if (double.TryParse(v.value, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && x >= 0
                        && !double.IsInfinity(x))
                        WolfMonth[v.name] = x;
                    else
                        Debug.LogError($"[Homestead] finance: saved colony line {v.name} = '{v.value}' is not a sum, not charged");
        }

        void SaveColonies(ConfigNode node)
        {
            var wn = node.AddNode("WOLF_MONTH");
            foreach (var kv in WolfMonth)
                wn.AddValue(kv.Key, kv.Value.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// В1: charge a WOLF money line (a route's virtual launch fee, a supply, a depot's wages): paid on the next payday,
        /// after everything (ФН19). <paramref name="line"/> is a config-safe name the month report shows (letters, digits,
        /// '_'); <paramref name="funds"/> above zero. True — done: charged, or nothing to charge because the module is off (the
        /// colonies cost nothing then); false — not a sum or no line name, nothing charged.
        /// </summary>
        public bool AccrueWolf(string line, double funds)
        {
            if (!(funds > 0) || double.IsInfinity(funds) || string.IsNullOrEmpty(line)) return false;
            if (!(accrueOverride ?? Finances.Enabled)) return true;
            if (!line.All(c => char.IsLetterOrDigit(c) || c == '_'))
            {
                // A name with '=', '{', '}' or '//' would break the save's WOLF_MONTH node.
                string safe = new string(line.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray());
                Debug.LogWarning($"[Homestead] finance: colony line name '{line}' is not config-safe, charged as '{safe}'");
                line = safe;
            }
            WolfMonth.TryGetValue(line, out double had);
            WolfMonth[line] = had + funds;
            return true;
        }

        public double WolfMonthTotal => WolfMonth.Values.Sum();

        /// <summary><see cref="AccrueWolf"/> charges now (the module on, or the switch being turned off books what ran while on):
        /// the one-way routes count their trips only with it (СЕР14, Cr2-10).</summary>
        public bool Accrues => accrueOverride ?? Finances.Enabled;

        /// <summary>Obligations of the colonies now, funds per month (sum of <see cref="WolfRateSources"/>). A source that
        /// fails or gives no number makes the sum unknown: <paramref name="complete"/> false (a new obligation is then refused).
        /// The failure is logged once per message (the windows ask twice a second), every time with <paramref name="logAlways"/>
        /// (a refusal says «details in KSP.log»: the cause must be next to it).</summary>
        public double WolfRate(out bool complete, bool logAlways = false)
        {
            double sum = 0;
            complete = true;
            foreach (var f in WolfRateSources)
            {
                try
                {
                    double v = f();
                    if (double.IsNaN(v) || double.IsInfinity(v)) throw new ArithmeticException("not a number: " + v);
                    if (v > 0) sum += v;
                }
                catch (Exception e)
                {
                    complete = false;
                    if (logAlways || lastRateError != e.Message)
                        Debug.LogError($"[Homestead] finance: a colony obligation source ({f.Method.DeclaringType?.FullName}) failed, " +
                                       $"«занято» is unknown: {e}");
                    lastRateError = e.Message;
                }
            }
            return sum;
        }

        public double WolfRate() => WolfRate(out _);

        /// <summary>
        /// В3, В4: may the colonies take a new obligation of <paramref name="perMonth"/> funds a month now? The threshold is
        /// computed as the window shows it (ФН20). WOLF code calls this before it takes an obligation: the routes' fleets when
        /// their launch fees grow (a ship joins a flying fleet, the intensity rises), a supply by Kerbin when it is ordered or grows
        /// (ScenarioPersister.SetSupply, with the new funds a month as <paramref name="perMonth"/>), a crew settling into a node (<see cref="SettleRefusal"/>;
        /// <paramref name="leaves"/> — what it takes off the roster's wages, so the threshold is the one after it).
        /// <paramref name="perMonth"/> is what comes on top of the obligations <see cref="WolfRateSources"/> count now (0 when
        /// the change is already in them).
        /// </summary>
        public Obligations.Refusal CanTakeObligation(double perMonth, out double allowed, out double taken, double leaves = 0, bool logAlways = true)
        {
            allowed = taken = 0;
            if (!Finances.Enabled) return Obligations.Refusal.None;   // no finances, no threshold
            WolfRate(out bool complete, logAlways);   // a refusal points to KSP.log: the cause is logged next to it
            var o = Summary(leaves);
            allowed = o.Allowed;
            taken = o.Taken;
            return complete ? o.CanTake(perMonth) : Obligations.Refusal.Unknown;
        }
    }
}
