using System;
using System.Collections.Generic;
using System.Globalization;

namespace Homestead.Finance.Core
{
    // Launch fee per takeoff from Kerbin (rules Г1–Г9: tools/wolf_economy/ECONOMY.md, section 18, block Г).
    // No KSP or Unity types here: the vessel module (LaunchFeeModule.cs) measures the vessel and feeds a Tick;
    // tests (src/Homestead.Tests/Finance/LaunchFeeLogicTests.cs) drive this class directly. Moved as is from BureaucracyFix 0.3.0
    // (MIT, Finance/NOTICE.txt; todo/finance-module-tz.md, Ф-8, ФН29).

    /// <summary>Fee = base + per tonne × mass, at the VAB or the SPH rate.</summary>
    public sealed class FeeRates
    {
        public double VabBase = 5000;
        public double VabPerTonne = 200;
        public double SphBase = 1000;
        public double SphPerTonne = 50;

        public double Fee(double massT, bool sph)
        {
            return Math.Max(0, sph ? SphBase + SphPerTonne * massT : VabBase + VabPerTonne * massT);
        }
    }

    /// <summary>Where the vessel is in the takeoff cycle.</summary>
    public enum Phase
    {
        /// <summary>Not looked at yet (new vessel, or a save from before this version).</summary>
        Unknown,
        /// <summary>In the ground state (Г1).</summary>
        Ground,
        /// <summary>Left the ground state or a transfer point below 1 km; the takeoff is not confirmed yet (Г3).</summary>
        Pending,
        /// <summary>Takeoff confirmed, or in the air since first seen, or away from Kerbin.</summary>
        Flying,
    }

    /// <summary>A position in the frame of the body (rotates with it), metres.</summary>
    public struct Vec3
    {
        public double X, Y, Z;

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public double DistanceTo(Vec3 o)
        {
            double dx = X - o.X, dy = Y - o.Y, dz = Z - o.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }

    /// <summary>One physics frame of a loaded vessel, measured by the vessel module.</summary>
    public struct Tick
    {
        public double Time;          // universal time, s
        public bool OverKerbin;      // main body is the home body
        public bool InGround;        // Г1, see LaunchFeeLogic.IsGroundState
        public double SrfSpeed;      // m/s relative to the surface
        public double MassT;         // wet mass, t
        public Vec3 Pos;             // body frame, m
        public double Altitude;      // above sea level, m
        public double LiftUp;        // vertical aerodynamic lift of the whole vessel, kN (wings, control surfaces, rotor blades, body lift)
        public double Weight;        // mass × local gravity, kN
        public bool InAtmosphere;
    }

    /// <summary>
    /// A takeoff two vessels share: one separated from the other after it left the ground and before the takeoff was
    /// confirmed (a rocket released from a winged sled, a booster with a probe core). Whichever of them confirms first
    /// pays it, once, counting the deposit; the other owes nothing for it. Not saved: KSP does not save a vessel flying
    /// low in the atmosphere, and a lost link can only mean the other one pays as well.
    /// </summary>
    public sealed class SharedTakeoff
    {
        public bool Paid;
        public double Deposit;
        public int DepositPayday;
    }

    /// <summary>Where a rollout deposit given back goes (todo/rollout-refund-tz.md, rule Г5): out of the month's launch fees
    /// (not paid yet) or onto the account (paid already, or not known which payday took it).</summary>
    public sealed class DepositRefund
    {
        public double FromMonth;
        public double ToAccount;
        /// <summary>Not given back: the deposit is said to be in this month's fees, but they hold less (never below zero).</summary>
        public double Missing;
    }

    /// <summary>A fee booked now (for the books, the log and the screen message).</summary>
    public sealed class Charge
    {
        public string Kind;          // "takeoff" or "wings dropped"
        public bool Sph;             // rate of this charge
        public double MassT;         // mass the fee is for
        public double LiftRatio;     // vertical lift / weight, averaged over the last second before leaving the ground
        public double Fee;           // full fee of the takeoff at this rate
        public double CountedBefore; // rollout deposit (takeoff) or what the takeoff already paid (wings dropped)
        public double Amount;        // booked now = max(0, Fee − CountedBefore)
    }

    public sealed class LaunchFeeLogic
    {
        public const double GroundHeightM = 20;    // Г1: hovering lower than this, slower than SlowMs, is the ground
        public const double SlowMs = 5;            // Г1, Г2
        public const double RiseM = 100;           // Г3: confirmed by rising this much above the leave point...
        public const double AwayM = 1000;          // ...or getting this far from it
        public const double TransferBelowM = 1000; // Г2: a transfer lower than this above the ground is a landing
        public const double LiftWindowS = 1;       // Г6: lift averaged over this long before leaving the ground
        public const double SphLiftShare = 0.5;    // Г6: SPH rate when the wings hold at least this share of the weight

        private readonly FeeRates _rates;
        private readonly Queue<double[]> _samples = new Queue<double[]>(); // {time, liftUp, weight}

        public Phase Phase = Phase.Unknown;
        /// <summary>The next confirmed takeoff is paid (after a landing, a rollout, a transfer below 1 km).</summary>
        public bool Armed;
        /// <summary>Rollout fee not yet counted against a takeoff (Г5).</summary>
        public double Deposit;
        /// <summary>The number of the payday that pays <see cref="Deposit"/> (the first one after the rollout); 0 — not known (a
        /// vessel rolled out before 0.8.109, or deposits merged at a docking with one of them not known). Deposits of different
        /// paydays merged keep the earliest: a refund of a deposit that may be paid already goes onto the account, which is right
        /// either way (paid — given back; not paid yet — the payday still takes it, the account comes out the same).</summary>
        public int DepositPayday;
        /// <summary>Highest mass since the window began: the ground state after a flight, a transfer, a split (Г4).</summary>
        public double MaxMass;
        public Vec3 AnchorPos;
        public double AnchorAlt;
        public double LeaveRatio;
        public bool LeaveSph;
        /// <summary>Set by the tick (or transfer) that put the vessel into Pending: the module records the lifting parts then.</summary>
        public bool JustAnchored;
        /// <summary>Set by the tick that put the vessel into Flying: a confirmed liftoff (Г3, paid or not), first seen in
        /// the air, or away from Kerbin. The module marks its copies flown then (mark E1, ФН35).</summary>
        public bool JustFlew;

        /// <summary>Set by the tick that confirmed a liftoff from Kerbin (Г3) — not by «first seen in the air» or «away from
        /// Kerbin»: experience of parts is counted only then (Ф-15), so a vessel the player never launched (a rescue pod of a
        /// contract) gives none.</summary>
        public bool JustConfirmed;

        /// <summary>The takeoff in progress is shared with a vessel that separated during it (see SharedTakeoff).</summary>
        public SharedTakeoff Share;

        // Г7: after a takeoff at the SPH rate, until the vessel lands or leaves the atmosphere (a touch-and-go keeps it)
        public bool WingWatch;
        public double TakeoffMass;
        public double TakeoffLiftRatio;
        public double PaidForTakeoff;
        /// <summary>Г7: lifting parts recorded for this takeoff ended up on another vessel at a separation (set by the
        /// vessel module at the event, so it counts even if they are destroyed before the takeoff is confirmed).</summary>
        public bool LiftPartsSeparated;
        /// <summary>Parts that gave lift at the takeoff (persistentId), filled by the vessel module.</summary>
        public List<uint> LiftParts = new List<uint>();

        public LaunchFeeLogic(FeeRates rates)
        {
            _rates = rates;
        }

        /// <summary>Г1. landedLike = LANDED, SPLASHED or PRELAUNCH; heightAboveGround — lowest point of the vessel.</summary>
        public static bool IsGroundState(bool landedLike, double heightAboveGround, double srfSpeed)
        {
            return landedLike || (heightAboveGround < GroundHeightM && srfSpeed < SlowMs);
        }

        /// <summary>One physics frame. Returns the fee to book, or null.</summary>
        public Charge Step(Tick t)
        {
            JustAnchored = false;
            JustFlew = false;
            JustConfirmed = false;
            if (!t.OverKerbin)
            {
                JustFlew = Phase != Phase.Flying;
                Phase = Phase.Flying;
                WingWatch = false;
                _samples.Clear();
                return null;
            }

            _samples.Enqueue(new[] { t.Time, t.LiftUp, t.Weight });
            while (_samples.Count > 0 && _samples.Peek()[0] < t.Time - LiftWindowS)
                _samples.Dequeue();

            if (t.InGround)
            {
                if (Phase != Phase.Ground)
                {
                    // Г4: the window starts with every ground state, a bounce after an unconfirmed hop included (mass left
                    // behind in the air did not fly; fuel taken on after the bounce is counted from here).
                    MaxMass = t.MassT;
                    Phase = Phase.Ground;
                    ReleaseShare();
                }
                MaxMass = Math.Max(MaxMass, t.MassT);
                if (t.SrfSpeed < SlowMs)
                {
                    Armed = true; // Г2: a landing. A touch-and-go never gets this slow.
                    WingWatch = false;
                    LiftPartsSeparated = false;
                }
                return null;
            }

            switch (Phase)
            {
                case Phase.Unknown:
                    Phase = Phase.Flying; // first seen in the air: nothing is due
                    JustFlew = true;
                    return null;
                case Phase.Ground:
                    Anchor(t);
                    break;
                case Phase.Flying:
                    if (WingWatch && !t.InAtmosphere)
                        WingWatch = false;
                    return null;
            }

            // Pending
            MaxMass = Math.Max(MaxMass, t.MassT);
            if (t.Altitude - AnchorAlt > RiseM || t.Pos.DistanceTo(AnchorPos) > AwayM)
                return Confirm(t);
            return null;
        }

        /// <summary>
        /// Г2: a resource transfer, docking or crew transfer with another vessel while lower than 1 km above the
        /// ground over Kerbin (the caller checks the height). A landing at this point: the next confirmed takeoff
        /// from here is paid, by the mass from now on.
        /// </summary>
        public void Transfer(Tick t)
        {
            ReleaseShare(); // a landing of its own: no longer part of a takeoff shared with a separated vessel
            Armed = true;
            WingWatch = false;
            LiftPartsSeparated = false;
            MaxMass = t.MassT; // Г4: the window starts at the last transfer, on the ground too (cargo unloaded does not fly)
            if (Phase == Phase.Ground)
                return;
            Anchor(t);
        }

        /// <summary>Г9: this vessel separated, on the ground, from a vessel standing on the ground. A new mass window;
        /// child = the separated vessel starts "on the ground" (paid next takeoff, no deposit).</summary>
        public void SplitOnGround(Tick t, bool child)
        {
            MaxMass = t.MassT;
            if (!child)
                return;
            Armed = true;
            Deposit = 0;
            DepositPayday = 0;
            if (t.InGround)
            {
                Phase = Phase.Ground;
            }
            else
            {
                Anchor(t); // e.g. separated on top of a tall stand: counts from here
            }
        }

        /// <summary>Docking: this vessel absorbs other (KSP keeps the target's vessel). Deposits add up; the mass is
        /// measured on the merged vessel (a docking below 1 km also starts a new window through Transfer).</summary>
        public void Absorb(LaunchFeeLogic other)
        {
            DepositPayday = EarlierPayday(Deposit, DepositPayday, other.Deposit, other.DepositPayday);
            Deposit += other.Deposit;
            Armed |= other.Armed;
        }

        /// <summary>The payday of two deposits put together: the earlier one, 0 if either is not known (deposits of 0 ignored).</summary>
        public static int EarlierPayday(double depositA, int paydayA, double depositB, int paydayB)
        {
            if (depositA <= 0) return depositB > 0 ? paydayB : 0;
            if (depositB <= 0) return paydayA;
            if (paydayA <= 0 || paydayB <= 0) return 0;
            return Math.Min(paydayA, paydayB);
        }

        /// <summary>
        /// This vessel separated from parent while parent's takeoff was not confirmed yet (Г3: what lifted it does not
        /// matter). It carries on that takeoff: the leave point, the rate, the mass window of the whole vessel, the
        /// recorded lifting parts. The two share the takeoff: it is paid once, by whichever confirms first. The module
        /// marks LiftPartsSeparated on the side the lifting parts left. False if parent was not taking off.
        /// </summary>
        public bool InheritTakeoff(LaunchFeeLogic parent)
        {
            if (parent.Phase != Phase.Pending)
                return false;
            if (parent.Share == null)
            {
                parent.Share = new SharedTakeoff { Deposit = parent.Deposit, DepositPayday = parent.DepositPayday };
                parent.Deposit = 0;
                parent.DepositPayday = 0;
            }
            Share = parent.Share;
            Phase = Phase.Pending;
            Armed = parent.Armed;
            Deposit = 0;
            DepositPayday = 0;
            MaxMass = parent.MaxMass;
            AnchorPos = parent.AnchorPos;
            AnchorAlt = parent.AnchorAlt;
            LeaveRatio = parent.LeaveRatio;
            LeaveSph = parent.LeaveSph;
            LiftParts = new List<uint>(parent.LiftParts);
            LiftPartsSeparated = parent.LiftPartsSeparated;
            WingWatch = false;
            return true;
        }

        /// <summary>Rollout from the VAB/SPH: its fee is the deposit of the first takeoff (Г5). payday — the number of the payday
        /// that pays it (0 — not known).</summary>
        public void Rollout(double deposit, int payday = 0)
        {
            Armed = true;
            Deposit = deposit;
            DepositPayday = deposit > 0 ? payday : 0;
        }

        /// <summary>The vessel is recovered with a deposit no confirmed takeoff has counted (todo/rollout-refund-tz.md): the
        /// deposit is given back whole. Returns it (0 — nothing to give back) and its payday; the vessel keeps none. A deposit
        /// still parked in an unconfirmed shared takeoff comes with it (a stage recovered before its own tick released the
        /// share, e.g. the commanded part was lost): given back once — the other vessel finds the share empty, and should it
        /// confirm that takeoff later, pays it in full.</summary>
        public double TakeRefund(out int payday)
        {
            ReleaseShare();
            double deposit = Math.Max(0, Deposit);
            payday = deposit > 0 ? DepositPayday : 0;
            Deposit = 0;
            DepositPayday = 0;
            return deposit;
        }

        /// <summary>
        /// Where a deposit given back goes. Its payday is the next one (<paramref name="nextPayday"/>): it is still in the month's
        /// launch fees — they go down by it, never below zero (what they lack is <see cref="DepositRefund.Missing"/>, not given
        /// back). Any other payday, or not known: onto the account. Never more than the deposit.
        /// </summary>
        public static DepositRefund Refund(double deposit, int depositPayday, int nextPayday, double monthFees)
        {
            var r = new DepositRefund();
            if (!(deposit > 0))
                return r;
            if (depositPayday > 0 && depositPayday == nextPayday)
            {
                r.FromMonth = Math.Min(deposit, Math.Max(0, monthFees));
                r.Missing = deposit - r.FromMonth;
            }
            else
            {
                r.ToAccount = deposit;
            }
            return r;
        }

        /// <summary>Г7: a part that gave lift at the SPH-rate takeoff left the vessel before it left the atmosphere.
        /// The takeoff is recounted at the VAB rate on the takeoff mass; the difference is booked.</summary>
        public Charge WingsDropped()
        {
            if (!WingWatch)
                return null;
            WingWatch = false;
            LiftPartsSeparated = false;
            double vab = _rates.Fee(TakeoffMass, false);
            var c = new Charge
            {
                Kind = "wings dropped",
                Sph = false,
                MassT = TakeoffMass,
                LiftRatio = TakeoffLiftRatio,
                Fee = vab,
                CountedBefore = PaidForTakeoff,
                Amount = Math.Max(0, vab - PaidForTakeoff),
            };
            PaidForTakeoff = Math.Max(PaidForTakeoff, vab);
            return c;
        }

        private void Anchor(Tick t)
        {
            double lift = 0, weight = 0;
            foreach (double[] s in _samples)
            {
                lift += s[1];
                weight += s[2];
            }
            LeaveRatio = weight > 0 ? lift / weight : 0;
            LeaveSph = LeaveRatio >= SphLiftShare;
            AnchorPos = t.Pos;
            AnchorAlt = t.Altitude;
            Phase = Phase.Pending;
            JustAnchored = true;
        }

        /// <summary>Back on the ground: a shared takeoff not paid yet gives this vessel its deposit back.</summary>
        private void ReleaseShare()
        {
            if (Share == null)
                return;
            if (!Share.Paid)
            {
                DepositPayday = EarlierPayday(Deposit, DepositPayday, Share.Deposit, Share.DepositPayday);
                Deposit += Share.Deposit;
                Share.Deposit = 0;
                Share.DepositPayday = 0;
            }
            Share = null;
        }

        private Charge Confirm(Tick t)
        {
            Phase = Phase.Flying;
            JustFlew = true;
            JustConfirmed = true;
            SharedTakeoff share = Share;
            Share = null;
            if (!Armed)
                return null; // touch-and-go, a bounce after a paid takeoff, or first seen in the air; the wing watch
                             // of an earlier SPH takeoff goes on
            if (share != null && share.Paid)
            {
                Armed = false; // the vessel it separated from paid this takeoff
                LiftPartsSeparated = false;
                return null;
            }
            double deposit = Deposit + (share?.Deposit ?? 0);
            double fee = _rates.Fee(MaxMass, LeaveSph);
            var c = new Charge
            {
                Kind = "takeoff",
                Sph = LeaveSph,
                MassT = MaxMass,
                LiftRatio = LeaveRatio,
                Fee = fee,
                CountedBefore = deposit,
                Amount = Math.Max(0, fee - deposit),
            };
            if (share != null)
            {
                share.Paid = true;
                share.Deposit = 0;
                share.DepositPayday = 0;
            }
            TakeoffMass = MaxMass;
            TakeoffLiftRatio = LeaveRatio;
            PaidForTakeoff = Math.Max(fee, deposit);
            Deposit = 0;
            DepositPayday = 0;
            Armed = false;
            WingWatch = LeaveSph && t.InAtmosphere;
            if (!WingWatch)
            {
                LiftParts.Clear();
                LiftPartsSeparated = false;
            }
            return c;
        }

        // ------------------------------------------------------------ save / load

        public void Save(Action<string, string> set)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            set("phase", Phase.ToString());
            set("armed", Armed.ToString());
            set("deposit", Deposit.ToString("R", inv));
            set("depositPayday", DepositPayday.ToString(inv));
            set("maxMass", MaxMass.ToString("R", inv));
            set("anchor", string.Format(inv, "{0:R},{1:R},{2:R},{3:R}", AnchorPos.X, AnchorPos.Y, AnchorPos.Z, AnchorAlt));
            set("leaveRatio", LeaveRatio.ToString("R", inv));
            set("leaveSph", LeaveSph.ToString());
            set("wingWatch", WingWatch.ToString());
            set("takeoffMass", TakeoffMass.ToString("R", inv));
            set("takeoffLiftRatio", TakeoffLiftRatio.ToString("R", inv));
            set("liftPartsSeparated", LiftPartsSeparated.ToString());
            set("paidForTakeoff", PaidForTakeoff.ToString("R", inv));
            set("liftParts", string.Join(",", LiftParts));
        }

        /// <summary>Returns false when the node holds no state (a vessel from before this version).</summary>
        public bool Load(Func<string, string> get)
        {
            string phase = get("phase");
            if (string.IsNullOrEmpty(phase))
                return false;
            CultureInfo inv = CultureInfo.InvariantCulture;
            Enum.TryParse(phase, out Phase);
            bool.TryParse(get("armed"), out Armed);
            double.TryParse(get("deposit"), NumberStyles.Float, inv, out Deposit);
            int.TryParse(get("depositPayday"), NumberStyles.Integer, inv, out DepositPayday);   // missing (before 0.8.109) — 0
            double.TryParse(get("maxMass"), NumberStyles.Float, inv, out MaxMass);
            string[] a = (get("anchor") ?? "").Split(',');
            if (a.Length == 4)
            {
                double.TryParse(a[0], NumberStyles.Float, inv, out AnchorPos.X);
                double.TryParse(a[1], NumberStyles.Float, inv, out AnchorPos.Y);
                double.TryParse(a[2], NumberStyles.Float, inv, out AnchorPos.Z);
                double.TryParse(a[3], NumberStyles.Float, inv, out AnchorAlt);
            }
            double.TryParse(get("leaveRatio"), NumberStyles.Float, inv, out LeaveRatio);
            bool.TryParse(get("leaveSph"), out LeaveSph);
            bool.TryParse(get("wingWatch"), out WingWatch);
            double.TryParse(get("takeoffMass"), NumberStyles.Float, inv, out TakeoffMass);
            double.TryParse(get("takeoffLiftRatio"), NumberStyles.Float, inv, out TakeoffLiftRatio);
            bool.TryParse(get("liftPartsSeparated"), out LiftPartsSeparated);
            double.TryParse(get("paidForTakeoff"), NumberStyles.Float, inv, out PaidForTakeoff);
            LiftParts.Clear();
            foreach (string id in (get("liftParts") ?? "").Split(','))
                if (uint.TryParse(id, out uint v))
                    LiftParts.Add(v);
            return true;
        }
    }
}
