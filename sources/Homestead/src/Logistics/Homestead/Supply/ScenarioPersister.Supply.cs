using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Routes.Core;
using Homestead.Supply;
using Homestead.Supply.Core;
using UnityEngine;
using RouteFleets = Homestead.Routes.Fleets;

namespace Homestead
{
    /// <summary>
    /// The supplies by Kerbin in the registry (В7; stage 7, portion 7-6а): a line a depot and a resource, its steps a day already
    /// in the depot's stream (Depot.NegotiateProvider), saved in the registry's node next to the depots — the two are saved and
    /// loaded together, so a line and its stream do not part. The money is an integral over time (В1): a clock up to which the
    /// lines are booked as the colony line <see cref="Supplies.Line"/>; every change books first. A line whose depot did not read
    /// is kept and saved back, but not charged (its stream is not in the game) and not changed.
    /// </summary>
    public partial class ScenarioPersister
    {
        public static readonly string SUPPLY_NODE_NAME = "KERBIN_SUPPLY";

        readonly List<SupplyLine> _supplies = new List<SupplyLine>();
        /// <summary>LINE nodes of the save that did not read: saved back as they were (their streams stay in the depots).</summary>
        readonly List<ConfigNode> _unreadSupplies = new List<ConfigNode>();
        readonly FeeClock _supplyFees = new FeeClock();
        bool _supplyNoFinanceWarned, _supplyFailedWarned, _supplyBehindWarned;
        readonly HashSet<string> _supplyNoPriceWarned = new HashSet<string>();

        /// <summary>KERBIN_SUPPLY as the save had it at the start of OnLoad: written back unchanged when reading it failed
        /// (<see cref="_suppliesRead"/> false) — the lines are the only record of what the depots' streams hold from Kerbin.</summary>
        ConfigNode _supplyNodeRead;
        bool _suppliesRead;

        /// <summary>The supplies now (copies: the window and the MCP bridge read them).</summary>
        public List<SupplyLine> Supplies =>
            _supplies.Select(l => new SupplyLine { Body = l.Body, Biome = l.Biome, Resource = l.Resource, Steps = l.Steps }).ToList();

        /// <summary>UT the supplies are booked up to (the MCP bridge, the log); NaN — no clock yet.</summary>
        public double SupplyFeesBookedUT => _supplyFees.UT;

        /// <summary>Steps a day of <paramref name="resource"/> the depot buys now (0 — none).</summary>
        public int SupplySteps(string body, string biome, string resource) =>
            _supplies.FirstOrDefault(l => l.Body == body && l.Biome == biome && l.Resource == resource)?.Steps ?? 0;

        /// <summary>The depot of the line is in the game (read): only then its stream flows and the line is charged.</summary>
        public bool SupplyDepotRead(string body, string biome) => Depots.Any(d => d.Body == body && d.Biome == biome);

        /// <summary>Funds a day of every supply whose depot is in the game, at the game's prices. A resource without a price now
        /// (gone from the game) costs nothing — said once in KSP.log.</summary>
        public double SupplyFeesPerDay() =>
            SupplyMath.FundsPerDay(_supplies.Where(l => SupplyDepotRead(l.Body, l.Biome)), PriceOrWarn);

        /// <summary>Funds a month of the finance module (ФН20 «занято»).</summary>
        public double SupplyFeesPerMonth() =>
            SupplyFeesPerDay() * Finance.FinanceScenario.MonthSeconds / RouteFleets.DaySeconds;

        double? PriceOrWarn(string resource)
        {
            double? p = Homestead.Supply.Supplies.PricePerStep(resource);
            if (p == null && _supplyNoPriceWarned.Add(resource))
                Debug.LogError($"[Homestead] supply: {resource} has no price or step in this game — its supply stays in the depot and " +
                               "costs nothing (said once)");
            return p;
        }

        /// <summary>
        /// В1: what the supplies owe from the clock to <paramref name="upTo"/>; <paramref name="book"/> — charge it as the colony
        /// line of the month and move the clock (a charge that did not land leaves it: the next booking tries again). No clock
        /// yet — it starts at <paramref name="upTo"/> (a save with supplies starts it at its own time, <see cref="LoadSupplies"/>);
        /// a time before it — nothing (said once).
        /// </summary>
        public double BookSupplyFees(double upTo, bool book)
        {
            if (double.IsNaN(upTo) || double.IsInfinity(upTo))
                return 0;
            if (!_supplyFees.Started)
            {
                if (book)
                {
                    if (_supplies.Count > 0)
                        Debug.LogWarning($"[Homestead] supply: the clock is missing with {_supplies.Count} supplies — it starts at UT " +
                                         $"{upTo:F0}, the time before it is not charged");
                    _supplyFees.MoveTo(upTo);
                }
                return 0;
            }
            if (upTo <= _supplyFees.UT)
            {
                if (book && _supplyFees.UT - upTo > 1 && !_supplyBehindWarned)
                {
                    _supplyBehindWarned = true;
                    Debug.LogWarning($"[Homestead] supply: booked up to UT {upTo:F0}, before the clock UT {_supplyFees.UT:F0} — nothing " +
                                     "booked (said once)");
                }
                return 0;
            }
            double funds = SupplyMath.Owed(SupplyFeesPerDay(), _supplyFees.UT, upTo, RouteFleets.DaySeconds);
            if (!book)
                return funds;
            if (funds > 0)
            {
                var fin = Finance.FinanceScenario.Instance;
                if (fin == null)
                {
                    // no finance module (not a career): the supplies cost nothing, as with the finances off
                    if (Finance.Finances.Enabled && !_supplyNoFinanceWarned)
                    {
                        _supplyNoFinanceWarned = true;
                        Debug.LogError("[Homestead] supply: the finances are on, but their scenario is not loaded — supplies not charged");
                    }
                }
                else if (!fin.AccrueWolf(Homestead.Supply.Supplies.Line, funds))
                {
                    if (!_supplyFailedWarned)
                    {
                        _supplyFailedWarned = true;
                        Debug.LogError($"[Homestead] supply: {funds} up to UT {upTo:F0} not charged — the clock stays at UT " +
                                       $"{_supplyFees.UT:F0}, the next booking tries again (said once)");
                    }
                    return 0;
                }
            }
            _supplyFees.MoveTo(upTo);
            return funds;
        }

        /// <summary>
        /// Sets the supply of <paramref name="resource"/> to the depot to <paramref name="steps"/> a day (0 — none) and answers
        /// what the player reads. Refused: the registry or the supplies did not read; the depot is not in the game or not on
        /// Kerbin's surface; the resource is not sold; more money a month the colonies may not take (В3, В4); more than a depot's
        /// stream holds; less stream than the depot's consumers take (its balance would go below zero). Books the supplies up to
        /// now first (the old numbers ran until this moment), a refusal too.
        /// </summary>
        public string SetSupply(string body, string biome, string resource, int steps, out bool changed)
        {
            changed = false;
            if (!IsLoaded || !_suppliesRead)
            {
                Debug.LogError($"[Homestead] supply: {resource} to {body}:{biome} refused — the colonies' registry " +
                               $"{(!_suppliesRead ? "supplies" : "")} did not read at load (see the error above)");
                return KSP.Localization.Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            var depot = Depots.FirstOrDefault(d => d.Body == body && d.Biome == biome);
            if (depot == null)
                return Homestead.Supply.Supplies.L(HasUnreadDepot(body, biome) ? "DepotNotRead" : "NoDepot", body, biome);
            var line = _supplies.FirstOrDefault(l => l.Body == body && l.Biome == biome && l.Resource == resource);
            int had = line?.Steps ?? 0;
            bool home = Colonies.Places.IsHomeSurfaceDepot(body, biome);
            string title = Homestead.Supply.Supplies.Title(resource);
            switch (SupplyMath.Check(had, steps, home, Homestead.Supply.Supplies.IsSold(resource)))
            {
                case SupplyRefusal.BadAmount: return Homestead.Supply.Supplies.L("BadAmount");
                case SupplyRefusal.Same: return Homestead.Supply.Supplies.L("Same", title, Homestead.Supply.Supplies.PerDay(resource, had));
                case SupplyRefusal.NotHomeSurface: return Homestead.Supply.Supplies.L("NotHomeSurface", Homestead.Supply.Supplies.DepotTitle(body, biome));
                case SupplyRefusal.NotSold: return Homestead.Supply.Supplies.ClosedReason(resource) ?? Homestead.Supply.Supplies.L("NotSold", title);
            }
            try
            {
                BookSupplyFees(Finance.FinanceScenario.Now(), true);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] supply: booking before a change failed, the change goes on: {e}");
            }
            var stream = depot.GetResources().FirstOrDefault(r => r.ResourceName == resource);
            int incoming = stream?.Incoming ?? 0;
            // what this line really holds in the stream: never more than the stream (a record larger than its stream — a save
            // edited by hand, a stream another provider lowered — is lowered as far as the stream goes, never below zero)
            int held = Math.Min(had, incoming);
            if (held < had)
                Debug.LogError($"[Homestead] supply: {resource} to {body}:{biome} — the record says {had} steps a day, the depot's " +
                               $"stream holds only {incoming} incoming; the change counts from {held}");
            int delta = steps - held;
            if (steps > had)
            {
                if ((long)incoming + delta > int.MaxValue)
                {
                    Debug.Log($"[Homestead] supply: {resource} to {body}:{biome} {had} -> {steps} steps a day refused — the stream " +
                              $"would pass {int.MaxValue} (incoming {incoming})");
                    return Homestead.Supply.Supplies.L("TooMuch", title);
                }
                // В3, В4: more funds a month are a new money obligation of the colonies
                double addPerDay = (steps - had) * (Homestead.Supply.Supplies.PricePerStep(resource) ?? 0);
                string why = SupplyObligationRefusal(addPerDay);
                if (why != null)
                {
                    Debug.Log($"[Homestead] supply: {resource} to {body}:{biome} {had} -> {steps} steps a day refused — {why}");
                    return why;
                }
            }
            if (delta != 0)
            {
                var result = depot.NegotiateProvider(new Dictionary<string, int> { { resource, delta } });
                // only Ok changed the stream: a smaller stream that would leave the depot's consumers short comes back Broken (not
                // Failed — NegotiationResults.cs has no common refusal), and the depot then changed nothing
                if (!(result is OkNegotiationResult))
                {
                    int least = Math.Max(0, held - (stream?.Available ?? 0));
                    Debug.Log($"[Homestead] supply: {resource} to {body}:{biome} {had} -> {steps} steps a day refused by the depot " +
                              $"({result?.GetType().Name}: incoming {stream?.Incoming}, outgoing {stream?.Outgoing})");
                    return Homestead.Supply.Supplies.L("Used", title, Homestead.Supply.Supplies.PerDay(resource, least));
                }
            }
            if (line == null)
                _supplies.Add(line = new SupplyLine { Body = body, Biome = biome, Resource = resource, Steps = steps });
            else
                line.Steps = steps;
            if (line.Steps <= 0)
                _supplies.Remove(line);
            changed = true;
            double perDay = steps * (Homestead.Supply.Supplies.PricePerStep(resource) ?? 0);
            Debug.Log($"[Homestead] supply: {resource} to {body}:{biome} {had} -> {steps} steps a day ({perDay:F2} funds a day); all " +
                      $"supplies {SupplyFeesPerDay():F2} funds a day, booked up to UT {_supplyFees.UT:F0}");
            return steps == 0
                ? Homestead.Supply.Supplies.L("Removed", title, Homestead.Supply.Supplies.DepotTitle(body, biome))
                : Homestead.Supply.Supplies.L("Done", title, Homestead.Supply.Supplies.PerDay(resource, steps),
                    Homestead.Supply.Supplies.FundsPerMonth(perDay));
        }

        /// <summary>Null — the colonies may take <paramref name="addPerDay"/> funds a day more (no finance module or it is off —
        /// no threshold); else why not (В3: the account below zero; В4: above the threshold; the obligations not counted).</summary>
        static string SupplyObligationRefusal(double addPerDay)
        {
            if (!(addPerDay > 1e-9) || double.IsInfinity(addPerDay))
                return null;
            var fin = Finance.FinanceScenario.Instance;
            if (fin == null)
                return null;
            double addPerMonth = addPerDay * Finance.FinanceScenario.MonthSeconds / RouteFleets.DaySeconds;
            switch (fin.CanTakeObligation(addPerMonth, out double allowed, out double taken))
            {
                case Finance.Core.Obligations.Refusal.Minus:
                    return Homestead.Supply.Supplies.L("Minus", RouteFleets.Funds(addPerMonth));
                case Finance.Core.Obligations.Refusal.AboveThreshold:
                    return Homestead.Supply.Supplies.L("Threshold", RouteFleets.Funds(addPerMonth), RouteFleets.Funds(taken + addPerMonth),
                        RouteFleets.Funds(allowed)) + Homestead.Training.TrainingScenario.PromisedText();
                case Finance.Core.Obligations.Refusal.Unknown:
                    return Homestead.Supply.Supplies.L("Unknown");
                default:
                    return null;
            }
        }

        /// <summary>The save's KERBIN_SUPPLY as it is, before anything reads (the start of OnLoad).</summary>
        void KeepSupplyNode(ConfigNode node)
        {
            _supplyNodeRead = node.GetNode(SUPPLY_NODE_NAME)?.CreateCopy();
            _suppliesRead = false;
        }

        /// <summary>Reads the lines and the clock right after the depots (their streams hold the lines' steps). Never throws: a
        /// failure leaves <see cref="_suppliesRead"/> false — the node is then saved back as it was and nothing changes a supply.</summary>
        void LoadSupplies(ConfigNode node)
        {
            _supplies.Clear();
            _unreadSupplies.Clear();
            _supplyFees.UT = double.NaN;
            _supplyNoFinanceWarned = _supplyFailedWarned = _supplyBehindWarned = false;
            try
            {
                var sn = node.GetNode(SUPPLY_NODE_NAME);
                if (sn == null)
                {
                    _suppliesRead = true;
                    return;
                }
                string saved = sn.GetValue("feesUT");
                if (!_supplyFees.Load(saved))
                    Debug.LogError($"[Homestead] supply: saved clock «{saved}» unreadable — the supplies run from the save's time, the " +
                                   "time since the last booking is not charged");
                foreach (var ln in sn.GetNodes("LINE"))
                {
                    var l = SupplyMath.Read(ln.GetValue("body"), ln.GetValue("biome"), ln.GetValue("resource"), ln.GetValue("steps"));
                    if (l == null || _supplies.Any(o => o.Body == l.Body && o.Biome == l.Biome && o.Resource == l.Resource))
                    {
                        _unreadSupplies.Add(ln.CreateCopy());
                        Debug.LogError($"[Homestead] supply: a saved line did not read (or twice) — kept as it was, not charged: {ln}");
                        continue;
                    }
                    _supplies.Add(l);
                    // the line against its depot's stream: only said — the stream is the depot's, the line is the money
                    var depot = Depots.FirstOrDefault(d => d.Body == l.Body && d.Biome == l.Biome);
                    if (depot == null)
                        Debug.LogError($"[Homestead] supply: {l.Resource} to {l.DepotKey} — its depot is not in the game " +
                                       $"({(HasUnreadDepot(l.Body, l.Biome) ? "it did not read" : "no such depot")}): kept, not charged");
                    else
                    {
                        int incoming = depot.GetResources().FirstOrDefault(r => r.ResourceName == l.Resource)?.Incoming ?? 0;
                        if (incoming < l.Steps)
                            Debug.LogError($"[Homestead] supply: {l.Resource} to {l.DepotKey} — {l.Steps} steps a day saved, but the " +
                                           $"depot's stream holds only {incoming} incoming (a change of the supply counts from that)");
                    }
                }
                // supplies with no clock (not read): they run from the save's time; a clock ahead of the save's time (a hand-edited or
                // copied save) would let them run free until the game caught up
                double saveUT = HighLogic.CurrentGame?.flightState?.universalTime ?? 0;
                if (!(saveUT > 0))
                    saveUT = Planetarium.GetUniversalTime();
                if (!_supplyFees.Started && _supplies.Count > 0)
                {
                    _supplyFees.MoveTo(saveUT);
                    Debug.Log($"[Homestead] supply: the clock starts at the save's time UT {saveUT:F0} (none read)");
                }
                if (_supplyFees.AheadOf(saveUT) > 1)
                {
                    Debug.LogError($"[Homestead] supply: the clock UT {_supplyFees.UT:F0} is ahead of the save's time UT {saveUT:F0} — " +
                                   "set back to the save's time");
                    _supplyFees.UT = saveUT;
                }
                _suppliesRead = true;
                if (_supplies.Count > 0)
                    Debug.Log($"[Homestead] supply: {_supplies.Count} supplies read, {SupplyFeesPerDay():F2} funds a day, booked up to " +
                              $"UT {_supplyFees.UT:F0}");
            }
            catch (Exception e)
            {
                _supplies.Clear();
                _unreadSupplies.Clear();
                _supplyFees.UT = double.NaN;
                Debug.LogError($"[Homestead] supply: the supplies did not read — saved back as they were, no supply can change: {e}");
            }
        }

        void SaveSupplies(ConfigNode node)
        {
            if (node.HasNode(SUPPLY_NODE_NAME))
                node.RemoveNode(SUPPLY_NODE_NAME);
            if (!_suppliesRead)
            {
                if (_supplyNodeRead != null)
                {
                    node.AddNode(_supplyNodeRead.CreateCopy());
                    Debug.LogError("[Homestead] supply: the supplies did not read — saved as they were read");
                }
                return;
            }
            if (_supplies.Count == 0 && _unreadSupplies.Count == 0 && !_supplyFees.Started)
                return;
            var sn = node.AddNode(SUPPLY_NODE_NAME);
            string ut = _supplyFees.Save();
            if (ut != null)
                sn.AddValue("feesUT", ut);
            foreach (var l in _supplies)
            {
                var ln = sn.AddNode("LINE");
                ln.AddValue("body", l.Body);
                ln.AddValue("biome", l.Biome);
                ln.AddValue("resource", l.Resource);
                ln.AddValue("steps", l.Steps.ToString(CultureInfo.InvariantCulture));
            }
            foreach (var u in _unreadSupplies)
                sn.AddNode(u.CreateCopy());
        }
    }
}
