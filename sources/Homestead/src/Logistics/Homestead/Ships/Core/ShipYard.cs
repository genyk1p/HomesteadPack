using System;
using System.Collections.Generic;
using System.Linq;

// Pure logic of the ship department's queue and the list of ships on Kerbin, the replacement of KCT
// (todo/finance-module-tz.md, step 2: Ф-11, Ф-12; rules — tools/wolf_economy/economy/rules_finance.txt ФН16, ФН35, ФН37;
// maintenance on Kerbin — todo/eng-tz.md Э9в). No KSP or Unity types here: these files are also compiled into
// Homestead.Tests and tested without the game. The craft files, the money and the game's checks are the game side's.
namespace Homestead.Ships.Core
{
    /// <summary>Where a ship of the list is.</summary>
    public enum ShipState
    {
        /// <summary>Its build job is in the queue.</summary>
        Building,
        /// <summary>In the list, ready: can be rolled out (a flown one — after maintenance), scrapped.</summary>
        Ready,
        /// <summary>A flown ship: its maintenance job is in the queue (Э9в).</summary>
        Servicing,
        /// <summary>Its rollout job is in the queue; the launch site is taken.</summary>
        RollingOut,
        /// <summary>Rolled out: waits on the launch site to be launched.</summary>
        OnPad,
        /// <summary>The launch began (the flight scene loads): the ship leaves the list when the game rolls it out; if the
        /// flight scene never comes (a craft the game cannot load, a crash, a revert to the editor), it is back on its site.</summary>
        Launching,
        /// <summary>Its edit (todo/refit-tz.md Р5, РЕД18) is in the queue: no rollout, maintenance, scrap or second edit; the
        /// craft of the store stays the old one until the edit is done.</summary>
        Refitting,
    }

    public enum ShipJobKind { Build, Service, Rollout, Recondition, Refit }

    /// <summary>A copy of a launcher in a ship of the list (todo/serial-tz.md Н-10).</summary>
    public sealed class LauncherUse
    {
        public string Key;
        /// <summary>k of the launcher's series when the ship was queued.</summary>
        public double K;
        /// <summary>The copy's build work without the series, t (its dry mass + a tonne a part).</summary>
        public double Work;
    }

    /// <summary>One ship of the list on Kerbin (ФН37: the list is the store — VAB, SPH, launch site).</summary>
    public sealed class ShipEntry
    {
        /// <summary>The list's own id (Guid, "N" format); the craft file is kept by the game side under it.</summary>
        public string Id;
        public string Name;
        /// <summary>Built in the SPH (launched from the runway's list), else the VAB.</summary>
        public bool Sph;
        /// <summary>Masses of the ship as it is in the list, t: dry — part of its build work (ShipRules.BuildWork, ФН16, КЛВ1)
        /// and of an edit's comparison, full — pad work (ФН37).</summary>
        public double DryMass, FullMass;
        /// <summary>What was paid when it was queued (dry + fuel, without the crew's inventories), funds; 0 for a ship
        /// put back into the list after a flight (ФН37: "без денег"). Returned on cancel before it is built.</summary>
        public double Price;
        /// <summary>What its queued maintenance cost (Э9в), funds: returned when the maintenance is cancelled.</summary>
        public double ServicePrice;
        /// <summary>What the top-ups of this flown ship's rollouts cost since it came into the list (Ф28 А): part of the price of
        /// its launch for the line «на ракеты» (ФН67).</summary>
        public double TopUpPrice;
        /// <summary>The ship came back from a flight (mark E1): before the next launch — maintenance (Э9в, Q9 B, ДВ3 Б).</summary>
        public bool Flown;
        /// <summary>A flown ship whose maintenance is done: it may be rolled out.</summary>
        public bool Serviced;
        public ShipState State;
        /// <summary>The launch site while rolling out or on it.</summary>
        public string Site;
        /// <summary>UT when it entered the list.</summary>
        public double Added;
        /// <summary>The edit in the queue (Р5): taken when it was queued, given when it is done (the scrap above А, РЕД9).</summary>
        public double RefitPaid, RefitCredit;
        /// <summary>What the edits since the ship came into the list cost (taken − given, may be below zero): part of the price of
        /// its next launch for the line «на ракеты» (ФН67, РЕД10).</summary>
        public double RefitSpent;
        /// <summary>The ship after the edit in the queue: flown, serviced, name, masses, building (РЕД13, РЕД14, РЕД18).</summary>
        public bool RefitFlown, RefitServiced, RefitSph;
        public string RefitName;
        public double RefitDry, RefitFull;
        /// <summary>Who sat where in the VAB when the craft was written (todo/vab-crew-remember-tz.md): the launch's crew window
        /// starts from it. Null — not kept (a ship queued before 0.8.48, or one that came back from a flight): the window's
        /// first filling. Empty — the VAB left every seat empty.</summary>
        public List<SavedSeat> Seats;
        /// <summary>The seating of the edit in the queue, taken by <see cref="Seats"/> when the edit is done.</summary>
        public List<SavedSeat> RefitSeats;
        /// <summary>Круг «serial» (todo/serial-tz.md Н-10): the copies of launchers in the ship when it was queued — key, the
        /// series k then (fixed with the price, ФН16) and the launcher copy's build work, t. Null — none (or queued before 0.8.139).</summary>
        public List<LauncherUse> Launchers;

        /// <summary>A flown ship rolls out only after its maintenance.</summary>
        public bool NeedsService => Flown && !Serviced;
    }

    /// <summary>A line of the ship department's queue: work in tonnes (1 point of the department = 1 t a day, ФИН-21).</summary>
    public sealed class ShipJob
    {
        public ShipJobKind Kind;
        /// <summary>The ship of the list (Build, Service, Rollout); null for Recondition — the ship has flown away.</summary>
        public string ShipId;
        /// <summary>The launch site (Rollout, Recondition).</summary>
        public string Site;
        /// <summary>Name for texts.</summary>
        public string Name;
        public double Total, Left;
    }

    /// <summary>The model's numbers the queue and the refunds use (filled from the finance model).</summary>
    public sealed class ShipRules
    {
        /// <summary>finance_pad: t of pad work per tonne of the ship's full mass, the mass cap, the rollout's share (ФН37).</summary>
        public double PadWorkPerTonne, PadCapTonnes, RolloutShare;
        /// <summary>salvage.rf[1]: the least share of a copy's price its maintenance costs (Q9 B, ДВ3 Б).</summary>
        public double ServiceShare;
        /// <summary>ship_service.critical_share: a copy with a critical failure is serviced at this share (ДВ3 Б).</summary>
        public double CriticalShare;
        /// <summary>salvage.b: a flown copy is refunded at this share of today's dry price (ФН35).</summary>
        public double FlownRefundShare;
        /// <summary>refit.work_mult: the work of an edit of a ship of the store, t = this × (new dry mass + ShipWorkPerPart per
        /// new hull part) (РЕД11, КЛ6).</summary>
        public double RefitWorkMult;
        /// <summary>finance_ship_work.work_per_part (КЛВ1): t of build work for each part of a ship, on top of its dry mass.</summary>
        public double ShipWorkPerPart;

        public static ShipRules From(Homestead.Finance.Core.FinanceModel m) => new ShipRules
        {
            PadWorkPerTonne = m.PadWorkPerTonne, PadCapTonnes = m.PadCapTonnes, RolloutShare = m.PadRolloutShare,
            ServiceShare = m.ServiceShare, CriticalShare = m.ServiceCriticalShare, FlownRefundShare = m.FlownRefundShare,
            RefitWorkMult = m.RefitWorkMult, ShipWorkPerPart = m.ShipWorkPerPart,
        };

        /// <summary>Build work of a ship, t (КЛ5, КЛ13 — the one function of the queue, the window «Строить», the comparison of
        /// an edit with a new ship and the career log): dry mass + ShipWorkPerPart × parts (parts — PART nodes of the craft,
        /// ShipConstruct.parts: items in containers are not parts, only their mass).</summary>
        public double BuildWork(double dry, int parts) => Math.Max(0, dry) + ShipWorkPerPart * Math.Max(0, parts);

        /// <summary>Rules СЕР6 (круг «serial»): the build work with copies of launchers in it, t — each copy's own build work
        /// <c>work</c> counts × S(k) <c>series</c> of its launcher: BuildWork(dry, parts) − Σ work × (1 − series).</summary>
        public double BuildWork(double dry, int parts, IEnumerable<KeyValuePair<double, double>> launchers)
        {
            double w = BuildWork(dry, parts);
            if (launchers != null)
                foreach (var l in launchers) w -= Math.Max(0, l.Key) * (1 - Math.Min(1, Math.Max(0, l.Value)));
            return Math.Max(0, w);
        }

        /// <summary>Pad work of a ship, t: rollout and reconditioning together (ФН37).</summary>
        public double PadWork(double fullMass) => PadWorkPerTonne * Math.Min(Math.Max(0, fullMass), PadCapTonnes);
        public double RolloutWork(double fullMass) => RolloutShare * PadWork(fullMass);
        public double ReconditionWork(double fullMass) => (1 - RolloutShare) * PadWork(fullMass);
    }

    /// <summary>A job the work finished (see <see cref="ShipYard.Work"/>).</summary>
    public sealed class ShipJobDone
    {
        public ShipJob Job;
        /// <summary>The ship the job was for, null for reconditioning.</summary>
        public ShipEntry Ship;
    }

    /// <summary>
    /// The list of ships on Kerbin and the ship department's queue (ФН16: one pool of points and one queue for VAB and SPH,
    /// the player can move a line up; ФН37: rollout and reconditioning in the department's points, reconditioning does not
    /// take the launch site). New builds and maintenance go to the end of the queue; pad work (rollout, reconditioning)
    /// goes before them, in the order it was asked for — the player asked to launch now, and reconditioning costs the
    /// department its time as the model counts it (dept_pad_days), not only the points nothing else needed.
    /// </summary>
    public sealed class ShipYard
    {
        public readonly List<ShipEntry> Ships = new List<ShipEntry>();
        public readonly List<ShipJob> Jobs = new List<ShipJob>();

        public ShipEntry Find(string id) => id == null ? null : Ships.FirstOrDefault(s => s.Id == id);
        public ShipJob JobOf(string shipId) => shipId == null ? null : Jobs.FirstOrDefault(j => j.ShipId == shipId);

        /// <summary>The ship that is rolling out to or waits on the site, or null.</summary>
        public ShipEntry OnSite(string site) =>
            Ships.FirstOrDefault(s => (s.State == ShipState.RollingOut || s.State == ShipState.OnPad || s.State == ShipState.Launching)
                                      && s.Site == site);

        /// <summary>The ship whose launch began, or null (one at a time: the launch loads the flight scene).</summary>
        public ShipEntry LaunchingShip => Ships.FirstOrDefault(s => s.State == ShipState.Launching);

        /// <summary>The launch of a ship waiting on its site begins.</summary>
        public bool BeginLaunch(string id)
        {
            var s = Find(id);
            if (s == null || s.State != ShipState.OnPad || LaunchingShip != null) return false;
            s.State = ShipState.Launching;
            return true;
        }

        /// <summary>The launch did not happen: the ship waits on its site again.</summary>
        public bool LaunchFailed(string id)
        {
            var s = Find(id);
            if (s == null || s.State != ShipState.Launching) return false;
            s.State = ShipState.OnPad;
            return true;
        }

        int PadInsertIndex()
        {
            // the work at the end of the queue: builds, maintenance, edits (refit-C2-r2) — pad work goes before them
            int i = Jobs.FindIndex(j => j.Kind == ShipJobKind.Build || j.Kind == ShipJobKind.Service || j.Kind == ShipJobKind.Refit);
            return i < 0 ? Jobs.Count : i;
        }

        /// <summary>A new ship from the editor: the entry and its build job at the end of the queue; its work —
        /// <paramref name="work"/>, t (ShipRules.BuildWork: dry mass and parts, ФН16, КЛВ1). Money is the caller's: it has
        /// already taken <paramref name="price"/>.</summary>
        public ShipEntry Queue(string id, string name, bool sph, double dryMass, double fullMass, double price, double now, double work)
        {
            if (string.IsNullOrEmpty(id) || Find(id) != null)
                throw new ArgumentException("ship id is empty or already in the list: " + id);
            var s = new ShipEntry
            {
                Id = id, Name = name ?? "", Sph = sph, DryMass = Math.Max(0, dryMass), FullMass = Math.Max(0, fullMass),
                Price = Math.Max(0, price), State = ShipState.Building, Added = now,
            };
            Ships.Add(s);
            double w = Math.Max(0, double.IsNaN(work) ? 0 : work);
            var job = new ShipJob { Kind = ShipJobKind.Build, ShipId = id, Name = s.Name, Total = w, Left = w };
            if (job.Left <= 0)
                s.State = ShipState.Ready;
            else
                Jobs.Add(job);
            return s;
        }

        /// <summary>A ship back from a flight, put into the list without money (ФН37); it needs maintenance to fly again.</summary>
        public ShipEntry AddFlown(string id, string name, bool sph, double dryMass, double fullMass, double now)
        {
            if (string.IsNullOrEmpty(id) || Find(id) != null)
                throw new ArgumentException("ship id is empty or already in the list: " + id);
            var s = new ShipEntry
            {
                Id = id, Name = name ?? "", Sph = sph, DryMass = Math.Max(0, dryMass), FullMass = Math.Max(0, fullMass),
                Flown = true, State = ShipState.Ready, Added = now,
            };
            Ships.Add(s);
            return s;
        }

        /// <summary>Queue the maintenance of a flown ship (Э9в): <paramref name="price"/> is taken by the caller,
        /// <paramref name="work"/> — Σ s × mass, t. Null when it is queued; else why not.</summary>
        public string QueueService(string id, double price, double work)
        {
            var s = Find(id);
            if (s == null) return "no such ship";
            if (s.State != ShipState.Ready) return "not ready";
            if (!s.NeedsService) return "needs no maintenance";
            s.ServicePrice = Math.Max(0, price);
            if (work <= 0)
            {
                s.Serviced = true;
                return null;
            }
            s.State = ShipState.Servicing;
            Jobs.Add(new ShipJob { Kind = ShipJobKind.Service, ShipId = id, Name = s.Name, Total = work, Left = work });
            return null;
        }

        /// <summary>
        /// Queue the edit of a ready ship (Р5, РЕД12): <paramref name="paid"/> was taken by the caller; <paramref name="credit"/> is
        /// given when it is done; the ship after the edit — <paramref name="after"/> (its name, masses, building, flown, serviced).
        /// Work above 0 — a line at the end of the queue, the ship «refitting»; else it is done at once: the caller then applies
        /// it (its craft, <see cref="FinishRefit"/>). Null when queued or done, else why not.
        /// </summary>
        public string QueueRefit(string id, double paid, double credit, double work, ShipEntry after, out bool done)
        {
            done = false;
            var s = Find(id);
            if (s == null) return "no such ship";
            if (s.State != ShipState.Ready) return "not ready";
            s.RefitPaid = Math.Max(0, paid);
            s.RefitCredit = Math.Max(0, credit);
            s.RefitName = after.Name ?? s.Name;
            s.RefitDry = Math.Max(0, after.DryMass);
            s.RefitFull = Math.Max(0, after.FullMass);
            s.RefitSph = after.Sph;
            s.RefitFlown = after.Flown;
            s.RefitServiced = after.Serviced;
            s.RefitSeats = after.Seats;
            if (!(work > 0))
            {
                done = true;
                return null;
            }
            s.State = ShipState.Refitting;
            Jobs.Add(new ShipJob { Kind = ShipJobKind.Refit, ShipId = id, Name = s.Name, Total = work, Left = work });
            return null;
        }

        /// <summary>The edit is done (its line finished, or it had no work): the ship takes its record after the edit, the edit's
        /// money goes into <see cref="ShipEntry.RefitSpent"/>, the ship is ready. Returns what is to be given now (the credit).</summary>
        public double FinishRefit(ShipEntry s)
        {
            double credit = s.RefitCredit;
            s.Name = s.RefitName ?? s.Name;
            s.DryMass = s.RefitDry;
            s.FullMass = s.RefitFull;
            s.Sph = s.RefitSph;
            s.Flown = s.RefitFlown;
            s.Serviced = s.RefitServiced;
            // the edit's craft was written from the VAB: its seating replaces the kept one (todo/vab-crew-remember-tz.md, п. 1)
            if (s.RefitSeats != null) s.Seats = s.RefitSeats;
            s.RefitSpent += s.RefitPaid - s.RefitCredit;
            s.State = ShipState.Ready;
            ClearRefit(s);
            return credit;
        }

        static void ClearRefit(ShipEntry s)
        {
            s.RefitPaid = s.RefitCredit = s.RefitDry = s.RefitFull = 0;
            s.RefitName = null;
            s.RefitFlown = s.RefitServiced = s.RefitSph = false;
            s.RefitSeats = null;
        }

        /// <summary>Why the ship cannot be rolled out to the site, or null. The game's own checks (facility limits, a vessel
        /// lying on the site, the building working) are the caller's.</summary>
        public string RolloutRefusal(string id, string site)
        {
            var s = Find(id);
            if (s == null) return "no such ship";
            if (s.State != ShipState.Ready) return "not ready";
            if (s.NeedsService) return "needs maintenance";
            if (string.IsNullOrEmpty(site)) return "no launch site";
            var other = OnSite(site);
            return other != null ? "site taken by " + other.Name : null;
        }

        /// <summary>Start the rollout (its job before the builds); null when started, else why not.</summary>
        public string Rollout(ShipRules r, string id, string site)
        {
            string why = RolloutRefusal(id, site);
            if (why != null) return why;
            var s = Find(id);
            s.Site = site;
            double w = r.RolloutWork(s.FullMass);
            if (w <= 0)
            {
                s.State = ShipState.OnPad;
                return null;
            }
            s.State = ShipState.RollingOut;
            Jobs.Insert(PadInsertIndex(), new ShipJob { Kind = ShipJobKind.Rollout, ShipId = id, Site = site, Name = s.Name, Total = w, Left = w });
            return null;
        }

        /// <summary>Take a ship rolling out or on its site back into the list; the rollout's work is lost.</summary>
        public bool RollBack(string id)
        {
            var s = Find(id);
            if (s == null || (s.State != ShipState.RollingOut && s.State != ShipState.OnPad)) return false;
            Jobs.RemoveAll(j => j.Kind == ShipJobKind.Rollout && j.ShipId == id);
            s.State = ShipState.Ready;
            s.Site = null;
            return true;
        }

        /// <summary>The ship was launched from its site (the game rolled it out): it leaves the list, the site's
        /// reconditioning goes into the queue (before the builds). Returns the entry, or null when it was not launching or
        /// on a site.</summary>
        public ShipEntry Launched(ShipRules r, string id)
        {
            var s = Find(id);
            if (s == null || (s.State != ShipState.OnPad && s.State != ShipState.Launching)) return null;
            Ships.Remove(s);
            double w = r.ReconditionWork(s.FullMass);
            if (w > 0)
                Jobs.Insert(PadInsertIndex(), new ShipJob { Kind = ShipJobKind.Recondition, Site = s.Site, Name = s.Name, Total = w, Left = w });
            return s;
        }

        /// <summary>Cancel the job of a ship: a build — the ship leaves the list and its price comes back (ФН16: cancel only
        /// adds); maintenance — its price comes back, the ship stays flown; a rollout — as <see cref="RollBack"/>.
        /// Returns the money to give back (0 when nothing), or -1 when there is nothing to cancel.</summary>
        public double Cancel(string id)
        {
            var s = Find(id);
            if (s == null) return -1;
            switch (s.State)
            {
                case ShipState.Building:
                    Jobs.RemoveAll(j => j.ShipId == id);
                    Ships.Remove(s);
                    return s.Price;
                case ShipState.Servicing:
                    Jobs.RemoveAll(j => j.ShipId == id);
                    s.State = ShipState.Ready;
                    double back = s.ServicePrice;
                    s.ServicePrice = 0;
                    return back;
                case ShipState.RollingOut:
                case ShipState.OnPad:
                    RollBack(id);
                    return 0;
                case ShipState.Refitting:
                    // РЕД18: what was taken comes back whole; the craft of the store was not touched (the caller drops the edit's)
                    Jobs.RemoveAll(j => j.ShipId == id);
                    s.State = ShipState.Ready;
                    double paid = s.RefitPaid;
                    ClearRefit(s);
                    return paid;
                default:
                    return -1;
            }
        }

        /// <summary>Remove a ready ship from the list (scrap): the refund (ФН35) is the caller's, from the copies of the
        /// craft. Returns the entry, or null when it is not ready.</summary>
        public ShipEntry Scrap(string id)
        {
            var s = Find(id);
            if (s == null || s.State != ShipState.Ready) return null;
            Ships.Remove(s);
            return s;
        }

        /// <summary>Move a line of the queue one place up (ФН16).</summary>
        public bool MoveUp(int index)
        {
            if (index <= 0 || index >= Jobs.Count) return false;
            var j = Jobs[index];
            Jobs[index] = Jobs[index - 1];
            Jobs[index - 1] = j;
            return true;
        }

        /// <summary>Do <paramref name="tonnes"/> of work in queue order; finished jobs leave the queue and go to
        /// <paramref name="done"/>, their ships change state (built and serviced — Ready, rolled out — OnPad). Returns the
        /// work used; the rest is lost (ФН16: points with nothing to do are not kept). A finished edit only leaves the queue: the
        /// caller applies it (its craft and money, <see cref="FinishRefit"/>; refit-C1-r2).</summary>
        public double Work(double tonnes, List<ShipJobDone> done)
        {
            double used = 0;
            int i = 0;
            while (i < Jobs.Count && tonnes > 1e-12)
            {
                var j = Jobs[i];
                double take = Math.Min(tonnes, j.Left);
                j.Left -= take;
                tonnes -= take;
                used += take;
                if (j.Left > 1e-9)
                {
                    i++;
                    continue;
                }
                j.Left = 0;
                Jobs.RemoveAt(i);
                var s = Find(j.ShipId);
                if (s != null)
                    switch (j.Kind)
                    {
                        case ShipJobKind.Build:
                            s.State = ShipState.Ready;
                            break;
                        case ShipJobKind.Service:
                            s.State = ShipState.Ready;
                            s.Serviced = true;   // ServicePrice stays: what this flight cost (the line «на ракеты»)
                            break;
                        case ShipJobKind.Rollout:
                            s.State = ShipState.OnPad;
                            break;
                    }
                done?.Add(new ShipJobDone { Job = j, Ship = s });
            }
            return used;
        }

        /// <summary>Days until the job at <paramref name="index"/> is done at <paramref name="tonnesPerDay"/>, everything
        /// before it in the queue first; +∞ when the department makes nothing.</summary>
        public double DaysTo(int index, double tonnesPerDay)
        {
            if (index < 0 || index >= Jobs.Count) return 0;
            double left = 0;
            for (int i = 0; i <= index; i++) left += Jobs[i].Left;
            return tonnesPerDay > 0 ? left / tonnesPerDay : double.PositiveInfinity;
        }
    }
}
