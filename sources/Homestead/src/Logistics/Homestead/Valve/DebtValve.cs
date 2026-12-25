using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction;
using Homestead.Departments;
using Homestead.Departments.Core;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using Homestead.Radiation.Core;
using Homestead.UI.Core;
using Homestead.Valve.Core;
using Homestead.Waste.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Valve
{
    /// <summary>
    /// The debt's valve (todo/departments-tz.md, D-6 = В6; ECONOMY.md section 1, exception 2, section 18; ОВ13, ОВ14, ФН21, ОТ11,
    /// ОТ12, РС15, РС37): while the colonies' debt is above zero the player may take a module of a node apart by hand — one, or a
    /// set of the node's modules at once (ОВ15: a pair or a group feeding each other, which one by one would never go). Every module
    /// joining a depot leaves its record there (<see cref="Record"/> — both doors, «Подключить» and the
    /// warehouse's batch); a module that joined before 0.8.136 has none and is not seen. A module (a set) goes when no stream of
    /// the node falls below zero without it (every booking — works, guests, tickets, fleets — is a consumer); a terminal, while the
    /// tickets and flights of its node do not need it. A module held only by modules of its node that feed on it names them
    /// (<see cref="Together"/>). Nothing comes back: no funds, no part, no place on the warehouse; the rewards, the
    /// yard's experience and the camp's counter stay as they are. The works that needed it stand (<see cref="Stops"/> — said before).
    /// The window — <see cref="ValveWindow"/>.
    /// </summary>
    public static class DebtValve
    {
        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Valve_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        internal static string Node(string body, string biome) => $"{body}:{biome}";

        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        // ------------------------------------------------------------------ the records (ОВ14)

        /// <summary>The record of a module as it joins: <paramref name="recipe"/> — as the depot takes it (by its body, its place);
        /// <paramref name="placeKey"/> — the «body|real biome» of its node. Null — no module of a colony (the route connector).</summary>
        internal static ModuleRecord Of(JoiningModule m, IRecipe recipe, string placeKey)
        {
            if (m == null || recipe == null || !m.IsColonyModule) return null;
            var r = new ModuleRecord { Key = m.Key ?? "", Title = m.LongTitle ?? m.Key ?? "", MassT = m.MassT };
            foreach (var kv in recipe.InputIngredients)
                if (kv.Value > 0) r.In[kv.Key] = kv.Value;
            foreach (var kv in recipe.OutputIngredients)
                if (kv.Value > 0) r.Out[kv.Key] = kv.Value;
            if (m.Option != null && m.Option.OnePerBiome) r.PlaceKey = placeKey ?? "";
            if (m.Option != null && m.Option.IsTerminal)
            {
                r.Terminal = true;
                r.Seats = m.Option.TerminalSeats;
                r.InFlight = m.Option.TerminalInFlight;
            }
            if (Solar.SolarSites.StationPower(m.Option?.RecipeKey, recipe, out int power)) r.SolarPower = power;
            return r;
        }

        /// <summary>The batch joined <paramref name="depot"/> (after its Negotiate and its waste's Carry): its modules' records, each
        /// with its share of the waste. <paramref name="went"/> — the ways the routes took (WasteSites.Carry).</summary>
        /// <paramref name="brigade"/> — set by a brigade's work: its buildings with people wait for their berms (8.5, BermSites.Joined);
        /// else a camp's or a vessel's, at once.
        internal static void Record(Depot depot, IList<ModuleRecord> records, WastePlan waste, IDictionary<Way, bool> went, bool brigade)
        {
            if (records == null || records.Count == 0) return;
            if (depot == null) throw new ArgumentNullException(nameof(depot));
            if (waste != null && waste.Ways.Count > 0)
            {
                string why;
                try
                {
                    var rules = Waste.WasteSites.Rules(out why);
                    if (rules != null)
                        ValveRules.ShareWaste(waste, rules, records, depot.Body, depot.Biome, Waste.WasteSites.EndsOf,
                            w => went != null && went.TryGetValue(w, out bool there) ? there : (bool?)null, out why);
                }
                catch (Exception e)
                {
                    why = e.ToString();
                }
                if (why != null)
                    Debug.LogError($"[Homestead] valve: the waste of the modules joining {Node(depot.Body, depot.Biome)} not shared out to them — " +
                                   $"those giving it cannot be taken apart: {why}");
            }
            double ut = Planetarium.GetUniversalTime();
            foreach (var r in records)
            {
                r.Ut = ut;
                depot.AddModule(r);
            }
            Debug.Log($"[Homestead] valve: {Node(depot.Body, depot.Biome)}: recorded {string.Join(", ", records.Select(r => $"#{r.Id} {r.Key}").ToArray())}");
            try
            {
                Radiation.BermSites.Joined(depot, records, waste, brigade);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] berm: the buildings joining {Node(depot.Body, depot.Biome)} not looked at: {e}");
            }
        }

        /// <summary>A module that has just joined the node stands on the plan's square <paramref name="cellId"/> (BasePlan, Jobs):
        /// its record remembers it.</summary>
        internal static void Stood(string body, string biome, string title, int cellId)
        {
            var free = DepotOf(body, biome)?.Modules.Where(m => m.CellId == 0 && m.Field.Length == 0).ToList() ?? new List<ModuleRecord>();
            // by its title; a work queued before the part or its recipe got another name (or the language changed) keeps the old
            // title in its square — then the last that joined just now
            var r = free.LastOrDefault(m => m.Title == title) ?? free.LastOrDefault(m => Planetarium.GetUniversalTime() - m.Ut < 1);
            if (r != null) r.CellId = cellId;
            else
                Debug.LogError($"[Homestead] valve: {Node(body, biome)}: no record of «{title}» on the plan's square {cellId} — the square stays held " +
                               "when the module is taken apart");
        }

        internal static Depot DepotOf(string body, string biome)
        {
            var reg = Routes.Fleets.Registry;
            return reg != null && reg.TryGetDepot(body, biome, out var d) ? d as Depot : null;
        }

        // ------------------------------------------------------------------ when (ОВ14 п. 1)

        /// <summary>The colonies' debt in force, funds — what the finance window shows (Payday.Debt); 0 — none, or the finances are
        /// off (or not loaded).</summary>
        public static double Debt()
        {
            var s = FinanceScenario.Instance;
            if (s == null || !Finances.Enabled || Funding.Instance == null) return 0;
            return Payday.Debt(Funding.Instance.Funds, s.WolfDebt);
        }

        /// <summary>Why nothing may be taken apart now, or null: no debt, the finances off.</summary>
        internal static string Closed()
        {
            if (FinanceScenario.Instance == null || !Finances.Enabled || Funding.Instance == null) return L("Off");
            return Debt() > 0 ? null : L("NoDebt");
        }

        // ------------------------------------------------------------------ may it go (ОВ14 п. 3)

        /// <summary>Why the module <paramref name="r"/> of the node may not be taken apart, the debt aside, or null: a stream that
        /// would fall below zero (and what holds it), the route of its waste gone, tickets or flights that need the terminal.</summary>
        internal static string Holds(Depot depot, ModuleRecord r) => Holds(depot, new[] { r });

        /// <summary>ОВ15: why the modules <paramref name="set"/> of the node may not be taken apart together, the debt aside, or null —
        /// by the whole set: what they give each other is freed with them.</summary>
        internal static string Holds(Depot depot, IList<ModuleRecord> set)
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null || !ConstructionScenario.IsLoaded) return L("NotLoaded");
            bool many = set.Count > 1;
            var why = new List<string>();
            foreach (var c in ValveRules.Changes(set, depot.Body, depot.Biome))
            {
                bool here = c.Body == depot.Body && c.Biome == depot.Biome;
                var at = here ? depot : DepotOf(c.Body, c.Biome);
                if (at == null) return L("NodeGone", Node(c.Body, c.Biome));
                var streams = at.GetResources();
                KeyValuePair<int, int> Stream(string resource)
                {
                    var s = streams.FirstOrDefault(x => x.ResourceName == resource);
                    return new KeyValuePair<int, int>(s?.Incoming ?? 0, s?.Outgoing ?? 0);
                }
                foreach (var kv in ValveRules.Short(c, Stream).OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    string title = kv.Key == Training.Core.CourseTable.Places ? L("Places") : Colonies.Units.VeinTitle(kv.Key) ?? kv.Key;
                    string holders = Holders(reg, at, here, set, kv.Key, Stream(kv.Key).Value);
                    string line = holders.Length > 0 ? L(many ? "ShortHeldSet" : "ShortHeld", title, HomesteadUnits.Format(kv.Value), holders)
                        : L(many ? "ShortSet" : "Short", title, HomesteadUnits.Format(kv.Value));
                    why.Add(here ? line : L("AtNode", Node(c.Body, c.Biome), line));
                }
            }
            // a route carries the waste of the whole set: their steps added up
            foreach (var g in set.SelectMany(m => m.Cargo).GroupBy(c => $"{c.Haul}|{c.FromBody}|{c.FromBiome}|{c.ToBody}|{c.ToBiome}|{c.Resource}"))
            {
                var cargo = g.First();
                int steps = g.Sum(c => c.Steps);
                if (cargo.Haul)
                {
                    if (Homestead.Roads.RoadHauls.Carried(cargo.FromBody, cargo.FromBiome, cargo.ToBiome, cargo.Resource) < steps)
                        why.Add(L("RouteGone", cargo.Resource, Node(cargo.ToBody, cargo.ToBiome)));
                    continue;
                }
                if (!(reg.GetRoute(cargo.FromBody, cargo.FromBiome, cargo.ToBody, cargo.ToBiome) is Route route)
                    || !route.GetResources().TryGetValue(cargo.Resource, out int has) || has < steps)
                    why.Add(L("RouteGone", cargo.Resource, Node(cargo.ToBody, cargo.ToBiome)));
            }
            string terminal = HoldsTerminal(depot, set);
            if (terminal != null) why.Add(terminal);
            string haul = HoldsHaul(depot, set);
            if (haul != null) why.Add(haul);
            return why.Count == 0 ? null : string.Join("\n", why.ToArray());
        }

        /// <summary>ТС24: the t·km a day the network would lack without the freight yards of the set, by what they really give (a yard waiting for its berm gives none); then the energy of the
        /// recharging post a base with two ways or more needs once its last yard is gone.</summary>
        static string HoldsHaul(Depot depot, IList<ModuleRecord> set)
        {
            int Given(string stream) => set.SelectMany(m => m.Given).Where(o => o.Key == stream).Sum(o => o.Value);
            var less = Homestead.Roads.Core.RoadRules.Kinds.Select(k => Given(Homestead.Roads.Core.RoadRules.StreamOf(k))).ToArray();
            if (less.All(v => v == 0) || !Homestead.Roads.RoadNets.Has(depot.Body)) return null;
            var net = Homestead.Roads.RoadNets.Of(depot.Body);
            if (net == null) return Homestead.Roads.RoadBuilds.L("NoRules");   // what goes over the roads is not known: the yard stays
            var no = net.CanDropYards(new Dictionary<string, int[]> { [depot.Biome] = less });
            if (no != null) return Homestead.Roads.RoadBuilds.L("HeldHauls", NumberFormat.Number(no.Lacks, 0, Ru), Homestead.Roads.RoadBuilds.L("Haul_" + Homestead.Roads.Core.RoadRules.IdOf(no.Kind)));
            bool yardLeft = Homestead.Roads.Core.RoadRules.Kinds.Any(k => Homestead.Roads.RoadNets.Given(depot, k) > less[(int)k]);
            if (yardLeft || !Homestead.Roads.Core.RoadNet.NeedsPost(false, Homestead.Roads.RoadPosts.WaysAt(depot.Body, depot.Biome))) return null;
            string power = Homestead.Roads.RoadPosts.Power;
            int free = Homestead.Roads.RoadPosts.FreePower(depot) + set.Sum(m => m.In.TryGetValue(power, out int v) ? v : 0) - Given(power);
            int kw = Homestead.Roads.RoadSites.Rules.PostKW;
            return free >= kw ? null : Homestead.Roads.RoadBuilds.L("HeldPost", kw, Math.Max(0, free));
        }

        static string HoldsTerminal(Depot depot, IList<ModuleRecord> set)
        {
            // a terminal waiting for its berm is not registered yet (8.5)
            var terminals = set.Where(m => m.Terminal && m.Berm != Berm.Waiting).ToList();
            if (terminals.Count == 0) return null;
            if (!PassengersScenario.IsLoaded) return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            string body = depot.Body, biome = depot.Biome;
            PassengersScenario.Totals(body, biome, out int f, out int q);
            int tickets = Tickets.All.Count(t => t.Active && t.Legs.Skip(t.Next).Any(l =>
                l.FromBody == body && l.FromBiome == biome || l.ToBody == body && l.ToBiome == biome));
            int arriving = Trips.All.Where(t => t.ToBody == body && t.ToBiome == biome).Sum(t => t.Kerbals.Count);
            int departed = TripRules.InFlightFrom(Trips.All, body, biome);
            switch (ValveRules.HoldsTerminal(f - terminals.Sum(m => m.Seats), q - terminals.Sum(m => m.InFlight), tickets, arriving, departed))
            {
                case ValveRules.TerminalHold.Flights: return L("HeldFlights", arriving + departed);
                case ValveRules.TerminalHold.Tickets: return L("HeldTickets", tickets);
                default: return null;
            }
        }

        /// <summary>Who takes <paramref name="resource"/> at the node <paramref name="at"/> — «жители 3, маршруты 12, прочее 1» — for
        /// the refusal: the share of the modules going (<paramref name="set"/>; <paramref name="here"/> — they are this node's) left
        /// out, what nobody known holds as «прочее» (a fleet's fuel, the modules that joined before the records).</summary>
        static string Holders(ScenarioPersister reg, Depot at, bool here, IList<ModuleRecord> set, string resource, int outgoing)
        {
            var parts = new List<string>();
            int known = 0;
            void Add(string key, int n)
            {
                if (n <= 0) return;
                known += n;
                parts.Add(L("By" + key, HomesteadUnits.Format(n)));
            }
            int Of(IDictionary<string, int> d) => d != null && d.TryGetValue(resource, out int v) ? v : 0;
            string body = at.Body, biome = at.Biome;
            int Taken(ModuleRecord m, bool its) => (its ? Of(m.In) : 0) + m.Flows.Where(x => x.Body == body && x.Biome == biome).Sum(x => Of(x.In));
            int Cargo(ModuleRecord m, bool haul) => m.Cargo.Where(c => c.Haul == haul && c.FromBody == body && c.FromBiome == biome && c.Resource == resource).Sum(c => c.Steps);
            try
            {
                if (resource == "Habitation" || resource == "LifeSupport")
                {
                    Add("Residents", at.Residents?.Count(r => resource == "Habitation" || !r.NoLifeSupport) ?? 0);
                    Add("Guests", Guests.At(body, biome).Count + Trips.All.Where(t => t.HeldBody == body && t.HeldBiome == biome).Sum(t => t.Kerbals.Count));
                    Add("Tickets", Tickets.HeldAt(body, biome));
                }
                Add("Settlement", at.Needs.TryGetValue(resource, out int needs) ? needs : 0);
                Add("Modules", at.Modules.Where(m => !set.Contains(m)).Sum(m => Taken(m, true)));
                Add("Routes", reg.GetRoutes().Where(x => x.OriginBody == body && x.OriginBiome == biome).Sum(x => Of(x.GetResources())) - set.Sum(m => Cargo(m, false)));
                Add("Roads", Roads.RoadHauls.GivenBy(body, biome, resource) - set.Sum(m => Cargo(m, true)));
                Add("Hoppers", reg.GetHoppers().Where(h => ReferenceEquals(h.Depot, at)).Sum(h => Of(h.Recipe?.InputIngredients)));
                if (resource == Solar.SolarSites.PowerResource) Add("Lines", PowerLines.GivenBy(body, biome));
                if (resource == Roads.RoadPosts.Power) Add("Posts", Roads.RoadPosts.HeldAt(body, biome));
                int works = ConstructionScenario.JobsOf(body, biome).Sum(j => Of(j.Booked) + (j.Build != null ? Of(j.Build.Reserved()) : 0)
                    + (j.Upkeep != null ? Of(j.Upkeep.Reserved()) : 0) + (j.Way != null ? Of(j.Way.Reserved()) : 0)
                    + (resource == Jobs.FlowResource(j) ? j.Flow : 0));
                if (YardScenario.Instance != null)
                    works += YardScenario.Instance.At(body, biome).Sum(o => Of(o.Reserved()) + Of(o.RefuelReserved()));
                Add("Works", works);
                Add("Ports", Ports.PortFills.HeldAt(body, biome, resource));
                int courses = Training.TrainingScenario.Instance?.HeldAt(body, biome, resource) ?? 0;
                if (courses > 0)
                {
                    known += courses;
                    parts.Add(L("ByCourses", HomesteadUnits.Format(courses), Training.TrainingScenario.Instance.HoldersAt(body, biome, resource)));
                }
                Add("Brigades", ConstructionScenario.AllBrigades.Where(b => b.Body == body && b.Biome == biome).Sum(b => Of(b.Booked)));
                Add("Acceptance", Acceptance.AcceptanceRun.HeldAt(body, biome, resource));
                Add("Contracts", reg.ContractSteps(body, biome, resource));
                Add("Other", outgoing - known - set.Sum(m => Taken(m, here) + Cargo(m, false) + Cargo(m, true)));
            }
            catch (Exception e)
            {
                // only the reason's detail: the refusal itself stands
                if (_said.Add("holders|" + e.Message))
                    Debug.LogError($"[Homestead] valve: who takes {resource} at {Node(body, biome)} not counted (logged once): {e}");
            }
            return string.Join(", ", parts.ToArray());
        }

        /// <summary>
        /// ОТ12, РС37: the works that would stand without the module, a line each — the ships and the modules built on the spot of
        /// the node's body that need a department only this module gives (all nodes of the body), the ships of the node's yard
        /// above the limit left. Empty — none.
        /// </summary>
        internal static List<string> Stops(Depot depot, ModuleRecord r) => Stops(depot, new[] { r });

        /// <summary>ОВ15: the works that would stand without the whole set (their outputs added up).</summary>
        internal static List<string> Stops(Depot depot, IList<ModuleRecord> set)
        {
            var lines = new List<string>();
            var reg = Routes.Fleets.Registry;
            if (reg == null || !ConstructionScenario.IsLoaded) return lines;
            var yard = YardScenario.Instance;
            var gives = DeptSet.None;
            var outs = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in set.SelectMany(m => m.Given))
            {
                gives |= DepartmentRules.OfStream(kv.Key);
                outs[kv.Key] = (outs.TryGetValue(kv.Key, out int had) ? had : 0) + kv.Value;
            }
            if (gives != DeptSet.None && DepartmentParameters.On)
            {
                bool home = DepartmentPresence.IsHome(depot.Body);
                var now = DepartmentPresence.On(depot.Body, reg);
                var after = DepartmentRules.Present(reg.GetDepots().Where(d => d.Body == depot.Body).SelectMany(d => d.GetResources()
                    .Select(s => new KeyValuePair<string, int>(s.ResourceName, s.Incoming
                        - (ReferenceEquals(d, depot) && outs.TryGetValue(s.ResourceName, out int own) ? own : 0)))).ToList());
                var jobs = new List<KeyValuePair<JobRecord, DeptSet>>();
                foreach (var j in ConstructionScenario.AllJobs.Where(j => j.Body == depot.Body))
                {
                    if (j.IsModule && j.Build != null) jobs.Add(new KeyValuePair<JobRecord, DeptSet>(j, j.Build.Needed));
                    else if (j.IsYard && yard?.Find(j.OrderId) is YardOrder o) jobs.Add(new KeyValuePair<JobRecord, DeptSet>(j, o.Needed));
                }
                var stood = new HashSet<JobRecord>(DepartmentRules.Stalled(jobs, home, now).Select(s => s.Job));
                foreach (var s in DepartmentRules.Stalled(jobs, home, after).Where(s => !stood.Contains(s.Job)))
                    lines.Add(L("StopDept", s.Job.IsModule ? s.Job.Build.Name : yard.Find(s.Job.OrderId).Name, s.Job.Node, ModuleBuilds.Names(s.Missing)));
            }
            // ДО-4: the roads of the body whose builder would be left without a freight yard of their kind in its network
            foreach (var kind in Homestead.Roads.Core.RoadRules.Kinds)
            {
                if (!outs.TryGetValue(Homestead.Roads.Core.RoadRules.StreamOf(kind), out int hauls)) continue;
                var net = Homestead.Roads.RoadNets.Of(depot.Body);
                int own = Homestead.Roads.RoadNets.Given(depot, kind);
                if (net == null || own > hauls) continue;
                foreach (var j in ConstructionScenario.AllJobs.Where(j => j.IsRoad && j.Body == depot.Body && Homestead.Roads.RoadsScenario.Piece(j.Way.PieceId)?.Kind == kind))
                {
                    var near = net.Component(j.Biome);
                    if (near.Contains(depot.Biome) && !reg.GetDepots().Any(d => d.Body == depot.Body && d.Biome != depot.Biome && near.Contains(d.Biome) && Homestead.Roads.RoadNets.Given(d, kind) > 0))
                        lines.Add(Homestead.Roads.RoadBuilds.L("StopRoad", j.Way.Title));
                }
            }
            if (yard != null && outs.TryGetValue(Shipyard.LimitResource, out int limit))
            {
                int now = Shipyard.LimitT(depot), after = Math.Max(0, now - limit);
                foreach (var j in ConstructionScenario.JobsOf(depot.Body, depot.Biome).Where(j => j.IsYard || j.IsService && j.Upkeep?.IsShop == false))
                {
                    var o = j.IsYard ? yard.Find(j.OrderId) : null;
                    if (j.IsYard && (o == null || o.Built)) continue;
                    double dry = o?.DryT ?? j.Upkeep.DryT;
                    if (!YardRules.Fits(dry, now, YardCraft.PerModuleT, out _, out _) || YardRules.Fits(dry, after, YardCraft.PerModuleT, out _, out _)) continue;
                    lines.Add(L("StopYard", o?.Name ?? j.Upkeep.Vessel, NumberFormat.Number(dry, 1, Ru), after));
                }
            }
            return lines;
        }

        // ------------------------------------------------------------------ taking it apart (ОВ14 п. 4)

        /// <summary>
        /// The module <paramref name="id"/> of the node is taken apart (checked again: the debt, the streams): its record and all it
        /// took and gave go — its recipe, its waste here, on the routes and where they bring it —, its one-per-biome mark, its solar
        /// station's record, the terminal's F and Q, its square on the plan (the slab stays, Р41). Nothing comes back. The message
        /// for the player.
        /// </summary>
        public static string Dismantle(string body, string biome, int id) => Dismantle(body, biome, new[] { id });

        /// <summary>Test (MCP): <see cref="Dismantle(string, string, IList{int})"/> of the modules «3,5».</summary>
        public static string DismantleIds(string body, string biome, string ids) =>
            Dismantle(body, biome, (ids ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => int.Parse(x.Trim(), CultureInfo.InvariantCulture)).ToList());

        /// <summary>
        /// ОВ15: the modules <paramref name="ids"/> of the node are taken apart at once — checked as one set (the debt, the streams
        /// without all of them, the routes of their waste, the terminals), then each goes as <see cref="Dismantle(string, string, int)"/>
        /// says. Nothing refuses half way: all go or none. The message for the player.
        /// </summary>
        public static string Dismantle(string body, string biome, IList<int> ids)
        {
            var depot = DepotOf(body, biome);
            var set = new List<ModuleRecord>();
            var wanted = (ids ?? new int[0]).Distinct().ToList();
            foreach (int id in wanted)
            {
                var m = depot?.Modules.FirstOrDefault(x => x.Id == id);
                if (m == null) return wanted.Count == 1 ? L("Gone") : L("GoneSome");
                set.Add(m);
            }
            if (set.Count == 0) return L("Gone");
            string names = Names(set);
            string why = Closed() ?? Holds(depot, set);
            if (why != null) return set.Count == 1 ? L("Refused", set[0].Title, why) : L("RefusedSet", names, why);
            var stops = Stops(depot, set);

            // every depot and route of the changes is there and affords the whole set (Holds): from here nothing refuses. Each record
            // goes before its streams: a failure after it leaves the node holding too much, never a module's streams taken off twice
            var reg = Routes.Fleets.Registry;
            foreach (var r in set)
            {
                depot.RemoveModule(r);
                // a failure of one module's streams must not keep the next of the set: it would hold what this one gave
                try
                {
                    TakeOff(depot, r, body, biome, reg);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] valve: {Node(body, biome)}: module #{r.Id} {r.Key} taken apart, but its streams not all taken off " +
                                   $"(the node holds too much now): {e}");
                }
                var rec = r;
                Diagnostics.CareerEvents.Fire("module_dismantled", () => Diagnostics.CareerEvents.F("node", Node(body, biome), "recipe", rec.Key,
                    "mass", rec.MassT, "debt", Debt(), "set", set.Count));
            }
            if (stops.Count > 0)
                Debug.Log($"[Homestead] valve: {Node(body, biome)}: works that stand now: {stops.Count}");
            Jobs.Poke();
            string done = set.Count == 1 ? L("Done", set[0].Title, Node(body, biome)) : L("DoneSet", Node(body, biome), names);
            return stops.Count == 0 ? done : done + "\n" + StopsText(stops);
        }

        /// <summary>7.5: a solar station taken down by the node's brigades (Construction/JobsStrip): it leaves the node with all it took and
        /// gave, as by the valve; the caller held its power.</summary>
        internal static void TakeDown(Depot depot, ModuleRecord r)
        {
            depot.RemoveModule(r);
            TakeOff(depot, r, depot.Body, depot.Biome, Routes.Fleets.Registry);
        }

        /// <summary>All the module <paramref name="r"/> took and gave (its record gone already): its streams here and where its waste
        /// goes, its waste on the routes, its one-per-biome mark, its solar station, its terminal, its square of the plan.</summary>
        static void TakeOff(Depot depot, ModuleRecord r, string body, string biome, ScenarioPersister reg)
        {
            foreach (var c in ValveRules.Changes(r, body, biome))
            {
                var at = c.Body == body && c.Biome == biome ? depot : DepotOf(c.Body, c.Biome);
                var streams = at.GetResources();
                foreach (var kv in c.Incoming) Less(streams, at, kv.Key, kv.Value, true);
                foreach (var kv in c.Outgoing) Less(streams, at, kv.Key, kv.Value, false);
            }
            foreach (var cargo in r.Cargo)
                if (cargo.Haul) Homestead.Roads.RoadHauls.DropCargo(cargo.FromBody, cargo.FromBiome, cargo.ToBiome, cargo.Resource, cargo.Steps);
                else (reg.GetRoute(cargo.FromBody, cargo.FromBiome, cargo.ToBody, cargo.ToBiome) as Route)?.DropCargo(cargo.Resource, cargo.Steps);
            if (!string.IsNullOrEmpty(r.PlaceKey))
                Step(r, "its one-per-biome mark", () => Colonies.OnePerBiomeScenario.Free(r.Key, r.PlaceKey));
            if (r.SolarPower >= 0 && !depot.RemoveSolarStation(r.Key, r.SolarPower))
                Debug.LogError($"[Homestead] valve: {Node(body, biome)} has no solar station's record {r.Key} of {r.SolarPower} kW to remove");
            if (r.Terminal && r.Berm != Berm.Waiting && !PassengersScenario.RemoveTerminal(body, biome, r.Key, r.Seats, r.InFlight))
                Debug.LogError($"[Homestead] valve: {Node(body, biome)} has no terminal {r.Key} (F {r.Seats}, Q {r.InFlight}) to remove");
            if (r.Berm == Berm.Waiting || r.Berm == Berm.Unshielded)
                Step(r, "its berm", () => Jobs.DropBermOf(body, biome, r.Id));
            if (r.CellId > 0)
                Step(r, "its square of the plan", () => ConstructionScenario.ClearCell(r.CellId));
            Debug.Log($"[Homestead] valve: {Node(body, biome)}: module #{r.Id} {r.Key} «{r.Title}» taken apart (debt {Debt():F0}): " +
                      $"gave [{Text(r.Out)}], took [{Text(r.In)}]" +
                      (r.Flows.Count + r.Cargo.Count > 0 ? $", waste flows {r.Flows.Count}, on routes {r.Cargo.Count}" : ""));
        }

        /// <summary>«A», «B» — the titles of a set, in the order given.</summary>
        internal static string Names(IEnumerable<ModuleRecord> set) =>
            string.Join(", ", set.Select(m => "«" + m.Title + "»").ToArray());

        /// <summary>ОВ15: the modules <see cref="Together"/> found to take apart with a module, and why the whole set may not go
        /// (null — it may: «Вместе»).</summary>
        internal sealed class TogetherWith
        {
            public List<ModuleRecord> With;
            public string Held;
        }

        sealed class TogetherSeen
        {
            public string Sig;
            public float At;
            public TogetherWith Result;
        }

        static readonly Dictionary<string, TogetherSeen> _together = new Dictionary<string, TogetherSeen>(StringComparer.Ordinal);
        /// <summary>How long a search is kept while the node's modules and streams stay the same (the window asks twice a second).</summary>
        const float TogetherSeconds = 2f;

        /// <summary>
        /// ОВ15: the modules of the node to take apart with <paramref name="r"/> when only modules of its node feeding on it hold it
        /// (<see cref="ValveRules.Partners"/>); with <see cref="TogetherWith.Held"/> — why even the whole set may not go (the routes
        /// of its waste, the terminals). Null — no such modules.
        /// </summary>
        internal static TogetherWith Together(Depot depot, ModuleRecord r)
        {
            var reg = Routes.Fleets.Registry;
            if (depot == null || r == null || reg == null || !ConstructionScenario.IsLoaded) return null;
            string key = Node(depot.Body, depot.Biome) + "#" + r.Id;
            var own = depot.GetResources();
            string sig = string.Join(",", depot.Modules.Select(m => m.Id.ToString(CultureInfo.InvariantCulture)).ToArray()) + "|"
                         + string.Join(",", own.Select(x => $"{x.ResourceName}:{x.Incoming}:{x.Outgoing}").ToArray());
            float now = Time.realtimeSinceStartup;
            if (_together.TryGetValue(key, out var seen) && seen.Sig == sig && now - seen.At < TogetherSeconds) return seen.Result;
            var streams = new Dictionary<string, List<IResourceStream>>(StringComparer.Ordinal) { [Node(depot.Body, depot.Biome)] = own };
            KeyValuePair<int, int> Stream(string body, string biome, string resource)
            {
                string at = Node(body, biome);
                if (!streams.TryGetValue(at, out var list))
                    streams[at] = list = DepotOf(body, biome)?.GetResources() ?? new List<IResourceStream>();
                var s = list.FirstOrDefault(x => x.ResourceName == resource);
                return new KeyValuePair<int, int>(s?.Incoming ?? 0, s?.Outgoing ?? 0);
            }
            TogetherWith result = null;
            var partners = ValveRules.Partners(r, depot.Modules, depot.Body, depot.Biome, Stream);
            if (partners != null)
            {
                var set = new List<ModuleRecord> { r };
                set.AddRange(partners);
                result = new TogetherWith { With = partners, Held = Holds(depot, set) };
            }
            _together[key] = new TogetherSeen { Sig = sig, At = now, Result = result };
            return result;
        }

        /// <summary>«Встанут работы:» and a line each, indented.</summary>
        internal static string StopsText(List<string> stops) =>
            L("StopsHead") + "\n" + string.Join("\n", stops.Select(s => "  " + s).ToArray());

        static void Step(ModuleRecord r, string what, Action act)
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] valve: module {r.Key} taken apart, but {what} failed: {e}");
            }
        }

        /// <summary>A stream loses <paramref name="steps"/> of what comes in or goes out (not below 0: KSP.log says, the save's sums
        /// differ).</summary>
        static void Less(List<IResourceStream> streams, Depot at, string resource, int steps, bool incoming)
        {
            var s = streams.FirstOrDefault(x => x.ResourceName == resource);
            int has = s == null ? 0 : incoming ? s.Incoming : s.Outgoing;
            if (has < steps)
                Debug.LogError($"[Homestead] valve: {Node(at.Body, at.Biome)}: {resource} has {(incoming ? "incoming" : "outgoing")} {has} < the module's {steps} — " +
                               "the save's sums differ");
            if (s == null) return;
            if (incoming) s.Incoming = Math.Max(0, has - steps);
            else s.Outgoing = Math.Max(0, has - steps);
        }

        static string Text(Dictionary<string, int> d) => string.Join(", ", d.Select(kv => kv.Key + " " + kv.Value).ToArray());

        // ------------------------------------------------------------------ what the window and MCP show

        /// <summary>The module's whole title, what it gives and takes a day, for the tooltip: a group a line, an item a line indented.</summary>
        internal static string Describe(ModuleRecord r)
        {
            var lines = new List<string> { r.Title };
            void Group(string key, Dictionary<string, int> d)
            {
                if (d.Count == 0) return;
                lines.Add("");
                lines.Add("<b>" + L(key) + "</b>");
                lines.AddRange(d.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => "  " + (Colonies.Units.VeinTitle(kv.Key) ?? kv.Key) + " " + HomesteadUnits.Format(kv.Value)));
            }
            Group("Gives", r.Given.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));
            Group("Takes", r.In);
            Group("Held", r.Held);
            if (lines.Count == 1) lines.Add(L("NoFlows"));
            return TextLayout.Indented(string.Join("\n", lines.ToArray()));
        }

        /// <summary>The nodes with modules the valve sees, by body and name.</summary>
        internal static List<Depot> Nodes()
        {
            var reg = Routes.Fleets.Registry;
            return reg == null ? new List<Depot>()
                : reg.GetDepots().OfType<Depot>().Where(d => d.Modules.Count > 0)
                    .OrderBy(d => d.Body, StringComparer.Ordinal).ThenBy(d => d.Biome, StringComparer.Ordinal).ToList();
        }

        /// <summary>Test (MCP): the recorded modules of the node — number, recipe, what it gives and takes, why it may not go now.</summary>
        public static string McpList(string body, string biome)
        {
            var depot = DepotOf(body, biome);
            if (depot == null) return $"no depot {Node(body, biome)}";
            var lines = new List<string> { $"{Node(body, biome)}: {depot.Modules.Count} modules, debt {Debt().ToString("F0", CultureInfo.InvariantCulture)}, {Closed() ?? "open"}" };
            foreach (var r in depot.Modules)
            {
                lines.Add($"#{r.Id} {r.Key} «{r.Title}» {r.MassT.ToString("0.###", CultureInfo.InvariantCulture)} t out [{Text(r.Out)}] in [{Text(r.In)}]" +
                          (r.PlaceKey.Length > 0 ? $" one per {r.PlaceKey}" : "") + (r.Terminal ? $" F {r.Seats} Q {r.InFlight}" : "") +
                          (r.SolarPower >= 0 ? $" solar {r.SolarPower}" : "") + (r.CellId > 0 ? $" cell {r.CellId}" : "") +
                          (r.Berm != Berm.None ? $" berm {BermRules.Key(r.Berm)} held [{Text(r.Held)}]" : ""));
                foreach (var f in r.Flows) lines.Add($"   flow {Node(f.Body, f.Biome)} out [{Text(f.Out)}] in [{Text(f.In)}]");
                foreach (var c in r.Cargo) lines.Add($"   cargo {Node(c.FromBody, c.FromBiome)} -> {Node(c.ToBody, c.ToBiome)} {c.Resource} {c.Steps}");
                string held = Holds(depot, r);
                lines.Add("   " + (held?.Replace("\n", " / ") ?? "may go"));
                var together = held == null ? null : Together(depot, r);
                if (together != null)
                    lines.Add("   together with " + string.Join(", ", together.With.Select(p => $"#{p.Id} {p.Key}").ToArray())
                              + (together.Held != null ? " — held too: " + together.Held.Replace("\n", " / ") : ""));
                lines.AddRange(Stops(depot, r).Select(s => "   stops: " + s));
            }
            return string.Join("\n", lines.ToArray());
        }
    }
}
