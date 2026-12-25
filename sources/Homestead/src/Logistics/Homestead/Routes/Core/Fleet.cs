using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Homestead.Routes.Core
{
    /// <summary>A cargo container a ship of the fleet carries (П5 of todo/pieces-tz.md): the part and its payload, kg.</summary>
    public struct FleetContainer
    {
        public string Part;
        public double Kg;
    }

    /// <summary>
    /// A ship of a route's fleet (ECONOMY.md 8.1 «флот», Б1; ТЗ этап 4, порция 4-2б): what its scored sample round trip left —
    /// its depots, class, dry mass, containers (C), the fuel each leg burned (F, only what the model pays), its service and its
    /// cycle — and the vessel it was. The snapshot of the vessel itself (without resources and science, Б7) is the game's
    /// business (Route keeps it by <see cref="Id"/>). Pure: compiled into Homestead.Tests too.
    /// </summary>
    public sealed class FleetShip
    {
        public string Id;
        public string Name;
        /// <summary>The vessel the ship was (Guid): removed from the game after scoring, <see cref="Removed"/> once it is.</summary>
        public string VesselId;
        public bool Removed;
        /// <summary>Depot A: the sample started and ended here; the ship is serviced here (spares, quartermaster).</summary>
        public string HomeBody, HomeBiome;
        /// <summary>Depot B: the far end; it pays the fuel of the way back, unless <see cref="HomePaysAll"/>.</summary>
        public string AwayBody, AwayBiome;
        /// <summary>The route's type (8.6, Q3 B), chosen when the sample is scored and kept: true — «всё с отправителя», depot A pays the fuel of
        /// both legs (the sample was not refuelled on the way); false — «по плечам», each depot its own leg.</summary>
        public bool HomePaysAll;
        public ShipClass Class;
        /// <summary>Dry mass at A without the containers (a box weighs its cargo, the model counts it apart as C), t.</summary>
        public double DryT;
        /// <summary>C: the containers' payload, kg (0 for a ship with seats).</summary>
        public double ContainersKg;
        public readonly List<FleetContainer> Containers = new List<FleetContainer>();
        /// <summary>S: the seats of a passenger ship (П21: its sample's passengers, the same both ways); 0 — a cargo ship. A ship is
        /// one or the other (П1): seats and containers both — it does not load.</summary>
        public int Seats;
        public bool HasSeats => Seats > 0;
        public int Crew;
        /// <summary>The crew by name (4-3б): «on assignment» while the ship is in the fleet (Routes/RouteCrew.cs), back in their
        /// seats of the snapshot when it comes back. A retired one's place goes to the kerbal hired for it. Empty in a ship scored
        /// before 4-3б (no crew then).</summary>
        public readonly List<string> CrewNames = new List<string>();
        public double StartUT, ArriveUT, EndUT;
        /// <summary>When «Засчитать рейс» took it into the route: from here its time in the route counts (<see cref="NodeTimes"/>). NaN — a ship
        /// scored before 0.9.36: <see cref="EndUT"/>, the same moment then (<see cref="InRouteSince"/>).</summary>
        public double ScoredUT = double.NaN;
        public double InRouteSince => double.IsNaN(ScoredUT) ? EndUT : ScoredUT;
        /// <summary>When its sample left A and B (Ф1, SampleFlight.DepartUT): the ways, and the phase of the launch window, count from these. NaN — not
        /// known (scored before 0.9.37, a sample begun before; [1] of a one-way ship): from the connections.</summary>
        public readonly double[] DepartUT = { double.NaN, double.NaN };

        /// <summary>The moment the phase of the leg's launch window is taken at: its departure, else the connection at its depot.</summary>
        public double WindowFrom(bool outbound) =>
            !double.IsNaN(DepartUT[outbound ? 0 : 1]) ? DepartUT[outbound ? 0 : 1] : outbound ? StartUT : ArriveUT;

        /// <summary>The way of a leg, days of <paramref name="day"/> s; 0 — not known.</summary>
        public double LegDays(bool outbound, double day)
        {
            double span = (outbound ? ArriveUT : EndUT) - WindowFrom(outbound);
            return span > 0 && day > 0 ? span / day : 0;
        }
        /// <summary>Days of the home world (the model's DAY_S).</summary>
        public double FlightDays, ServiceDays, CycleDays;
        /// <summary>The two bodies whose phases the window waits for and its period, days; empty and 0 — no window.</summary>
        public string WindowA, WindowB;
        public double SynodicDays;
        /// <summary>«Без окон» (Б4): a pair with a window, but the ship's Δv covers 90 % of the days — it leaves any day, its cycle
        /// is not rounded up to windows, and <see cref="FuelKg"/> is the fuel of the mean day: the sample's × <see cref="FuelRatio"/>
        /// (1 — a ship with a window or none needed, or scored before 0.8.59).</summary>
        public bool NoWindow;
        public readonly double[] FuelRatio = { 1, 1 };
        /// <summary>
        /// П35: a leg with a window leaves only in it — while the phase of the window's bodies is within this arc of its sample's
        /// own phase when that leg left (<see cref="WindowFrom"/>; rad, behind and ahead: [0] A -> B, [1] B -> A): the phases whose transfer the ship's own Δv covers (NoWindow.OpenArc). NaN — not known (a
        /// ship scored before 0.8.65, a leg that could not be judged): half a step of the scan each side, the sample's own day.
        /// </summary>
        public readonly double[] ArcBehind = { double.NaN, double.NaN }, ArcAhead = { double.NaN, double.NaN };
        /// <summary>MaterialKits a flight takes from its home, kg: by the wear of its nodes in the sample (ГМ13, RouteService); a ship scored before 0.9.39 — a
        /// share of its dry mass by its class, till a new sample (ГМ20).</summary>
        public double SparesKg;
        /// <summary>Funds a flight for its maintenance, with an end of the route on Kerbin's surface (ГМ14; <see cref="SparesKg"/> is 0 then); counted also
        /// while the finances are off. 0 — another route, or a ship scored before 0.9.39.</summary>
        public double ServiceFunds;
        /// <summary>F: what each leg burned that a depot pays (the model has a step for it), kg a flight: [0] A -> B, [1] B -> A.</summary>
        public readonly Dictionary<string, double>[] FuelKg = { new Dictionary<string, double>(), new Dictionary<string, double>() };
        public readonly double[] DeltaV = new double[2];
        public double LaunchFee;
        public int Takeoffs;
        public bool FeesUntracked;
        /// <summary>A ship of a one-way route (todo/serial-tz.md, stage 4; СЕР14): a rocket built again for every trip — no vessel
        /// kept, nothing reserved at the depots, the trips paid as money (<see cref="Trip"/>) and built by the ship department.</summary>
        public bool Disposable;
        /// <summary>The trip of a <see cref="Disposable"/> ship: its rocket's numbers (Cr2-9); null for any other ship.</summary>
        public OneWayTrip Trip;
        /// <summary>Keys of the last <see cref="Load"/> it could not read (for the log).</summary>
        public readonly List<string> LoadErrors = new List<string>();

        public string Home => FleetMath.Key(HomeBody, HomeBiome);
        public string Away => FleetMath.Key(AwayBody, AwayBiome);

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public void Save(Action<string, string> set)
        {
            set("id", Id ?? "");
            set("name", Name ?? "");
            set("vesselId", VesselId ?? "");
            set("removed", Removed.ToString());
            set("home", HomeBody + "|" + HomeBiome);
            set("away", AwayBody + "|" + AwayBiome);
            if (HomePaysAll)
                set("homePaysAll", "True");
            set("class", Class.ToString());
            set("dryT", N(DryT));
            set("containersKg", N(ContainersKg));
            // part names have neither ',' nor '='
            set("containers", string.Join(",", Containers.Select(c => c.Part + "=" + N(c.Kg))));
            if (Seats != 0)
                set("seats", Seats.ToString(Inv));
            set("crew", Crew.ToString(Inv));
            // kerbal names have no '|'
            set("crewNames", string.Join("|", CrewNames));
            set("ut", string.Join(",", N(StartUT), N(ArriveUT), N(EndUT)));
            if (!double.IsNaN(ScoredUT))
                set("scoredUT", N(ScoredUT));
            if (!double.IsNaN(DepartUT[0]) || !double.IsNaN(DepartUT[1]))
                set("departUT", string.Join(",", N(DepartUT[0]), N(DepartUT[1])));
            set("flightDays", N(FlightDays));
            set("serviceDays", N(ServiceDays));
            set("cycleDays", N(CycleDays));
            set("window", (WindowA ?? "") + "|" + (WindowB ?? "") + "|" + N(SynodicDays));
            set("noWindow", NoWindow ? N(FuelRatio[0]) + "|" + N(FuelRatio[1]) : "");
            if (!double.IsNaN(ArcBehind[0]) || !double.IsNaN(ArcBehind[1]))
                set("windowArc", string.Join("|", N(ArcBehind[0]), N(ArcAhead[0]), N(ArcBehind[1]), N(ArcAhead[1])));
            set("sparesKg", N(SparesKg));
            if (ServiceFunds != 0)
                set("serviceFunds", N(ServiceFunds));
            for (int i = 0; i < 2; i++)
            {
                set("fuelKg" + i, string.Join(",", FuelKg[i].OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + N(p.Value))));
                set("deltaV" + i, N(DeltaV[i]));
            }
            set("launchFee", N(LaunchFee));
            set("takeoffs", Takeoffs.ToString(Inv));
            set("feesUntracked", FeesUntracked.ToString());
            if (Disposable)
            {
                set("disposable", "True");
                Trip?.Save(set);
            }
        }

        /// <summary>False — the ship cannot work without what failed (its id, depots, C or cycle; <see cref="LoadErrors"/>). A
        /// value only shown (Δv, the launch fee, the window's bodies) that fails is left at zero, its key in the errors too.</summary>
        public bool Load(Func<string, string> get)
        {
            LoadErrors.Clear();
            Containers.Clear();
            FuelKg[0].Clear();
            FuelKg[1].Clear();
            Id = get("id");
            if (string.IsNullOrEmpty(Id))
                Error("id");
            Name = get("name") ?? "";
            VesselId = get("vesselId") ?? "";
            Removed = Flag(get, "removed");
            if (!Pair(get("home"), out HomeBody, out HomeBiome))
                Error("home");
            if (!Pair(get("away"), out AwayBody, out AwayBiome))
                Error("away");
            HomePaysAll = get("homePaysAll") == "True";   // optional: a ship scored before 0.9.13 has none — by legs
            if (!Enum.TryParse(get("class") ?? "", out Class) || !Enum.IsDefined(typeof(ShipClass), Class))
                Error("class");
            DryT = Number(get, "dryT");
            ContainersKg = Number(get, "containersKg");
            foreach (var item in Items(get("containers")))
            {
                int e = item.LastIndexOf('=');
                if (e > 0 && Amount(item.Substring(e + 1), out double kg))
                    Containers.Add(new FleetContainer { Part = item.Substring(0, e), Kg = kg });
                else
                    Error("containers");
            }
            // optional: a cargo ship (and every ship scored before 5-3) has none
            Seats = 0;
            string seats = get("seats");
            if (seats != null && !int.TryParse(seats, NumberStyles.Integer, Inv, out Seats))
            {
                Seats = 0;
                Error("seats");
            }
            Crew = (int)Number(get, "crew");
            CrewNames.Clear();
            // a ship scored before 4-3б has no names (and no crew): not an error
            foreach (var name in (get("crewNames") ?? "").Split('|'))
                if (name.Length > 0 && !CrewNames.Contains(name))
                    CrewNames.Add(name);
            var ut = Items(get("ut")).ToArray();
            if (ut.Length == 3 && double.TryParse(ut[0], NumberStyles.Float, Inv, out StartUT)
                && double.TryParse(ut[1], NumberStyles.Float, Inv, out ArriveUT) && double.TryParse(ut[2], NumberStyles.Float, Inv, out EndUT))
            { }
            else
                Error("ut");
            ScoredUT = get("scoredUT") == null ? double.NaN : Number(get, "scoredUT");   // optional: a ship scored before 0.9.36
            if (LoadErrors.Contains("scoredUT"))
                ScoredUT = double.NaN;
            DepartUT[0] = DepartUT[1] = double.NaN;
            string left = get("departUT");   // optional: a ship scored before 0.9.37
            if (left != null)
            {
                var two = left.Split(',');
                if (two.Length == 2 && double.TryParse(two[0], NumberStyles.Float, Inv, out double out0)
                    && double.TryParse(two[1], NumberStyles.Float, Inv, out double back0))
                {
                    DepartUT[0] = out0;
                    DepartUT[1] = back0;
                }
                else
                    Error("departUT");
            }
            FlightDays = Number(get, "flightDays");
            ServiceDays = Number(get, "serviceDays");
            CycleDays = Number(get, "cycleDays");
            var w = (get("window") ?? "").Split('|');
            if (w.Length == 3 && double.TryParse(w[2], NumberStyles.Float, Inv, out SynodicDays))
            {
                WindowA = w[0].Length > 0 ? w[0] : null;
                WindowB = w[1].Length > 0 ? w[1] : null;
            }
            else
                Error("window");
            // optional: a ship scored before 0.8.59 has none (not «без окон»); only shown — FuelKg already has the ratio in it
            NoWindow = false;
            FuelRatio[0] = FuelRatio[1] = 1;
            string nw = get("noWindow");
            if (!string.IsNullOrEmpty(nw))
            {
                var r = nw.Split('|');
                if (r.Length == 2 && double.TryParse(r[0], NumberStyles.Float, Inv, out double r0)
                    && double.TryParse(r[1], NumberStyles.Float, Inv, out double r1))
                {
                    NoWindow = true;
                    FuelRatio[0] = r0;
                    FuelRatio[1] = r1;
                }
                else
                    Error("noWindow");
            }
            // optional: a ship scored before 0.8.65 has none (its window is its sample's own day); only the passengers' «Пуск» uses it
            for (int i = 0; i < 2; i++)
                ArcBehind[i] = ArcAhead[i] = double.NaN;
            string arc = get("windowArc");
            if (!string.IsNullOrEmpty(arc))
            {
                var a = arc.Split('|');
                var v = new double[4];
                bool ok = a.Length == 4;
                for (int i = 0; ok && i < 4; i++)
                    ok = double.TryParse(a[i], NumberStyles.Float, Inv, out v[i]) && (double.IsNaN(v[i]) || (v[i] >= 0 && v[i] <= Math.PI));
                if (ok)
                {
                    ArcBehind[0] = v[0];
                    ArcAhead[0] = v[1];
                    ArcBehind[1] = v[2];
                    ArcAhead[1] = v[3];
                }
                else
                    Error("windowArc");
            }
            SparesKg = Number(get, "sparesKg");
            ServiceFunds = get("serviceFunds") == null ? 0 : Number(get, "serviceFunds");   // optional: only a route with an end on Kerbin has it
            for (int i = 0; i < 2; i++)
            {
                string s = get("fuelKg" + i);
                if (s == null)
                    Error("fuelKg" + i);
                foreach (var item in Items(s))
                {
                    int e = item.LastIndexOf('=');
                    if (e > 0 && Amount(item.Substring(e + 1), out double kg))
                        FuelKg[i][item.Substring(0, e)] = kg;
                    else
                        Error("fuelKg" + i);
                }
                DeltaV[i] = Number(get, "deltaV" + i);
            }
            LaunchFee = Number(get, "launchFee");
            Takeoffs = (int)Number(get, "takeoffs");
            FeesUntracked = Flag(get, "feesUntracked");
            // optional: a ship of a one-way route has it (stage 4 of the serial launcher); its trip is vital to it
            Disposable = get("disposable") == "True";
            Trip = null;
            if (Disposable)
            {
                Trip = new OneWayTrip();
                if (!Trip.Load(get) || Trip.LauncherKey.Length == 0)   // a ship's trip grows its launcher's series
                {
                    Error("trip");
                    foreach (var k in Trip.LoadErrors)
                        Error(k);   // which value, for the log (not vital by themselves: «trip» is)
                    if (Trip.LauncherKey.Length == 0)
                        Error("tripLauncher");
                }
            }
            // What the depots reserve by: no cycle or cargo, or a negative amount (a hand-edited or broken save), would reserve
            // nothing or cancel another ship's quartermaster — the ship does not load.
            if (CycleDays <= 0)
                Error("cycleDays");
            // cargo or seats (П1): neither carries nothing, both — a ship that would sit in two fleets
            if (Seats < 0 || (Seats > 0 && ContainersKg > 0))
                Error("seats");
            else if (ContainersKg <= 0 && Seats == 0)
                Error("containersKg");
            if (DryT < 0)
                Error("dryT");
            if (ServiceDays < 0)
                Error("serviceDays");
            if (SparesKg < 0)
                Error("sparesKg");
            if (Crew < 0)
                Error("crew");
            // names that do not match the count (a hand-edited save): the names win — they are who is on assignment, and a ship
            // that does not load would keep them there for good; not vital
            if (CrewNames.Count > 0 && CrewNames.Count != Crew)
            {
                Error("crewNames");
                Crew = CrewNames.Count;
            }
            return !LoadErrors.Any(k => Vital.Contains(k));
        }

        /// <summary>An amount of a list (kg): a finite number, not negative.</summary>
        private static bool Amount(string s, out double v) =>
            double.TryParse(s, NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v) && v >= 0;

        /// <summary>What the ship cannot work without: who it is, its depots, its class (service, spares), C, its cycle, its fuel.</summary>
        private static readonly HashSet<string> Vital = new HashSet<string>
        {
            "id", "home", "away", "class", "dryT", "containersKg", "seats", "crew", "serviceDays", "cycleDays", "sparesKg", "fuelKg0", "fuelKg1",
            "trip",
        };

        private void Error(string key)
        {
            if (!LoadErrors.Contains(key))
                LoadErrors.Add(key);
        }

        private double Number(Func<string, string> get, string key)
        {
            if (double.TryParse(get(key), NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v))
                return v;
            Error(key);
            return 0;
        }

        private bool Flag(Func<string, string> get, string key)
        {
            if (bool.TryParse(get(key), out bool v))
                return v;
            Error(key);
            return false;
        }

        private static bool Pair(string s, out string body, out string biome)
        {
            body = biome = null;
            int bar = (s ?? "").IndexOf('|');
            if (bar <= 0 || bar == s.Length - 1)
                return false;
            body = s.Substring(0, bar);
            biome = s.Substring(bar + 1);
            return true;
        }

        private static string N(double v) => v.ToString("R", Inv);

        private static IEnumerable<string> Items(string s) =>
            (s ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// The fleet of one pair of depots (8.7: a cycle carries both ways, the two routes A -> B and B -> A have one capacity):
    /// its ships and the intensity the player gave it — a share of the most it can do, one flight a cycle of every ship (8.5,
    /// Б6). A ship's home may be either end (a ship of the far base sampled B -> A -> B).
    /// </summary>
    public sealed class RouteFleet
    {
        /// <summary>0 … 1: flights a day of every ship = share ÷ its cycle.</summary>
        public double Share;
        public readonly List<FleetShip> Ships = new List<FleetShip>();
        /// <summary>A passenger fleet's paid flights accrued (П31, Passengers.Core.TripRules.Accrue) as of <see cref="PaidUT"/>, each way:
        /// [0] — from the origin of the route that keeps the fleet, [1] — back. A flight of the fleet is a cycle A -> B -> A: it
        /// carries both ways (8.7), so each way accrues at the fleet's flights a day, from 0 at the registration, at most its
        /// ships; «Пуск» of a leg spends one of its way (decided by the developer: the model's «seats a month each way», 3.8 «раз в
        /// 30 сут на каждом плече»). NaN UT — not started.</summary>
        public readonly double[] Paid = new double[2];
        public double PaidUT = double.NaN;
        /// <summary>A one-way fleet's number (its colony line «disposable_N»), given at its start and kept; 0 — none.</summary>
        public int Number;
    }

    /// <summary>
    /// The numbers of a fleet (8.5, 8.8; econ.py route_intensity_out): flights a day, the capacity each way and what the
    /// depots reserve for it — for ever, like any input (аксиома WOLF): the fuel of each leg at the depot that fuels it
    /// (по плечам; or both at the ship's home, FleetShip.HomePaysAll), MaterialKits and the quartermaster at the ship's home. A depot sums what all fleets need of a resource and
    /// rounds up once to whole steps (the model: «депо суммирует и округляет вверх»); the quartermaster: ⌈Σ flights a day ×
    /// service⌉ points, twice that for ships without crew (the dispatchers, r4-Q11 A); the crew's life support (Б6, r4-Q5 A) — one
    /// LifeSupport a kerbal at the ship's home (as a kerbal of a depot eats one), whatever the share: the kerbals live while the
    /// ship waits. Pure.
    /// </summary>
    public static class FleetMath
    {
        public const string Spares = "MaterialKits";
        public const string Quartermaster = "QuartermasterCrewPoint";
        /// <summary>The crew's life support (Б6): a depot's abstract resource, one a kerbal.</summary>
        public const string LifeSupport = "LifeSupport";
        public const double MaxShare = 1;

        public static string Key(string body, string biome) => body + ":" + biome;

        public static double FlightsPerDay(FleetShip s, double share) =>
            s != null && s.CycleDays > 0 && share > 0 ? share / s.CycleDays : 0;

        /// <summary>Kg a day each way the fleet carries at its share.</summary>
        public static double KgPerDay(RouteFleet f) =>
            f == null ? 0 : f.Ships.Sum(s => FlightsPerDay(s, f.Share) * s.ContainersKg);

        /// <summary>Flights a day of all the fleet's ships at its share.</summary>
        public static double FlightsPerDay(RouteFleet f) =>
            f == null ? 0 : f.Ships.Sum(s => FlightsPerDay(s, f.Share));

        /// <summary>Seats a day each way a passenger fleet flies at its share (Σ flights a day × S; a cargo ship has none).</summary>
        public static double SeatsPerDay(RouteFleet f) =>
            f == null ? 0 : f.Ships.Sum(s => FlightsPerDay(s, f.Share) * Math.Max(0, s.Seats));

        /// <summary>A fleet of passenger ships (П1: a pair's seats and its cargo are two fleets).</summary>
        public static bool IsSeats(RouteFleet f) => f != null && f.Ships.Count > 0 && f.Ships.All(s => s.HasSeats);

        /// <summary>The capacity each way, whole kg a day (rounded down: never more than the ships carry; at most int.MaxValue).</summary>
        public static int CapacityKg(RouteFleet f)
        {
            double kg = Math.Floor(KgPerDay(f) + 1e-6);
            return double.IsNaN(kg) || kg <= 0 ? 0 : kg >= int.MaxValue ? int.MaxValue : (int)kg;
        }

        /// <summary>The ship's virtual launch fee a flight (Б9: the fees of every takeoff of its sample from Kerbin's surface);
        /// not a number or below zero (a broken save) — 0, so it cannot poison a sum.</summary>
        public static double Fee(FleetShip s) =>
            s == null || double.IsNaN(s.LaunchFee) || double.IsInfinity(s.LaunchFee) || s.LaunchFee <= 0 ? 0 : s.LaunchFee;

        /// <summary>The money of the ship's maintenance a flight (ГМ14); not a number or below zero — 0.</summary>
        public static double ServiceFee(FleetShip s) =>
            s == null || double.IsNaN(s.ServiceFunds) || double.IsInfinity(s.ServiceFunds) || s.ServiceFunds <= 0 ? 0 : s.ServiceFunds;

        /// <summary>All the money of a flight: the launch fee and the maintenance.</summary>
        public static double FlightMoney(FleetShip s) => Fee(s) + ServiceFee(s);

        /// <summary>Funds a day the fleet costs at its intensity (В1, Б9; econ.py launch_fee_per_month = fee a flight × flights a day × days a month; ГМ14):
        /// Σ flights a day × the money of a flight. What the finances count by; its two lines — <see cref="LaunchPerDay"/>, <see cref="ServicePerDay"/>.</summary>
        public static double FeePerDay(RouteFleet f) =>
            f == null ? 0 : f.Ships.Sum(s => FlightsPerDay(s, f.Share) * FlightMoney(s));

        /// <summary>The virtual launch fees of <see cref="FeePerDay"/>.</summary>
        public static double LaunchPerDay(RouteFleet f) =>
            f == null ? 0 : f.Ships.Sum(s => FlightsPerDay(s, f.Share) * Fee(s));

        /// <summary>The maintenance on Kerbin of <see cref="FeePerDay"/>.</summary>
        public static double ServicePerDay(RouteFleet f) =>
            f == null ? 0 : f.Ships.Sum(s => FlightsPerDay(s, f.Share) * ServiceFee(s));

        /// <summary>The same ships at another intensity (a reckoning, not the fleet itself).</summary>
        public static RouteFleet At(RouteFleet f, double share)
        {
            var at = new RouteFleet { Share = share };
            if (f != null) at.Ships.AddRange(f.Ships);
            return at;
        }

        /// <summary>ЗК22: the least intensity the fleet carries <paramref name="kg"/> a day each way at, whole percent (the window sets them so): 1 at least, 100 at most —
        /// also when the fleet cannot carry so much.</summary>
        public static int LeastPercent(RouteFleet f, double kg)
        {
            for (int p = 1; p < 100; p++)
                if (CapacityKg(At(f, p / 100d)) >= kg) return p;
            return 100;
        }

        /// <summary>
        /// What the fleets owe — <paramref name="perDay"/> of each, all their money by default — from <paramref name="fromUT"/> to <paramref name="toUT"/> (В1: an integral of
        /// the intensity over time — the numbers did not change between the two moments, every change books first).
        /// <paramref name="daySeconds"/> — a day of the home world. Nothing for a span not forward or not a number.
        /// </summary>
        public static double FeesBetween(IEnumerable<RouteFleet> fleets, double fromUT, double toUT, double daySeconds, Func<RouteFleet, double> perDay = null)
        {
            double span = toUT - fromUT;
            if (!(span > 0) || double.IsInfinity(span) || !(daySeconds > 0))
                return 0;
            return (fleets ?? Enumerable.Empty<RouteFleet>()).Sum(perDay ?? FeePerDay) * span / daySeconds;
        }

        /// <summary>The capacity each way without <paramref name="ship"/> (the window greys «Снять» by it; the registry checks
        /// again when the ship is taken out).</summary>
        public static int CapacityKgWithout(RouteFleet f, FleetShip ship)
        {
            if (f == null)
                return 0;
            var rest = new RouteFleet { Share = f.Share };
            rest.Ships.AddRange(f.Ships.Where(s => s != ship));
            return CapacityKg(rest);
        }

        /// <summary>Whole steps for so much (rounded up, a hair of float noise ignored). NaN or not positive — 0; more than an
        /// int holds — int.MaxValue (a depot cannot have it: the reserve is refused rather than freed).</summary>
        public static int Ceil(double v)
        {
            if (double.IsNaN(v) || v <= 1e-9)
                return 0;
            double c = Math.Ceiling(v - 1e-9);
            return c >= int.MaxValue ? int.MaxValue : (int)c;
        }

        /// <summary>
        /// What every depot reserves for all <paramref name="fleets"/>, steps a day (points for the quartermaster), by depot key
        /// (<see cref="Key"/>). <paramref name="stepKg"/>: the model's step of a resource, kg, or null — a depot cannot pay it
        /// (such a resource goes to <paramref name="unpaid"/> and is not reserved).
        /// </summary>
        public static Dictionary<string, Dictionary<string, int>> Reserves(IEnumerable<RouteFleet> fleets, Func<string, double?> stepKg,
                                                                          ICollection<string> unpaid = null)
        {
            var kg = new Dictionary<string, Dictionary<string, double>>();
            var qm = new Dictionary<string, double[]>();   // [unmanned, manned] Σ flights a day × service days
            var crew = new Dictionary<string, int>();      // kerbals by home, for their life support
            foreach (var f in fleets ?? Enumerable.Empty<RouteFleet>())
            {
                if (f == null)
                    continue;
                foreach (var s in f.Ships)
                {
                    if (s.Crew > 0)
                    {
                        crew.TryGetValue(s.Home, out int c);
                        crew[s.Home] = c + s.Crew;
                    }
                    double n = FlightsPerDay(s, f.Share);
                    if (n <= 0)
                        continue;
                    foreach (var p in s.FuelKg[0])
                        Add(kg, s.Home, p.Key, n * p.Value);
                    foreach (var p in s.FuelKg[1])
                        Add(kg, s.HomePaysAll ? s.Home : s.Away, p.Key, n * p.Value);
                    Add(kg, s.Home, Spares, n * s.SparesKg);
                    if (!qm.TryGetValue(s.Home, out var q))
                        qm[s.Home] = q = new double[2];
                    double points = n * s.ServiceDays;
                    if (points > 0 && !double.IsInfinity(points))   // a negative service (broken save) must not cancel another ship's
                        q[s.Crew > 0 ? 1 : 0] += points;
                }
            }
            var result = new Dictionary<string, Dictionary<string, int>>();
            foreach (var depot in kg)
            {
                foreach (var r in depot.Value)
                {
                    double? step = stepKg(r.Key);
                    if (step == null || step.Value <= 0)
                    {
                        if (unpaid != null && !unpaid.Contains(r.Key))
                            unpaid.Add(r.Key);
                        continue;
                    }
                    int steps = Ceil(r.Value / step.Value);
                    if (steps > 0)
                        Of(result, depot.Key)[r.Key] = steps;
                }
            }
            foreach (var depot in qm)
            {
                int points = 2 * Ceil(depot.Value[0]) + Ceil(depot.Value[1]);
                if (points > 0)
                    Of(result, depot.Key)[Quartermaster] = points;
            }
            foreach (var depot in crew)
                Of(result, depot.Key)[LifeSupport] = depot.Value;
            return result;
        }

        /// <summary>What changes from <paramref name="was"/> to <paramref name="now"/>, by depot: now − was, zeros left out.</summary>
        public static Dictionary<string, Dictionary<string, int>> Diff(Dictionary<string, Dictionary<string, int>> was,
                                                                       Dictionary<string, Dictionary<string, int>> now)
        {
            var diff = new Dictionary<string, Dictionary<string, int>>();
            foreach (var depot in (was?.Keys ?? Enumerable.Empty<string>()).Union(now?.Keys ?? Enumerable.Empty<string>()))
            {
                Dictionary<string, int> a = null, b = null;
                was?.TryGetValue(depot, out a);
                now?.TryGetValue(depot, out b);
                foreach (var r in (a?.Keys ?? Enumerable.Empty<string>()).Union(b?.Keys ?? Enumerable.Empty<string>()))
                {
                    int x = 0, y = 0;
                    a?.TryGetValue(r, out x);
                    b?.TryGetValue(r, out y);
                    if (y != x)
                        Of(diff, depot)[r] = y - x;
                }
            }
            return diff;
        }

        /// <summary><paramref name="a"/> + <paramref name="diff"/>, by depot and resource (a new dictionary; zeros left out).</summary>
        public static Dictionary<string, Dictionary<string, int>> Plus(Dictionary<string, Dictionary<string, int>> a,
                                                                       Dictionary<string, Dictionary<string, int>> diff)
        {
            var sum = new Dictionary<string, Dictionary<string, int>>();
            foreach (var src in new[] { a, diff })
            {
                if (src == null)
                    continue;
                foreach (var depot in src)
                    foreach (var r in depot.Value)
                    {
                        var d = Of(sum, depot.Key);
                        d.TryGetValue(r.Key, out int was);
                        d[r.Key] = was + r.Value;
                    }
            }
            foreach (var depot in sum.Keys.ToList())
            {
                foreach (var r in sum[depot].Where(r => r.Value == 0).Select(r => r.Key).ToList())
                    sum[depot].Remove(r);
                if (sum[depot].Count == 0)
                    sum.Remove(depot);
            }
            return sum;
        }

        private static Dictionary<string, int> Of(Dictionary<string, Dictionary<string, int>> d, string depot)
        {
            if (!d.TryGetValue(depot, out var r))
                d[depot] = r = new Dictionary<string, int>();
            return r;
        }

        /// <summary>Adds a need; not positive or not a number (a broken save) — left out, so it cannot poison the depot's sum.</summary>
        private static void Add(Dictionary<string, Dictionary<string, double>> d, string depot, string resource, double v)
        {
            if (!(v > 0) || double.IsInfinity(v))
                return;
            if (!d.TryGetValue(depot, out var r))
                d[depot] = r = new Dictionary<string, double>();
            r.TryGetValue(resource, out double was);
            r[resource] = was + v;
        }
    }
}
