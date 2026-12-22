using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Waste.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>What the player picked to deploy: a place of the node's warehouse, or a slot of an inventory of the active vessel at
    /// that node — with what the tab showed there (another item there now is not deployed).</summary>
    internal sealed class DeploySource
    {
        /// <summary>A place of the warehouse (its id), or 0 — a slot or a place a work holds.</summary>
        public int PlaceId;
        /// <summary>A place a work of the queue holds (Jobs: off the warehouse while the work waits and runs), or null.</summary>
        public Place Held;
        public Part Part;
        public int Slot = -1;
        /// <summary>What the tab showed (null — not compared: MCP).</summary>
        public string PartName;
        public int Quantity;

        public bool IsPlace => PlaceId > 0 || Held != null;
        /// <summary>One key per source: the tab's batch keeps them.</summary>
        public string Key => Held != null ? "p" + Held.Id : IsPlace ? "p" + PlaceId : $"s{Part?.flightID}:{Slot}";

        public static DeploySource OfPlace(Place p) => new DeploySource { PlaceId = p.Id, PartName = p.PartName, Quantity = p.Quantity };

        public static DeploySource OfHeld(Place p) => new DeploySource { Held = p, PartName = p.PartName, Quantity = p.Quantity };

        public static DeploySource OfSlot(Part part, int slot, string partName, int quantity) =>
            new DeploySource { Part = part, Slot = slot, PartName = partName, Quantity = quantity };
    }

    /// <summary>A source as it reads now.</summary>
    internal sealed class DeployItem
    {
        public DeploySource Source;
        public ConfigNode Snapshot;
        public int Quantity;
        public JoiningModule Module;
        /// <summary>The inventory's part of a slot (null — a place): its slot is cleared.</summary>
        public ModuleInventoryPart Inventory;
    }

    /// <summary>A batch checked by <see cref="CampDeploy.Check"/>.</summary>
    internal sealed class DeployPlan
    {
        public string Body, Biome;
        public Depot Depot;
        /// <summary>The active vessel at the node, or null.</summary>
        public Vessel Vessel;
        public readonly List<DeployItem> Items = new List<DeployItem>();
        /// <summary>Each module's recipe on this body, a piece of a stack once per piece.</summary>
        public readonly List<IRecipe> Recipes = new List<IRecipe>();
        public readonly List<string> Keys = new List<string>();
        public List<CampModule> Camp = new List<CampModule>();
        public readonly List<Homestead_RecipeOption> OnePerBiome = new List<Homestead_RecipeOption>();
        public readonly List<(string key, int seats, int inFlight)> Terminals = new List<(string, int, int)>();
        /// <summary>Д5: the batch's solar stations, once per piece, with the Power each gives here (recorded at the join).</summary>
        public readonly List<(string recipe, int power)> SolarStations = new List<(string, int)>();
        /// <summary>ОВ14: the batch's modules as the node keeps them for the debt's valve, once per piece (recorded at the join).</summary>
        public readonly List<Valve.Core.ModuleRecord> Records = new List<Valve.Core.ModuleRecord>();
        public string PlaceKey;
        /// <summary>Where the waste of the batch's stations goes (Е4).</summary>
        public WastePlan Waste;
        /// <summary>The waste would go by a route and none is picked yet: the press asks which of these (the node affords them).</summary>
        public List<WastePlan> AskRoutes;
        /// <summary>A solar station of the batch, no light kept for the node yet and the vessel here: the press starts counting it
        /// (the name of the station); nothing after it is checked.</summary>
        public string LightFor;
        /// <summary>Why the batch may not deploy; null — it may (or the press asks first: <see cref="LightFor"/>, <see cref="AskRoutes"/>).</summary>
        public string Refusal;
        /// <summary>The refusal is the depot's sums: what it lacks, in the resources' steps (Р33: what a batch's module must give);
        /// null — another refusal, or none.</summary>
        public Dictionary<string, int> Missing;
        /// <summary>Checked for a brigade's work (Jobs): no camp ceiling, places only.</summary>
        public bool Brigade;
        /// <summary>What the player should know before and after: a stored module's chosen recipe gone from the game (it deploys
        /// by another, as a live part would work by it).</summary>
        public readonly List<string> Notes = new List<string>();

        /// <summary>«Жилой модуль, Модуль ЖО ×2».</summary>
        public string Titles => string.Join(", ", Items.Select(i => WarehouseActions.Named(i.Module.LongTitle, i.Quantity)).ToArray());
        /// <summary>The batch's mass, t (the modules' as the camp counts them).</summary>
        public double MassT => Items.Sum(i => i.Module.MassT * i.Quantity);
    }

    /// <summary>
    /// «Развернуть как лагерь» (ECONOMY_draft.txt 24.2 Р7, 24.10 Н7; stage 7, portion 7-1б-4): a packed module of a colony — a
    /// place of the node's warehouse, or an item in an inventory of the active vessel at the node (no unloading: no weight limit,
    /// the frame stays aboard) — joins the node's depot at once, without a brigade or a crane; several in one batch with their sums
    /// together (Н7 (1), as Р33). The same talk with the depot as «Подключить» (Homestead_ConverterModule.ConnectToDepot) — every
    /// module told by its snapshot (<see cref="JoiningModule.FromSnapshot"/>): the recipe chosen in the editor (Р36 б), its trial
    /// and tech node, its bodies, Kerbin's surface, one per biome, a solar station's light, a terminal and its pad, the waste's
    /// way (a route the player picks), the depot's sums (Depot.Negotiate); with «Стройка базы» on — modules of camp types within
    /// what is left of the base's ceiling (Р3, Р6 а). Off — any module, as «Подключить» then. No crew joins (a packed module has
    /// none). After it joined the place leaves the warehouse, the item its slot (Н7 (2)); the camp's counter grows (Р5).
    /// </summary>
    internal static class CampDeploy
    {
        /// <summary>Whether a stored part is a module of a colony «развернуть» may take (a converter with a recipe key).</summary>
        public static bool IsModule(ConfigNode part)
        {
            try
            {
                return JoiningModule.FromSnapshot(part)?.IsColonyModule == true;
            }
            catch (Exception e)
            {
                // the tab asks twice a second: said once per part; no button then (its check would fail the same way)
                if (Said.Add("module|" + part?.GetValue("name")))
                    Debug.LogError($"[Homestead] construction: whether {part?.GetValue("name")} is a module of a colony not read — " +
                                   $"it cannot be deployed: {e}");
                return false;
            }
        }

        /// <summary>What was logged once already (the tab asks twice a second).</summary>
        static readonly HashSet<string> Said = new HashSet<string>();

        /// <summary>
        /// The batch <paramref name="sources"/> at the depot <paramref name="body"/>:<paramref name="biome"/>, checked without a
        /// change anywhere (the tab asks it twice a second): <see cref="DeployPlan.Refusal"/> says why it may not deploy.
        /// <paramref name="wasteChoice"/> — the waste's way the player picked (WasteSites.Signature), else none.
        /// </summary>
        /// <paramref name="brigade"/> — for a brigade's work (Jobs): no camp ceiling, places only. A work checked again when no
        /// vessel may be at the node (its start, its end — in the background) passes what was found with the vessel when it was
        /// queued: <paramref name="placeKey"/> — the one-per-biome key, <paramref name="terminalOk"/> — the terminal's site accepted.
        public static DeployPlan Check(string body, string biome, IList<DeploySource> sources, string wasteChoice = null, bool brigade = false,
                                       string placeKey = null, bool terminalOk = false)
        {
            var plan = new DeployPlan { Body = body, Biome = biome, Brigade = brigade };
            var reg = Routes.Fleets.Registry;
            if (!ConstructionScenario.IsLoaded || reg == null)
                return Refuse(plan, Localizer.Format("#LOC_Homestead_Store_TabNotLoaded"));
            if (!reg.HasEstablishedDepot(body, biome) || !(reg.GetDepot(body, biome) is Depot depot))
                return Refuse(plan, Localizer.Format("#LOC_Homestead_Store_DeployNoDepot", $"{body}:{biome}"));
            plan.Depot = depot;
            plan.Vessel = WarehouseActions.Here(body, biome, out _);
            var seen = new HashSet<string>();
            foreach (var s in sources ?? new List<DeploySource>())
            {
                if (s == null || !seen.Add(s.Key)) continue;
                // Р34: a brigade unpacks a place of the warehouse; an item of a slot is unloaded first
                if (brigade && !s.IsPlace)
                {
                    var title = PartLoader.getPartInfoByName(s.PartName ?? "")?.title ?? s.PartName;
                    return Refuse(plan, Localizer.Format("#LOC_Homestead_Job_OnlyStore", title));
                }
                var item = Read(s, plan, out string why);
                if (item == null) return Refuse(plan, why);
                plan.Items.Add(item);
            }
            if (plan.Items.Count == 0)
                return Refuse(plan, Localizer.Format("#LOC_Homestead_Store_BatchEmpty"));

            bool homeSurface = Colonies.Places.IsHomeSurfaceDepot(body, biome);
            plan.PlaceKey = !string.IsNullOrEmpty(placeKey) ? placeKey : Colonies.DepotRewards.PlaceKey(body, biome, plan.Vessel);
            foreach (var item in plan.Items)
            {
                var m = item.Module;
                // the recipe chosen in the editor is gone from the game: it deploys by the one its part would work by, said
                // (as the live part says it when it starts, Homestead_RecipeOptionController)
                if (m.ReplacedKey != null)
                    plan.Notes.Add(Localizer.Format("#LOC_Homestead_RECIPE_GONE_MESSAGE", m.Title, m.ReplacedKey, m.Option?.DisplayName));
                // each piece of a stack asks: a second module of one per biome is a refusal
                for (int n = 0; n < item.Quantity; n++)
                {
                    var why = Homestead_ConverterModule.OptionRefusal(m.Option, body, homeSurface, plan.PlaceKey, plan.OnePerBiome, true);
                    if (why != null) return Refuse(plan, why);
                }
                // Б15: a terminal's recipe must be a terminal's; a ground node needs its pad
                if (m.TerminalPart && (m.Option == null || !m.Option.IsTerminal))
                {
                    // the tab asks twice a second: said once per part and recipe
                    if (Said.Add("terminal|" + item.Snapshot.GetValue("name") + "|" + m.Key))
                        Debug.LogError($"[Homestead] construction: {item.Snapshot.GetValue("name")}: the recipe «{m.Key ?? "none"}» is not a " +
                                       "terminal's (Economy/Passengers.cfg not applied?) — not deployed");
                    return Refuse(plan, Localizer.Format("#LOC_Homestead_PAX_TERMINAL_BROKEN", m.Title));
                }
                if (m.Option != null && m.Option.IsTerminal)
                {
                    var noTerminal = terminalOk ? null : Passengers.Terminals.Refusal(plan.Vessel, body, biome);
                    if (noTerminal != null) return Refuse(plan, noTerminal);
                    for (int n = 0; n < item.Quantity; n++)
                        plan.Terminals.Add((m.Option.RecipeKey, m.Option.TerminalSeats, m.Option.TerminalInFlight));
                }
                // Д1–Д5: a solar station gives the power of its place — no light kept and the vessel here: the press starts it (as
                // «Подключить» does); no vessel — RecipeOnBody below says the light is unknown
                if (m.Option != null && Solar.SolarSites.IsStation(m.Option.RecipeKey, out _)
                    && Solar.SolarSites.LightOf(body, biome, reg) == null)
                {
                    double? pending = Solar.SolarSites.Pending(body, biome);
                    if (pending != null)
                        return Refuse(plan, Localizer.Format("#LOC_Homestead_Store_DeployLightPending", m.Option.DisplayName,
                            Math.Round(pending.Value * 100).ToString("0", CultureInfo.InvariantCulture)));
                    if (plan.Vessel != null)
                    {
                        plan.LightFor = m.Option.DisplayName;
                        return plan;
                    }
                }
                var recipe = Homestead_ConverterModule.RecipeOnBody(m, body, out var refusal, out _, false, biome, reg);
                if (recipe == null) return Refuse(plan, refusal);
                bool station = Solar.SolarSites.StationPower(m.Option?.RecipeKey, recipe, out int stationPower);
                for (int n = 0; n < item.Quantity; n++)
                {
                    plan.Recipes.Add(recipe);
                    plan.Keys.Add(m.Key);
                    if (Valve.DebtValve.Of(m, recipe, plan.PlaceKey) is Valve.Core.ModuleRecord record)
                        plan.Records.Add(record);
                    if (station)
                        plan.SolarStations.Add((m.Option.RecipeKey, stationPower));
                }
            }

            // Р3, Р6 а: with «Стройка базы» on — modules of camp types within what is left of the ceiling (a brigade's work is
            // no camp: Р40)
            plan.Camp = CampSites.BatchOf(plan.Items.SelectMany(i => Enumerable.Repeat(i.Module, i.Quantity)));
            if (!brigade && CampSites.Binds(body, biome))
            {
                var camp = CampSites.Refusal(depot, plan.Camp, true);
                if (camp != null) return Refuse(plan, camp);
            }
            // 8.5 (РД8): the reactors' zones leave the batch its squares (a brigade's — checked with its slabs, Jobs.SlabsOf)
            if (!brigade)
            {
                var zone = BasePlan.CampRefusal(body, biome, plan.Items.SelectMany(i => Enumerable.Repeat(i.Module, Math.Max(1, i.Quantity))));
                if (zone != null) return Refuse(plan, zone);
            }

            // Е4 (20.4): the waste of the batch's stations must have somewhere to go — as at «Подключить»
            Waste.WasteSites.Sum(plan.Recipes, out var vesselIn, out var vesselOut);
            var plans = Waste.WasteSites.Plans(reg, depot, vesselIn, vesselOut, true, out var wasteRefusal);
            if (plans.Count == 0) return Refuse(plan, wasteRefusal);
            var chosen = plans[0];
            if (chosen.UsesRoutes)
            {
                chosen = plans.FirstOrDefault(p => Waste.WasteSites.Signature(p) == wasteChoice);
                if (chosen == null)
                {
                    // only the ways the node affords; none — what it lacks, with the first way by route
                    var routed = plans.Where(p => p.UsesRoutes).ToList();
                    var affordable = routed.Where(p => Missing(depot, plan.Recipes, p).Count == 0).ToList();
                    if (affordable.Count == 0)
                    {
                        var short0 = Missing(depot, plan.Recipes, routed[0]);
                        Refuse(plan, MissingText(short0));
                        plan.Missing = short0;
                        return plan;
                    }
                    plan.AskRoutes = affordable;
                    return plan;
                }
            }
            plan.Waste = chosen;
            // the depot's sums, as Depot.Negotiate would find them (Н7 (1): the batch's together)
            var missing = Missing(depot, plan.Recipes, chosen);
            if (missing.Count > 0)
            {
                Refuse(plan, MissingText(missing));
                plan.Missing = missing;
            }
            return plan;
        }

        /// <summary>
        /// Deploys the batch (the press of «Развернуть» or «Развернуть партию»): checked again (<see cref="Check"/>); a solar
        /// station's light not kept — counting starts (said); a waste route to pick — asked, the choice deploys again. Then the
        /// depot takes the recipes (Depot.Negotiate), the routes the waste, the camp's counter and one per biome are recorded,
        /// the terminals registered, and the sources go: the places off the warehouse, the items out of their slots (a slot still
        /// holding its item — a copy, said). Returns the messages for the player (none while a dialog asks).
        /// </summary>
        public static List<string> Deploy(string body, string biome, IList<DeploySource> sources, string wasteChoice = null)
        {
            var plan = Check(body, biome, sources, wasteChoice);
            if (plan.LightFor != null && plan.Refusal == null)
            {
                var wait = Solar.SolarSites.Request(plan.Vessel, body, biome, Routes.Fleets.Registry, plan.LightFor);
                // «…count started, connect when it comes» said in this button's word
                if (wait != null && wait == Loc.T("#LOC_Homestead_SOLAR_STARTED_MESSAGE", plan.LightFor))
                    wait = Localizer.Format("#LOC_Homestead_Store_DeployLightStarted", plan.LightFor);
                if (wait != null) return new List<string> { wait };
                // an orbital node counts its light at once: checked again (once — no light then is a refusal of RecipeOnBody)
                plan = Check(body, biome, sources, wasteChoice);
                if (plan.LightFor != null)
                    return new List<string> { Localizer.Format("#LOC_Homestead_SOLAR_FAILED_MESSAGE", $"{body}:{biome}") };
            }
            if (plan.Refusal != null)
                return new List<string> { Localizer.Format("#LOC_Homestead_Store_DeployNo", plan.Refusal) };
            if (plan.AskRoutes != null)
            {
                var again = sources.ToList();
                Waste.WasteSites.AskRoute(plan.AskRoutes, sig =>
                {
                    // called by the dialog's button: nothing above it would catch or say a failure
                    try
                    {
                        foreach (var line in Deploy(body, biome, again, sig))
                            Messenger.DisplayMessage(line);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] construction: deploying at {body}:{biome} after the waste route was picked failed: {e}");
                        Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                    }
                });
                return new List<string>();
            }
            return Join(plan, out _);
        }

        /// <summary>The batch's recipes with its waste's way (what the depot takes at the deploy, and a brigade's work holds in part
        /// from its start, Jobs).</summary>
        internal static List<IRecipe> AllRecipes(DeployPlan plan) =>
            plan.Recipes.Concat(plan.Waste.Origin().Select(f => (IRecipe)new Recipe(f.In, f.Out))).ToList();

        /// <summary>
        /// A batch checked without a refusal, a light to count or a route to ask (<see cref="Check"/>) joins the depot: the depot
        /// takes the recipes (Depot.Negotiate), the routes the waste, the camp's counter (not a brigade's work: Р40) and one per
        /// biome are recorded, the terminals registered, and the sources go — the places off the warehouse, the items out of their
        /// slots; a place a work holds is the work's to drop. <paramref name="joined"/> — the depot took it (false: nothing
        /// changed; the message says why). Returns the messages for the player.
        /// </summary>
        internal static List<string> Join(DeployPlan plan, out bool joined)
        {
            joined = false;
            string body = plan.Body, biome = plan.Biome;
            var recipes = AllRecipes(plan);
            var result = plan.Depot.Negotiate(recipes);
            if (result is FailedNegotiationResult failed)
                return new List<string> { Localizer.Format(plan.Brigade ? "#LOC_Homestead_Job_No" : "#LOC_Homestead_Store_DeployNo",
                    MissingText(failed.MissingResources)) };
            joined = true;

            // in the depot from here: nothing is taken back (a second press would join twice). The sources go first — a module
            // left where it was could be deployed again —, then the records, each step on its own: a failure is logged and said
            var messages = new List<string>();
            var copies = new List<string>();
            foreach (var item in plan.Items)
            {
                bool gone;
                try
                {
                    gone = Take(item, body, biome);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] construction: {item.Source.Key} deployed at {body}:{biome} could not leave where it was: {e}");
                    gone = false;
                }
                if (gone) continue;
                copies.Add(WarehouseActions.Named(item.Module.LongTitle, item.Quantity));
                // the copy left behind is refused from now on (this session; KSP.log names it)
                Copies.Add(CopyKey(item.Source, item.Snapshot.GetValue("name")));
            }
            var reg = Routes.Fleets.Registry;
            var went = new Dictionary<Way, bool>();
            Step(messages, "carrying the waste by its route (it stays in the depot)", body, biome, () =>
            {
                var carryFailed = Waste.WasteSites.Carry(reg, plan.Waste, went);
                if (carryFailed != null) messages.Add(carryFailed);
            }, "#LOC_Homestead_WASTE_CARRY_FAILED_MESSAGE");
            // ОВ14: what the debt's valve may take apart later — before the plan's squares, which the records remember
            Step(messages, "the modules' records for the debt's valve", body, biome, () => Valve.DebtValve.Record(plan.Depot, plan.Records, plan.Waste, went, plan.Brigade));
            if (!plan.Brigade)
            {
                Step(messages, "the camp's counter", body, biome, () => CampSites.Count(plan.Depot, plan.Camp));
                // Р88: a camp stands round the depot on the base's plan (a brigade's batch stands on its squares, Jobs)
                BasePlan.PlaceJoined(body, biome, plan.Items.SelectMany(i => Enumerable.Repeat(i.Module, Math.Max(1, i.Quantity))));
            }
            Step(messages, "one per biome", body, biome, () =>
            {
                foreach (var option in plan.OnePerBiome)
                    Colonies.OnePerBiomeScenario.Take(option.RecipeKey, plan.PlaceKey);
            });
            Step(messages, "the journal of the field trials", body, biome, () => Trials.FieldTrials.RecordDeployed(plan.Keys));
            // Д5 (ТЗ 6.7 б): what each solar station gave — the depot keeps only the sum
            Step(messages, "the records of the solar stations", body, biome, () => Solar.SolarSites.Record(plan.Depot, plan.SolarStations));
            // 8.5: a terminal waiting for its berm serves nobody yet — registered once it is done (BermSites.Release)
            var terminals = plan.Terminals.ToList();
            foreach (var w in plan.Records.Where(r => r.Terminal && r.Berm == Radiation.Core.Berm.Waiting))
                terminals.Remove((w.Key, w.Seats, w.InFlight));
            try
            {
                Passengers.Terminals.Register(null, body, biome, terminals);
            }
            catch (Exception e)
            {
                // in the depot, but the node's F and Q do not count them: said per terminal, as Register says a lost record
                Debug.LogError($"[Homestead] construction: the terminals deployed at {body}:{biome} not registered: {e}");
                foreach (var t in terminals)
                    messages.Add(Localizer.Format("#LOC_Homestead_PAX_TERMINAL_LOST", t.key, $"{body}:{biome}"));
            }
            Debug.Log($"[Homestead] construction: deployed at {body}:{biome} {(plan.Brigade ? "by the brigades' work" : "as a camp")}: " +
                      string.Join(", ", plan.Items.Select(i => $"{i.Source.Key} {i.Module.Key} ×{i.Quantity}").ToArray()) +
                      $" ({plan.MassT.ToString("0.###", CultureInfo.InvariantCulture)} t)");

            messages.Insert(0, Localizer.Format(plan.Brigade ? "#LOC_Homestead_Job_Done" : "#LOC_Homestead_Store_Deployed", $"{body}:{biome}",
                string.Join(", ", plan.Items.Select(From).ToArray())));
            var rules = CampSites.Rules;
            if (!plan.Brigade && CampSites.Binds(body, biome) && rules != null)
                messages.Add(Localizer.Format("#LOC_Homestead_Store_DeployedCamp", CampSites.Tonnes(plan.Depot.CampT), CampSites.Tonnes(rules.CapT)));
            string bare = plan.Brigade ? null : Radiation.BermSites.CampNote(plan.Depot, plan.Records);
            if (bare != null) messages.Add(bare);
            messages.AddRange(plan.Notes);
            messages.AddRange(Waste.WasteSites.Describe(plan.Waste));
            foreach (var c in copies)
                messages.Add(Localizer.Format("#LOC_Homestead_Store_DeployCopy", c));
            return messages;
        }

        /// <summary>A record after the batch joined: a failure is logged and said (<paramref name="failedKey"/>, else the plain
        /// «failed»), the steps after it still run.</summary>
        static void Step(List<string> messages, string what, string body, string biome, Action act,
                         string failedKey = "#LOC_Homestead_UI_ActionFailedPlain")
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] construction: {what} after deploying at {body}:{biome} failed: {e}");
                messages.Add(Localizer.Format(failedKey));
            }
        }

        /// <summary>Sources deployed but still where they were (a slot that would not empty, a place that would not go): the
        /// copy is refused for the rest of the session — another press would join the module twice.</summary>
        static readonly HashSet<string> Copies = new HashSet<string>();

        static string CopyKey(DeploySource s, string partName) => s.Key + "|" + partName;

        /// <summary>«Жилой модуль (со склада)», «Модуль ЖО (из «Рама»)».</summary>
        static string From(DeployItem i)
        {
            string what = WarehouseActions.Named(i.Module.LongTitle, i.Quantity);
            return i.Source.IsPlace ? Localizer.Format("#LOC_Homestead_Store_FromStore", what)
                : Localizer.Format("#LOC_Homestead_Store_FromSlot", what, i.Inventory?.part?.partInfo?.title ?? i.Inventory?.part?.name);
        }

        /// <summary>The source goes: the place off the warehouse, the item out of its slot. False — it is still there (a copy).</summary>
        static bool Take(DeployItem item, string body, string biome)
        {
            // a work's place is not on the warehouse: the work drops it with itself
            if (item.Source.Held != null) return true;
            if (item.Source.IsPlace)
            {
                if (ConstructionScenario.Remove(item.Source.PlaceId)) return true;
                Debug.LogError($"[Homestead] construction: place {item.Source.PlaceId} deployed at {body}:{biome} could not leave the warehouse");
                return false;
            }
            var inv = item.Inventory;
            int slot = item.Source.Slot;
            try
            {
                inv.ClearPartAtSlot(slot);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] construction: clearing slot {slot} of {inv?.part?.partInfo?.name} after deploying failed: {e}");
            }
            if (inv != null && inv.IsSlotEmpty(slot)) return true;
            Debug.LogError($"[Homestead] construction: slot {slot} of {inv?.part?.partInfo?.name} still holds {item.Snapshot.GetValue("name")} " +
                           $"deployed at {body}:{biome} — it is in the depot and in the slot now (a copy)");
            return false;
        }

        /// <summary>The source as it is now, or null with why: gone, changed, not a module of a colony, holding items.</summary>
        static DeployItem Read(DeploySource s, DeployPlan plan, out string why)
        {
            why = null;
            ConfigNode snapshot;
            int quantity;
            ModuleInventoryPart inv = null;
            if (s.Held != null)
            {
                snapshot = s.Held.Part;
                quantity = Math.Max(1, s.Held.Quantity);
                if (snapshot == null)
                {
                    why = Localizer.Format("#LOC_Homestead_Store_SlotGone");
                    return null;
                }
            }
            else if (s.IsPlace)
            {
                var p = ConstructionScenario.Find(s.PlaceId);
                if (p == null || p.Body != plan.Body || p.Biome != plan.Biome || s.PartName != null && (p.PartName != s.PartName || p.Quantity != s.Quantity))
                {
                    why = Localizer.Format("#LOC_Homestead_Store_SlotGone");
                    return null;
                }
                snapshot = p.Part;
                quantity = Math.Max(1, p.Quantity);
            }
            else
            {
                // Н7 (3): only a vessel at the node, loaded (the tab lists the active vessel's slots only)
                if (plan.Vessel == null || s.Part == null || s.Part.vessel != plan.Vessel)
                {
                    why = Localizer.Format("#LOC_Homestead_Store_NotHere");
                    return null;
                }
                inv = s.Part.Modules.GetModule<ModuleInventoryPart>();
                var sp = inv?.storedParts?.Values.FirstOrDefault(x => x != null && x.slotIndex == s.Slot);
                if (sp?.snapshot == null || s.PartName != null && (sp.partName != s.PartName || Math.Max(1, sp.quantity) != Math.Max(1, s.Quantity)))
                {
                    why = Localizer.Format("#LOC_Homestead_Store_SlotGone");
                    return null;
                }
                snapshot = new ConfigNode("PART");
                sp.snapshot.Save(snapshot);
                quantity = Math.Max(1, sp.quantity);
            }
            var m = JoiningModule.FromSnapshot(snapshot);
            string title = m?.Title ?? PartLoader.getPartInfoByName(snapshot.GetValue("name") ?? "")?.title ?? snapshot.GetValue("name");
            if (m == null || !m.IsColonyModule)
            {
                why = Localizer.Format("#LOC_Homestead_Store_DeployNotModule", title);
                return null;
            }
            if (m.Half)
            {
                why = Localizer.Format("#LOC_Homestead_Half_NotWhole", title);
                return null;
            }
            if (Copies.Contains(CopyKey(s, snapshot.GetValue("name"))))
            {
                why = Localizer.Format("#LOC_Homestead_Store_DeployIsCopy", title);
                return null;
            }
            // its own inventory would go into the depot with it: emptied first
            if (HoldsItems(snapshot))
            {
                why = Localizer.Format("#LOC_Homestead_Store_DeployFull", title);
                return null;
            }
            return new DeployItem { Source = s, Snapshot = snapshot, Quantity = quantity, Module = m, Inventory = inv };
        }

        static bool HoldsItems(ConfigNode part)
        {
            foreach (var m in part.GetNodes("MODULE"))
                if (m.GetValue("name") == "ModuleInventoryPart" && (m.GetNode("STOREDPARTS")?.GetNodes("STOREDPART").Length ?? 0) > 0)
                    return true;
            return false;
        }

        static Dictionary<string, int> Missing(IDepot depot, List<IRecipe> recipes, WastePlan waste) =>
            Waste.WasteSites.Missing(depot, recipes.Concat(waste.Origin().Select(f => (IRecipe)new Recipe(f.In, f.Out))));

        /// <summary>«не сходится: в депо не хватает Power 12, Food 3» (the resources' steps, as «Подключить» says them).</summary>
        internal static string MissingText(IEnumerable<KeyValuePair<string, int>> missing) =>
            Localizer.Format("#LOC_Homestead_Store_DeployMissing", string.Join(", ", missing.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => (Colonies.Units.VeinTitle(kv.Key) ?? kv.Key) + " " + HomesteadUnits.Format(kv.Value)).ToArray()));

        static DeployPlan Refuse(DeployPlan plan, string why)
        {
            plan.Refusal = why ?? Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            plan.LightFor = null;
            plan.AskRoutes = null;
            return plan;
        }

        // ---------------------------------------------------------------- MCP

        /// <summary>«p12,s5:0» — place 12, slot 0 of the active vessel's part 5.</summary>
        static List<DeploySource> Parse(string sources)
        {
            var list = new List<DeploySource>();
            var v = FlightGlobals.ActiveVessel;
            foreach (var raw in (sources ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw.StartsWith("p") && int.TryParse(raw.Substring(1), out int id))
                    list.Add(new DeploySource { PlaceId = id });
                else if (raw.StartsWith("s") && raw.IndexOf(':') > 1
                         && int.TryParse(raw.Substring(1, raw.IndexOf(':') - 1), out int pi)
                         && int.TryParse(raw.Substring(raw.IndexOf(':') + 1), out int slot)
                         && v != null && pi >= 0 && pi < v.parts.Count)
                    list.Add(new DeploySource { Part = v.parts[pi], Slot = slot });
                else
                    throw new ArgumentException($"source «{raw}»: p<place id> or s<part index>:<slot>");
            }
            return list;
        }

        /// <summary>Test (MCP): the check of a batch at body:biome — its refusal, or what the press would do.</summary>
        public static string McpCheck(string body, string biome, string sources)
        {
            var plan = Check(body, biome, Parse(sources));
            return string.Concat(plan.Notes.Select(n => "note: " + n + "\n").ToArray()) + (plan.Refusal != null ? "refused: " + plan.Refusal
                : plan.LightFor != null ? "light to count: " + plan.LightFor
                : plan.AskRoutes != null ? $"asks a waste route ({plan.AskRoutes.Count})"
                : $"ok: {plan.Titles}, {plan.MassT.ToString("0.###", CultureInfo.InvariantCulture)} t, recipes {plan.Recipes.Count}");
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): deploys a batch at body:biome; <paramref name="wasteChoice"/> — a waste plan's
        /// signature, or empty. Returns the messages.</summary>
        public static string McpDeploy(string body, string biome, string sources, string wasteChoice)
        {
            var lines = Deploy(body, biome, Parse(sources), string.IsNullOrEmpty(wasteChoice) ? null : wasteChoice);
            return lines.Count == 0 ? "(a dialog asks)" : string.Join("\n", lines.ToArray());
        }
    }
}
