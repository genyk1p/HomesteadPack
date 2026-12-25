using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Homestead.Finance.Core;
using Homestead.Ships.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The list of ships on Kerbin and the ship department's queue (todo/finance-module-tz.md, step 2: Ф-11, Ф-12;
    /// rules_finance.txt ФН16, ФН37). A ship is paid when it is queued (its price without the crew's inventories); its
    /// craft is kept here, in the save; it is built by the ship department's work, rolled out (pad work) and launched from
    /// the list only. A launch marks the ship «launching» and loads the flight scene; when the game rolls it out
    /// (OnVesselRollout, with its charge of the price and the crew's inventories) the ship leaves the list, what the game
    /// took for the ship without the inventories comes back (the price was paid at queueing: the crew's pockets stay
    /// charged, Ф-12) and the site's reconditioning goes into the queue. A launch that never reached the flight scene (a
    /// crash, a revert to the editor — its state is the save made before the launch) puts the ship back on its site.
    /// </summary>
    public partial class FinanceScenario
    {
        /// <summary>The list and the queue (pure logic, Ships/Core).</summary>
        public readonly ShipYard Yard = new ShipYard();
        /// <summary>Craft of every ship of the list, by its id (the game's ShipConstruct.SaveShip node).</summary>
        readonly Dictionary<string, ConfigNode> crafts = new Dictionary<string, ConfigNode>();
        /// <summary>The SHIPYARD node as it was read when reading it failed: written back unchanged, so a bad load does not
        /// erase the paid ships from the save.</summary>
        ConfigNode unreadShipyard;
        /// <summary>The list or the queue changed (the ships window rebuilds).</summary>
        public event Action ShipsChanged;

        const string LaunchCraftFile = "Homestead_launch.craft";
        static readonly HashSet<string> warnedSites = new HashSet<string>();

        public ShipRules ShipRules => ShipRules.From(Model);

        public ConfigNode Craft(string id) => id != null && crafts.TryGetValue(id, out var c) ? c : null;

        static string T(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Ships_" + key, args);

        /// <summary>The ship department's points now: paid output + duty shift (ФН10), t a day — the routes' reserve
        /// included; the queue's own are <see cref="QueuePointsNow"/>.</summary>
        public double ShipPointsNow()
        {
            var d = Depts[(int)Core.Dept.Ship];
            return d.Paid + Model[Core.Dept.Ship].BasePoints;
        }

        void Changed()
        {
            Autopause.Autopauses.Changed = true;   // the ship queue changed: the autopauses foresee again now
            try
            {
                ShipsChanged?.Invoke();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: a listener of the list failed: {e}");
            }
        }

        #region Persistence
        void LoadShips(ConfigNode node)
        {
            Yard.Ships.Clear();
            Yard.Jobs.Clear();
            crafts.Clear();
            refitCrafts.Clear();
            refitRefundDue = 0;
            unreadShipyard = null;
            var yn = node.GetNode("SHIPYARD");
            if (yn == null) return;
            try
            {
                ReadShips(yn);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the list of ships is unreadable — kept in the save unchanged, not usable: {e}");
                Yard.Ships.Clear();
                Yard.Jobs.Clear();
                crafts.Clear();
                refitCrafts.Clear();
                refitRefundDue = 0;
                unreadShipyard = yn.CreateCopy();
                ScreenMessages.PostScreenMessage(T("LoadFailed"), 10f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        void ReadShips(ConfigNode yn)
        {
            foreach (var sn in yn.GetNodes("SHIP"))
            {
                string id = sn.GetValue("id");
                var craft = sn.GetNode("CRAFT");
                string name = sn.GetValue("name") ?? "";
                if (string.IsNullOrEmpty(id) || craft == null || Yard.Find(id) != null)
                {
                    Debug.LogError($"[Homestead] ships: «{name}» of the list is unreadable (id «{id}», craft {(craft != null ? "yes" : "no")}) — dropped, its price {Saved(sn, "price", 0):F0} lost");
                    continue;
                }
                var s = new ShipEntry
                {
                    Id = id, Name = name, Sph = sn.GetValue("sph") == "True",
                    DryMass = Math.Max(0, Saved(sn, "dry", 0)), FullMass = Math.Max(0, Saved(sn, "full", 0)),
                    Price = Math.Max(0, Saved(sn, "price", 0)), ServicePrice = Math.Max(0, Saved(sn, "servicePrice", 0)),
                    TopUpPrice = Math.Max(0, Saved(sn, "topUpPrice", 0)),
                    Flown = sn.GetValue("flown") == "True", Serviced = sn.GetValue("serviced") == "True",
                    Site = sn.GetValue("site"), Added = Saved(sn, "added", 0),
                    // Р5: the edits' money since the list (may be below zero: scrap above the new parts) and an edit in the queue
                    RefitSpent = Saved(sn, "refitSpent", 0), RefitPaid = Math.Max(0, Saved(sn, "refitPaid", 0)),
                    RefitCredit = Math.Max(0, Saved(sn, "refitCredit", 0)), RefitName = sn.GetValue("refitName"),
                    RefitDry = Math.Max(0, Saved(sn, "refitDry", 0)), RefitFull = Math.Max(0, Saved(sn, "refitFull", 0)),
                    RefitFlown = sn.GetValue("refitFlown") == "True", RefitServiced = sn.GetValue("refitServiced") == "True",
                    RefitSph = sn.GetValue("refitSph") == "True",
                };
                string st = sn.GetValue("state");
                if (!Enum.TryParse(st, out ShipState state) || !Enum.IsDefined(typeof(ShipState), state))
                {
                    Debug.LogError($"[Homestead] ships: «{s.Name}» has an unknown state «{st}» — made ready");
                    state = ShipState.Ready;
                }
                bool onSite = state == ShipState.RollingOut || state == ShipState.OnPad || state == ShipState.Launching;
                if (onSite && string.IsNullOrEmpty(s.Site))
                {
                    Debug.LogError($"[Homestead] ships: «{s.Name}» is {state} without a launch site — made ready");
                    state = ShipState.Ready;
                }
                s.State = state;
                s.Seats = ReadSeats(sn.GetNode("CREW"), s.Name);
                if (state == ShipState.Refitting) s.RefitSeats = ReadSeats(sn.GetNode("REFITCREW"), s.Name);
                foreach (var ln in sn.GetNodes("LAUNCHER"))
                    (s.Launchers ?? (s.Launchers = new List<LauncherUse>())).Add(new LauncherUse
                    {
                        Key = ln.GetValue("key") ?? "", K = Saved(ln, "k", 0), Work = Saved(ln, "work", 0),
                    });
                Yard.Ships.Add(s);
                crafts[id] = craft.CreateCopy();
                var refitCraft = sn.GetNode("REFITCRAFT");
                if (state == ShipState.Refitting && refitCraft != null) refitCrafts[id] = refitCraft.CreateCopy();
            }
            foreach (var jn in yn.GetNodes("JOB"))
            {
                string k = jn.GetValue("kind");
                if (!Enum.TryParse(k, out ShipJobKind kind) || !Enum.IsDefined(typeof(ShipJobKind), kind))
                {
                    Debug.LogError($"[Homestead] ships: a queue line of unknown kind «{k}» — dropped");
                    continue;
                }
                var j = new ShipJob
                {
                    Kind = kind, ShipId = jn.GetValue("ship"), Site = jn.GetValue("site"), Name = jn.GetValue("name") ?? "",
                    Total = Math.Max(0, Saved(jn, "total", 0)), Left = Math.Max(0, Saved(jn, "left", 0)),
                };
                if (kind != ShipJobKind.Recondition && Yard.Find(j.ShipId) == null)
                {
                    Debug.LogError($"[Homestead] ships: queue line {kind} «{j.Name}» has no ship in the list — dropped");
                    continue;
                }
                if (kind == ShipJobKind.Refit && Yard.Find(j.ShipId).State != ShipState.Refitting)
                {
                    // its end would apply an empty edit to the ship (refit-tz Р5)
                    Debug.LogError($"[Homestead] ships: an edit line of «{j.Name}», a ship not being edited — dropped");
                    continue;
                }
                Yard.Jobs.Add(j);
            }
            refitRefundDue = Math.Max(0, Saved(yn, "refitRefundDue", 0));
            // A ship whose state wants a queue line that is not there (a broken save) goes back to where it can be used.
            foreach (var s in Yard.Ships)
            {
                bool wantsJob = s.State == ShipState.Building || s.State == ShipState.Servicing || s.State == ShipState.RollingOut
                                || s.State == ShipState.Refitting;
                bool noRefitCraft = s.State == ShipState.Refitting && !refitCrafts.ContainsKey(s.Id);
                if (wantsJob && (Yard.JobOf(s.Id) == null || noRefitCraft))
                {
                    Debug.LogError($"[Homestead] ships: «{s.Name}» is {s.State} without its queue line or its edit's craft — made ready");
                    if (s.State == ShipState.Refitting)
                    {
                        // Р5: the edit is dropped, what it took comes back at the first chance (refitRefundDue)
                        refitRefundDue += s.RefitPaid;
                        Yard.Jobs.RemoveAll(j => j.ShipId == s.Id);
                        refitCrafts.Remove(s.Id);
                        s.RefitPaid = s.RefitCredit = 0;
                    }
                    s.State = ShipState.Ready;
                }
            }
            // A launch that did not reach the flight scene: only a new launch's flight scene rolls the ship out.
            var launching = Yard.LaunchingShip;
            if (launching != null && !NewLaunchScene && LaunchedBeforeRollout(launching)) return;
            if (launching != null && !NewLaunchScene)
            {
                Yard.LaunchFailed(launching.Id);
                Debug.LogError($"[Homestead] ships: the launch of «{launching.Name}» did not happen (scene {HighLogic.LoadedScene}) — it waits on {launching.Site} again");
                Diagnostics.CareerEvents.Fire("ship_launch_failed", () => Diagnostics.CareerEvents.F("id", launching.Id,
                    "name", launching.Name, "site", launching.Site, "why", "no flight scene of the launch"));
                ScreenMessages.PostScreenMessage(T("LaunchBack", launching.Name), 10f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        /// <summary>
        /// The flight scene of the launch was left before the game rolled the ship out: the game fires OnVesselRollout some
        /// frames into the scene (FlightDriver.PostInit), but the vessel is already made and the save on leaving has it,
        /// standing on its site (seen 2026-11-15: the Space Center a few seconds after the flight scene loaded). The launch did
        /// happen then — the vessel stays, as in the stock game — so the ship leaves the list and its site's reconditioning
        /// goes into the queue (<see cref="ShipYard.Launched"/>); put back «on its site» it would be a second ship, the vessel
        /// a free one. Its price was paid at queueing; what the rollout would have added — the launch fee's deposit (its
        /// first takeoff then pays the whole fee), the markup of the crew's new pocket items, the launch record of the line
        /// «на ракеты», the drain of a launch from closed facilities (FacilityClosure), the career log's marks — is not there
        /// (the game took nothing either). True
        /// when this was the case and the ship left the list; a failure here is logged and the launch counts as not happened.
        /// </summary>
        bool LaunchedBeforeRollout(ShipEntry launching)
        {
            try
            {
                var state = HighLogic.CurrentGame?.flightState;
                if (state == null) return false;
                var vessel = ShipConstruction.FindVesselsLandedAt(state, launching.Site)
                    .FirstOrDefault(pv => pv.situation == Vessel.Situations.PRELAUNCH && pv.vesselName == launching.Name);
                if (vessel == null) return false;
                if (Yard.Launched(ShipRules, launching.Id) == null) return false;
                crafts.Remove(launching.Id);
                Debug.LogWarning($"[Homestead] ships: the flight scene of «{launching.Name}» was left before the game rolled it out — " +
                                 $"its vessel stands on {launching.Site}: launched (the ship leaves the list, its site's reconditioning is queued)");
                Diagnostics.CareerEvents.Fire("ship_launch_unrolled", () => Diagnostics.CareerEvents.F("id", launching.Id,
                    "name", launching.Name, "site", launching.Site, "vessel_id", vessel.persistentId));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: whether «{launching.Name}» was launched before its rollout is not known — it counts as not launched: {e}");
                return false;
            }
        }

        /// <summary>The flight scene of a new launch from the list's craft file.</summary>
        static bool NewLaunchScene =>
            HighLogic.LoadedScene == GameScenes.FLIGHT && FlightDriver.StartupBehaviour == FlightDriver.StartupBehaviours.NEW_FROM_FILE
            && (FlightDriver.newShipToLoadPath ?? "").EndsWith(LaunchCraftFile, StringComparison.OrdinalIgnoreCase);

        /// <summary>The VAB's seating kept with a ship (todo/vab-crew-remember-tz.md): a node of SEAT {part, seat, kerbal}; no node —
        /// not kept (null). A seat that does not read is dropped with a warning: the launch window then leaves it empty.</summary>
        static List<SavedSeat> ReadSeats(ConfigNode n, string ship)
        {
            if (n == null) return null;
            var list = new List<SavedSeat>();
            foreach (var x in n.GetNodes("SEAT"))
            {
                if (!uint.TryParse(x.GetValue("part"), out uint part) || !int.TryParse(x.GetValue("seat"), out int seat) || seat < 0)
                {
                    Debug.LogWarning($"[Homestead] ships: «{ship}»: a kept seat does not read (part «{x.GetValue("part")}», seat «{x.GetValue("seat")}») — dropped");
                    continue;
                }
                list.Add(new SavedSeat { Part = part, Seat = seat, Kerbal = x.GetValue("kerbal") });
            }
            return list;
        }

        static void WriteSeats(ConfigNode parent, string name, List<SavedSeat> seats)
        {
            if (seats == null) return;
            var n = parent.AddNode(name);
            foreach (var x in seats)
            {
                var sn = n.AddNode("SEAT");
                sn.AddValue("part", x.Part);
                sn.AddValue("seat", x.Seat);
                if (!string.IsNullOrEmpty(x.Kerbal)) sn.AddValue("kerbal", x.Kerbal);
            }
        }

        void SaveShips(ConfigNode node)
        {
            if (unreadShipyard != null)
            {
                node.AddNode("SHIPYARD", unreadShipyard.CreateCopy());
                return;
            }
            var yn = node.AddNode("SHIPYARD");
            if (refitRefundDue > 0) yn.AddValue("refitRefundDue", refitRefundDue.ToString("R", CultureInfo.InvariantCulture));
            foreach (var s in Yard.Ships)
            {
                if (!crafts.TryGetValue(s.Id, out var craft))
                {
                    Debug.LogError($"[Homestead] ships: «{s.Name}» has no craft — not saved");
                    continue;
                }
                var sn = yn.AddNode("SHIP");
                sn.AddValue("id", s.Id);
                sn.AddValue("name", s.Name);
                sn.AddValue("sph", s.Sph);
                sn.AddValue("dry", s.DryMass.ToString("R", CultureInfo.InvariantCulture));
                sn.AddValue("full", s.FullMass.ToString("R", CultureInfo.InvariantCulture));
                sn.AddValue("price", s.Price.ToString("R", CultureInfo.InvariantCulture));
                sn.AddValue("servicePrice", s.ServicePrice.ToString("R", CultureInfo.InvariantCulture));
                if (s.TopUpPrice > 0) sn.AddValue("topUpPrice", s.TopUpPrice.ToString("R", CultureInfo.InvariantCulture));
                sn.AddValue("flown", s.Flown);
                sn.AddValue("serviced", s.Serviced);
                sn.AddValue("state", s.State.ToString());
                if (!string.IsNullOrEmpty(s.Site)) sn.AddValue("site", s.Site);
                sn.AddValue("added", s.Added.ToString("R", CultureInfo.InvariantCulture));
                if (s.RefitSpent != 0) sn.AddValue("refitSpent", s.RefitSpent.ToString("R", CultureInfo.InvariantCulture));
                if (s.State == ShipState.Refitting)
                {
                    sn.AddValue("refitPaid", s.RefitPaid.ToString("R", CultureInfo.InvariantCulture));
                    sn.AddValue("refitCredit", s.RefitCredit.ToString("R", CultureInfo.InvariantCulture));
                    if (s.RefitName != null) sn.AddValue("refitName", s.RefitName);
                    sn.AddValue("refitDry", s.RefitDry.ToString("R", CultureInfo.InvariantCulture));
                    sn.AddValue("refitFull", s.RefitFull.ToString("R", CultureInfo.InvariantCulture));
                    sn.AddValue("refitFlown", s.RefitFlown);
                    sn.AddValue("refitServiced", s.RefitServiced);
                    sn.AddValue("refitSph", s.RefitSph);
                    if (refitCrafts.TryGetValue(s.Id, out var rc)) sn.AddNode("REFITCRAFT", rc.CreateCopy());
                    WriteSeats(sn, "REFITCREW", s.RefitSeats);
                }
                WriteSeats(sn, "CREW", s.Seats);
                if (s.Launchers != null)
                    foreach (var l in s.Launchers)
                    {
                        var ln = sn.AddNode("LAUNCHER");
                        ln.AddValue("key", l.Key);
                        ln.AddValue("k", l.K.ToString("R", CultureInfo.InvariantCulture));
                        ln.AddValue("work", l.Work.ToString("R", CultureInfo.InvariantCulture));
                    }
                sn.AddNode("CRAFT", craft.CreateCopy());
            }
            foreach (var j in Yard.Jobs)
            {
                var jn = yn.AddNode("JOB");
                jn.AddValue("kind", j.Kind.ToString());
                if (j.ShipId != null) jn.AddValue("ship", j.ShipId);
                if (j.Site != null) jn.AddValue("site", j.Site);
                jn.AddValue("name", j.Name);
                jn.AddValue("total", j.Total.ToString("R", CultureInfo.InvariantCulture));
                jn.AddValue("left", j.Left.ToString("R", CultureInfo.InvariantCulture));
            }
        }
        #endregion

        /// <summary>The ship department's work of the interval to the queue (called by TakeWork). Points with nothing to do
        /// are lost (ФН16).</summary>
        void ShipWork()
        {
            double tonnes = Produced[(int)Core.Dept.Ship];
            Produced[(int)Core.Dept.Ship] = 0;
            // the routes' reserve (СЕР25) is work done: the rockets of the trips
            double reserved = reserveTaken;
            reserveTaken = 0;
            if (Yard.Jobs.Count == 0 || tonnes <= 0)
            {
                State(Core.Dept.Ship).Account(tonnes + reserved, reserved);
                return;
            }
            var done = new List<ShipJobDone>();
            State(Core.Dept.Ship).Account(tonnes + reserved, Yard.Work(tonnes, done) + reserved);
            foreach (var d in done)
            {
                if (d.Job.Kind == ShipJobKind.Service && d.Ship != null)
                    ServiceDone(d.Ship);
                // only a ship being edited: a second edit line of one ship (a broken save) must not apply an empty edit
                if (d.Job.Kind == ShipJobKind.Refit && d.Ship != null && d.Ship.State == ShipState.Refitting)
                    RefitDone(d.Ship);
                string key = d.Job.Kind switch
                {
                    ShipJobKind.Build => "Built",
                    ShipJobKind.Service => "Serviced",
                    ShipJobKind.Rollout => "RolledOut",
                    ShipJobKind.Refit => "Refitted",
                    _ => "Reconditioned",
                };
                string where = d.Job.Site != null ? SiteName(d.Job.Site) : "";
                Debug.Log($"[Homestead] ships: {d.Job.Kind} of «{d.Job.Name}» done ({d.Job.Total:F2} t){(where != "" ? " at " + d.Job.Site : "")}");
                var doneJob = d;
                Diagnostics.CareerEvents.Fire("ship_job_done", () => Diagnostics.CareerEvents.F("kind", doneJob.Job.Kind.ToString(),
                    "id", doneJob.Job.ShipId, "name", doneJob.Ship?.Name ?? doneJob.Job.Name, "work_t", doneJob.Job.Total,
                    "site", doneJob.Job.Site));
                if (d.Job.Kind != ShipJobKind.Recondition)
                    Autopause.Autopauses.Event(d.Job.Kind == ShipJobKind.Rollout ? Autopause.Core.AutopauseKind.RolledOut
                        : Autopause.Core.AutopauseKind.ShipBuilt, T(key, d.Ship?.Name ?? d.Job.Name, where));
            }
            if (done.Count > 0) Changed();
        }

        /// <summary>Parts of a craft the game does not have (a mod or a patch removed them): the game could not load the
        /// ship and would drop the launch.</summary>
        public static List<string> MissingParts(ConfigNode craft)
        {
            var missing = new List<string>();
            foreach (var pn in craft.GetNodes("PART"))
            {
                string p = pn.GetValue("part") ?? "";
                int bar = p.LastIndexOf('_');
                string name = bar > 0 ? p.Substring(0, bar) : p;
                if (PartLoader.getPartInfoByName(name) == null && !missing.Contains(name)) missing.Add(name);
            }
            return missing;
        }

        #region Queue from the editor (Ф-11)
        /// <summary>Price, masses and the work of the ship in the editor, as it would be queued: the price without the
        /// crew's inventories (ShipConstruct.GetShipCosts; the module costs of the parts are in it).</summary>
        public static void ShipNumbers(ShipConstruct ship, out double price, out double dry, out double full) =>
            ShipNumbers(ship, out price, out dry, out full, out _);

        /// <summary>The same and its parts (КЛ13): ShipConstruct.parts — the number of PART nodes its craft saves, items in
        /// containers not among them. The build work is ShipRules.BuildWork(dry, parts) — the queue, the window «Строить» and
        /// the edit's comparison take it from here.</summary>
        public static void ShipNumbers(ShipConstruct ship, out double price, out double dry, out double full, out int parts)
        {
            price = ship.GetShipCosts(out _, out _);
            full = ship.GetShipMass(out float dryMass, out _);
            dry = dryMass;
            parts = ship.parts?.Count ?? 0;
        }

        /// <summary>The next payday as it would go with <paramref name="funds"/> on the account now (ФН16: the queue's window
        /// shows whether a purchase leads to a cut, of which department, by how much, and the severance). Nothing changes:
        /// the bonuses are read, not taken; the month's WOLF lines are those accrued so far plus the running ones (В1) up to the
        /// payday at their numbers now — what the payday will book if nothing changes (the warning «minus after the payday»,
        /// the warp-down forecast).</summary>
        public PaydayResult PaydayPreview(double funds)
        {
            double now = Now();
            var input = new PaydayInput
            {
                Funds = funds, WolfDebt = WolfDebt, Reputation = Reputation.CurrentRep,
                Upkeep = UpkeepTotalNow(), Wages = WagesNow(), Evumin = AevuminForecast(), Bonuses = Crew.BonusesDue,
                LaunchFees = LaunchFeesMonth, WolfLines = WolfMonthTotal + BookWolf(NextPayday > now ? NextPayday : now, false),
                Contracts = ContractMonthTotal + BookContracts(NextPayday > now ? NextPayday : now, false),
            };
            foreach (var d in Depts) input.Sums[(int)d.Kind] = d.Sum;
            foreach (var d in Depts) input.Floors[(int)d.Kind] = SumFloor(d.Kind);   // СЕР28; the forecast counts no trips (СЕР26)
            return Payday.Run(Model, input, NextPaydayNumber);
        }

        /// <summary>Why the ship cannot be queued now (no money: ФН16), or null.</summary>
        public string QueueRefusal(double price)
        {
            if (!Finances.Enabled) return T("Off");
            if (Funding.Instance == null) return T("NoFunding");
            if (unreadShipyard != null) return T("LoadFailed");   // a new ship would not reach the save
            double shortBy = ShipMoney.Shortfall(Funding.Instance.Funds, WolfDebt, price);
            return shortBy > 0 ? T("ShortBy", Money(shortBy)) : null;
        }

        /// <summary>Queue the ship of the editor (its checks passed): the price is taken now and kept (ФН16), the craft
        /// goes into the list. Returns the entry, or null with <paramref name="why"/>. A failure after the money was taken
        /// and before the ship is in the list gives the money back.</summary>
        public ShipEntry QueueShip(ShipConstruct ship, bool sph, out string why)
        {
            why = null;
            ShipEntry s = null;
            double price = 0;
            string name = "";
            bool paid = false;
            try
            {
                // круг «serial» (Н-10, СЕР2, СЕР10): the launcher pieces of the ship, the editor's prices by them
                var series = Homestead.Ships.Series.SeriesRegistry.Refresh(ship);
                if (series.WholeLauncher)
                {
                    why = Localizer.Format("#LOC_Homestead_Serial_WholeLauncher");
                    return null;
                }
                ShipNumbers(ship, out price, out double dry, out double full, out int parts);
                double work = ShipRules.BuildWork(dry, parts, series.WorkAndSeries());   // КЛВ1, СЕР6
                why = QueueRefusal(price);
                if (why != null) return null;
                var craft = ship.SaveShip();
                if (craft == null)
                {
                    Debug.LogError("[Homestead] ships: the editor gave no craft to queue");
                    why = T("NoCraft");
                    return null;
                }
                // What each copy is paid goes into the craft (ФН35: a copy that has not flown recovers it).
                double priced = Homestead.Ships.ShipCopies.Price(craft, out int noRecord);
                if (Math.Abs(priced - price) > Math.Max(1, 1e-4 * Math.Abs(price)) || noRecord > 0)
                    Debug.LogWarning($"[Homestead] ships: «{ship.shipName}»: the copies add up to {priced:F2} for the price {price:F2}; " +
                                     $"{noRecord} copies without the record module (they recover at today's price)");
                // РЕД21: a new ship's nodes are new — a craft saved from an edit of a flown ship carries their wear.
                Homestead.Ships.ShipCopies.ResetNew(craft);
                double now = Now();
                name = string.IsNullOrEmpty(ship.shipName) ? T("NoName") : ship.shipName;
                if (price > 0)
                {
                    AllowNegativeAccount();
                    OwnFunds(-price);
                }
                paid = true;
                string id = Guid.NewGuid().ToString("N");
                crafts[id] = craft;
                Homestead.Ships.Series.SeriesRegistry.WriteMarks(craft, ship.parts, series);   // СЕР10: the numbers the liftoff counts by
                s = Yard.Queue(id, name, sph, dry, full, price, now, work);
                s.Seats = EditorSeats(craft, name);
                s.Launchers = series.Uses();
                NoteRouteDraft(id, ship, series, sph);   // Н-21: a cargo rocket — its draft as a one-way rocket (СЕР17)
                if (price > 0)
                    AddJournal(new MoneyLine { Time = now, Article = "rocket", Amount = -price, Note = name });
                AutoSave();
                Debug.Log($"[Homestead] ships: «{name}» queued ({(sph ? "SPH" : "VAB")}): price {price:F0}, dry {dry:F3} t, {parts} parts, " +
                          $"work {work:F3} t, full {full:F3} t");
                Diagnostics.CareerEvents.Fire("ship_queued", () =>
                {
                    ship.GetShipCosts(out float dryCost, out float fuelCost);
                    double markup = 0;
                    foreach (var p in ship.parts)
                        markup += p?.Modules.GetModule<Homestead.Ships.Homestead_PartRecord>()?.GetModuleCost(0, ModifierStagingSituation.CURRENT) ?? 0;
                    return Diagnostics.CareerEvents.F("id", id, "name", name, "sph", sph, "price", price, "dry_cost", (double)dryCost,
                        "fuel_cost", (double)fuelCost, "markup", markup, "dry_t", dry, "full_t", full, "work_t", work,
                        "part_count", parts, "parts", Diagnostics.CareerEvents.Parts(craft));
                });
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: queueing «{name}» failed (paid {paid}, in the list {s != null}): {e}");
                if (paid && s == null && price > 0)
                {
                    OwnFunds(price);   // not in the list: the money back
                    Debug.LogError($"[Homestead] ships: {price:F0} given back");
                }
                if (s == null)
                {
                    why = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
                    return null;
                }
            }
            Changed();
            return s;
        }
        #endregion

        /// <summary>The craft file the game's launch button writes (EditorLogic.launchVessel: «Auto-Saved Ship»): the Space
        /// Center's launch-site click opens its window only when the save has a craft file, and that window is what the
        /// list replaces — without the file the game says «nothing to launch» instead.</summary>
        static void AutoSave()
        {
            try
            {
                ShipConstruction.SaveShip(KSPUtil.SanitizeString(EditorLogic.autoShipName, '_', true));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] ships: the auto-saved craft not written: {e.Message}");
            }
        }

        #region Rollout and launch (Ф-12)
        /// <summary>The launch sites a ship of the VAB or the SPH may go to: the stock pad or runway, and the Making History
        /// sites of the same kind when the game allows other sites.</summary>
        public static List<string> Sites(bool sph)
        {
            var list = new List<string> { sph ? "Runway" : "LaunchPad" };
            try
            {
                bool others = HighLogic.CurrentGame?.Parameters?.Difficulty?.AllowOtherLaunchSites ?? false;
                if (others && PSystemSetup.Instance != null)
                    foreach (var site in PSystemSetup.Instance.LaunchSites)
                        if (site != null && !string.IsNullOrEmpty(site.name) && !list.Contains(site.name)
                            && site.editorFacility == (sph ? EditorFacility.SPH : EditorFacility.VAB))
                            list.Add(site.name);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] ships: other launch sites not read: {e}");
            }
            return list;
        }

        public static string SiteName(string site)
        {
            try
            {
                string n = PSystemSetup.Instance?.GetLaunchSiteDisplayName(site);
                if (string.IsNullOrEmpty(n)) return site;
                // the game's Russian names carry a gender mark («Стартовая площадка^F»)
                return System.Text.RegularExpressions.Regex.Replace(Localizer.Format(n), @"\^[A-Za-z]{1,3}\b", "");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] ships: no display name of launch site {site}: {e.Message}");
                return site;
            }
        }

        /// <summary>The game's checks of a craft against the levels of the buildings (ФН37: at the rollout as at queueing):
        /// part count, size and mass for the site; the site's building works; nothing lies on the site. The checks of the
        /// queueing that a ship of the list can fail since (Ф-11): its experimental parts (Д-fin-16: a test contract may have
        /// ended) and KerbinNuclearBan's cargo with the crew going, at the launch (Д-fin-14). The craft is the one that rolls
        /// out: a flown ship's after its top-up (Д-fin-17, <see cref="AsRolledOut"/>).</summary>
        static List<PreFlightTests.IPreFlightTest> SiteTests(ConfigNode craft, bool sph, string site, IEnumerable<ProtoCrewMember> crew = null)
        {
            var t = new ShipTemplate();
            t.LoadShip(craft);
            var tests = LimitTests(null, t, sph, site);
            tests.Add(new PreFlightTests.ExperimentalPartsAvailable(VesselCrewManifest.FromConfigNode(craft)));
            tests.Add(Homestead.Ships.NuclearCargo.Test(Homestead.Ships.NuclearCargo.OfCraft(craft, crew)));
            tests.Add(Homestead.Construction.FrameCargo.Test(Homestead.Construction.FrameCargo.OfCraft(craft)));   // D-9
            if (PSystemSetup.Instance.GetSpaceCenterFacility(site) != null)
                tests.Add(new PreFlightTests.FacilityOperational(site, site));
            tests.Add(new PreFlightTests.LaunchSiteClear(site, PSystemSetup.Instance.GetLaunchSiteDisplayName(site), HighLogic.CurrentGame));
            return tests;
        }

        /// <summary>The stock tests of the editor's launch (EditorLogic.GetStockPreFlightCheck) that stay with the list:
        /// part count of the building, size and mass of the site's level (for the sites the game itself checks by name).
        /// Exactly one of ship and template is given.</summary>
        public static List<PreFlightTests.IPreFlightTest> LimitTests(ShipConstruct ship, ShipTemplate t, bool sph, string site)
        {
            var tests = new List<PreFlightTests.IPreFlightTest>();
            var building = sph ? SpaceCenterFacility.SpaceplaneHangar : SpaceCenterFacility.VehicleAssemblyBuilding;
            int parts = GameVariables.Instance.GetPartCountLimit(ScenarioUpgradeableFacilities.GetFacilityLevel(building), !sph);
            tests.Add(ship != null ? new PreFlightTests.CraftWithinPartCountLimit(ship, building, parts)
                : new PreFlightTests.CraftWithinPartCountLimit(t, building, parts));
            bool pad = site == "LaunchPad" || site == "Woomerang_Launch_Site" || site == "Desert_Launch_Site";
            bool runway = site == "Runway" || site == "Island_Airfield" || site == "Desert_Airfield";
            if (!pad && !runway)
            {
                if (warnedSites.Add(site ?? ""))
                    Debug.LogWarning($"[Homestead] ships: launch site «{site}» is not one the game checks by name — no size and mass test there (as in the game's editor)");
                return tests;
            }
            var where = pad ? SpaceCenterFacility.LaunchPad : SpaceCenterFacility.Runway;
            float level = ScenarioUpgradeableFacilities.GetFacilityLevel(where);
            var size = GameVariables.Instance.GetCraftSizeLimit(level, pad);
            double mass = GameVariables.Instance.GetCraftMassLimit(level, pad);
            tests.Add(ship != null ? new PreFlightTests.CraftWithinSizeLimits(ship, where, size)
                : new PreFlightTests.CraftWithinSizeLimits(t, where, size));
            tests.Add(ship != null ? new PreFlightTests.CraftWithinMassLimits(ship, where, mass)
                : new PreFlightTests.CraftWithinMassLimits(t, where, mass));
            return tests;
        }

        /// <summary>The tests as the game runs them: a dialog for each failed one (a warning may be passed by the player).</summary>
        public static PreFlightCheck Check(IEnumerable<PreFlightTests.IPreFlightTest> tests, Callback ok, Callback abort)
        {
            var check = new PreFlightCheck(ok, abort);
            foreach (var t in tests) check.AddTest(t);
            return check;
        }

        /// <summary>The tests at once, without dialogs (MCP): the first failed one that may not be passed, as text, or null.
        /// A warning the player may pass (a proceed option) does not stop.</summary>
        public static string FirstFailed(IEnumerable<PreFlightTests.IPreFlightTest> tests)
        {
            foreach (var t in tests)
                if (!t.Test() && string.IsNullOrEmpty(t.GetProceedOption()))
                    return t.GetWarningTitle() + ": " + t.GetWarningDescription();
            return null;
        }

        /// <summary>Why a ship of the list cannot go to a site now, before the game's tests: the module off, the craft lost or
        /// with parts the game no longer has. Null when it may.</summary>
        string ShipRefusal(ShipEntry s, ConfigNode craft)
        {
            if (!Finances.Enabled) return T("Off");
            if (s == null) return T("NotInList");
            string locked = RefitLock(s.Id);   // refit-C3-r2: a rollout in the edit's editor would change the craft it counts from
            if (locked != null) return locked;
            if (craft == null)
            {
                Debug.LogError($"[Homestead] ships: «{s.Name}» has no craft");
                return T("NoCraft");
            }
            var missing = MissingParts(craft);
            if (missing.Count > 0)
            {
                Debug.LogError($"[Homestead] ships: «{s.Name}» has parts the game does not have: {string.Join(", ", missing)}");
                return T("MissingParts", string.Join(", ", missing));
            }
            return null;
        }

        /// <summary>Run <paramref name="body"/> (a dialog's button too): an exception is logged and told, <paramref name="after"/>
        /// gets the answer — null when done, else why not.</summary>
        static void Guarded(string what, Action<string> after, Func<string> body)
        {
            string r;
            try
            {
                r = body();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: {what} failed: {e}");
                r = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            try
            {
                after?.Invoke(r);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the answer to {what} failed: {e}");
            }
        }

        /// <summary>Roll a ready ship out to a site: the game's checks first (their dialogs are the game's), then the rollout
        /// line goes into the queue. <paramref name="after"/> gets null when it started, else why not.</summary>
        public void Rollout(string id, string site, Action<string> after)
        {
            // a failure before the game's dialogs (the tests run up to the first one here) reaches the window too, not only KSP.log
            Guarded("rollout", r => { if (r != null) after?.Invoke(r); }, () =>
            {
                var s = Yard.Find(id);
                var craft = Craft(id);
                string why = ShipRefusal(s, craft) ?? Yard.RolloutRefusal(id, site) ?? TopUpRefusal(s, craft);
                if (why != null)
                {
                    after?.Invoke(why);
                    return null;
                }
                Check(SiteTests(AsRolledOut(s, craft), s.Sph, site),
                    () => Guarded("rollout", after, () =>
                    {
                        string t = Yard.RolloutRefusal(id, site) ?? TopUpRefusal(s, craft);   // the site may be taken by now
                        if (t != null) return t;
                        TopUpFlown(s, craft);
                        string r = Yard.Rollout(ShipRules, id, site);
                        if (r == null)
                        {
                            RolloutStarted(s, site);
                            Changed();
                        }
                        return r;
                    }),
                    () => after?.Invoke(T("ChecksFailed"))).RunTests();
                return null;
            });
        }

        /// <summary>The rollout line of a ship is in the queue (the window's path and MCP's).</summary>
        void RolloutStarted(ShipEntry s, string site)
        {
            Debug.Log($"[Homestead] ships: «{s.Name}» rolls out to {site} ({ShipRules.RolloutWork(s.FullMass):F2} t of work)");
            Diagnostics.CareerEvents.Fire("ship_rollout", () => Diagnostics.CareerEvents.F("id", s.Id, "name", s.Name,
                "site", site, "full_t", s.FullMass, "work_t", ShipRules.RolloutWork(s.FullMass), "flown", s.Flown));
        }

        /// <summary>The career log's line «crew_items» of a launch from the list (only when the crew has items or paid for some):
        /// what the items bought now for the crew's pockets cost (<paramref name="bought"/>), their markup of experience, what
        /// each kerbal carries.</summary>
        static void CrewItemsLine(ShipEntry s, double bought, double markup)
        {
            if (!Diagnostics.CareerEvents.Listening) return;
            IDictionary<string, object> kerbals;
            try
            {
                kerbals = Diagnostics.CareerEvents.Pockets(ShipConstruction.ShipManifest?.GetAllCrew(false));
            }
            catch (Exception e)
            {
                kerbals = Diagnostics.CareerEvents.F("error", e.GetType().Name + ": " + e.Message);
            }
            if (kerbals.Count == 0 && bought < 0.5 && markup < 0.5) return;
            Diagnostics.CareerEvents.Fire("crew_items", () => Diagnostics.CareerEvents.F("what", "rollout", "id", s.Id, "name", s.Name,
                "bought", bought, "markup", markup, "kerbals", kerbals));
        }

        /// <summary>Ф32 Г: bought items taken out of the crew's pockets in the editor are sold as parts recovered at the Space
        /// Center (Ships/PocketsWatch.cs) — a line «на ракеты».</summary>
        public void PocketsSold(double money, IList<string> what)
        {
            string list = string.Join(", ", what);
            Diagnostics.CareerEvents.Fire("crew_items", () => Diagnostics.CareerEvents.F("what", "sold", "money", money,
                "items", what.Select(x => (object)x).ToList()));
            if (money >= 0.5)
            {
                OwnFunds(money);
                AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = money, Note = T("PocketsSold", list) });
                Changed();
            }
            Debug.Log($"[Homestead] ships: items taken out of the crew's pockets in the editor ({list}) paid back {money:F0} (Ф32 Г)");
        }

        /// <summary>Ф28 А: why a flown ship cannot have its tanks topped up for its rollout now (no money: ФН16; the craft could
        /// not be counted), or null.</summary>
        string TopUpRefusal(ShipEntry s, ConfigNode craft)
        {
            if (s == null || craft == null || !s.Flown) return null;
            double cost;
            try
            {
                cost = Homestead.Ships.ShipCopies.TopUp(craft, false);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the top-up of «{s.Name}» could not be counted: {e}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            if (cost < 0.5) return null;
            if (Funding.Instance == null) return T("NoFunding");
            double shortBy = ShipMoney.Shortfall(Funding.Instance.Funds, WolfDebt, cost);
            return shortBy > 0 ? T("TopUpShort", Money(cost), Money(shortBy)) : null;
        }

        /// <summary>Д-fin-17: the craft as it will roll out — a flown ship's topped up to its first level (Ф28 А) on a copy, so
        /// the site's mass limit is checked with the tanks it will have, before any money is taken; else the craft itself.</summary>
        static ConfigNode AsRolledOut(ShipEntry s, ConfigNode craft)
        {
            if (s == null || craft == null || !s.Flown) return craft;
            var filled = craft.CreateCopy();
            Homestead.Ships.ShipCopies.TopUp(filled, true);
            return filled;
        }

        /// <summary>
        /// Ф28 А: a flown ship's tanks are topped up to the level of its first queueing when it rolls out, at today's prices
        /// (a tank empty then stays empty, nothing above the level is drained) — a line «на ракеты»; what each copy gets is
        /// added to its ceiling (Ф29 А), its full mass grows by it. Before the rollout itself: a failure of the rollout after it
        /// leaves the tanks full and paid for, the next rollout adds nothing.
        /// </summary>
        void TopUpFlown(ShipEntry s, ConfigNode craft)
        {
            if (s == null || craft == null || !s.Flown) return;
            // Filled on a copy: the ship's craft changes only after the money is taken.
            var filled = craft.CreateCopy();
            var units = new Dictionary<string, double>();
            double cost = Homestead.Ships.ShipCopies.TopUp(filled, true, units);
            if (units.Count == 0) return;
            double mass = 0;
            foreach (var u in units)
            {
                var def = PartResourceLibrary.Instance?.GetDefinition(u.Key);
                if (def != null) mass += u.Value * def.density;
            }
            if (cost >= 0.5)
            {
                AllowNegativeAccount();
                OwnFunds(-cost);
            }
            crafts[s.Id] = filled;
            s.FullMass += mass;
            s.TopUpPrice += Math.Max(0, cost);
            if (cost >= 0.5)
                AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = -cost, Note = s.Name + ": " + T("TopUp") });
            Debug.Log($"[Homestead] ships: «{s.Name}» topped up to its first level for {cost:F0} (+{mass:F3} t): " +
                      string.Join(", ", units.Select(u => $"{u.Key} {u.Value:F2}")));
            Changed();
        }

        public bool RollBack(string id)
        {
            bool ok = Yard.RollBack(id);
            if (ok) Changed();
            if (ok) Diagnostics.CareerEvents.Fire("ship_rollback", () => Diagnostics.CareerEvents.F("id", id, "name", Yard.Find(id)?.Name));
            return ok;
        }

        /// <summary>
        /// The crew manifest of a launch of a ship of the list (the craft keeps no crew: ФН37). With the VAB's seating kept
        /// (<see cref="ShipEntry.Seats"/>, todo/vab-crew-remember-tz.md) its kerbals sit where they sat when they are free;
        /// one who is not leaves his seat empty and a line in <paramref name="absent"/> (who, why, the seat), nobody else is put
        /// there; <paramref name="kept"/> — true. Without it (a ship queued before 0.8.48, or back from a flight) the seats are
        /// empty and <paramref name="kept"/> false: the window fills them as the editor fills a new ship. Null when the ship or
        /// its craft is gone.
        /// </summary>
        public VesselCrewManifest LaunchManifest(string id, List<string> absent, out bool kept)
        {
            kept = false;
            var craft = Craft(id);
            var s = Yard.Find(id);
            if (craft == null || s == null) return null;
            var manifest = VesselCrewManifest.FromConfigNode(craft);
            if (s.Seats == null) return manifest;
            kept = true;
            var parts = manifest.GetCrewableParts();
            var gone = new List<SeatAbsent>();
            var names = CrewSeats.Restore(parts.Select(p => (p.PartID, p.partCrew.Length)).ToList(), s.Seats, Absence, gone, out int unplaced);
            if (unplaced > 0)
                Debug.LogWarning($"[Homestead] ships: «{s.Name}»: {unplaced} kept seats are not in its craft any more (or a kerbal twice) — left empty");
            int at = 0;
            foreach (var p in parts)
                for (int i = 0; i < p.partCrew.Length; i++, at++)
                {
                    if (names[at] == null) continue;
                    var k = HighLogic.CurrentGame.CrewRoster[names[at]];
                    try
                    {
                        p.AddCrewToSeat(k, i);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] ships: «{s.Name}»: kept kerbal «{names[at]}» not seated in seat {at + 1}: {e}");
                        gone.Add(new SeatAbsent { Kerbal = names[at], Seat = at, Why = KerbalAbsence.Flying });
                    }
                }
            foreach (var g in gone)
                absent?.Add(T("CrewAbsent", g.Kerbal, AbsenceText(g), g.Seat + 1));
            if (gone.Count > 0)
                Debug.Log($"[Homestead] ships: «{s.Name}»: kept crew not free, seats left empty: " +
                          string.Join(", ", gone.Select(g => $"{g.Kerbal} ({g.Why}, seat {g.Seat + 1})")));
            return manifest;
        }

        /// <summary>Why a kept kerbal cannot fly now: not in the roster (settled into a node — expunged, a tourist let go); an
        /// applicant — fired (the Astronaut Complex's sack, KerbalRoster.SackAvailable, makes him an applicant and keeps him
        /// «available»); else by the roster's status (Dead — a retired kerbal too, ФН30).</summary>
        static KerbalAbsence Absence(string name)
        {
            var k = HighLogic.CurrentGame?.CrewRoster?[name];
            if (k == null) return KerbalAbsence.NotInRoster;
            if (k.type != ProtoCrewMember.KerbalType.Crew && k.type != ProtoCrewMember.KerbalType.Tourist) return KerbalAbsence.Fired;
            switch (k.rosterStatus)
            {
                case ProtoCrewMember.RosterStatus.Available: return k.inactive ? KerbalAbsence.OnAssignment : KerbalAbsence.None;
                case ProtoCrewMember.RosterStatus.Dead: return KerbalAbsence.Dead;
                case ProtoCrewMember.RosterStatus.Missing: return KerbalAbsence.Missing;
                default: return KerbalAbsence.Flying;
            }
        }

        /// <summary>The reason's words; one flying aboard a vessel the game knows — «в полёте на «…»».</summary>
        static string AbsenceText(SeatAbsent g)
        {
            switch (g.Why)
            {
                case KerbalAbsence.Dead: return T("CrewWhyDead");
                case KerbalAbsence.Missing: return T("CrewWhyMissing");
                case KerbalAbsence.Fired: return T("CrewWhyFired");
                case KerbalAbsence.NotInRoster: return T("CrewWhyGone");
                case KerbalAbsence.OnAssignment: return T("CrewWhyOnAssignment");
            }
            try
            {
                foreach (var pv in HighLogic.CurrentGame?.flightState?.protoVessels ?? new List<ProtoVessel>())
                    if (pv.GetVesselCrew().Any(c => c.name == g.Kerbal))
                        return T("CrewWhyFlyingOn", pv.vesselName);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] ships: the vessel of «{g.Kerbal}» not found: {e.Message}");
            }
            return T("CrewWhyFlying");
        }

        /// <summary>
        /// Who sits where in the VAB's crew tab now — the manifest the game's own launch takes (EditorLogic.launchVessel:
        /// CrewAssignmentDialog.GetManifest, else the roster's default crew for the craft — here without hiring;
        /// Assembly-CSharp.full.cs:126015-126032),
        /// by the part's id in <paramref name="craft"/> and the seat. Null when it cannot be read: the ship keeps no seating and
        /// its launch window fills the seats itself, as before 0.8.48.
        /// </summary>
        static List<SavedSeat> EditorSeats(ConfigNode craft, string ship) => Seats(KSP.UI.CrewAssignmentDialog.Instance?.GetManifest(), craft, ship, true);

        /// <summary>
        /// The seating of an edit (todo/vab-crew-remember-tz.md, п. 1): the crew tab of the edit's editor — unless it is just the
        /// editor's own default crew of the loaded craft (the store's craft keeps no crew; loading it the editor seats free crew
        /// in the first crewed part: EditorLogic.ResetCrewAssignment -> DefaultCrewForVessel), then null and the ship keeps its
        /// seating: an edit that did not touch the crew tab must not lose the tourists and the other parts' kerbals.
        /// </summary>
        internal static List<SavedSeat> EditedSeats(ConfigNode craft, string ship)
        {
            var seats = Seats(KSP.UI.CrewAssignmentDialog.Instance?.GetManifest(), craft, ship, false);
            var byDefault = Seats(null, craft, ship, false);
            if (seats == null || (byDefault != null && Seating.Same(seats, byDefault)))
            {
                Debug.Log($"[Homestead] refit: «{ship}»: the crew tab is the editor's default — the kept seating stays");
                return null;
            }
            Debug.Log($"[Homestead] refit: «{ship}»: the edit's seating kept — " +
                      (seats.Any(x => x.Kerbal != null) ? string.Join(", ", seats.Where(x => x.Kerbal != null).Select(x => x.Kerbal)) : "every seat empty"));
            return seats;
        }

        /// <summary>The seating of a manifest (null — the roster's default crew for the craft, without hiring); null on a failure.</summary>
        static List<SavedSeat> Seats(VesselCrewManifest manifest, ConfigNode craft, string ship, bool log)
        {
            try
            {
                var m = manifest ?? HighLogic.CurrentGame.CrewRoster.DefaultCrewForVessel(craft, null, autohire: false);
                if (m == null) return null;
                var list = new List<SavedSeat>();
                foreach (var p in m.GetCrewableParts())
                    for (int i = 0; i < p.partCrew.Length; i++)
                        list.Add(new SavedSeat { Part = p.PartID, Seat = i, Kerbal = string.IsNullOrEmpty(p.partCrew[i]) ? null : p.partCrew[i] });
                if (log) Debug.Log($"[Homestead] ships: «{ship}»: the VAB's seating kept — " +
                          (list.Any(x => x.Kerbal != null) ? string.Join(", ", list.Where(x => x.Kerbal != null).Select(x => x.Kerbal)) : "every seat empty"));
                return list;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: «{ship}»: the VAB's seating not read — its launch window fills the seats itself: {e}");
                return null;
            }
        }

        /// <summary>Launch a ship waiting on its site with this crew: the game's site checks again (something may have landed
        /// there), then the craft goes to the flight scene as the editor's launch does (FlightDriver.StartWithNewLaunch).
        /// <paramref name="after"/> gets null when the launch began, else why not (the checks' dialogs say their own).</summary>
        public void Launch(string id, VesselCrewManifest crew, Action<string> after)
        {
            // a failure before the game's dialogs (the tests run up to the first one here) reaches the window too, not only KSP.log
            Guarded("launch", r => { if (r != null) after?.Invoke(r); }, () =>
            {
                var s = Yard.Find(id);
                var craft = Craft(id);
                string why = ShipRefusal(s, craft) ?? (s.State != ShipState.OnPad ? T("NotOnSite") : null);
                if (why != null)
                {
                    after?.Invoke(why);
                    return null;
                }
                Check(SiteTests(craft, s.Sph, s.Site, crew?.GetAllCrew(false)),
                    () => Guarded("launch", after, () => DoLaunch(s, craft, crew)),
                    () => after?.Invoke(T("ChecksFailed"))).RunTests();
                return null;
            });
        }

        /// <summary>
        /// What stands on the launch site is recovered here, before the flight scene, as the editor's own launch does after
        /// the game's test «launch site not clear» was let pass (EditorLogic.proceedWithVesselLaunch: RecoverVesselFromFlight of
        /// every obstructing vessel). The game's recovery of the crew (VesselRecovery: back to the roster), its science and
        /// its money (RecoveryRefund) run in this scene (Space Center or editor — the scenes of the ships window). Left to the
        /// flight scene, FlightDriver recovers the vessel before that scenario is up: its crew stays «assigned» to no vessel and
        /// the game sets it missing, then dead (seen 2026-11-15 on a copy of kerbalizm2: Jeb missing, −16.55 reputation).
        /// A quick recovery (no recovery window), as the editor's mission launch does (EditorLogic.proceedWithMissionLaunch):
        /// the crew, science and money are the same (VesselRecovery.recoverVesselCrew and onVesselRecoveryProcessing run
        /// either way; RecoveryRefund takes a null window), and in the editor the window's dismissal would call the editor's
        /// own goForLaunch — a stock launch on top of ours (EditorLogic listens to that window). A failure is logged; the
        /// flight scene then clears the site as before.
        /// </summary>
        static void ClearSite(string site)
        {
            try
            {
                var state = HighLogic.CurrentGame?.flightState;
                if (state == null || string.IsNullOrEmpty(site)) return;
                foreach (var pv in ShipConstruction.FindVesselsLandedAt(state, site))
                {
                    var crew = pv.GetVesselCrew();
                    Debug.Log($"[Homestead] ships: «{pv.vesselName}» stands on {site}: recovered before the launch" +
                              (crew.Count > 0 ? ", its crew back to the roster: " + string.Join(", ", crew.Select(k => k.name)) : ""));
                    ShipConstruction.RecoverVesselFromFlight(pv, state, quick: true);
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: what stands on {site} not recovered before the launch — the flight scene clears it, and its crew may go missing: {e}");
            }
        }

        /// <summary>The ship is marked «launching» (it stays in the list, so the save the game makes before the flight scene
        /// has it), its craft goes to a file, what stands on its site is recovered (<see cref="ClearSite"/>) and the flight
        /// scene loads it. Null when the launch began, else why not.</summary>
        string DoLaunch(ShipEntry s, ConfigNode craft, VesselCrewManifest crew)
        {
            if (Yard.LaunchingShip != null || s.State != ShipState.OnPad) return T("NotOnSite");
            string path;
            try
            {
                string dir = Path.Combine(KSPUtil.ApplicationRootPath, "saves", HighLogic.SaveFolder, "Ships");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, LaunchCraftFile);
                craft.Save(path);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the craft of «{s.Name}» not written for the launch: {e}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            if (!Yard.BeginLaunch(s.Id)) return T("NotOnSite");
            HighLogic.CurrentGame.editorFacility = s.Sph ? EditorFacility.SPH : EditorFacility.VAB;
            Debug.Log($"[Homestead] ships: «{s.Name}» launching from {s.Site}, crew: " +
                      string.Join(", ", (crew?.GetAllCrew(false) ?? new List<ProtoCrewMember>()).Select(k => k.name)));
            Diagnostics.CareerEvents.Fire("ship_launch", () => Diagnostics.CareerEvents.F("id", s.Id, "name", s.Name, "site", s.Site,
                "sph", s.Sph, "price", s.Price, "flown", s.Flown, "full_t", s.FullMass,
                "crew", (crew?.GetAllCrew(false) ?? new List<ProtoCrewMember>()).Select(k => (object)k.name).ToList()));
            ClearSite(s.Site);
            try
            {
                FlightDriver.StartWithNewLaunch(path, HighLogic.CurrentGame.flagURL, s.Site, crew ?? new VesselCrewManifest());
            }
            catch
            {
                Yard.LaunchFailed(s.Id);   // no flight scene: the ship waits on its site again
                Diagnostics.CareerEvents.Fire("ship_launch_failed", () => Diagnostics.CareerEvents.F("id", s.Id, "name", s.Name,
                    "site", s.Site, "why", "the flight scene did not start"));
                throw;
            }
            return null;
        }

        /// <summary>
        /// The game rolled out a new vessel. If it is the list's launch (a ship «launching», the flight scene of a new launch
        /// from the list's craft file), the ship leaves the list, its site's reconditioning goes into the queue, and what the
        /// game took comes back but its share of the crew's inventories (the price was paid when the ship was queued; what
        /// the game took is its charge after the currency modifiers — a strategy may cut a rollout's cost). Returns the price
        /// of the launch for the line «на ракеты» (ФН67): the queued price + what the crew's pockets cost; NaN when this is
        /// not the list's launch (a launch past it — kRPC — the game pays as usual).
        /// </summary>
        double RefundListRollout(ShipConstruct ship)
        {
            var s = Yard.LaunchingShip;
            if (s == null || ship == null) return double.NaN;
            if (!NewLaunchScene)
            {
                Debug.LogWarning($"[Homestead] ships: a rollout of «{ship.shipName}» while «{s.Name}» is launching is not the list's craft — the game's charge stays");
                return double.NaN;
            }
            double bare = 0, withCrew = 0, charged = 0, back = 0;
            try
            {
                bare = ship.GetShipCosts(out _, out _);
                withCrew = ship.GetShipCosts(out _, out _, ShipConstruction.ShipManifest);
                var q = CurrencyModifierQuery.RunQuery(TransactionReasons.VesselRollout, -(float)withCrew, 0f, 0f);
                charged = withCrew - q.GetEffectDelta(Currency.Funds);
                // The ship was paid at queueing; of the crew's pockets only the items bought now stay paid (Ф32 Г: an item
                // with «paid» is the kerbal's — the game charges it at every rollout, it is given back).
                double pocketsAll = Math.Max(0, withCrew - bare), toBuy = pocketsAll;
                try
                {
                    toBuy = Math.Min(pocketsAll, Homestead.Ships.ShipCopies.PocketsToBuy(ShipConstruction.ShipManifest?.GetAllCrew(false)));
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] ships: the crew's pockets of «{s.Name}» not counted — all of them stay paid ({pocketsAll:F0}): {e}");
                }
                back = withCrew > 0 ? charged * (withCrew - toBuy) / withCrew : 0;
                if (back > 0)
                {
                    OwnFunds(back);
                    AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = back, Note = s.Name });
                }
                Debug.Log($"[Homestead] ships: «{s.Name}» rolled out from the list: the game took {charged:F0} (price {withCrew:F0}), {back:F0} given back, the items bought now for the crew's pockets {charged - back:F0} stay (Ф32 Г)");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the game's charge for «{s.Name}» NOT given back ({bare:F0}): {e}");
                ScreenMessages.PostScreenMessage(T("RefundFailed", s.Name, Money(bare)), 10f, ScreenMessageStyle.UPPER_CENTER);
            }
            double pockets = 0;
            bool pocketsCharged = false;
            try
            {
                // ФН68 п. 1: the markup of experience of the new items in the crew's pockets, a line of its own; then they are
                // marked paid (bought once, Ф32 Г: no markup at the next rollout).
                var crew = ShipConstruction.ShipManifest?.GetAllCrew(false);
                pockets = Homestead.Ships.ShipCopies.PocketsMarkup(crew, false);
                if (pockets >= 0.5)
                {
                    AllowNegativeAccount();
                    OwnFunds(-pockets);
                    AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = -pockets, Note = s.Name + ": " + T("PocketsMarkup") });
                    pocketsCharged = true;
                    Debug.Log($"[Homestead] experience: «{s.Name}»: the markup of the new items in the crew's pockets {pockets:F0}");
                }
                else pockets = 0;
                Homestead.Ships.ShipCopies.PocketsMarkup(crew, true);
            }
            catch (Exception e)
            {
                if (!pocketsCharged) pockets = 0;
                Debug.LogError(pocketsCharged
                    ? $"[Homestead] experience: «{s.Name}»: the markup of the crew's pockets ({pockets:F0}) was charged, but not all the items were marked paid — those pay it again at their next rollout: {e}"
                    : $"[Homestead] experience: «{s.Name}»: the markup of the crew's pockets not charged (they went at today's price): {e}");
            }
            CrewItemsLine(s, Math.Max(0, charged - back), pockets);
            Yard.Launched(ShipRules, s.Id);
            crafts.Remove(s.Id);
            Changed();
            // a flown ship: its maintenance and top-up; an edited one: its edits (РЕД10, may be below zero)
            return s.Price + s.ServicePrice + s.TopUpPrice + s.RefitSpent + Math.Max(0, charged - back) + pockets;
        }
        #endregion

        #region Without dialogs (MCP, todo/finance-module-tz.md, раздел «MCP», п. 2)
        /// <summary>Queue the ship of the editor as its launch button does, the game's tests at once (a warning passes).
        /// Returns "queued ID" or why not.</summary>
        public string McpQueueEditorShip()
        {
            var ship = EditorLogic.fetch?.ship;
            if (ship == null || ship.parts.Count == 0) return "no ship in the editor";
            bool sph = EditorDriver.editorFacility == EditorFacility.SPH;
            string site = string.IsNullOrEmpty(EditorDriver.SelectedLaunchSiteName) ? (sph ? "Runway" : "LaunchPad") : EditorDriver.SelectedLaunchSiteName;
            var tests = LimitTests(ship, null, sph, site);
            tests.Add(new PreFlightTests.ExperimentalPartsAvailable(ship));
            tests.Add(Homestead.Ships.NuclearCargo.Test(Homestead.Ships.NuclearCargo.OfParts(ship.parts)));
            tests.Add(Homestead.Construction.FrameCargo.Test(Homestead.Construction.FrameCargo.OfParts(ship.parts)));   // D-9
            string failed = FirstFailed(tests);
            if (failed != null) return "refused: " + failed;
            var e = QueueShip(ship, sph, out string why);
            return e != null ? "queued " + e.Id : "refused: " + why;
        }

        /// <summary>Roll a ship out, the game's site tests at once. Returns "" when started, else why not.</summary>
        public string McpRollout(string id, string site)
        {
            var s = Yard.Find(id);
            var craft = Craft(id);
            string why = ShipRefusal(s, craft) ?? Yard.RolloutRefusal(id, site) ?? TopUpRefusal(s, craft)
                         ?? FirstFailed(SiteTests(AsRolledOut(s, craft), s.Sph, site));
            if (why != null) return why;
            TopUpFlown(s, craft);
            why = Yard.Rollout(ShipRules, id, site);
            if (why == null)
            {
                RolloutStarted(s, site);
                Changed();
            }
            return why ?? "";
        }

        /// <summary>Launch a ship waiting on its site with these kerbals ("Jebediah Kerman,Bill Kerman"; empty: no crew),
        /// seated in order into the crewed parts. Returns "" when the launch began, else why not.</summary>
        public string McpLaunch(string id, string crewNames)
        {
            string result = null;
            Guarded("launch (MCP)", r => result = r, () =>
            {
                var s = Yard.Find(id);
                var craft = Craft(id);
                string why = ShipRefusal(s, craft) ?? (s.State != ShipState.OnPad ? "not on a site" : null);
                if (why != null) return why;
                var manifest = VesselCrewManifest.FromConfigNode(craft);
                var names = (crewNames ?? "").Split(',').Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
                var roster = HighLogic.CurrentGame.CrewRoster;
                var seats = manifest.GetCrewableParts().SelectMany(p => Enumerable.Range(0, p.partCrew.Length).Select(i => (p, i))).ToList();
                if (names.Count > seats.Count) return $"{names.Count} kerbals for {seats.Count} seats";
                for (int i = 0; i < names.Count; i++)
                {
                    var k = roster[names[i]];
                    if (k == null || k.rosterStatus != ProtoCrewMember.RosterStatus.Available || k.inactive) return "not available: " + names[i];
                    seats[i].p.AddCrewToSeat(k, seats[i].i);
                }
                // the tests with the crew seated: their pockets go too (Д-fin-14)
                why = FirstFailed(SiteTests(craft, s.Sph, s.Site, manifest.GetAllCrew(false)));
                return why ?? DoLaunch(s, craft, manifest);
            });
            return result ?? "";
        }
        #endregion

        #region Flown ships: into the list, maintenance (ФН37, Э9в)
        /// <summary>Why a flown ship cannot be put into the list now (the list was not read), or null.</summary>
        public string StoreRefusal() => unreadShipyard != null ? T("LoadFailed") : null;

        /// <summary>A flown ship into the list without money (ФН37): its craft was made from the vessel at the recovery
        /// (StorageRecovery). Null when stored, else why not.</summary>
        public string StoreFlown(string name, bool sph, ConfigNode craft, double dry, double full) => StoreFlown(name, sph, craft, dry, full, out _);

        /// <summary>The same, with the ship's <paramref name="storedId"/> in the list (null — not stored).</summary>
        public string StoreFlown(string name, bool sph, ConfigNode craft, double dry, double full, out string storedId)
        {
            storedId = null;
            string why = StoreRefusal();
            if (why != null) return why;
            if (craft == null) return T("NoCraft");
            if (string.IsNullOrEmpty(name)) name = T("NoName");
            string id = Guid.NewGuid().ToString("N");
            try
            {
                crafts[id] = craft;
                Yard.AddFlown(id, name, sph, dry, full, Now());
            }
            catch (Exception e)
            {
                crafts.Remove(id);
                Debug.LogError($"[Homestead] ships: «{name}» not put into the list: {e}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            Debug.Log($"[Homestead] ships: «{name}» back in the {(sph ? "SPH" : "VAB")} list without money (flown), dry {dry:F3} t, full {full:F3} t");
            Diagnostics.CareerEvents.Fire("ship_stored", () => Diagnostics.CareerEvents.F("id", id, "name", name, "sph", sph,
                "from_id", Homestead.Ships.ShipCopies.ShipIdOf(craft), "lifted_off", Diagnostics.CareerEvents.Liftoff(Homestead.Ships.ShipCopies.LiftoffOf(craft)),
                "dry_t", dry, "full_t", full, "part_count", craft.GetNodes("PART").Length, "parts", Diagnostics.CareerEvents.Parts(craft)));
            ScreenMessages.PostScreenMessage(T("Stored", name), 8f, ScreenMessageStyle.UPPER_CENTER);
            Changed();
            storedId = id;
            return null;
        }

        /// <summary>A ship just put into the list out of it again (what put it there did not go through, Routes.Fleets).</summary>
        internal void TakeBackStored(string id)
        {
            if (id == null) return;
            crafts.Remove(id);
            Yard.Ships.RemoveAll(s => s.Id == id);
            Changed();
        }

        /// <summary>The maintenance of a flown ship of the list on Kerbin (Э9в; Э9б «Кербин»): money Σ s × copy price, work
        /// Σ s × dry mass, t (s = max(10 %, wear), a critical failure — 100 %). False when its craft is missing or could not be
        /// counted.</summary>
        public bool ServiceNumbers(string id, out double price, out double work)
        {
            price = work = 0;
            var craft = Craft(id);
            if (craft == null)
            {
                if (warnedNoCraft.Add(id))
                    Debug.LogWarning($"[Homestead] ships: «{Yard.Find(id)?.Name}» has no craft in the save — no maintenance, no launch");
                return false;
            }
            try
            {
                price = ShipMoney.KerbinService(ShipRules, Homestead.Ships.ShipCopies.ServiceCopies(craft), out work);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the maintenance of «{Yard.Find(id)?.Name}» could not be counted: {e}");
                return false;
            }
        }

        /// <summary>Why the maintenance of the ship cannot be queued now (no money: ФН16; cargo that keeps it on Kerbin:
        /// Д-fin-14), or null; its numbers.</summary>
        public string ServiceRefusal(string id, out double price, out double work)
        {
            price = work = 0;
            if (!Finances.Enabled) return T("Off");
            if (Funding.Instance == null) return T("NoFunding");
            var s = Yard.Find(id);
            if (s == null) return T("NotInList");
            if (s.State != ShipState.Ready || !s.NeedsService) return T("NotReady");
            string locked = RefitLock(id);
            if (locked != null) return locked;
            if (!ServiceNumbers(id, out price, out work)) return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            // Д-fin-14: no maintenance for a ship that will not leave Kerbin (it can only be scrapped)
            string cargo = Homestead.Ships.NuclearCargo.OfCraft(Craft(id));
            if (cargo != null) return Homestead.Ships.NuclearCargo.Short(cargo);
            double shortBy = ShipMoney.Shortfall(Funding.Instance.Funds, WolfDebt, price);
            return shortBy > 0 ? T("ShortBy", Money(shortBy)) : null;
        }

        /// <summary>Queue the maintenance of a flown ship (Э9в): its price is taken now, its work goes into the ship
        /// department's queue; when it is done every node of the craft is as new (Э9а) and the ship can be rolled out. Null
        /// when queued, else why not.</summary>
        public string QueueShipService(string id)
        {
            string why = ServiceRefusal(id, out double price, out double work);
            if (why != null) return why;
            var s = Yard.Find(id);
            why = Yard.QueueService(id, price, work);
            if (why != null) return why;
            if (price > 0)
            {
                AllowNegativeAccount();
                OwnFunds(-price);
                AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = -price, Note = s.Name });
            }
            Debug.Log($"[Homestead] ships: maintenance of «{s.Name}» queued: {price:F0}, work {work:F3} t");
            Diagnostics.CareerEvents.Fire("ship_service", () =>
            {
                // why it needs the maintenance (the log only): left the ground or only taken off its pad (РК-К9), and its copies
                var craft = Craft(id);
                var copies = Homestead.Ships.ShipCopies.ServiceCopies(craft);
                string liftoff = Homestead.Ships.ShipCopies.LiftoffOf(craft);
                int refit = copies.Count(c => c.AfterRefit);
                return Diagnostics.CareerEvents.F("id", id, "name", s.Name, "price", price, "work_t", work,
                    "reason", Homestead.Ships.Core.LaunchMarks.ServiceReason(liftoff, refit),
                    "lifted_off", Diagnostics.CareerEvents.Liftoff(liftoff), "copies", copies.Count,
                    "worn", copies.Count(c => !c.Critical && c.Wear > ShipRules.ServiceShare),
                    "critical", copies.Count(c => c.Critical), "refit", refit,
                    "max_wear", copies.Count > 0 ? copies.Max(c => c.Wear) : 0.0);
            });
            if (s.Serviced) ServiceDone(s);
            Changed();
            return null;
        }

        /// <summary>The maintenance is done: the craft's failure nodes as new (Э9а). If they could not be reset the ship
        /// still needs its maintenance and its price comes back (it must not fly worn as if serviced).</summary>
        void ServiceDone(ShipEntry s)
        {
            var craft = Craft(s.Id);
            try
            {
                if (craft == null) throw new InvalidOperationException("no craft in the save");
                // on a copy: a failure halfway must not leave some nodes reset in the save (the catch says «not reset»)
                var copy = craft.CreateCopy();
                int n = Homestead.Ships.ShipCopies.ResetNodes(copy, Now());
                crafts[s.Id] = copy;
                Debug.Log($"[Homestead] ships: maintenance of «{s.Name}» done: {n} nodes as new");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: maintenance of «{s.Name}» done, but its nodes were NOT reset — not serviced, " +
                               $"{s.ServicePrice:F0} back: {e}");
                s.Serviced = false;
                if (s.ServicePrice > 0)
                {
                    OwnFunds(s.ServicePrice);
                    AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = s.ServicePrice, Note = s.Name });
                    s.ServicePrice = 0;
                }
                ScreenMessages.PostScreenMessage(T("ServiceFailed", s.Name), 10f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        static readonly HashSet<string> warnedNoCraft = new HashSet<string>();

        public string McpStoreActiveVessel(bool sph) => Homestead.Ships.StorageRecovery.Store(FlightGlobals.ActiveVessel, sph) ?? "";

        public string McpService(string id) => QueueShipService(id) ?? "";

        /// <summary>MCP: what «Scrap» of a ship of the list would bring (<see cref="ScrapValue"/>) and each copy's dry part of
        /// it — «part flown/home: today's dry price, paid, back» — without scrapping.</summary>
        public string McpScrapValue(string id)
        {
            var s = Yard.Find(id);
            var craft = Craft(id);
            if (s == null || craft == null) return "no ship or no craft: " + id;
            var copies = Homestead.Ships.ShipCopies.Recovered(craft);
            ShipMoney.RecoveryValue(ShipRules, copies.Select(c => c.Copy).ToList(),
                Homestead.Ships.ShipCopies.RecoveryFactor(craft), 1, out _, out _);
            return ScrapValue(s).ToString("F2", CultureInfo.InvariantCulture) + "\n" + string.Join("\n", copies.Select(c =>
                $"{c.Info?.name} flown={c.Copy.Flown} home={c.Copy.HomeOnly}: dry {c.Copy.DryToday:F2}, paid {c.Copy.Paid:F2}, " +
                $"back {c.Copy.DryBack:F2} + res {c.Copy.ResourcesBack:F2}"));
        }
        #endregion

        #region Cancel, scrap, order
        /// <summary>Cancel the queue line of a ship (ФН16: cancel only adds): a build — the ship leaves the list, its price
        /// comes back; maintenance — its price comes back; a rollout — the ship is back in the list. Null when done, else
        /// why not.</summary>
        public string CancelShip(string id)
        {
            var s = Yard.Find(id);
            if (s == null) return T("NotInList");
            bool refit = s.State == ShipState.Refitting;
            bool hadWork = Yard.Jobs.Count > 0;
            double back = Yard.Cancel(id);
            if (back < 0) return T("NothingToCancel");
            if (Yard.Find(id) == null)
            {
                crafts.Remove(id);
                DropRouteDraft(id);   // Cr2-15
            }
            if (refit)
            {
                refitCrafts.Remove(id);   // РЕД18: the craft of the store was not touched
                DropPendingRouteDraft(id);   // the old rocket keeps its draft
            }
            if (back > 0)
            {
                OwnFunds(back);
                AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = back, Note = s.Name });
            }
            Debug.Log($"[Homestead] ships: «{s.Name}» cancelled, {back:F0} back");
            Diagnostics.CareerEvents.Fire("ship_cancel", () => Diagnostics.CareerEvents.F("id", id, "name", s.Name, "back", back,
                "price", s.Price));
            Changed();
            CheckIdle(Dept.Ship, hadWork, Yard.Jobs.Count > 0);   // the queue emptied by the player: paid for nothing
            return null;
        }

        /// <summary>What scrapping a ready ship brings: its copies counted as a recovery at the Space Center (ФН35, РС25: a
        /// copy that has not flown — its paid price; a flown one — 25 % of today's dry price, not above paid; resources of
        /// copies that have not flown — not above what they cost). A ship without its craft — its price if it has not flown,
        /// nothing if it has; copies that could not be counted — its price if it has not flown, NaN (refused) if it has.</summary>
        public double ScrapValue(ShipEntry s)
        {
            var craft = Craft(s?.Id);
            if (craft == null) return s == null || s.Flown ? 0 : s.Price;
            try
            {
                var copies = Homestead.Ships.ShipCopies.Recovered(craft);
                // Resources at 1: the ceiling carried into the list holds the distance already, a top-up was bought here.
                return ShipMoney.RecoveryValue(ShipRules, copies.Select(c => c.Copy).ToList(),
                    Homestead.Ships.ShipCopies.RecoveryFactor(craft), 1, out _, out _);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the copies of «{s.Name}» could not be counted: {e}");
                return s.Flown ? double.NaN : s.Price;
            }
        }

        /// <summary>Scrap a ready ship: <see cref="ScrapValue"/> comes back. Null when done, else why not.</summary>
        public string ScrapShip(string id)
        {
            var s = Yard.Find(id);
            if (s == null) return T("NotInList");
            if (s.State != ShipState.Ready) return T("NotReady");
            string locked = RefitLock(id);
            if (locked != null) return locked;
            double back = ScrapValue(s);
            if (double.IsNaN(back)) return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            if (Yard.Scrap(id) == null) return T("NotReady");
            crafts.Remove(id);
            DropRouteDraft(id);   // Cr2-15
            if (back > 0)
            {
                OwnFunds(back);
                AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = back, Note = s.Name });
            }
            Debug.Log($"[Homestead] ships: «{s.Name}» scrapped ({(s.Flown ? "flown" : "not flown")}), {back:F0} back (price {s.Price:F0})");
            Diagnostics.CareerEvents.Fire("ship_scrap", () => Diagnostics.CareerEvents.F("id", id, "name", s.Name, "flown", s.Flown,
                "back", back, "price", s.Price));
            Changed();
            return null;
        }

        public bool MoveShipJobUp(int index)
        {
            bool ok = Yard.MoveUp(index);
            if (ok) Changed();
            if (ok) Diagnostics.CareerEvents.Fire("ship_queue_change", () => Diagnostics.CareerEvents.F("moved_up_from", index,
                "jobs", Yard.Jobs.Select(j => (object)$"{j.Kind} {j.Name} {j.Left:F2}/{j.Total:F2} t").ToList()));
            return ok;
        }
        #endregion
    }
}
