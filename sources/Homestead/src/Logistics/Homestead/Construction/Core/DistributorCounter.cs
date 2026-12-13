using System;

namespace Homestead.Construction.Core
{
    /// <summary>The counter of one «Кабельный раздатчик» part (Р17 в; not saved: a load loses at most the one step asked before it,
    /// and what the counter held — no more than the brigades take before the distributor's next step).</summary>
    public sealed class DistributorState
    {
        /// <summary>EC in the counter: its vessel's, confirmed, for the brigades it feeds to draw.</summary>
        public double Balance;
        /// <summary>EC asked of its vessel at its last step; confirmed (into <see cref="Balance"/>) at the start of the next.</summary>
        public double PendingEc;
        /// <summary>The next step goes without a request: the battery charges (Н1, as a brigade's own power, Р18).</summary>
        public bool Skip;
        /// <summary>The last checked step was not confirmed: «ждёт ЭЦ своего корабля» until one is.</summary>
        public bool Starved;
        /// <summary>The seconds of its last step and the kW it was asked for then (the window: the battery a step needs).</summary>
        public double LastStepS, LastKW;
        /// <summary>The game time of its last step; &lt; 0 — none since the load.</summary>
        public double LastStepUT = -1;
        /// <summary>For the tests and the bridge.</summary>
        public long Steps, Failed;
        public double AskedEc, DepositedEc, DrawnEc, LostEc;
    }

    /// <summary>
    /// Р17 в (ECONOMY_draft.txt 24.3; stage 7, portion 7-3в), with Н1: a cable distributor gives the EC of ITS vessel to the brigades
    /// it feeds, always through this counter — for loaded vessels too (one loaded and the other not is the usual case).
    /// - Each of its Kerbalism steps it asks its vessel for the demand of the brigades it feeds that work now, no more than its cap
    ///   (100 kW a part) × the step. The step is confirmed — its EC goes into the counter — at the start of the NEXT step, and only if
    ///   the vessel's EC is above 0 there (Н1); else not, and the step after asks nothing (the battery charges).
    /// - A brigade draws its step's power from the counter: the share it got is known at once (BrigadeEnergy.Fed).
    /// - The rest is lost: the counter holds no more than what its brigades draw before its next step — the demand × (its step + the
    ///   longest step of a brigade it feeds); above that, and all of it when no brigade it feeds works, is gone. Else the counter
    ///   would be a free battery for later (B-M4). A brigade that did not ask its last step (no work, its own kits ran out) is not
    ///   in the demand (Distributors.Demand); what the distributor asked for it in the step it stopped is dropped by the cap.
    /// It never powers a node (Р17 в: its vessel leaving would drop the node's modules).
    /// </summary>
    public static class DistributorCounter
    {
        /// <summary>
        /// One step of the distributor over <paramref name="elapsed"/> s: checks the step asked before by <paramref name="ecOk"/> (its
        /// vessel's EC above 0 now), drops what the counter holds above its cap, and returns the EC to ask of the vessel for this step
        /// (0 — none). <paramref name="demandKW"/> — the kW of the brigades it feeds that work now; <paramref name="horizonS"/> — the
        /// longest step of those brigades; <paramref name="maxKW"/> — the part's cap.
        /// </summary>
        public static double Advance(DistributorState s, double demandKW, double horizonS, double maxKW, bool ecOk, double elapsed)
        {
            s.Steps++;
            if (s.PendingEc > 0)
            {
                if (ecOk)
                {
                    s.Balance += s.PendingEc;
                    s.DepositedEc += s.PendingEc;
                    s.Starved = false;
                }
                else
                {
                    s.Starved = true;
                    s.Skip = true;
                    s.Failed++;
                }
                s.PendingEc = 0;
            }
            bool valid = elapsed > 0 && !double.IsInfinity(elapsed);
            double kw = Clean(Math.Min(Clean(demandKW), Clean(maxKW)));
            double step = valid ? elapsed : 0;
            if (valid) s.LastStepS = elapsed;
            s.LastKW = kw;
            double cap = kw * (step + Clean(horizonS));
            if (s.Balance > cap)
            {
                s.LostEc += s.Balance - cap;
                s.Balance = cap;
            }
            if (!(kw > 0))
            {
                // nobody to feed: not «waiting for EC» either (its window would say so after the work ended)
                s.Starved = false;
                return 0;
            }
            if (!valid) return 0;
            if (s.Skip)
            {
                s.Skip = false;
                return 0;
            }
            if (!ecOk)
            {
                // empty now: asking would fail
                s.Starved = true;
                return 0;
            }
            // the whole demand of the step: what the counter holds now is drawn before this step is confirmed (a top-up to the cap
            // would starve a loaded brigade every second step of an unloaded distributor)
            double ask = kw * step;
            if (!(ask > 0)) return 0;
            s.PendingEc = ask;
            s.AskedEc += ask;
            return ask;
        }

        /// <summary>Without Kerbalism, a loaded distributor each physics frame: the game says at once what of <paramref name="asked"/>
        /// (from <see cref="Advance"/> with ecOk) its vessel gave — <paramref name="got"/> goes into the counter now.</summary>
        public static void Confirm(DistributorState s, double asked, double got)
        {
            got = Math.Max(0, Clean(got));
            s.PendingEc = 0;
            s.Balance += got;
            s.DepositedEc += got;
            s.Starved = asked > 0 && got < asked * BrigadeEnergy.FullShare;
        }

        /// <summary>A brigade's draw: up to <paramref name="ask"/> EC out of the counter; what it got.</summary>
        public static double Draw(DistributorState s, double ask)
        {
            if (s == null || !(ask > 0) || double.IsInfinity(ask)) return 0;
            double got = Math.Min(ask, Math.Max(0, s.Balance));
            s.Balance -= got;
            s.DrawnEc += got;
            return got;
        }

        static double Clean(double v) => v > 0 && !double.IsInfinity(v) ? v : 0;
    }
}
