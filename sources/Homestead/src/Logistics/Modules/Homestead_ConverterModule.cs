using KSP.Localization;
using System.Collections.Generic;
using System.Linq;

namespace Homestead
{
    public class Homestead_ConverterModule : Homestead_AbstractPartModule
    {
        /// <summary>И13: doses of Aevumin a day the module takes besides its recipe, while Aevumin is on (life support; written by
        /// tools/gen_economy.py into Economy/Recipes.cfg); 0 — none. Read by RecipeOnBody (Homestead.Aevumin.AevuminRules).</summary>
        [KSPField]
        public int AevuminDoses;

        /// <summary>The doses in the part's info: written while parts load, before any game — so with their condition.</summary>
        protected override string ExtraInputInfo =>
            AevuminDoses > 0 ? Localizer.Format("#LOC_Homestead_Aevumin_PartInfo", AevuminDoses) : null;

        protected static string CONNECT_TO_DEPOT_GUI_NAME = "#LOC_Homestead_CONNECT_TO_DEPOT_GUI_NAME"; // "Connect to depot.";
        protected static string CREW_NOT_ELIGIBLE_MESSAGE = "#LOC_Homestead_CREW_NOT_ELIGIBLE_MESSAGE"; // "Kerbals need some experience before they can work in a colony.";

        /// <summary>
        /// Checks for issues that would prevent connecting to a depot.
        /// </summary>
        /// <returns>A message if there was an error, otherwise empty string.</returns>
        protected string CanConnectToDepot() => CanConnectToDepot(false);

        /// <param name="idleHopperRides">М3 (todo/econ-small-batch.md, решение игрока 2026-12-16): a route's ship may carry a hopper —
        /// refuelling on the way from the colony's stream (rule 8.1); only a hopper connected now stops it («disconnect it first»:
        /// the ship leaves the game for its fleet at scoring, the hopper would keep holding the depot's stream). The other modules
        /// join the depot themselves — any hopper aboard stops them, as before.</param>
        protected string CanConnectToDepot(bool idleHopperRides) => PlaceRefusal(vessel, _registry, idleHopperRides);

        /// <summary>The same for any vessel: a real ship taken into a node asks it too (Homestead.Acceptance, todo/accept-tz.md).</summary>
        internal static string PlaceRefusal(Vessel vessel, IDepotRegistry registry, bool idleHopperRides = false)
        {
            var body = vessel.mainBody.name;
            var biome = GetVesselBiome(vessel);

            if (biome == string.Empty)
            {
                return Messenger.INVALID_SITUATION_MESSAGE;
            }
            if (biome.StartsWith("Orbit") && biome != "Orbit")
            {
                return Messenger.INVALID_ORBIT_SITUATION_MESSAGE + Messenger.OrbitRefusal(vessel, biome);
            }
            if (!registry.HasEstablishedDepot(body, biome))
            {
                return Messenger.MISSING_DEPOT_MESSAGE;
            }
            var otherDepotModules = vessel.FindPartModulesImplementing<Homestead_DepotModule>()
                .Where(p => !(p is Homestead_SurveyModule));
            if (otherDepotModules.Any())
            {
                return Messenger.INVALID_DEPOT_PART_ATTACHMENT_MESSAGE;
            }
            var otherHopperModules = vessel.FindPartModulesImplementing<Homestead_HopperModule>();
            if (idleHopperRides)
            {
                if (otherHopperModules.Any(h => h.IsConnectedToDepot))
                    return Localizer.Format("#LOC_Homestead_ROUTE_HOPPER_CONNECTED");
            }
            else if (otherHopperModules.Any())
            {
                return Messenger.INVALID_HOPPER_PART_ATTACHMENT_MESSAGE;
            }
            return string.Empty;
        }

        /// <summary>
        /// todo/survey-timed-tz.md п. 8.8: where the vessel leaves the game (its modules join the depot — Poof; a route's ship goes to
        /// its fleet) its drives go with it, and an untransmitted survey file with them (before п. 8 the survey's science came at
        /// its end). Refused, not asked (решено разработчиком: the connection already asks about the recipe and the waste) —
        /// transmit it first. Null — none aboard.
        /// </summary>
        protected string SurveyFileRefusal() => SurveyFileRefusal(vessel);

        internal static string SurveyFileRefusal(Vessel vessel)
        {
            var files = Homestead.Surveys.SurveyScience.FilesOnBoard(vessel);
            return files.Count == 0 ? null
                : KSP.Localization.Localizer.Format("#LOC_Homestead_Survey_FileAboard", string.Join(", ", files.Distinct().ToArray()));
        }

        /// <summary>
        /// Why the chosen recipe <paramref name="option"/> may not join the depot of <paramref name="body"/> (<paramref name="place"/>
        /// — its «body|real biome», DepotRewards.PlaceKey), or null; null option — nothing to ask (a part with one recipe: RecipeOnBody
        /// asks its trial). In this order: its tech node or field trial closed; a recipe of other bodies (Bodies: the air of Y-16 а,
        /// He-3 from regolith of ВЭ2 — the editor offers every one: it has no body); Е2: not on Kerbin's surface
        /// (<paramref name="homeSurface"/>; R5B-1), one per real biome (r4-Q2 A) — taken already, or a second one in this batch
        /// (<paramref name="onePerBiome"/> collects the batch's, the caller records them once the batch joined). «Подключить» and
        /// «развернуть как лагерь» (Construction/CampDeploy) ask it alike; <paramref name="stored"/> — the latter, its words
        /// («в партии», «разверните»).
        /// </summary>
        internal static string OptionRefusal(Homestead_RecipeOption option, string body, bool homeSurface, string place,
                                             List<Homestead_RecipeOption> onePerBiome, bool stored = false)
        {
            if (option == null)
                return null;
            var closed = option.ClosedMessage;
            if (closed != null)
                return closed;
            if (!option.WorksOn(body))
                return Localizer.Format("#LOC_Homestead_RECIPE_WRONG_BODY_MESSAGE", option.DisplayName, option.BodiesTitle);
            if (option.NotOnKerbinSurface && homeSurface)
                return Localizer.Format(stored ? "#LOC_Homestead_Store_DeployNotHomeSurface" : "#LOC_Homestead_RECIPE_NOT_HOME_SURFACE_MESSAGE",
                                        option.DisplayName);
            if (option.OnePerBiome)
            {
                var taken = Colonies.OnePerBiomeScenario.IsTaken(option.RecipeKey, place);
                var why = taken == null ? "#LOC_Homestead_RECIPE_ONE_PER_BIOME_UNKNOWN_MESSAGE"
                    : taken == true ? "#LOC_Homestead_RECIPE_ONE_PER_BIOME_MESSAGE"
                    : onePerBiome.Exists(o => o.RecipeKey == option.RecipeKey)
                        ? (stored ? "#LOC_Homestead_Store_DeployOnePerBiomeTwo" : "#LOC_Homestead_RECIPE_ONE_PER_BIOME_TWO_MESSAGE")
                    : null;
                if (why != null)
                    return Localizer.Format(why, option.DisplayName);
                onePerBiome.Add(option);
            }
            return null;
        }

        static readonly HashSet<string> _warnedNoOutput = new HashSet<string>();   // RecipeKey|body, logged once

        /// <summary>
        /// The recipe <paramref name="module"/> brings to a depot on <paramref name="body"/> (internal name): its own, or — chem
        /// 4.1, ВЭ2 (в): He-3 from regolith — a copy with the outputs × the body's factor (Homestead_RecipeOption.OutputFactors;
        /// <paramref name="factor"/>, else 1; rounded down, an output below one step left out — OutputFactors.Scale). The part's
        /// own recipe stays as it is, so a second try does not scale it twice.
        /// Null — the recipe does not work there, <paramref name="refusal"/> says why for the player: its field trial not passed
        /// (todo/trials-tz.md Т4; the option's key or the part's own, Т2); another body of a recipe with Bodies; or settings
        /// errors (logged): no factor for the body, the output of its vein (or every output) below one
        /// step there (OutputFactors.LostMainOutput), the part's recipe unreadable. ConnectToDepot joins
        /// with it; the VAB planner shows it (ColonyUI.PlannerTab); «развернуть как лагерь» asks it of a stored part
        /// (Construction/CampDeploy) — so all give the same numbers.
        /// A solar station (этап 5, Д1–Д5) gives the power of its place: the light kept for the depot <paramref name="biome"/> (its
        /// base's or its own, Solar/SolarSites) — a copy with Power = the station's kW there, rounded down; no light kept yet, or
        /// no light there — null with why (ConnectToDepot asks SolarSites.Request first).
        /// </summary>
        internal static IRecipe RecipeOnBody(IRecipeProvider module, string body, out string refusal, out double factor,
                                             bool homeSurface = false, string biome = null, IDepotRegistry registry = null) =>
            RecipeOnBody(JoiningModule.Of(module), body, out refusal, out factor, homeSurface, biome, registry);

        /// <summary>The same for a module told by its parts (<see cref="JoiningModule"/>): a live part's, or a part stored as a
        /// snapshot (Construction/CampDeploy: «развернуть как лагерь», Р7).</summary>
        internal static IRecipe RecipeOnBody(JoiningModule module, string body, out string refusal, out double factor,
                                             bool homeSurface = false, string biome = null, IDepotRegistry registry = null)
        {
            refusal = null;
            factor = 1;
            if (module.Half)
            {
                // 7.5: a half of a solar station taken down joins no depot and gives nothing (Construction/Halves)
                refusal = Localizer.Format("#LOC_Homestead_Half_NotWhole", module.Title);
                return null;
            }
            var recipe = module.Recipe;
            var option = module.Option;
            if (recipe == null)
            {
                // the part's InputResources / OutputResources did not parse (ParseRecipe logged it)
                refusal = Localizer.Format("#LOC_Homestead_RECIPE_BROKEN_MESSAGE", module.Title);
                return null;
            }
            // Y-4: the yard's module only at an orbital node with an anchor (D-7: of any body; Kerbin's only while the departments
            // are switched off) — here, so
            // every door asks it: the button of any module of the vessel, the brigades' work «модуль», the VAB planner
            refusal = Homestead.Yard.Shipyard.DeployRefusal(recipe, body, biome, registry)
                // ДО-6: a freight yard where it could never haul, or with the roads switched off
                ?? Homestead.Roads.RoadSites.YardRefusal(recipe, body, biome)
                // ШК-0: an academy on Kerbin or its orbits, or with the training at bases switched off
                ?? Homestead.Training.AcademyRules.DeployRefusal(recipe, body);
            if (refusal != null)
                return null;
            // Т4 б (todo/trials-tz.md): a recipe closed by a field trial — the chosen option's key, or the part's own (Т2)
            var key = module.Key;
            if (!Trials.FieldTrials.IsRecipeOpen(key))
            {
                // the recipe's name (Localization/Economy, generated for every written recipe), else the part's
                var name = option != null ? option.DisplayName
                    : Localizer.TryGetStringByTag("#LOC_Homestead_RECIPE_" + key, out var recipeName) ? recipeName
                    : module.Title ?? key;
                // «закрыт, пока не пройдено полевое испытание …» or a reactor's «нет лицензии: …» (Т6)
                refusal = Trials.FieldTrials.ClosedMessage(key, name);
                return null;
            }
            if (option == null)
                return Homestead.Aevumin.AevuminRules.LifeSupport(recipe, module.AevuminDoses, out refusal);
            // another body; Е4: a repository — not at an orbital depot (20.2); КТР-2: protein crystals — only there
            refusal = option.SpotRefusal(body, biome);
            if (refusal != null)
                return null;
            // Е2, Д6: a depot on Kerbin's surface takes only the solar and the aneutronic power recipes (ConnectToDepot refuses
            // them on its own before; the planner asks with homeSurface)
            if (homeSurface && option.NotOnKerbinSurface)
            {
                refusal = Localizer.Format("#LOC_Homestead_RECIPE_NOT_HOME_SURFACE_MESSAGE", option.DisplayName);
                return null;
            }
            // Е4: a repository at the intake the player set, its packaging in the same share (20.2)
            if (!string.IsNullOrEmpty(option.IntakeScaled))
                return Waste.WasteSites.Scaled(recipe, option.IntakeScaledList, module.IntakeShare);
            if (Solar.SolarSites.IsStation(option.RecipeKey, out bool tracking))
                return Solar.SolarSites.StationRecipe(recipe, tracking, option.DisplayName, body, biome, registry, out refusal, out factor);
            if (!option.HasOutputFactors)
                return recipe;
            if (!option.TryOutputFactor(body, out factor))
            {
                refusal = Localizer.Format("#LOC_Homestead_RECIPE_NO_FACTOR_MESSAGE", option.DisplayName, body);
                return null;
            }
            var outputs = Colonies.Core.OutputFactors.Scale(recipe.OutputIngredients, factor);
            var lost = Colonies.Core.OutputFactors.LostMainOutput(recipe.InputIngredients.Keys, recipe.OutputIngredients, outputs);
            if (lost != null)
            {
                // He-3 (or every output) below one step on this body: a module for by-products only — the generator refuses
                // such factors, so only a hand-edited config gets here (logged once: the VAB planner asks again and again)
                if (_warnedNoOutput.Add(option.RecipeKey + "|" + body))
                    UnityEngine.Debug.LogError($"[Homestead] recipe {option.RecipeKey}: on {body} × {factor} {lost} is below one " +
                                               "step — the recipe joins no depot there");
                refusal = Localizer.Format("#LOC_Homestead_RECIPE_NO_OUTPUT_MESSAGE", option.DisplayName, lost, body);
                return null;
            }
            return new Recipe(new Dictionary<string, int>(recipe.InputIngredients), outputs);
        }

        protected override void ConnectToDepot()
        {
            // Е4: the route the player picked in the dialog — for this call only (a refusal before the waste would keep it, and a
            // later «Connect» would make the route permanent without asking)
            var wasteChoice = _wasteChoice;
            _wasteChoice = null;
            // Check for issues that would prevent deployment
            var deployCheckResult = CanConnectToDepot();
            if (string.IsNullOrEmpty(deployCheckResult))
                deployCheckResult = SurveyFileRefusal();
            if (!string.IsNullOrEmpty(deployCheckResult))
            {
                DisplayMessage(deployCheckResult);
                return;
            }
            // Р6 в, Н3: a part of the construction aboard would vanish with the vessel — always (the inventories go through the
            // warehouse just below, Р6 г)
            var equipment = Construction.CampSites.WouldVanish(vessel);
            if (equipment != null)
            {
                DisplayMessage(equipment);
                return;
            }
            // Р6 г, Н6: the inventories aboard go to the node's warehouse before Poof — a place it would not take (weight,
            // science, a decaying resource, the pad's lock) refuses the vessel, always
            var unload = Construction.Unloading.Plan(vessel, GetVesselBiome());
            if (unload.Refusal != null)
            {
                DisplayMessage(unload.Refusal);
                return;
            }

            // A recipe whose tech node is not researched (Homestead_RecipeOption.TechRequired) or whose field trial is not passed
            // (todo/trials-tz.md Т4) does not join a depot — the editor only offers open ones, but a craft saved earlier, or a
            // part whose recipes are all closed, may carry one. A part with one recipe is asked in RecipeOnBody below.
            var place = Colonies.DepotRewards.PlaceKey(vessel, GetVesselBiome());
            var onePerBiome = new List<Homestead_RecipeOption>();
            bool homeSurface = Colonies.Places.IsHomeSurface(vessel);
            foreach (var changer in vessel.FindPartModulesImplementing<Homestead_RecipeOptionController>())
            {
                var why = changer.half ? Localizer.Format("#LOC_Homestead_Half_NotWhole", changer.part.partInfo?.title)
                    : OptionRefusal(changer.SelectedOption, vessel.mainBody.name, homeSurface, place, onePerBiome);
                if (why != null)
                {
                    DisplayMessage(why);
                    return;
                }
            }

            // Д1–Д5: a solar station gives the power of its place — no light kept for this depot yet: start it and wait
            var depotBiome = GetVesselBiome();
            foreach (var changer in vessel.FindPartModulesImplementing<Homestead_RecipeOptionController>())
            {
                var option = changer.SelectedOption;
                if (option == null || !Solar.SolarSites.IsStation(option.RecipeKey, out _)
                    || Solar.SolarSites.LightOf(vessel.mainBody.name, depotBiome, _registry) != null)
                    continue;
                var wait = Solar.SolarSites.Request(vessel, vessel.mainBody.name, depotBiome, _registry, option.DisplayName);
                if (wait != null)
                {
                    DisplayMessage(wait);
                    return;
                }
            }

            // Get recipes from all attached Homestead PartModules — as they work on this body (RecipeOnBody)
            var recipes = new List<IRecipe>();
            var deployedKeys = new List<string>();
            var solarStations = new List<(string recipe, int power)>();   // Д5: recorded in the depot once it took them
            var records = new List<Valve.Core.ModuleRecord>();   // ОВ14: for the debt's valve, recorded in the depot once it took them
            foreach (var p in vessel.FindPartModulesImplementing<Homestead_AbstractPartModule>().Where(p => !(p is Homestead_SurveyModule)))
            {
                var recipe = RecipeOnBody(p, vessel.mainBody.name, out var refusal, out var factor, false, depotBiome, _registry);
                if (recipe == null)
                {
                    DisplayMessage(refusal);
                    return;
                }
                string deployedKey = p.part.FindModuleImplementing<Homestead_RecipeOptionController>()?.SelectedOption?.RecipeKey ?? p.RecipeKey;
                deployedKeys.Add(deployedKey);
                if (Solar.SolarSites.StationPower(deployedKey, recipe, out int stationPower))
                    solarStations.Add((deployedKey, stationPower));
                if (Valve.DebtValve.Of(JoiningModule.Of(p), recipe, place) is Valve.Core.ModuleRecord record)
                    records.Add(record);
                if (!ReferenceEquals(recipe, p.HomesteadRecipe))
                    UnityEngine.Debug.Log($"[Homestead] {p.part.partInfo?.name} on {vessel.mainBody.name}: outputs × {factor} — " +
                                          string.Join(", ", recipe.OutputIngredients.Select(o => o.Key + " " + o.Value).ToArray()));
                recipes.Add(recipe);
            }

            // Add crew recipe
            var crewModule = vessel.vesselModules
                .Where(m => m is Homestead_CrewModule)
                .FirstOrDefault() as Homestead_CrewModule;
            if (crewModule == null)
            {
                DisplayMessage("BUG: Could not find crew module.");
                return;
            }
            else if (!crewModule.IsCrewEligible())
            {
                DisplayMessage(CREW_NOT_ELIGIBLE_MESSAGE);
                return;
            }

            var crewRecipe = crewModule.GetCrewRecipe();
            recipes.Add(crewRecipe);

            // Ф-18: the node keeps the names of who settled (ФН50) — taken before anything changes; a kerbal that cannot be kept
            // is not settled (Poof would erase them for good).
            var residents = Colonies.Residents.Capture(vessel, out string captureError);
            if (residents == null)
            {
                DisplayMessage(captureError);
                return;
            }
            // ФН54: the service term left; В3, В4: their wages are a lasting obligation of the colonies
            var wages = Colonies.Unsettling.TermRefusal(residents) ?? Finance.FinanceScenario.SettleRefusal(residents);
            if (wages != null)
            {
                DisplayMessage(wages);
                return;
            }

            // Negotiate recipes with the depot
            var body = vessel.mainBody.name;
            var biome = GetVesselBiome();

            // Б15: a pad kit aboard would vanish with the vessel (it is laid by its own button)
            var padKit = Passengers.Homestead_PadKitModule.Aboard(vessel);
            if (padKit != null)
            {
                DisplayMessage(padKit);
                return;
            }
            // Б15: a passenger terminal among the modules — a ground node needs its pad (or Kerbin's stock pad / runway); F and Q
            // are taken now, the vessel is gone after Poof
            var terminals = Passengers.Terminals.OnVessel(vessel, out var brokenTerminal);
            if (brokenTerminal != null)
            {
                DisplayMessage(brokenTerminal);
                return;
            }
            if (terminals.Count > 0)
            {
                var noTerminal = Passengers.Terminals.Refusal(vessel, body, biome);
                if (noTerminal != null)
                {
                    DisplayMessage(noTerminal);
                    return;
                }
            }
            var terminalRecords = terminals.Select(o => (o.RecipeKey, o.TerminalSeats, o.TerminalInFlight)).ToList();

            var depot = _registry.GetDepot(body, biome);

            // Р3, Р6 а (stage 7): with «Стройка базы» on, only a camp deploys at once — modules of camp types within what is left of
            // the base's ceiling; anything else a brigade sets up from the warehouse
            var campBatch = Construction.CampSites.Batch(
                vessel.FindPartModulesImplementing<Homestead_AbstractPartModule>().Where(p => !(p is Homestead_SurveyModule)));
            if (Construction.CampSites.Binds(body, biome))
            {
                var campRefusal = Construction.CampSites.Refusal(depot as Depot, campBatch);
                if (campRefusal != null)
                {
                    DisplayMessage(campRefusal);
                    return;
                }
            }

            // 8.5 (РД8): the reactors' zones leave its modules their squares round the depot
            var joining = vessel.FindPartModulesImplementing<Homestead_AbstractPartModule>().Where(p => !(p is Homestead_SurveyModule))
                .Select(p => JoiningModule.Of(p)).Where(m => m.IsColonyModule).ToList();
            var zoneRefusal = Construction.BasePlan.CampRefusal(body, biome, joining, vessel.id);
            if (zoneRefusal != null)
            {
                DisplayMessage(zoneRefusal);
                return;
            }

            // Е4 (ECONOMY_draft.txt 20.4): the waste of the vessel's stations must have somewhere to go — into the node's
            // reprocessing or repository by itself; else by a route to a node that takes it (the player confirms that the route
            // becomes permanent, or picks one of several); else the vessel does not join
            Waste.WasteSites.Sum(recipes, out var vesselIn, out var vesselOut);
            var wastePlans = Waste.WasteSites.Plans(_registry, depot, vesselIn, vesselOut, true, out var wasteRefusal);
            if (wastePlans.Count == 0)
            {
                DisplayMessage(wasteRefusal);
                return;
            }
            var wastePlan = wastePlans[0];
            if (wastePlan.UsesRoutes)
            {
                // the player's choice of the dialog below (the plans are counted anew: the same one, if it still fits)
                wastePlan = wastePlans.FirstOrDefault(p => Waste.WasteSites.Signature(p) == wasteChoice);
                if (wastePlan == null)
                {
                    // only the ways the node can afford (a reprocessing here gives fuel back: its plan may need less uranium);
                    // none — what the node lacks is said, no question about a route for a vessel that cannot join anyway
                    var routed = wastePlans.Where(p => p.UsesRoutes).ToList();
                    var affordable = routed.Where(p => Waste.WasteSites.Missing(depot, recipes.Concat(
                        p.Origin().Select(f => (IRecipe)new Recipe(f.In, f.Out)))).Count == 0).ToList();
                    if (affordable.Count == 0)
                    {
                        ShowMissing(Waste.WasteSites.Missing(depot, recipes.Concat(
                            routed[0].Origin().Select(f => (IRecipe)new Recipe(f.In, f.Out)))));
                        return;
                    }
                    Waste.WasteSites.AskRoute(affordable, sig =>
                    {
                        if (this == null || vessel == null || part == null || !vessel.loaded)
                        {
                            UnityEngine.Debug.LogWarning("[Homestead] waste: the route was picked, but the vessel is gone or unloaded — nothing joined");
                            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_WASTE_VESSEL_GONE_MESSAGE"));
                            return;
                        }
                        _wasteChoice = sig;
                        ConnectToDepot();
                    });
                    return;
                }
            }
            foreach (var flow in wastePlan.Origin())
                recipes.Add(new Recipe(flow.In, flow.Out));

            // what the node lacks is said before the question, not after its «yes»
            var lacking = Waste.WasteSites.Missing(depot, recipes);
            if (lacking.Count > 0)
            {
                ShowMissing(lacking);
                return;
            }
            // А8: the crew is the settlement's growth — its needs with them
            var growth = Colonies.Settlements.GrowthRefusal(depot as Depot, residents.Count, recipes, Colonies.Settlements.HousingOf(records));
            if (growth != null)
            {
                DisplayMessage(growth);
                return;
            }
            if (AskVanish(() =>
                {
                    _wasteChoice = wasteChoice;
                    ConnectToDepot();
                })) return;
            var result = depot.Negotiate(recipes);

            if (result is FailedNegotiationResult)
            {
                ShowMissing((result as FailedNegotiationResult).MissingResources);
                return;
            }
            // Д5 (ТЗ 6.7 б): the solar stations and what each gave — the depot keeps only the sum; a failure is logged, the vessel
            // joins anyway (its recipes are in the depot already)
            try
            {
                Solar.SolarSites.Record(depot as Depot, solarStations);
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogError($"[Homestead] solar: the records of the stations of {vessel.vesselName} at {body}:{biome} not written " +
                                           $"(they joined all the same): {e}");
            }
            // the waste the routes take (its depot holds it now); a failure here is a bug — said, the vessel joins anyway (its
            // recipes are in the depot already: stopping here would leave the vessel to join a second time)
            var went = new Dictionary<Waste.Core.Way, bool>();
            try
            {
                var carryFailed = Waste.WasteSites.Carry(_registry, wastePlan, went);
                if (carryFailed != null)
                    DisplayMessage(carryFailed);
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogError($"[Homestead] waste: carrying the waste of {vessel.vesselName} by its route failed — the waste stays in " +
                               $"{body}:{biome}: {e}");
                DisplayMessage(Localizer.Format("#LOC_Homestead_WASTE_CARRY_FAILED_MESSAGE"));
            }

            // ОВ14: what the debt's valve may take apart later; a failure is logged, the vessel joins anyway — before the plan's
            // squares (PlaceJoined), which the records remember
            try
            {
                Valve.DebtValve.Record(depot as Depot, records, wastePlan, went, false);
                string bare = Radiation.BermSites.CampNote(depot as Depot, records);
                if (bare != null) DisplayMessage(bare);
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogError($"[Homestead] valve: the modules of {vessel.vesselName} at {body}:{biome} not recorded (they joined all the same; " +
                                           $"the debt's valve will not see them): {e}");
                DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }

            // The reputation is +1 per name outside Kerbin (А6, ФН52, КРБ-7), no longer a reward per crew point. Whoever Poof took
            // becomes a resident even if Poof fails half way (Residents.Settle checks the roster).
            var homeWorld = vessel.mainBody.isHomeWorld;
            // Р5: the camp's counter grows by the batch's camp modules (the switch on or off) — they are in the depot for good
            Construction.CampSites.Count(depot as Depot, campBatch);
            // Р88: the modules that joined stand round the depot on the base's plan (7-2б; logged inside, never throws)
            Construction.BasePlan.PlaceJoined(body, biome, joining, vessel.id);
            // Е2: recorded before the vessel goes — the module is in the depot for good from here
            foreach (var option in onePerBiome)
                Colonies.OnePerBiomeScenario.Take(option.RecipeKey, place);
            // Т8: the journal of deployed recipes (seeding of the field trials), kept with the trials off too
            Trials.FieldTrials.RecordDeployed(deployedKeys);
            // Р6 г: the inventories to the warehouse, the last thing before the vessel goes
            var stored = Construction.Unloading.Commit(unload);
            try
            {
                Poof.GoPoof(vessel);
            }
            finally
            {
                // the terminals first: each record on its own, a failure of the residents' must not lose them
                try
                {
                    Passengers.Terminals.Register(vessel, body, biome, terminalRecords);
                }
                finally
                {
                    Colonies.Residents.Settle(depot, residents, homeWorld);
                }
            }

            AnchorOnConnect(vessel);   // Б16: an old save's orbital node takes its band from the first connection
            DisplayMessage(string.Format(Messenger.SUCCESSFUL_DEPLOYMENT_MESSAGE, body));
            if (stored != null)
                DisplayMessage(stored);
            foreach (var line in Waste.WasteSites.Describe(wastePlan))
                DisplayMessage(line);
        }

        /// <summary>Е4: the plan the player picked in the dialog of a waste route (WasteSites.Signature), for the next
        /// ConnectToDepot only.</summary>
        string _wasteChoice;

        void ShowMissing(IEnumerable<KeyValuePair<string, int>> missing)
        {
            foreach (var missingResource in missing)
            {
                DisplayMessage(string.Format(
                    Messenger.MISSING_RESOURCE_MESSAGE,
                    HomesteadUnits.Format(missingResource.Value),
                    Colonies.Units.VeinTitle(missingResource.Key) ?? missingResource.Key));
            }
        }

        protected override void GetLocalizedTextValues()
        {
            base.GetLocalizedTextValues();

            if (Localizer.TryGetStringByTag(
                "#LOC_Homestead_CREW_NOT_ELIGIBLE_MESSAGE",
                out string crewNotEligibleMessage))
            {
                CREW_NOT_ELIGIBLE_MESSAGE = crewNotEligibleMessage;
            }

            if (Localizer.TryGetStringByTag(
                "#LOC_Homestead_CONNECT_TO_DEPOT_GUI_NAME",
                out string connectGuiName))
            {
                CONNECT_TO_DEPOT_GUI_NAME = connectGuiName;
            }
            Events["ConnectToDepotEvent"].guiName = CONNECT_TO_DEPOT_GUI_NAME;
            Actions["ConnectToDepotAction"].guiName = CONNECT_TO_DEPOT_GUI_NAME;
        }
    }
}
