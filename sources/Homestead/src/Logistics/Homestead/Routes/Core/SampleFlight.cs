using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Homestead.Routes.Core
{
    /// <summary>Where a sample round trip A -> B -> A is (ECONOMY.md section 8, Б1).</summary>
    public enum SamplePhase
    {
        /// <summary>Not started (or reset).</summary>
        None,
        /// <summary>Connected at A, flying to B: leg 0.</summary>
        Out,
        /// <summary>Connected at B, flying back to A: leg 1.</summary>
        Back,
        /// <summary>Docked, took resources or a part from another vessel, or the recording failed: it no longer counts (8.1),
        /// start again at A.</summary>
        Broken,
    }

    /// <summary>The ship's class by its sample (8.3, Б3), checked in this order.</summary>
    public enum ShipClass
    {
        /// <summary>Left the sphere of influence of the planet of depot A (the planet — the body going round the star).</summary>
        Interplanetary,
        /// <summary>Entered an atmosphere faster than <see cref="SampleFlight.FastEntryMs"/>.</summary>
        Reentry,
        /// <summary>Landed on its wheels (not landing legs) in an atmosphere after a flight.</summary>
        Plane,
        /// <summary>Never left the ground.</summary>
        Ground,
        /// <summary>Anything else.</summary>
        Vacuum,
    }

    /// <summary>Why a sample cannot be scored at A; <see cref="None"/> — it can.</summary>
    public enum SampleRefusal
    {
        None,
        /// <summary>Never connected at A (or started before this version).</summary>
        NotStarted,
        /// <summary>Not connected at B yet.</summary>
        NotBack,
        /// <summary>Docking or a transfer from another vessel on the way (<see cref="SampleFlight.BrokenBy"/>).</summary>
        Broken,
        /// <summary>Less than <see cref="SampleFlight.KeepDryShare"/> of the dry mass of the parts it left A with came back.</summary>
        DryMass,
        /// <summary>No cargo container stayed on board the whole way.</summary>
        NoContainers,
        /// <summary>An engine burned a propellant made of electric charge (KSPIE's VacuumPlasma; 8.2).</summary>
        EcPropellant,
        /// <summary>An engine burned a propellant the economy model has no step for: a depot cannot pay it.</summary>
        PropellantNotInModel,
    }

    /// <summary>
    /// The recorder of a sample round trip of a cargo route (ECONOMY.md section 8; ТЗ этап 4, порция 4-1: Б2, Б3, Б5, Б9) — pure,
    /// compiled into Homestead.Tests too. The transporter module feeds it every physics frame while the vessel is loaded:
    /// the amounts in its tanks (<see cref="Tanks"/>), the situation, the body, the thrust; events — the takeoffs from Kerbin
    /// with their fee, docking, transfers and parts from other vessels, a failure of the recording (<see cref="Break"/>).
    /// <para>What is burned (Б2): every fall of a counted resource from one frame to the next goes to <see cref="Burned"/> of the
    /// current leg, every rise to <see cref="Filled"/> (refuelling at B, a hopper, an onboard drill or ISRU) and is not paid. A
    /// resource gone from the tanks (a part dropped) fell to zero. Which resources count is the module's choice (it leaves out
    /// electric charge, intake air, massless resources and the crew's life support).</para>
    /// </summary>
    public sealed class SampleFlight
    {
        /// <summary>8.1: the sample counts if at least this share of the dry mass of the same parts came back to A.</summary>
        public const double KeepDryShare = 0.95;
        /// <summary>8.3, sign 2: entering an atmosphere faster than this, m/s relative to the surface, is a returning rocket.</summary>
        public const double FastEntryMs = 1500;
        /// <summary>A vessel in the air higher than this over the ground has left it (rover jumps and bounces do not count;
        /// the same height confirms a takeoff, Г3).</summary>
        public const double LeftGroundM = 100;

        public SamplePhase Phase;
        /// <summary>Why it broke: "docking", "transfer" or "error" (the module's key); null — not broken.</summary>
        public string BrokenBy;
        /// <summary>The planet of depot A: the body going round the star (no depot is at a star, А7).</summary>
        public string OriginPlanet;
        /// <summary>Universal time of the connection at A and at B, s.</summary>
        public double StartUT, ArriveUT;
        /// <summary>Crew on board at A.</summary>
        public int Crew;
        /// <summary>Dry mass of every part at A, t, by the part's persistent id.</summary>
        public readonly Dictionary<uint, double> StartDry = new Dictionary<uint, double>();
        /// <summary>Units burned, by resource: [0] — leg A -> B, [1] — leg B -> A.</summary>
        public readonly Dictionary<string, double>[] Burned = { new Dictionary<string, double>(), new Dictionary<string, double>() };
        /// <summary>Units that came into the tanks on the way, by resource, per leg (not paid).</summary>
        public readonly Dictionary<string, double>[] Filled = { new Dictionary<string, double>(), new Dictionary<string, double>() };
        /// <summary>Units that came into the tanks anywhere but at depot A, by resource (8.6: a route whose fuel A pays alone is flown on A's
        /// fuel only — a hopper, a drill, ISRU on the way close it). Null — not known: a sample started before 0.9.13
        /// (<see cref="Filled"/> then stands for it).</summary>
        public Dictionary<string, double> FilledAway = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Δv of the engines' thrust, m/s, per leg (for k_п of Б4).</summary>
        public readonly double[] DeltaV = new double[2];
        /// <summary>The engines' impulse, kN·s, and the propellant it took at their Isp, t, per leg (<see cref="Exhaust"/>,
        /// <see cref="RailsBurn"/>): the exhaust speed for the ship's own Δv and the fuel of the mean day (Б4). Not recorded before
        /// 0.8.59: a leg flown partly before has less of it than it burned — «без окон» sees the thrust as lost and keeps the window.</summary>
        public readonly double[] Impulse = new double[2], ImpulsePropellantT = new double[2];
        /// <summary>Thrust the module did not count, kN·s, per leg: an engine claimed it, but its propellant did not leave the tanks
        /// (production topping it up, an infinite-propellant cheat, a stopped engine). For the log; not saved.</summary>
        public readonly double[] SkippedImpulse = new double[2];
        public bool LeftPlanet, FastEntry, LandedOnWheels, LeftGround;
        /// <summary>Every body whose sphere of influence the vessel was in (Б5).</summary>
        public readonly SortedSet<string> Bodies = new SortedSet<string>(StringComparer.Ordinal);
        /// <summary>Σ of the full fees of its takeoffs from Kerbin (Б9: the route's virtual launch fee per flight).</summary>
        public double LaunchFee;
        public int Takeoffs;
        /// <summary>The full fee of its last takeoff (the rate it took off at): dropped wings (Г8) add the VAB fee minus this.</summary>
        public double LastTakeoffFee;
        /// <summary>The launch fee was not tracked at some moment of the trip (the finance module off): <see cref="LaunchFee"/>
        /// may miss takeoffs.</summary>
        public bool FeesUntracked;
        /// <summary>A sample of a one-way route (todo/serial-tz.md, stage 4; СЕР15): from the pad at A to the connection at B, scored
        /// there; set by the transporter right after <see cref="Start"/>.</summary>
        public bool OneWay;
        /// <summary>Resources the engines drew.</summary>
        public readonly SortedSet<string> Propellants = new SortedSet<string>(StringComparer.Ordinal);
        /// <summary>The first propellant made of electric charge an engine drew; null — none.</summary>
        public string EcPropellant;
        /// <summary>Keys of the last <see cref="Load"/> that were there but could not be read (for the log).</summary>
        public readonly List<string> LoadErrors = new List<string>();

        private readonly Dictionary<string, double> _last = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly List<string> _keys = new List<string>();
        private bool _known, _flying, _inAtmosphere;

        public bool Recording => Phase == SamplePhase.Out || Phase == SamplePhase.Back;
        /// <summary>0 — A -> B, 1 — B -> A.</summary>
        public int Leg => Phase == SamplePhase.Back ? 1 : 0;

        // ------------------------------------------------------------ the round trip

        /// <summary>Connected at A: a new sample, the tanks as they are now are the baseline (nothing burned yet).</summary>
        public void Start(double ut, string originPlanet, int crew, IEnumerable<KeyValuePair<uint, double>> dry,
                          IEnumerable<KeyValuePair<string, double>> tanks)
        {
            Reset();
            Phase = SamplePhase.Out;
            StartUT = ut;
            OriginPlanet = originPlanet;
            Crew = crew;
            foreach (var p in dry)
                StartDry[p.Key] = p.Value;
            foreach (var t in tanks)
                _last[t.Key] = t.Value;
        }

        /// <summary>Connected at B: leg 1 starts. False — not flying to B now.</summary>
        public bool ArriveAtDestination(double ut)
        {
            if (Phase != SamplePhase.Out)
                return false;
            Phase = SamplePhase.Back;
            ArriveUT = ut;
            return true;
        }

        /// <summary>Docking or a transfer from another vessel (<paramref name="by"/>): the sample no longer counts. Nothing
        /// happens when it is not being recorded.</summary>
        public void Break(string by)
        {
            if (!Recording)
                return;
            Phase = SamplePhase.Broken;
            BrokenBy = by;
        }

        public void Reset()
        {
            Phase = SamplePhase.None;
            BrokenBy = null;
            OriginPlanet = null;
            StartUT = ArriveUT = 0;
            Crew = 0;
            StartDry.Clear();
            for (int i = 0; i < 2; i++)
            {
                Burned[i].Clear();
                Filled[i].Clear();
                DeltaV[i] = 0;
                Impulse[i] = ImpulsePropellantT[i] = SkippedImpulse[i] = 0;
            }
            FilledAway = new Dictionary<string, double>(StringComparer.Ordinal);
            LeftPlanet = FastEntry = LandedOnWheels = LeftGround = false;
            Bodies.Clear();
            LaunchFee = 0;
            Takeoffs = 0;
            LastTakeoffFee = 0;
            FeesUntracked = false;
            OneWay = false;
            Propellants.Clear();
            EcPropellant = null;
            LoadErrors.Clear();
            _last.Clear();
            _known = _flying = _inAtmosphere = false;
        }

        // ------------------------------------------------------------ what the module feeds

        /// <summary>The counted resources in the tanks now, units. A fall since the last call is burned on this leg, a rise filled;
        /// a resource not given now fell to zero.</summary>
        public void Tanks(IReadOnlyDictionary<string, double> now)
        {
            FellNow.Clear();
            RoseNow.Clear();
            if (!Recording)
                return;
            _keys.Clear();
            _keys.AddRange(_last.Keys);
            foreach (var r in _keys)
                if (!now.ContainsKey(r))
                    Change(r, -_last[r]);
            foreach (var p in now)
            {
                _last.TryGetValue(p.Key, out double before);
                Change(p.Key, p.Value - before);
            }
            _last.Clear();
            foreach (var p in now)
                _last[p.Key] = p.Value;
        }

        /// <summary>What fell at the last <see cref="Tanks"/> (this frame), units by resource (float noise left out): an
        /// engine's thrust counts only if its propellant fell about as much as the engines drawing it claim — a stopped engine
        /// keeps its last thrust and draw (the module); on rails the fall itself is the burn of KSPIE's engines.</summary>
        public readonly Dictionary<string, double> FellNow = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>What rose at the last <see cref="Tanks"/> (this frame), units by resource (float noise left out).</summary>
        public readonly Dictionary<string, double> RoseNow = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>The vessel is not at depot A: what rose this frame was filled on the way (<see cref="FilledAway"/>).</summary>
        public void RoseAway()
        {
            if (!Recording || FilledAway == null)
                return;
            foreach (var p in RoseNow)
                Add(FilledAway, p.Key, p.Value);
        }

        /// <summary>The least that counts as refuelling on the way: a kilogram and a thousandth of what the trip burned of the resource —
        /// less is the noise of the tanks.</summary>
        public const double FilledNoiseT = 0.001, FilledNoiseShare = 0.001;

        /// <summary>8.6: the resources filled on the way and burned — with any, the depots pay the route leg by leg only; none — depot A may pay it all.
        /// <paramref name="density"/> — t a unit.</summary>
        public List<string> RefuelledOnWay(Func<string, double> density)
        {
            var away = FilledAway ?? Filled[0].Concat(Filled[1]).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Sum(p => p.Value));
            return away.Where(p =>
            {
                Burned[0].TryGetValue(p.Key, out double there);
                Burned[1].TryGetValue(p.Key, out double back);
                double t = density(p.Key);
                // a resource the trip never burned is no fuel: a reactor's waste, a fuel cell's by-product fill their tanks by themselves
                return t > 0 && (there + back) * t > FilledNoiseT && p.Value * t > FilledNoiseT + FilledNoiseShare * (there + back) * t;
            }).Select(p => p.Key).OrderBy(r => r, StringComparer.Ordinal).ToList();
        }

        private void Change(string resource, double d)
        {
            if (d < 0)
            {
                Add(Burned[Leg], resource, -d);
                if (d < -1e-9)
                    FellNow[resource] = -d;
            }
            else if (d > 0)
            {
                Add(Filled[Leg], resource, d);
                if (d > 1e-9)
                    RoseNow[resource] = d;
            }
        }

        /// <summary>What an engine drew of a resource the tanks do not count (the crew's water as a propellant): burned too.</summary>
        public void EngineDraw(string resource, double units)
        {
            if (Recording && units > 0)
                Add(Burned[Leg], resource, units);
        }

        /// <summary>An engine drew <paramref name="resource"/> this frame; <paramref name="madeOfEc"/> — the propellant is made of
        /// electric charge (the module knows which).</summary>
        public void Propellant(string resource, bool madeOfEc)
        {
            if (!Recording)
                return;
            Propellants.Add(resource);
            if (madeOfEc && EcPropellant == null)
                EcPropellant = resource;
        }

        /// <summary>The engines' thrust gave <paramref name="accel"/> m/s² for <paramref name="dt"/> s.</summary>
        public void Thrust(double accel, double dt)
        {
            if (Recording && accel > 0 && dt > 0 && !double.IsInfinity(accel) && !double.IsInfinity(dt))
                DeltaV[Leg] += accel * dt;
        }

        /// <summary>An engine gave <paramref name="thrustKN"/> kN at <paramref name="ispS"/> s for <paramref name="dt"/> s: its
        /// impulse and the propellant that took (F ÷ (Isp × g0) a second).</summary>
        public void Exhaust(double thrustKN, double ispS, double dt)
        {
            if (!Recording || thrustKN <= 0 || ispS <= 0 || dt <= 0 || double.IsNaN(thrustKN) || double.IsNaN(ispS))
                return;
            if (double.IsInfinity(thrustKN) || double.IsInfinity(ispS))
                return;   // KSPIE warns its engines can report infinite thrust or Isp: one such frame would spoil ve for the leg
            Impulse[Leg] += thrustKN * dt;
            ImpulsePropellantT[Leg] += thrustKN * dt / (ispS * NoWindow.G0);
        }

        /// <summary>
        /// A burn on rails (KSPIE's warp engines and electric or fusion controllers burn under time warp: propellant from the
        /// tanks, then a nudge of the orbit): <paramref name="propellantT"/> left the tanks this frame at exhaust speed
        /// <paramref name="ve"/>, the vessel weighs <paramref name="massAfterT"/> after it — Δv by the rocket equation, impulse and
        /// propellant for ve.
        /// </summary>
        public void RailsBurn(double propellantT, double ve, double massAfterT)
        {
            if (!Recording || !(propellantT > 0) || !(ve > 0) || !(massAfterT > 0)
                || double.IsInfinity(propellantT) || double.IsInfinity(ve) || double.IsInfinity(massAfterT))
                return;
            DeltaV[Leg] += ve * Math.Log((massAfterT + propellantT) / massAfterT);
            Impulse[Leg] += propellantT * ve;   // t × m/s = kN·s
            ImpulsePropellantT[Leg] += propellantT;
        }

        /// <summary>Thrust an engine claimed this frame but the module did not count (<see cref="SkippedImpulse"/>).</summary>
        public void Skipped(double thrustKN, double dt)
        {
            if (Recording && thrustKN > 0 && dt > 0 && !double.IsInfinity(thrustKN))
                SkippedImpulse[Leg] += thrustKN * dt;
        }

        /// <summary>The engines' exhaust speed on a leg, m/s: impulse ÷ propellant; NaN — no thrust recorded.</summary>
        public double Ve(int leg) => ImpulsePropellantT[leg] > 0 ? Impulse[leg] / ImpulsePropellantT[leg] : double.NaN;

        /// <summary>The class can be told (for the player, 1.13): a frame has been seen since the start or the load, or a sign is
        /// already set (a loaded sample keeps its signs). Before — a ship in orbit would read as «never left the ground».</summary>
        public bool ClassKnown => _known || LeftGround || LeftPlanet || FastEntry || LandedOnWheels;

        /// <summary>Signs of the class: on the ground (landed, splashed, prelaunch), its wheels touching (not landing legs), in an
        /// atmosphere, the speed relative to the surface (m/s), the height over the ground (m). The first frame of a sample only
        /// notes where it is: a sign needs a change between two frames. A plane lands on wheels in an atmosphere (8.3: «on a
        /// runway»; decided by the developer) — a rover lander on wheels on the Mun is vacuum.</summary>
        public void Situation(bool onGround, bool wheelsDown, bool inAtmosphere, double srfSpeed, double heightOverGround)
        {
            if (!Recording)
                return;
            bool up = !onGround && heightOverGround > LeftGroundM;
            if (!_known)
            {
                _known = true;
                _flying = up;
                if (up)
                    LeftGround = true;
                _inAtmosphere = inAtmosphere;
                return;
            }
            if (up)
            {
                LeftGround = true;
                _flying = true;
            }
            if (onGround)
            {
                if (_flying && wheelsDown && inAtmosphere)
                    LandedOnWheels = true;
                _flying = false;
            }
            if (!_inAtmosphere && inAtmosphere && srfSpeed > FastEntryMs)
                FastEntry = true;
            _inAtmosphere = inAtmosphere;
        }

        /// <summary>The vessel is in the sphere of influence of <paramref name="body"/>, whose planet is <paramref name="planet"/>
        /// (<paramref name="star"/> — the body is the star).</summary>
        public void Body(string body, string planet, bool star)
        {
            if (!Recording)
                return;
            Bodies.Add(body);
            if (star || planet != OriginPlanet)
                LeftPlanet = true;
        }

        /// <summary>A takeoff from Kerbin (Г): <paramref name="fee"/> — its full fee by its mass and rate, whatever the rollout
        /// deposit paid (a virtual flight has none). <paramref name="takeoff"/> false — the wings were dropped after it (Г8):
        /// <paramref name="fee"/> is then the full VAB fee of that takeoff, and the sample adds what it is above the fee the
        /// takeoff already added.</summary>
        public void Takeoff(double fee, bool takeoff)
        {
            if (!Recording || fee < 0)
                return;
            if (takeoff)
            {
                LaunchFee += fee;
                Takeoffs++;
            }
            else
                LaunchFee += Math.Max(0, fee - LastTakeoffFee);
            LastTakeoffFee = takeoff ? fee : Math.Max(fee, LastTakeoffFee);
        }

        // ------------------------------------------------------------ at A again

        public ShipClass Class =>
            LeftPlanet ? ShipClass.Interplanetary :
            FastEntry ? ShipClass.Reentry :
            LandedOnWheels ? ShipClass.Plane :
            !LeftGround ? ShipClass.Ground :
            ShipClass.Vacuum;

        /// <summary>Dry mass of the parts it left A with that are still on board (<paramref name="nowDry"/>: every part now, t)
        /// over their dry mass at A; each part counts at most its mass at A (things put into its inventory do not make up for a
        /// lost part); 0 if nothing was recorded.</summary>
        public double DryShare(IReadOnlyDictionary<uint, double> nowDry)
        {
            double start = StartDry.Values.Sum();
            if (start <= 0)
                return 0;
            double kept = 0;
            foreach (var p in StartDry)
                if (nowDry.TryGetValue(p.Key, out double m))
                    kept += Math.Min(m, p.Value);
            return kept / start;
        }

        /// <summary>Can it be scored now, back at A? <paramref name="notInModel"/> — the propellants it drew that the model has no
        /// step for (the module knows the steps).</summary>
        public SampleRefusal Check(IReadOnlyDictionary<uint, double> nowDry, bool containersKept, ICollection<string> notInModel)
        {
            if (Phase == SamplePhase.None)
                return SampleRefusal.NotStarted;
            if (Phase == SamplePhase.Broken)
                return SampleRefusal.Broken;
            if (Phase == SamplePhase.Out)
                return SampleRefusal.NotBack;
            // a one-way sample (СЕР15) is scored at B: nothing comes back, the fuel is money at the VAB's price (СЕР22)
            if (OneWay)
                return containersKept ? SampleRefusal.None : SampleRefusal.NoContainers;
            if (DryShare(nowDry) < KeepDryShare - 1e-9)
                return SampleRefusal.DryMass;
            if (!containersKept)
                return SampleRefusal.NoContainers;
            if (EcPropellant != null)
                return SampleRefusal.EcPropellant;
            if (notInModel != null && notInModel.Count > 0)
                return SampleRefusal.PropellantNotInModel;
            return SampleRefusal.None;
        }

        // ------------------------------------------------------------ save / load

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public void Save(Action<string, string> set)
        {
            set("phase", Phase.ToString());
            if (Phase == SamplePhase.None)
                return;
            set("brokenBy", BrokenBy ?? "");
            set("originPlanet", OriginPlanet ?? "");
            set("startUT", StartUT.ToString("R", Inv));
            set("arriveUT", ArriveUT.ToString("R", Inv));
            set("crew", Crew.ToString(Inv));
            set("startDry", string.Join(",", StartDry.Select(p => p.Key.ToString(Inv) + ":" + p.Value.ToString("R", Inv))));
            for (int i = 0; i < 2; i++)
            {
                set("burned" + i, Write(Burned[i]));
                set("filled" + i, Write(Filled[i]));
                set("deltaV" + i, DeltaV[i].ToString("R", Inv));
                set("exhaust" + i, Impulse[i].ToString("R", Inv) + ":" + ImpulsePropellantT[i].ToString("R", Inv));
            }
            if (FilledAway != null)
                set("filledAway", Write(FilledAway));
            set("signs", string.Format(Inv, "{0},{1},{2},{3}", LeftPlanet, FastEntry, LandedOnWheels, LeftGround));
            set("bodies", string.Join(",", Bodies));
            set("launchFee", LaunchFee.ToString("R", Inv));
            set("takeoffs", Takeoffs.ToString(Inv));
            set("lastTakeoffFee", LastTakeoffFee.ToString("R", Inv));
            set("feesUntracked", FeesUntracked.ToString());
            if (OneWay)
                set("oneWay", "True");
            set("propellants", string.Join(",", Propellants));
            set("ecPropellant", EcPropellant ?? "");
            set("last", Write(_last));
            set("situation", string.Format(Inv, "{0},{1},{2}", _known, _flying, _inAtmosphere));
        }

        /// <summary>False — no sample in the node (none started, a vessel from before this version, or a phase it cannot read:
        /// then <see cref="LoadErrors"/> says so). A value it cannot read is left at zero and its key goes to
        /// <see cref="LoadErrors"/> — the module breaks such a sample rather than score it with what is missing.</summary>
        public bool Load(Func<string, string> get)
        {
            Reset();
            string phaseText = get("phase");
            if (string.IsNullOrEmpty(phaseText))
                return false;
            if (!Enum.TryParse(phaseText, out SamplePhase phase) || !Enum.IsDefined(typeof(SamplePhase), phase))
            {
                LoadErrors.Add("phase");
                return false;
            }
            if (phase == SamplePhase.None)
                return false;
            Phase = phase;
            BrokenBy = Empty(get("brokenBy"));
            OriginPlanet = Empty(get("originPlanet"));
            StartUT = Number(get, "startUT");
            ArriveUT = Number(get, "arriveUT");
            Crew = (int)Number(get, "crew");
            foreach (var item in Items(get("startDry")))
            {
                int c = item.IndexOf(':');
                if (c > 0 && uint.TryParse(item.Substring(0, c), NumberStyles.Integer, Inv, out uint id)
                    && double.TryParse(item.Substring(c + 1), NumberStyles.Float, Inv, out double m))
                    StartDry[id] = m;
                else
                    Error("startDry");
            }
            if (StartDry.Count == 0)
                Error("startDry");
            for (int i = 0; i < 2; i++)
            {
                Read(get("burned" + i), Burned[i], "burned" + i);
                Read(get("filled" + i), Filled[i], "filled" + i);
                DeltaV[i] = Number(get, "deltaV" + i);
                // optional (not an error): a sample started before 0.8.59 has none — a leg flown then shows its thrust as lost or has no
                // exhaust speed, so «без окон» keeps the window (NoWindowReason.ThrustLost, NoExhaust)
                string ex = get("exhaust" + i);
                if (ex != null)
                {
                    string[] two = ex.Split(':');
                    if (two.Length == 2 && double.TryParse(two[0], NumberStyles.Float, Inv, out double imp)
                        && double.TryParse(two[1], NumberStyles.Float, Inv, out double prop))
                    {
                        Impulse[i] = imp;
                        ImpulsePropellantT[i] = prop;
                    }
                    else
                        Error("exhaust" + i);
                }
            }
            // optional (not an error): a sample started before 0.9.13 does not know where it was filled
            string away = get("filledAway");
            if (away == null)
                FilledAway = null;
            else
                Read(away, FilledAway, "filledAway");
            bool[] signs = Flags(get, "signs", 4);
            LeftPlanet = signs[0];
            FastEntry = signs[1];
            LandedOnWheels = signs[2];
            LeftGround = signs[3];
            foreach (var b in Items(get("bodies")))
                Bodies.Add(b);
            LaunchFee = Number(get, "launchFee");
            Takeoffs = (int)Number(get, "takeoffs");
            LastTakeoffFee = Number(get, "lastTakeoffFee");
            FeesUntracked = Flags(get, "feesUntracked", 1)[0];
            OneWay = get("oneWay") == "True";   // optional: a sample started before stage 4 of the serial launcher has none
            foreach (var p in Items(get("propellants")))
                Propellants.Add(p);
            EcPropellant = Empty(get("ecPropellant"));
            Read(get("last"), _last, "last");
            bool[] sit = Flags(get, "situation", 3);
            _known = sit[0];
            _flying = sit[1];
            _inAtmosphere = sit[2];
            return true;
        }

        private void Error(string key)
        {
            if (!LoadErrors.Contains(key))
                LoadErrors.Add(key);
        }

        /// <summary>A number of the node; missing or unreadable — 0 and the key in <see cref="LoadErrors"/>.</summary>
        private double Number(Func<string, string> get, string key)
        {
            if (double.TryParse(get(key), NumberStyles.Float, Inv, out double v))
                return v;
            Error(key);
            return 0;
        }

        /// <summary><paramref name="count"/> comma-separated true/false of the node; otherwise all false and the key in
        /// <see cref="LoadErrors"/>.</summary>
        private bool[] Flags(Func<string, string> get, string key, int count)
        {
            var result = new bool[count];
            string[] parts = (get(key) ?? "").Split(',');
            bool ok = parts.Length == count;
            for (int i = 0; ok && i < count; i++)
                ok = bool.TryParse(parts[i], out result[i]);
            if (!ok)
            {
                Error(key);
                Array.Clear(result, 0, count);
            }
            return result;
        }

        private static void Add(Dictionary<string, double> d, string key, double v)
        {
            d.TryGetValue(key, out double was);
            d[key] = was + v;
        }

        private static string Empty(string s) => string.IsNullOrEmpty(s) ? null : s;

        private static IEnumerable<string> Items(string s) =>
            (s ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

        // resource names have neither ',' nor '='
        private static string Write(Dictionary<string, double> d) =>
            string.Join(",", d.Select(p => p.Key + "=" + p.Value.ToString("R", Inv)));

        /// <summary>A list «name=amount,…»; missing — the key in <see cref="LoadErrors"/> (an empty list is written as ""), an
        /// item it cannot read too.</summary>
        private void Read(string s, Dictionary<string, double> d, string key)
        {
            if (s == null)
            {
                Error(key);
                return;
            }
            foreach (var item in Items(s))
            {
                int e = item.LastIndexOf('=');
                if (e > 0 && double.TryParse(item.Substring(e + 1), NumberStyles.Float, Inv, out double v))
                    d[item.Substring(0, e)] = v;
                else
                    Error(key);
            }
        }
    }
}
