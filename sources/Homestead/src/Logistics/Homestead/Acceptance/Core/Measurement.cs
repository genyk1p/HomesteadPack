using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Acceptance.Core
{
    /// <summary>Where the measurement is (ПМ1, ПМ5, ПМ7): going on rails, the trial, the warm-up, the counted day, its result.</summary>
    public enum MeasurePhase { Start, Probe, Warmup, Day, Result }

    /// <summary>Why a measurement ended without a result. The player's words: #LOC_Homestead_Accept_Why_&lt;name&gt;.</summary>
    public enum MeasureFail
    {
        None,
        // the player or the game ended it
        Cancelled, OffRails, Message, NoRails, SceneLeft, OtherVessel, SwitchedOff, Loaded, ModError,
        // the ship changed (ПМ16)
        Thrust, Orbit, Place, Body, Parts, Crew, Tanks, Transfer, Recovered,
        // the ship does not hold (ПМ3, ПМ5, ПМ8, ПМ11)
        EnergyOut, EnergyFell, HeatRose, HeatTop, Reactor, CrewSupplies, RanOut, Reserve, TankSmall,
        // the kerbals (Br2-1)
        Dose, Storm,
        // the node (ПМ6)
        NodeShort,
        // the load of a power station (ПМ12)
        Power,
        // the gas scoop aboard stopped (СГ14)
        Scoop,
    }

    /// <summary>What a step of the game brought for one resource: what the open tanks hold, what the crew moved, what the drills dug.</summary>
    public struct StepReading
    {
        public double Now, Crew, Mined, Fades;
    }

    /// <summary>
    /// The measurement of one ship, without the game (ПМ1, ПМ7): its resources' ledgers and the clock — the trial at 20 %, then
    /// 5 %, the warm-up, the counted day. The game's side hands in every step of Kerbalism's and writes the levels given back.
    /// </summary>
    public sealed class Measurement
    {
        public readonly AcceptNumbers Numbers;
        public readonly Dictionary<string, ResourceLedger> Ledgers = new Dictionary<string, ResourceLedger>(StringComparer.Ordinal);
        /// <summary>The game's day, s (43 200 with JNSQ).</summary>
        public readonly double Day;

        public MeasurePhase Phase { get; private set; } = MeasurePhase.Start;
        /// <summary>Game seconds since the phase began.</summary>
        public double PhaseSeconds { get; private set; }
        public MeasureFail Fail { get; private set; }
        /// <summary>What the failure names: a resource, a part, a number.</summary>
        public string FailDetail { get; private set; }
        /// <summary>The largest share of a swapped tank the station's processes drew in the last step, and which tank (a crew's drink is
        /// one at any rate). A process takes in a step no more
        /// than the tank holds (Kerbalism: than it held a step ago), so at a third of it and over the step is too long for the
        /// tank — the process would be measured slower than it is.</summary>
        public double Drain { get; private set; }
        public string DrainOf { get; private set; }
        public const double DrainMost = 1.0 / 3;
        /// <summary>A process that wants more than half of the tank in a step gets a half of it on the average: Kerbalism counts on what
        /// was there after the step before, and the mod has poured in since (seen in the game 2026-12-18).</summary>
        public const double DrainHalf = 0.45;

        /// <summary>The tank is too small for the slowest time warp too: the process cannot be measured at its pace.</summary>
        public bool TankTooSmall(int index) => index <= 1 && Drain >= DrainHalf;

        /// <summary>The time warp for the tanks: the highest rate, below the one at <paramref name="index"/>, whose step draws no more
        /// than <see cref="DrainMost"/> of them, judging by the last one; <paramref name="index"/> itself — it does already.</summary>
        public int SlowerIndex(IList<float> rates, int index)
        {
            if (Drain <= DrainMost || index <= 1) return index;
            double most = rates[index] * DrainMost / Drain;
            int i = index - 1;
            while (i > 1 && rates[i] > most) i--;
            return i;
        }

        /// <summary>Kerbals are aboard: an empty battery kills them, so it may not stay empty before the counted day either.</summary>
        public bool Crewed;
        /// <summary>So long the batteries may be empty before the counted day with a crew, game seconds: the first steps at a low
        /// level, until the generator fills them.</summary>
        public const double EmptyWait = 600;
        double emptyFor;
        /// <summary>The waste heat, a share of its scale, when the counted day began.</summary>
        public double HeatAtDay { get; private set; }
        public double EnergyAtDay { get; private set; }
        /// <summary>The lowest share of the batteries seen in the counted day.</summary>
        public double EnergyLow { get; private set; } = 1;

        double drawnKJ;
        /// <summary>The power the station's processes took in the phase, kW on the average (В-acc-7): not the crew's, not the drills', not what
        /// the factories of JoinRules.Unmetered took.</summary>
        public double DrawnKW => PhaseSeconds > 0 ? drawnKJ / PhaseSeconds : 0;

        /// <summary>The power the processes took in a step: before <see cref="Step"/> counts it.</summary>
        public void Draw(double kW, double elapsed)
        {
            if (Phase != MeasurePhase.Start && Phase != MeasurePhase.Result) drawnKJ += Math.Max(0, kW) * elapsed;
        }

        public Measurement(AcceptNumbers numbers, double day)
        {
            Numbers = numbers;
            Day = day;
        }

        public double PhaseLength =>
            Phase == MeasurePhase.Probe ? Numbers.ProbeSeconds : Phase == MeasurePhase.Warmup ? Numbers.WarmupSeconds
            : Phase == MeasurePhase.Day ? Numbers.DaySeconds(Day) : 0;

        /// <summary>The share of the whole measurement done.</summary>
        public double Progress
        {
            get
            {
                double done = Phase == MeasurePhase.Result ? Numbers.TotalSeconds(Day) : PhaseSeconds;
                if (Phase == MeasurePhase.Warmup || Phase == MeasurePhase.Day) done += Numbers.ProbeSeconds;
                if (Phase == MeasurePhase.Day) done += Numbers.WarmupSeconds;
                return Math.Min(1, done / Numbers.TotalSeconds(Day));
            }
        }

        /// <summary>The ship is on rails, its tanks are recorded: the trial begins. The ledgers to write at a level: every swapped one.</summary>
        public void Begin()
        {
            foreach (var l in Ledgers.Values) l.Begin();
            Enter(MeasurePhase.Probe, Numbers.LevelProbe);
        }

        void Enter(MeasurePhase phase, double level)
        {
            Phase = phase;
            PhaseSeconds = 0;
            drawnKJ = 0;
            foreach (var l in Ledgers.Values)
                if (l.Swapped && level > 0) l.Level(level);
                else l.NewPhase();
        }

        public void Failed(MeasureFail why, string detail = null)
        {
            if (Fail != MeasureFail.None) return;
            Fail = why;
            FailDetail = detail;
        }

        /// <summary>
        /// A step of <paramref name="elapsed"/> game seconds. <paramref name="read"/> — the resource's amount now and the crew's part
        /// of its change; <paramref name="heat"/> — the waste heat, a share of its scale. A failure found by the game's side before
        /// the step (<see cref="Failed"/>) keeps the inputs of the step unpoured. Returns true when every tank of a swapped
        /// resource goes to one level now (a phase began): write the ledgers' <see cref="ResourceLedger.Last"/> evenly.
        /// </summary>
        public bool Step(double elapsed, Func<ResourceLedger, StepReading> read, double heat)
        {
            if (Phase == MeasurePhase.Start || Phase == MeasurePhase.Result) return false;
            PhaseSeconds += elapsed;
            var readings = Ledgers.Values.Select(l => new KeyValuePair<ResourceLedger, StepReading>(l, read(l))).ToList();
            // ПМ16: first whether the step is good, then the pouring in — a failed step's inputs are the player's loss
            Drain = 0;
            foreach (var r in readings)
            {
                var l = r.Key;
                if (!l.Swapped || l.Energy || !(l.Last > 0)) continue;
                double share = (l.Last - r.Value.Now + Math.Min(0, r.Value.Crew)) / l.Last;
                if (share <= Drain) continue;
                Drain = share;
                DrainOf = l.Name;
            }
            bool day = Phase == MeasurePhase.Day;
            if (day && heat >= AcceptNumbers.HeatTop) Failed(MeasureFail.HeatTop);
            foreach (var r in readings)
                if (r.Key.Energy && r.Key.Room > 0)
                {
                    if (day) EnergyLow = Math.Min(EnergyLow, r.Value.Now / r.Key.Room);
                    bool empty = r.Value.Now <= r.Key.Room * 1e-6;
                    emptyFor = empty ? emptyFor + elapsed : 0;
                    if (empty && (day || Crewed && emptyFor >= EmptyWait)) Failed(MeasureFail.EnergyOut);
                }
            foreach (var r in readings)
            {
                r.Key.Step(r.Value.Now, r.Value.Crew, Fail == MeasureFail.None, r.Value.Fades);
                r.Key.Dig(r.Value.Mined);
                if (Fail != MeasureFail.None) continue;
                if (r.Key.CrewOut) Failed(MeasureFail.CrewSupplies, r.Key.Name);
                else if (Phase == MeasurePhase.Day && r.Key.RanOut(r.Value.Now)) Failed(MeasureFail.RanOut, r.Key.Name);
            }
            if (Fail != MeasureFail.None || PhaseSeconds < PhaseLength - 1e-6) return false;
            switch (Phase)
            {
                case MeasurePhase.Probe:
                    Enter(MeasurePhase.Warmup, Numbers.LevelDay);
                    return true;
                case MeasurePhase.Warmup:
                    // the levels stay: what has come by the warm-up stays in the tanks, the counted day starts from it
                    Enter(MeasurePhase.Day, 0);
                    HeatAtDay = heat;
                    EnergyAtDay = Energy?.Last ?? 0;
                    return false;
                default:
                    EndDay(heat);
                    return false;
            }
        }

        public ResourceLedger Energy => Ledgers.Values.FirstOrDefault(l => l.Energy);

        void EndDay(double heat)
        {
            var e = Energy;
            if (e != null && e.Last < EnergyAtDay - AcceptNumbers.EnergyEndTol * e.Room) Failed(MeasureFail.EnergyFell);
            else if (heat > HeatAtDay + AcceptNumbers.HeatEndTol) Failed(MeasureFail.HeatRose);
            else
            {
                var r = Ledgers.Values.FirstOrDefault(l => l.LivesByReserve);
                if (r != null) Failed(MeasureFail.Reserve, r.Name);
            }
            if (Fail == MeasureFail.None) Phase = MeasurePhase.Result;
        }

        /// <summary>The same of what the drills dug of it.</summary>
        public double MinedPerDay(ResourceLedger l) => PhaseSeconds > 0 ? l.Mined * Day / PhaseSeconds : 0;

        /// <summary>ПМ11: what a resource's net of the phase is a day, units of the game (the last step goes a little over the day).</summary>
        public double PerDay(ResourceLedger l) => PhaseSeconds > 0 ? l.Net * Day / PhaseSeconds : 0;

        /// <summary>
        /// ПМ11: steps a day: an input rounded up, an output down; a thousandth of a step is noise. Signed: over zero — output.
        /// </summary>
        public static int Steps(double unitsPerDay, double stepOfUnit)
        {
            double steps = unitsPerDay / stepOfUnit;
            if (Math.Abs(steps) < 1e-3) return 0;
            return steps < 0 ? -(int)Math.Ceiling(-steps - 1e-3) : (int)Math.Floor(steps + 1e-3);
        }
    }
}
