using KSP.Localization;
using System.Collections.Generic;
using System.Linq;
using static Vessel;

namespace Homestead
{
    [KSPModule("Depot")]
    public class Homestead_DepotModule : Homestead_AbstractPartModule
    {
        private static string CANNOT_ADD_CREW_MESSAGE = "#LOC_Homestead_DEPOT_CANNOT_ADD_CREW_MESSAGE"; // "Kerbals cannot live at this depot yet.";
        private static string DEPOT_ALREADY_ESTABLISHED_MESSAGE = "#LOC_Homestead_DEPOT_ALREADY_ESTABLISHED_MESSAGE"; // "A depot has already been established here!";
        private static string ESTABLISH_DEPOT_GUI_NAME = "#LOC_Homestead_ESTABLISH_DEPOT_GUI_NAME"; // "Establish depot."
        private static string INVALID_SITUATION_MESSAGE = "#LOC_Homestead_DEPOT_INVALID_SITUATION_MESSAGE"; // "Can only estabish a depot when landed on the surface or in orbit.";
        private static string INVALID_ORBIT_SITUATION_MESSAGE = "#LOC_Homestead_DEPOT_INVALID_ORBIT_SITUATION_MESSAGE"; // "Orbital depots must be in a low orbit with eccentricity below 0.1";
        private static string SUCCESSFUL_DEPLOYMENT_MESSAGE = "#LOC_Homestead_DEPOT_SUCCESSFUL_DEPLOYMENT_MESSAGE"; // "Your depot has been established at {0} on {1}!";

        private static readonly HarvestTypes[] DEFAULT_HARVEST_TYPES = new HarvestTypes[] { HarvestTypes.Atmospheric, HarvestTypes.Planetary };
        private static readonly HarvestTypes[] OCEANIC_HARVEST_TYPES = new HarvestTypes[] { HarvestTypes.Atmospheric, HarvestTypes.Oceanic, HarvestTypes.Planetary };
        private static readonly HarvestTypes[] ORBITAL_HARVEST_TYPES = new HarvestTypes[] { HarvestTypes.Exospheric };
        // Homestead (А3, R3B-3): no starting streams any more — upstream gave every depot Power (and on the home world Food,
        // MaterialKits, Oxygen, Water) from nothing: ten bases were ten free power plants.

        public const string HARVESTABLE_RESOURCE_SUFFIX = "Vein";

        /// <summary>
        /// The veins under <paramref name="v"/> (А3): its own body and that body's multiplier — an unloaded surveyor's is not the
        /// active vessel's (Surveys/BiomeSurvey ends a survey in the background; ResourceManager picks the multiplier by the
        /// body index). An unloaded vessel keeps its saved landed and splashed flags
        /// (checkLanded / checkSplashed change only a loaded one's).
        /// </summary>
        internal static Dictionary<string, int> CalculateAbundance(Vessel v, Configuration config)
        {
            v.checkLanded();
            v.checkSplashed();

            HarvestTypes[] harvestTypes;
            if (v.Splashed || v.situation == Situations.SPLASHED)
                harvestTypes = OCEANIC_HARVEST_TYPES;
            else if (v.situation == Situations.ORBITING)
                harvestTypes = ORBITAL_HARVEST_TYPES;
            else
                harvestTypes = DEFAULT_HARVEST_TYPES;

            return CalculateAbundance(v.mainBody, v.altitude, v.latitude, v.longitude, harvestTypes, config);
        }

        /// <summary>The veins under a point of dry ground, with no vessel (ФН46: the construction department on Kerbin).</summary>
        internal static Dictionary<string, int> CalculateAbundance(CelestialBody body, double altitude, double latitude, double longitude,
                                                                   Configuration config) =>
            CalculateAbundance(body, altitude, latitude, longitude, DEFAULT_HARVEST_TYPES, config);

        private static Dictionary<string, int> CalculateAbundance(CelestialBody body, double altitude, double latitude, double longitude,
                                                                  HarvestTypes[] harvestTypes, Configuration config) =>
            ResourceManager.GetResourceAbundance(
                bodyIndex: body.flightGlobalsIndex,
                altitude: altitude,
                latitude: latitude,
                longitude: longitude,
                harvestTypes: harvestTypes,
                config: config,
                forHomeworld: body.isHomeWorld);

        /// <summary>
        /// The place checks of a founding and of a survey (its start and its end, Surveys/BiomeSurvey): a star, no place a depot
        /// may be at (not landed, splashed or in orbit), an orbit out of the band. Null — fine, <paramref name="biome"/> is what
        /// GetVesselBiome says; else the message for the player. Changes nothing.
        /// </summary>
        internal static string PlaceRefusal(Vessel v, IRegistryCollection registry, bool isSurvey, out string biome)
        {
            biome = null;
            if (v.mainBody.isStar)
                // А7: no depot at a star (the Sun, the stars of Strange New Worlds)
                return Localizer.Format("#LOC_Homestead_DEPOT_STAR_ORBIT_MESSAGE");

            biome = GetVesselBiome(v);
            if (biome == string.Empty)
                return Localizer.Format(INVALID_SITUATION_MESSAGE);
            if (biome.StartsWith("Orbit") && biome != "Orbit")
            {
                // Б16: out of an existing node's band the reason is the node, not the orbit
                if (!isSurvey && registry.TryGetDepot(v.mainBody.name, "Orbit", out var node) && node != null && node.IsEstablished)
                    return Localizer.Format(DEPOT_ALREADY_ESTABLISHED_MESSAGE);
                return Localizer.Format(INVALID_ORBIT_SITUATION_MESSAGE) + Messenger.OrbitRefusal(v, biome);
            }
            return null;
        }

        protected override void ConnectToDepot()
        {
            EstablishDepot();
        }

        /// <summary>СГ16 (Acceptance/ScoopAdvice): how high the orbital base may stand for a ship with a gas scoop — the name and the value are set there.</summary>
        [KSPField(guiActive = false, guiActiveEditor = false, guiName = "#LOC_Homestead_Scoop_BaseMax")]
        public string ScoopBase = string.Empty;

        /// <summary>This module founds a depot (a survey does not, Homestead_SurveyModule).</summary>
        protected virtual bool Founds => true;

        protected override void LazyUpdate()
        {
            base.LazyUpdate();
            if (!Founds) return;
            var field = Fields["ScoopBase"];
            var row = Homestead.Acceptance.ScoopAdvice.Row(vessel, _registry);
            field.guiActive = row != null;
            if (row == null) return;
            field.guiName = row.Value.name;
            ScoopBase = row.Value.value;
        }

        /// <summary>The founding of a depot in one press. A survey takes time and power (Homestead_SurveyModule, Surveys/BiomeSurvey).</summary>
        protected void EstablishDepot()
        {
            // Check for issues that would prevent deployment
            var body = vessel.mainBody.name;
            var refusal = PlaceRefusal(vessel, _registry, isSurvey: false, out var biome);
            if (refusal != null)
            {
                DisplayMessage(refusal);
                return;
            }

            // Homestead: outside every base a depot founds a new base here (bases with coordinates).
            biome = Homestead.Bases.BaseLocator.PlanFounding(vessel, biome, out var plannedBase, out var baseMessage);
            if (biome == null)
            {
                DisplayMessage(baseMessage);
                return;
            }

            bool depotAlreadyExists = _registry.TryGetDepot(body, biome, out IDepot depot);
            Homestead.Construction.UnloadPlan unload = null;

            {   // a founding's own checks
                if (depotAlreadyExists && depot.IsEstablished)
                {
                    DisplayMessage(DEPOT_ALREADY_ESTABLISHED_MESSAGE);
                    return;
                }
                var otherHomesteadPartModules = vessel
                    .FindPartModulesImplementing<Homestead_AbstractPartModule>()
                    .Where(p => p != this);
                var otherHomesteadHoppers = vessel.FindPartModulesImplementing<Homestead_HopperModule>();
                if (otherHomesteadPartModules.Any() || otherHomesteadHoppers.Any())
                {
                    DisplayMessage(Messenger.INVALID_DEPOT_PART_ATTACHMENT_MESSAGE);
                    return;
                }
                // todo/survey-timed-tz.md п. 8.8: the founding vessel goes into the depot — a survey file on another of its drives
                // (the scanner taken off, or the file written past a full survey drive) would go with it
                var surveyFiles = Homestead.Surveys.SurveyScience.FilesOnBoard(vessel);
                if (surveyFiles.Count > 0)
                {
                    DisplayMessage(KSP.Localization.Localizer.Format("#LOC_Homestead_Survey_FileAboard", string.Join(", ", surveyFiles.Distinct().ToArray())));
                    return;
                }
                // Б15: a pad kit would vanish with the founding vessel (it is laid at a depot already founded)
                var padKit = Passengers.Homestead_PadKitModule.Aboard(vessel);
                if (padKit != null)
                {
                    DisplayMessage(padKit);
                    return;
                }
                // Р6 в, Н3 (stage 7): a part of the construction aboard would vanish too (the inventories — Unloading below, Р6 г)
                var vanish = Homestead.Construction.CampSites.WouldVanish(vessel);
                if (vanish != null)
                {
                    DisplayMessage(vanish);
                    return;
                }
                var crew = vessel.GetVesselCrew();
                if (crew != null && crew.Count > 0)
                {
                    DisplayMessage(CANNOT_ADD_CREW_MESSAGE);
                    return;
                }
                // Р6 г, Н6: the inventories aboard go to the new node's warehouse — a place it would not take refuses the founding
                unload = Homestead.Construction.Unloading.Plan(vessel, biome);
                if (unload.Refusal != null)
                {
                    DisplayMessage(unload.Refusal);
                    return;
                }
            }

            // ПЛ26 (todo/pad-tz.md З4): after «yes» the ground is not looked over again
            // СГ16: a base in orbit is one for a body and stays where it is founded — its height for a gas scoop is said here, a ship of one part too
            bool fits = true;
            var question = _vanishConfirmed ? null : NoPadPlace(biome, plannedBase) ?? Homestead.Acceptance.ScoopAdvice.Question(vessel, _registry, out fits);
            if (AskVanish(EstablishDepot, question, fits && biome == "Orbit" ? "#LOC_Homestead_Scoop_FoundYes" : null)) return;

            // А6: a save older than the reward marks gets them from its depots, before this founding sets its flag
            try
            {
                Homestead.Colonies.DepotRewards.EnsureSeeded(_registry);
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogError("[Homestead] depot rewards: marks of the save not taken (an old biome may pay again): " + e);
            }

            // Create depot if necessary
            if (!depotAlreadyExists)
            {
                Homestead.Bases.BaseLocator.Commit(plannedBase, vessel);
                depot = _registry.CreateDepot(body, biome);
            }

            {   // establish the depot
                depot.Establish();
                // Б16: an orbital node remembers the radius of its orbit — its band (GetVesselBiome checked the founding conditions)
                if (biome == "Orbit" && depot.AnchorRadius <= 0)
                {
                    depot.Anchor(vessel.orbit.semiMajorAxis);
                    UnityEngine.Debug.Log($"[Homestead] node {body}:Orbit founded, anchor {vessel.orbit.semiMajorAxis:F0} m: band " +
                                          $"{Homestead.Colonies.Core.OrbitBand.Low(vessel.orbit.semiMajorAxis):F0}–" +
                                          $"{Homestead.Colonies.Core.OrbitBand.High(vessel.orbit.semiMajorAxis):F0} m");
                    // И3: the node's radiation level by its band, once (counted with the switch «Радиация на базах» off too)
                    try
                    {
                        Homestead.Radiation.RadiationSites.OnAnchored(depot, vessel.mainBody);
                    }
                    catch (System.Exception e)
                    {
                        UnityEngine.Debug.LogError($"[Homestead] radiation: the level of the node {body}:Orbit not counted (the next scene counts it): {e}");
                    }
                    Homestead.Solar.SolarSites.OnAnchored(depot, vessel.mainBody);   // Д2: the node's light by its band, once (logs its own failure)
                }

                depot.NegotiateProvider(HomesteadRecipe.OutputIngredients);
                depot.NegotiateConsumer(HomesteadRecipe.InputIngredients);

                DisplayMessage(string.Format(SUCCESSFUL_DEPLOYMENT_MESSAGE, biome, body));

                // Rewards (А6): the model's table, once per real biome — read from the vessel before Poof takes it
                GiveRewards(biome, Homestead.Colonies.Core.DepotEvent.Founding);
                var stored = Homestead.Construction.Unloading.Commit(unload);
                Poof.GoPoof(vessel);
                if (stored != null)
                    DisplayMessage(stored);
            }
        }

        /// <summary>
        /// ПЛ26: the slope does not stop a founding, but without a landing pad the plants come only by road or are built on the spot. Off the home
        /// world, with «Стройка базы» and the bases with coordinates on, the circle of the base (<paramref name="planned"/>, or a place of view there) is
        /// looked over for a level place; none — the words to ask about; else null. A failure to look asks nothing (KSP.log says it).
        /// </summary>
        private string NoPadPlace(string biome, Homestead.Bases.Core.BaseSite planned)
        {
            try
            {
                var b = vessel.mainBody;
                if (b.isHomeWorld || !Homestead.Construction.ConstructionParameters.On || !Homestead.Bases.BasesOptions.IsOn || !Homestead.Bases.BaseLocator.IsOnSurface(vessel)) return null;
                var n = Homestead.Construction.CampSites.Pads;
                var finder = planned != null ? Homestead.Construction.PadFinder.OfPlanned(b, planned, vessel.id) : Homestead.Construction.PadFinder.Of(b.name, biome, vessel.id);
                if (finder == null || finder.Any(finder.Local(vessel.latitude, vessel.longitude)) != null) return null;
                UnityEngine.Debug.Log($"[Homestead] pads: no place for a landing pad round the new depot {b.name}:{biome}: the least drop {finder.LeastM:0.00} m, a part not drawn {finder.Unread}");
                return KSP.Localization.Localizer.Format("#LOC_Homestead_Pad_FoundWarning", Homestead.Construction.PadTexts.NoPlace(finder, n));
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogError($"[Homestead] pads: the ground round the new depot {vessel?.mainBody?.name}:{biome} was not looked over for a landing pad — founded without the question: {e}");
                return null;
            }
        }

        /// <summary>The reward never stops a founding half-way (it runs before Poof): an error goes to KSP.log.</summary>
        private void GiveRewards(string depotBiome, Homestead.Colonies.Core.DepotEvent ev)
        {
            try
            {
                Homestead.Colonies.DepotRewards.Give(vessel, depotBiome, ev);
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogError($"[Homestead] depot rewards: {ev} at {vessel?.mainBody?.name}: reward not paid or not complete — {e}");
            }
        }

        public override string GetInfo()
        {
            return PartInfo;
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);

            if (Localizer.TryGetStringByTag("#LOC_Homestead_DEPOT_CANNOT_ADD_CREW_MESSAGE", out string crewMessage))
            {
                CANNOT_ADD_CREW_MESSAGE = crewMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_DEPOT_ALREADY_ESTABLISHED_MESSAGE", out string depotMessage))
            {
                DEPOT_ALREADY_ESTABLISHED_MESSAGE = depotMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_DEPOT_INVALID_SITUATION_MESSAGE", out string situationMessage))
            {
                INVALID_SITUATION_MESSAGE = situationMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_DEPOT_INVALID_ORBIT_SITUATION_MESSAGE", out string orbitSituationMessage))
            {
                INVALID_ORBIT_SITUATION_MESSAGE = orbitSituationMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_DEPOT_SUCCESSFUL_DEPLOYMENT_MESSAGE", out string deploySuccessMessage))
            {
                SUCCESSFUL_DEPLOYMENT_MESSAGE = deploySuccessMessage;
            }

            if (Localizer.TryGetStringByTag("#LOC_Homestead_ESTABLISH_DEPOT_GUI_NAME", out string establishGuiName))
            {
                ESTABLISH_DEPOT_GUI_NAME = establishGuiName;
            }
            Events["ConnectToDepotEvent"].guiName = ESTABLISH_DEPOT_GUI_NAME;
            Actions["ConnectToDepotAction"].guiName = ESTABLISH_DEPOT_GUI_NAME;
        }
    }
}
