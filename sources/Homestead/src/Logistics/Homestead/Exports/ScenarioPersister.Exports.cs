using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Exports;
using Homestead.Exports.Core;
using Homestead.Finance;
using Homestead.Routes.Core;
using Homestead.Supply.Core;
using UnityEngine;
using RouteFleets = Homestead.Routes.Fleets;

namespace Homestead
{
    /// <summary>
    /// Kerbin's contracts in the registry (КТР-4, todo/contracts-tz.md; rules_contracts.txt), the mirror of the supply (ScenarioPersister.Supply): a line a base on
    /// Kerbin's surface and a good — so many steps a day taken from the base's stream for good (Depot.NegotiateConsumer), saved next to the depots whose streams hold
    /// them. A line only grows (ЗК10). The pay is counted from the sum of all the lines of the good (ЗК11), an integral over time: a clock up to which it is given to
    /// the finances (<see cref="FinanceScenario.AccrueContract"/>); every change books first. A line whose depot did not read is kept and saved back, but
    /// neither paid nor counted.
    /// </summary>
    public partial class ScenarioPersister
    {
        public static readonly string CONTRACT_NODE_NAME = "KERBIN_CONTRACT";

        readonly List<SupplyLine> _contracts = new List<SupplyLine>();
        /// <summary>LINE nodes of the save that did not read: saved back as they were (their streams stay taken in the depots).</summary>
        readonly List<ConfigNode> _unreadContracts = new List<ConfigNode>();
        readonly FeeClock _contractFees = new FeeClock();
        bool _contractFailedWarned, _contractBehindWarned;

        /// <summary>KERBIN_CONTRACT as the save had it: written back unchanged when reading it failed (<see cref="_contractsRead"/> false).</summary>
        ConfigNode _contractNodeRead;
        bool _contractsRead;

        /// <summary>The lines now (copies: the window and the MCP bridge read them).</summary>
        public List<SupplyLine> ContractLines =>
            _contracts.Select(l => new SupplyLine { Body = l.Body, Biome = l.Biome, Resource = l.Resource, Steps = l.Steps }).ToList();

        public bool ContractsRead => _contractsRead;

        /// <summary>Something the save has signed is not paid now: it did not read, its depot did not, or Kerbin's table has no such good in this game (each said in KSP.log).</summary>
        public bool ContractsTrouble => !_contractsRead || _unreadContracts.Count > 0
                                        || _contracts.Any(l => KerbinContracts.GoodOf(l.Resource) == null || !SupplyDepotRead(l.Body, l.Biome));

        /// <summary>UT the contracts are booked up to (the MCP bridge, the log); NaN — no clock yet.</summary>
        public double ContractsBookedUT => _contractFees.UT;

        /// <summary>Steps a day of the good this base gives by contract; 0 — none.</summary>
        public int ContractSteps(string body, string biome, string resource) =>
            _contracts.FirstOrDefault(l => l.Body == body && l.Biome == biome && l.Resource == resource)?.Steps ?? 0;

        /// <summary>Steps a day of the good by all the contracts that are paid: one curve for all the bases (ЗК11).</summary>
        public int ContractSteps(string resource)
        {
            long sum = _contracts.Where(l => l.Resource == resource && SupplyDepotRead(l.Body, l.Biome)).Sum(l => (long)l.Steps);
            return (int)Math.Min(int.MaxValue, sum);
        }

        /// <summary>Funds a month of one good, or of all (null), whether the contracts are switched on or not.</summary>
        public double ContractPay(string resource = null) =>
            KerbinContracts.Goods.Where(g => resource == null || g.Resource == resource)
                .Sum(g => ExportMath.PaySteps(g, ContractSteps(g.Resource), KerbinContracts.MonthDays));

        /// <summary>
        /// What the contracts owe the player from the clock to <paramref name="upTo"/>; <paramref name="book"/> — give it to the finances good by good and move the
        /// clock. While the contracts are switched off (<see cref="FinanceScenario.ContractsAccrue"/>) nothing is owed and the clock still moves. No clock yet — it
        /// starts at <paramref name="upTo"/>; a time before it — nothing (said once). The table of the goods did not read — nothing, and the clock waits: the time is paid
        /// when it reads again.
        /// </summary>
        public double BookContracts(double upTo, bool book)
        {
            if (double.IsNaN(upTo) || double.IsInfinity(upTo)) return 0;
            if (!_contractFees.Started)
            {
                if (!book) return 0;
                if (_contracts.Count > 0)
                    Debug.LogWarning($"[Homestead] contracts: the clock is missing with {_contracts.Count} contracts — it starts at UT {upTo:F0}, the time before it is not paid");
                _contractFees.MoveTo(upTo);
                return 0;
            }
            if (upTo <= _contractFees.UT)
            {
                if (book && _contractFees.UT - upTo > 1 && !_contractBehindWarned)
                {
                    _contractBehindWarned = true;
                    Debug.LogWarning($"[Homestead] contracts: booked up to UT {upTo:F0}, before the clock UT {_contractFees.UT:F0} — nothing booked (said once)");
                }
                return 0;
            }
            var fin = FinanceScenario.Instance;
            double sum = 0;
            if (fin != null && fin.ContractsAccrue)
            {
                if (_contracts.Count > 0 && KerbinContracts.Goods.Count == 0)
                {
                    if (!_contractFailedWarned)
                        Debug.LogError($"[Homestead] contracts: {_contracts.Count} signed, and the table of the goods did not read (see the error above) — not paid until it does, their clock waits at UT {_contractFees.UT:F0}");
                    _contractFailedWarned = true;
                    return 0;
                }
                // all counted first: a failure on the way gives nothing and leaves the clock where it was
                var owed = KerbinContracts.Goods.Select(g => new KeyValuePair<string, double>(g.Resource,
                    SupplyMath.Owed(ContractPay(g.Resource) / KerbinContracts.MonthDays, _contractFees.UT, upTo, RouteFleets.DaySeconds))).Where(o => o.Value > 0).ToList();
                foreach (var o in owed)
                {
                    string resource = o.Key;
                    double funds = o.Value;
                    if (book && !fin.AccrueContract(resource, funds))
                    {
                        // the clock goes on: the goods before it are given already, and the failure would give them again
                        if (!_contractFailedWarned)
                            Debug.LogError($"[Homestead] contracts: {funds} of {resource} up to UT {upTo:F0} not taken by the finances (said once)");
                        _contractFailedWarned = true;
                        continue;
                    }
                    sum += funds;
                }
            }
            if (book) _contractFees.MoveTo(upTo);
            return sum;
        }

        /// <summary>ЗК9: funds a kilogram of the good costs by the cheapest ship of the routes that bring it into the base; 0 — no route brings it, or a road does (a
        /// one-way route never comes here). Both directions of a pair share one fleet, kept by the route of its first ship.</summary>
        public double CheapestKgInto(string body, string biome, string resource)
        {
            bool Brings(Homestead.Routes.ICargoWay w) => w.DestinationBody == body && w.DestinationBiome == biome && w.GetResources().TryGetValue(resource, out int n) && n > 0;
            if (Homestead.Roads.RoadsScenario.Hauls.Any(Brings)) return 0;
            double best = double.NaN;
            foreach (var r in Routes.OfType<Route>().Where(r => !r.Closed && !r.Seats && Brings(r)))
                foreach (var s in PairFleet(r)?.Ships ?? new List<FleetShip>())
                {
                    if (!(s.ContainersKg > 0)) continue;
                    double kg = FleetMath.FlightMoney(s) / s.ContainersKg;
                    if (double.IsNaN(best) || kg < best) best = kg;
                }
            return double.IsNaN(best) ? 0 : best;
        }

        /// <summary>The fleet that flies the route's pair of bases, whichever direction keeps it; null — none.</summary>
        internal RouteFleet PairFleet(Route r) =>
            r.Fleet ?? Routes.OfType<Route>().FirstOrDefault(x => !x.Closed && !x.Seats && x.Fleet != null && x.OriginBody == r.DestinationBody && x.OriginBiome == r.DestinationBiome
                                                                  && x.DestinationBody == r.OriginBody && x.DestinationBiome == r.OriginBiome)?.Fleet;

        /// <summary>A route that brings goods of the contracts into a base (ЗК22, the line «маршрут»).</summary>
        public sealed class ContractRoute
        {
            public Route Route;
            /// <summary>It carries nothing but goods of the contracts, either way: its money is theirs.</summary>
            public bool Alone;
            /// <summary>The least intensity that carries its cargo, %, and what the fleet costs a month at it — launches, maintenance, the crews' wages and Aevumin, no fuel (it is
            /// in the supply's line); 0 and NaN — not <see cref="Alone"/>, or no fleet.</summary>
            public int Percent;
            public double PerMonth = double.NaN;
        }

        /// <summary>The routes that bring goods of the contracts into the base, signed already or not yet: what comes with a good waits for its own signature.</summary>
        public List<ContractRoute> ContractRoutes(string body, string biome)
        {
            var goods = new HashSet<string>(KerbinContracts.Goods.Select(g => g.Resource));
            var list = new List<ContractRoute>();
            foreach (var r in Routes.OfType<Route>().Where(r => !r.Closed && !r.Seats && r.DestinationBody == body && r.DestinationBiome == biome && r.GetResources().Any(kv => kv.Value > 0 && goods.Contains(kv.Key))))
            {
                var back = GetRoute(body, biome, r.OriginBody, r.OriginBiome) as Route;
                var c = new ContractRoute { Route = r };
                list.Add(c);
                c.Alone = !r.GetResources().Concat(back?.GetResources() ?? new Dictionary<string, int>()).Any(kv => kv.Value > 0 && !goods.Contains(kv.Key));
                var fleet = PairFleet(r);
                if (!c.Alone || fleet == null) continue;
                c.Percent = FleetMath.LeastPercent(fleet, Math.Max(r.CargoKg - r.LegacyPayload, back == null ? 0 : back.CargoKg - back.LegacyPayload));
                double month = FleetMath.FeePerDay(FleetMath.At(fleet, c.Percent / 100d)) * KerbinContracts.MonthDays;
                c.PerMonth = month + fleet.Ships.SelectMany(s => s.CrewNames).Sum(CrewPerMonth);
            }
            return list;
        }

        /// <summary>Wages and Aevumin of a kerbal of the roster, funds a month (0 — the finances off, or no such kerbal).</summary>
        static double CrewPerMonth(string name)
        {
            var fin = FinanceScenario.Instance;
            var k = HighLogic.CurrentGame?.CrewRoster?[name];
            return fin == null || k == null || !Finances.Enabled ? 0 : Finance.Core.Costs.Wage(fin.Model, k.experienceLevel) + fin.AevuminPerKerbal();
        }

        /// <summary>What this base's contracts bring of the whole pay, funds a month: its share of every good's stream.</summary>
        public double ContractPayAt(string body, string biome) =>
            _contracts.Where(l => l.Body == body && l.Biome == biome).Sum(l =>
            {
                int all = ContractSteps(l.Resource);
                return all > 0 ? ContractPay(l.Resource) * l.Steps / all : 0;
            });

        /// <summary>
        /// Signs <paramref name="steps"/> steps a day more of the good at the base, for ever (ЗК10), and answers what the player reads. Refused: the registry or the
        /// contracts did not read; they are switched off; no such base, or not on Kerbin's surface; no such good; more than the base has free; more than pays for its
        /// way (ЗК9). Books the contracts up to now first: the old numbers ran until this moment.
        /// </summary>
        public string SignContract(string body, string biome, string resource, int steps, out bool changed)
        {
            changed = false;
            if (!IsLoaded || !_contractsRead)
            {
                Debug.LogError($"[Homestead] contracts: {resource} at {body}:{biome} refused — the colonies' registry {(!_contractsRead ? "contracts" : "")} did not read at load (see the error above)");
                return KSP.Localization.Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            if (!FinanceScenario.ContractsOn || FinanceScenario.Instance == null) return KerbinContracts.L("Off");
            var depot = Depots.FirstOrDefault(d => d.Body == body && d.Biome == biome);
            if (depot == null)
                return Homestead.Supply.Supplies.L(HasUnreadDepot(body, biome) ? "DepotNotRead" : "NoDepot", body, biome);
            var good = KerbinContracts.GoodOf(resource);
            int free = KerbinContracts.Free(depot, resource), have = ContractSteps(resource);
            int limit = good == null ? 0 : ExportMath.Limit(good, have, free, CheapestKgInto(body, biome, resource), KerbinContracts.MonthDays);
            string title = KerbinContracts.Title(resource);
            switch (ExportMath.Check(steps, good != null, Colonies.Places.IsHomeSurfaceDepot(body, biome), free, limit))
            {
                case ExportRefusal.NotBought: return KerbinContracts.L("NotBought", title);
                case ExportRefusal.NotHomeSurface: return KerbinContracts.L("NotHomeSurface", Homestead.Supply.Supplies.DepotTitle(body, biome));
                case ExportRefusal.BadAmount: return KerbinContracts.L("BadAmount");
                case ExportRefusal.NotFree: return free > 0 ? KerbinContracts.L("NotFree", title, KerbinContracts.Amount(good, free)) : title + ": " + KerbinContracts.L("NothingFree");
                case ExportRefusal.Loss: return KerbinContracts.LossText(good, have, limit, free, CheapestKgInto(body, biome, resource));
            }
            var line = _contracts.FirstOrDefault(l => l.Body == body && l.Biome == biome && l.Resource == resource);
            if ((long)(line?.Steps ?? 0) + steps > int.MaxValue) return KerbinContracts.L("BadAmount");
            BookContracts(FinanceScenario.Now(), true);
            double before = ContractPay();
            var result = depot.NegotiateConsumer(new Dictionary<string, int> { { resource, steps } });
            if (!(result is OkNegotiationResult))
            {
                Debug.LogError($"[Homestead] contracts: {resource} at {body}:{biome}: the depot refused {steps} steps a day it had free a moment ago ({result?.GetType().Name})");
                return KerbinContracts.L("NotFree", title, KerbinContracts.Amount(good, KerbinContracts.Free(depot, resource)));
            }
            if (line == null) _contracts.Add(line = new SupplyLine { Body = body, Biome = biome, Resource = resource, Steps = steps });
            else line.Steps += steps;
            changed = true;
            double after = ContractPay();
            Debug.Log($"[Homestead] contracts: {resource} at {body}:{biome} +{steps} steps a day, {line.Steps} at this base, {ContractSteps(resource)} in all; all contracts pay " +
                      $"{before:F0} -> {after:F0} funds a month, booked up to UT {_contractFees.UT:F0}");
            Homestead.Diagnostics.CareerEvents.Fire("kerbin_contract", () => Homestead.Diagnostics.CareerEvents.F("body", body, "biome", biome, "resource", resource, "steps", steps,
                "base_steps", line.Steps, "all_steps", ContractSteps(resource), "pay_before", before, "pay_after", after));
            // Br2-5: this month pays only from now on, less than the summary's month
            var fin = FinanceScenario.Instance;
            double coming = fin.ContractMonthTotal + (fin.NextPayday > FinanceScenario.Now() ? fin.BookContracts(fin.NextPayday, false) : 0);
            return KerbinContracts.L("Done", title, KerbinContracts.Grams(good, steps), RouteFleets.Funds(after - before), RouteFleets.Funds(coming));
        }

        /// <summary>The save's KERBIN_CONTRACT as it is, before anything reads (the start of OnLoad).</summary>
        void KeepContractNode(ConfigNode node)
        {
            _contractNodeRead = node.GetNode(CONTRACT_NODE_NAME)?.CreateCopy();
            _contractsRead = false;
        }

        /// <summary>Reads the lines and the clock right after the depots whose streams they take. Never throws: a failure leaves <see cref="_contractsRead"/> false —
        /// the node is then saved back as it was, nothing is paid and nothing may be signed.</summary>
        void LoadContracts(ConfigNode node)
        {
            _contracts.Clear();
            _unreadContracts.Clear();
            _contractFees.UT = double.NaN;
            _contractFailedWarned = _contractBehindWarned = false;
            try
            {
                var cn = node.GetNode(CONTRACT_NODE_NAME);
                if (cn == null)
                {
                    _contractsRead = true;
                    return;
                }
                string saved = cn.GetValue("feesUT");
                if (!_contractFees.Load(saved))
                    Debug.LogError($"[Homestead] contracts: saved clock «{saved}» unreadable — they are paid from the save's time");
                foreach (var ln in cn.GetNodes("LINE"))
                {
                    var l = SupplyMath.Read(ln.GetValue("body"), ln.GetValue("biome"), ln.GetValue("resource"), ln.GetValue("steps"));
                    if (l == null || _contracts.Any(o => o.Body == l.Body && o.Biome == l.Biome && o.Resource == l.Resource))
                    {
                        _unreadContracts.Add(ln.CreateCopy());
                        Debug.LogError($"[Homestead] contracts: a saved line did not read (or twice) — kept as it was, not paid: {ln}");
                        continue;
                    }
                    _contracts.Add(l);
                    if (KerbinContracts.GoodOf(l.Resource) == null)
                        Debug.LogError($"[Homestead] contracts: {l.Resource} at {l.DepotKey}, {l.Steps} steps a day signed, but Kerbin does not buy it in this game: kept, not paid, its stream stays taken");
                    var depot = Depots.FirstOrDefault(d => d.Body == l.Body && d.Biome == l.Biome);
                    if (depot == null)
                        Debug.LogError($"[Homestead] contracts: {l.Resource} at {l.DepotKey} — its depot is not in the game ({(HasUnreadDepot(l.Body, l.Biome) ? "it did not read" : "no such depot")}): kept, not paid");
                    else
                    {
                        int taken = depot.GetResources().FirstOrDefault(r => r.ResourceName == l.Resource)?.Outgoing ?? 0;
                        if (taken < l.Steps)
                            Debug.LogError($"[Homestead] contracts: {l.Resource} at {l.DepotKey} — {l.Steps} steps a day signed, but only {taken} are taken from the depot's stream; paid by the contract");
                    }
                }
                double saveUT = HighLogic.CurrentGame?.flightState?.universalTime ?? 0;
                if (!(saveUT > 0)) saveUT = Planetarium.GetUniversalTime();
                if (!_contractFees.Started && _contracts.Count > 0)
                {
                    _contractFees.MoveTo(saveUT);
                    Debug.Log($"[Homestead] contracts: the clock starts at the save's time UT {saveUT:F0} (none read)");
                }
                if (_contractFees.AheadOf(saveUT) > 1)
                {
                    Debug.LogError($"[Homestead] contracts: the clock UT {_contractFees.UT:F0} is ahead of the save's time UT {saveUT:F0} — set back to the save's time");
                    _contractFees.UT = saveUT;
                }
                _contractsRead = true;
                if (_contracts.Count > 0)
                    Debug.Log($"[Homestead] contracts: {_contracts.Count} read, booked up to UT {_contractFees.UT:F0}");
            }
            catch (Exception e)
            {
                _contracts.Clear();
                _unreadContracts.Clear();
                _contractFees.UT = double.NaN;
                Debug.LogError($"[Homestead] contracts: they did not read — saved back as they were, not paid, none can be signed: {e}");
            }
        }

        void SaveContracts(ConfigNode node)
        {
            if (node.HasNode(CONTRACT_NODE_NAME)) node.RemoveNode(CONTRACT_NODE_NAME);
            if (!_contractsRead)
            {
                if (_contractNodeRead == null) return;
                node.AddNode(_contractNodeRead.CreateCopy());
                Debug.LogError("[Homestead] contracts: they did not read — saved as they were read");
                return;
            }
            if (_contracts.Count == 0 && _unreadContracts.Count == 0) return;
            var cn = node.AddNode(CONTRACT_NODE_NAME);
            string ut = _contractFees.Save();
            if (ut != null) cn.AddValue("feesUT", ut);
            foreach (var l in _contracts)
            {
                var ln = cn.AddNode("LINE");
                ln.AddValue("body", l.Body);
                ln.AddValue("biome", l.Biome);
                ln.AddValue("resource", l.Resource);
                ln.AddValue("steps", l.Steps.ToString(CultureInfo.InvariantCulture));
            }
            foreach (var u in _unreadContracts) cn.AddNode(u.CreateCopy());
        }
    }
}
