using KSP.Localization;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using USITools;

namespace Homestead
{
    [KSPModule("Hopper")]
    public class Homestead_HopperModule
        : USI_Converter, IRecipeProvider, ICorporeal
    {
        private static string CONNECT_TO_DEPOT_GUI_NAME = "#LOC_Homestead_CONNECT_TO_DEPOT_GUI_NAME"; // "Connect to depot.";
        private static string CURRENT_BIOME_GUI_NAME = "#LOC_Homestead_CURRENT_BIOME_GUI_NAME"; // "Current biome";
        private static string DISCONNECT_FROM_DEPOT_GUI_NAME = "#LOC_Homestead_DISCONNECT_FROM_DEPOT_GUI_NAME"; // "Disconnect from depot.";
        private static string ALREADY_CONNECTED_MESSAGE = "#LOC_Homestead_HOPPER_ALREADY_CONNECTED_MESSAGE"; // "This hopper is already connected to a depot!";
        private static string LOST_CONNECTION_MESSAGE = "#LOC_Homestead_HOPPER_LOST_CONNECTION_MESSAGE"; // "This hopper has lost its connection to the depot!";
        private static string NOT_CONNECTED_MESSAGE = "#LOC_Homestead_HOPPER_NOT_CONNECTED_MESSAGE"; // "You must connect this hopper to a depot first!";
        private static string DISCONNECTED_MESSAGE = "#LOC_Homestead_HOPPER_DISCONNECTED_MESSAGE"; // "Hopper has been disconnected from the depot.";

        private IRegistryCollection _registry;
        private double _nextBiomeUpdate = 0d;

        public IRecipe HomesteadRecipe { get; private set; }

        [KSPField(guiActive = true, guiActiveEditor = false, guiName = "Current biome test", isPersistant = false)]
        public string CurrentBiome = "???";

        [KSPField(isPersistant = true, guiActive = false, guiActiveEditor = false)]
        public string HopperId;

        // This value should match the moduleIndex value of the corresponding
        // Homestead_HopperBay (aka USI_SwappableBay.moduleIndex) in the part config file
        [KSPField(isPersistant = true, guiActive = false, guiActiveEditor = false)]
        public int ModuleIndex;

        [KSPField]
        public string InputResources = string.Empty;

        /// <summary>
        /// Homestead (roadmap item 20): how much of the option's resource this hopper takes from the depot, from 1
        /// unit up to the option's full amount (its InputResources). The output stream scales with it. 0 = full.
        /// Cannot be changed while connected to a depot.
        /// </summary>
        [KSPField(guiName = "#LOC_Homestead_Hopper_Amount", isPersistant = false, guiActive = true, guiActiveEditor = true, guiFormat = "N0"),
         UI_FloatEdit(scene = UI_Scene.All, minValue = 1f, maxValue = 500f, incrementLarge = 100f, incrementSmall = 10f, incrementSlide = 1f, sigFigs = 0)]
        public float Amount = 0f;

        /// <summary>
        /// The amount the player picked and the option (InputResources) it was picked for. While a vessel loads,
        /// the hopper first sees the option of the part config and only then the saved loadout, so the amount is
        /// kept per option: another option starts at its full amount.
        /// </summary>
        [KSPField(isPersistant = true)]
        public float SavedAmount = 0f;

        [KSPField(isPersistant = true)]
        public string SavedOption = string.Empty;

        /// <summary>Full amount of the selected option (its first input resource), in HomesteadUnits.</summary>
        public int MaxAmount { get; private set; }

        [KSPField(isPersistant = true)]
        public bool IsConnectedToDepot = false;
        /// <summary>Checks in a row the vessel was away from its depot (it disconnects at two): <see cref="Homestead.Colonies.Core.HopperPlace"/>.</summary>
        private int _awayChecks;

        [KSPField(isPersistant = true)]
        private string DepotBiome = string.Empty;

        [KSPField(isPersistant = true)]
        private string DepotBody = string.Empty;

        [KSPEvent(guiName = "changeme", active = true, guiActive = true, guiActiveEditor = false)]
        public void ConnectToDepotEvent()
        {
            // Check for issues that would prevent deployment
            if (IsConnectedToDepot)
            {
                Messenger.DisplayMessage(ALREADY_CONNECTED_MESSAGE);
                return;
            }

            var body = vessel.mainBody.name;
            var biome = Homestead_AbstractPartModule.GetVesselBiome(vessel);

            if (biome == string.Empty)
            {
                Messenger.DisplayMessage(Messenger.INVALID_SITUATION_MESSAGE);
                return;
            }
            if (biome.StartsWith("Orbit") && biome != "Orbit")
            {
                Messenger.DisplayMessage(Messenger.INVALID_ORBIT_SITUATION_MESSAGE + Messenger.OrbitRefusal(vessel, biome));
                return;
            }
            if (Homestead.Colonies.Places.IsHomeSurface(vessel))
            {
                // 7а: no hopper on Kerbin's surface — resources there come at the VAB price (the loop «hopper at the space
                // center -> rover -> transfer» filled rockets for free); Kerbin's orbit keeps its hoppers.
                Messenger.DisplayMessage(KSP.Localization.Localizer.Format("#LOC_Homestead_HOPPER_HOME_SURFACE_MESSAGE"));
                return;
            }
            if (!_registry.HasEstablishedDepot(body, biome))
            {
                Messenger.DisplayMessage(Messenger.MISSING_DEPOT_MESSAGE);
                return;
            }
            var otherDepotModules = vessel.FindPartModulesImplementing<Homestead_DepotModule>();
            if (otherDepotModules.Any())
            {
                Messenger.DisplayMessage(Messenger.INVALID_DEPOT_PART_ATTACHMENT_MESSAGE);
                return;
            }
            var otherHomesteadPartModules = vessel.FindPartModulesImplementing<Homestead_AbstractPartModule>();
            // М3 (todo/econ-small-batch.md, 2026-12-16): a route's transport computer may ride with it — refuelling on the way (rule 8.1);
            // the computer refuses its own steps while this hopper is connected.
            if (otherHomesteadPartModules.Any(p => !(p is ICorporeal) && !(p is Homestead_TransporterModule)))
            {
                Messenger.DisplayMessage(Messenger.INVALID_HOPPER_PART_ATTACHMENT_MESSAGE);
                return;
            }

            // Negotiate recipes with the depot
            var depot = _registry.GetDepot(body, biome);
            var result = depot.Negotiate(HomesteadRecipe);

            if (result is FailedNegotiationResult)
            {
                var failureResult = result as FailedNegotiationResult;
                foreach (var missingResource in failureResult.MissingResources)
                {
                    Messenger.DisplayMessage(string.Format(Messenger.MISSING_RESOURCE_MESSAGE, HomesteadUnits.Format(missingResource.Value),
                        Colonies.Units.VeinTitle(missingResource.Key) ?? missingResource.Key));
                }
                return;
            }

            // Register hopper
            HopperId = _registry.CreateHopper(depot, HomesteadRecipe);

            DepotBody = body;
            DepotBiome = biome;
            IsConnectedToDepot = true;
            SavedAmount = Amount;
            SavedOption = InputResources;
            UpdateAmountControl();

            Events["ConnectToDepotEvent"].guiActive = false;
            Events["DisconnectFromDepotEvent"].guiActive = true;

            // Hook into vessel destroyed event to release resources back to depot
            if (vessel != null)
            {
                vessel.OnJustAboutToBeDestroyed += OnVesselDestroyed;
                GameEvents.OnVesselRecoveryRequested.Add(OnVesselRecovered);
            }

            Homestead_AbstractPartModule.AnchorOnConnect(vessel);   // Б16: an old save's orbital node takes its band from the first connection
            Messenger.DisplayMessage(string.Format(Messenger.SUCCESSFUL_DEPLOYMENT_MESSAGE, body));
        }

        [KSPEvent(guiName = "changeme", active = true, guiActive = false, guiActiveEditor = false)]
        public void DisconnectFromDepotEvent()
        {
            if (IsConnectedToDepot)
            {
                StopResourceConverter();
                OnVesselDestroyed();
                IsConnectedToDepot = false;
                Events["DisconnectFromDepotEvent"].guiActive = false;
                Events["ConnectToDepotEvent"].guiActive = true;
                Messenger.DisplayMessage(DISCONNECTED_MESSAGE);
            }
        }

        public override void StartResourceConverter()
        {
            if (!IsConnectedToDepot)
                Messenger.DisplayMessage(NOT_CONNECTED_MESSAGE);
            else
                base.StartResourceConverter();
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);

            if (Localizer.TryGetStringByTag("#LOC_Homestead_HOPPER_ALREADY_CONNECTED_MESSAGE", out string alreadyConnectedMessage))
            {
                ALREADY_CONNECTED_MESSAGE = alreadyConnectedMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_HOPPER_DISCONNECTED_MESSAGE", out string disconnectedMessage))
            {
                DISCONNECTED_MESSAGE = disconnectedMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_HOPPER_LOST_CONNECTION_MESSAGE", out string lostConnectionMessage))
            {
                LOST_CONNECTION_MESSAGE = lostConnectionMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_HOPPER_NOT_CONNECTED_MESSAGE", out string notConnectedMessage))
            {
                NOT_CONNECTED_MESSAGE = notConnectedMessage;
            }

            if (Localizer.TryGetStringByTag("#LOC_Homestead_CONNECT_TO_DEPOT_GUI_NAME", out string connectGuiName))
            {
                CONNECT_TO_DEPOT_GUI_NAME = connectGuiName;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_DISCONNECT_FROM_DEPOT_GUI_NAME", out string disconnectGuiName))
            {
                DISCONNECT_FROM_DEPOT_GUI_NAME = disconnectGuiName;
            }

            if (Localizer.TryGetStringByTag("#LOC_Homestead_CURRENT_BIOME_GUI_NAME", out string currentBiomeGuiName))
            {
                CURRENT_BIOME_GUI_NAME = currentBiomeGuiName;
            }
            Fields["CurrentBiome"].guiName = CURRENT_BIOME_GUI_NAME;


            Events["ConnectToDepotEvent"].guiName = CONNECT_TO_DEPOT_GUI_NAME;
            Events["DisconnectFromDepotEvent"].guiName = DISCONNECT_FROM_DEPOT_GUI_NAME;

            // Find the Homestead scenario and parse the hopper recipe
            var scenario = FindObjectOfType<Homestead_ScenarioModule>();
            _registry = scenario.ServiceManager.GetService<IRegistryCollection>();

            ParseHomesteadRecipe();

            // Homestead: a connected hopper runs on what the depot actually reserved for it.
            if (IsConnectedToDepot)
            {
                var reserved = _registry.GetHoppers().FirstOrDefault(h => h.Id == HopperId)?.Recipe;
                var first = HomesteadRecipe?.InputIngredients.Keys.FirstOrDefault();
                if (reserved != null && first != null && reserved.InputIngredients.TryGetValue(first, out var reservedAmount)
                    && reservedAmount > 0 && reservedAmount != (int)Amount)
                {
                    SavedAmount = reservedAmount;
                    SavedOption = InputResources;
                    ParseHomesteadRecipe();
                }
            }
            Fields[nameof(Amount)].uiControlEditor.onFieldChanged = OnAmountChanged;
            Fields[nameof(Amount)].uiControlFlight.onFieldChanged = OnAmountChanged;

            // If we were previously connected to a depot, make sure we still are
            if (IsConnectedToDepot)
            {
                var body = vessel.mainBody.name;
                var biome = Homestead_AbstractPartModule.GetVesselBiome(vessel);
                var depot = _registry.GetDepot(DepotBody, DepotBiome);

                // no record at the depot: it gives this hopper nothing (its share turned over to less than a step — HydrazineSave)
                if (depot == null || depot.Body != body || depot.Biome != biome || ReservedAtDepot() == null)
                {
                    Debug.LogWarning($"[Homestead] Hopper lost connection to its depot {DepotBody}:{DepotBiome} (here {body}:{biome}; the depot's record of it {(ReservedAtDepot() == null ? "none" : "is there")}).");
                    Messenger.DisplayMessage(LOST_CONNECTION_MESSAGE + (DepotBiome == "Orbit" ? Messenger.OrbitRefusal(DepotBody, body == DepotBody ? biome : "") : ""));
                    StopResourceConverter();
                    ReleaseResources();
                }
                else
                {
                    // Hook into vessel destroyed event to release resources back to depot
                    if (vessel != null)
                    {
                        vessel.OnJustAboutToBeDestroyed += OnVesselDestroyed;
                        GameEvents.OnVesselRecoveryRequested.Add(OnVesselRecovered);
                    }
                }
            }

            Events["ConnectToDepotEvent"].guiActive = !IsConnectedToDepot;
            Events["DisconnectFromDepotEvent"].guiActive = IsConnectedToDepot;
        }

        /// <summary>The vessel leaves the game — or only its own Vessel: docked to a heavier one, its parts live on in that. The share goes back
        /// either way; a hopper left running then stops at its next look (<see cref="Update"/>) and pours nothing till then (<see cref="PrepareRecipe"/>).</summary>
        public void OnVesselDestroyed()
        {
            Debug.Log("[Homestead] Vessel with hopper attached was destroyed.");
            ReleaseResources();
            vessel.OnJustAboutToBeDestroyed -= OnVesselDestroyed;
            GameEvents.OnVesselRecoveryRequested.Remove(OnVesselRecovered);
            Events["DisconnectFromDepotEvent"].guiActive = false;
            Events["ConnectToDepotEvent"].guiActive = true;
        }

        void OnVesselRecovered(Vessel vessel)
        {
            if (vessel == this.vessel)
            {
                Debug.Log("[Homestead] Vessel with hopper attached was recovered.");
                OnVesselDestroyed();
            }
        }

        public void ParseHomesteadRecipe()
        {
            var inputIngredients = Homestead_AbstractPartModule.ParseRecipeIngredientList(InputResources);
            if (inputIngredients == null)
            {
                return;
            }

            // Homestead: the player picks the amount (Amount) up to the option's full amount.
            MaxAmount = inputIngredients.Count > 0 ? inputIngredients.First().Value : 0;
            if (MaxAmount > 0)
            {
                Amount = SavedOption == InputResources && SavedAmount >= 1f
                    ? Mathf.Clamp(Mathf.Round(SavedAmount), 1f, MaxAmount)
                    : MaxAmount;
            }

            var fraction = MaxAmount > 0 ? Amount / MaxAmount : 1f;
            var first = inputIngredients.Keys.FirstOrDefault();
            var scaled = inputIngredients.ToDictionary(
                i => i.Key,
                // the other inputs (LiquidFuel + Oxidizer, ВЭ-К1) round up: the depot pays at least what the vessel gets
                i => i.Key == first ? (int)Amount : System.Math.Max(1, (int)System.Math.Ceiling(i.Value * fraction - 1e-9)));

            HomesteadRecipe = new Recipe(scaled, new Dictionary<string, int>());
            UpdateAmountControl();
        }

        /// <summary>Output of the option scaled by the chosen amount (Homestead, roadmap item 20).</summary>
        protected override ConversionRecipe PrepareRecipe(double deltatime)
        {
            var recipe = base.PrepareRecipe(deltatime);
            if (recipe == null)
                return recipe;

            // Homestead: upstream's guard against changing the loadout of a connected hopper (Homestead_HopperBay.LoadSetup)
            // never runs: KSP calls the base class event. A connected hopper whose loadout no longer matches what the
            // depot reserved for it produces nothing. Nor does one without a depot (OnVesselDestroyed at a docking).
            if (IsConnectedToDepot ? LoadoutMismatch() : HighLogic.LoadedSceneIsFlight)
                return new ConversionRecipe();

            if (MaxAmount <= 0 || Amount >= MaxAmount)
                return recipe;

            double fraction = Amount / MaxAmount;
            var scaled = new ConversionRecipe
            {
                FillAmount = recipe.FillAmount,
                TakeAmount = recipe.TakeAmount,
            };
            foreach (var input in recipe.Inputs)
                scaled.Inputs.Add(ScaleRatio(input, fraction));
            foreach (var output in recipe.Outputs)
                scaled.Outputs.Add(ScaleRatio(output, fraction));
            scaled.Requirements.AddRange(recipe.Requirements);
            return scaled;
        }

        /// <summary>What its depot gives this hopper; null — the depot has no record of it.</summary>
        internal IRecipe ReservedAtDepot() =>
            (_registry ?? FindObjectOfType<Homestead_ScenarioModule>()?.ServiceManager?.GetService<IRegistryCollection>())?.GetHoppers().FirstOrDefault(r => r.Id == HopperId)?.Recipe;

        private string _mismatchCheckedFor;
        private bool _mismatch;

        private bool LoadoutMismatch()
        {
            if (_registry == null || HomesteadRecipe == null)
                return false;
            var key = HopperId + "|" + InputResources;
            if (key == _mismatchCheckedFor)
                return _mismatch;
            _mismatchCheckedFor = key;
            var reserved = ReservedAtDepot();
            // no record: the depot gives it nothing (its share turned over to less than a step, a node that did not read)
            _mismatch = reserved == null
                || !reserved.InputIngredients.Keys.OrderBy(k => k).SequenceEqual(HomesteadRecipe.InputIngredients.Keys.OrderBy(k => k));
            if (_mismatch)
                Debug.LogWarning($"[Homestead] hopper {HopperId}: {(reserved == null ? "its depot has no record of it" : "loadout changed while connected")} ({InputResources}), no output until it is set back or reconnected");
            return _mismatch;
        }

        private static ResourceRatio ScaleRatio(ResourceRatio ratio, double fraction)
        {
            var copy = ratio;
            copy.Ratio = ratio.Ratio * fraction;
            return copy;
        }

        private void UpdateAmountControl()
        {
            var field = Fields[nameof(Amount)];
            if (field == null)
                return;
            foreach (var control in new[] { field.uiControlEditor, field.uiControlFlight })
            {
                if (control is UI_FloatEdit edit)
                    edit.maxValue = System.Math.Max(1, MaxAmount);
            }
            var resource = HomesteadRecipe?.InputIngredients.Keys.FirstOrDefault() ?? string.Empty;
            field.guiName = Loc.T("#LOC_Homestead_Hopper_Amount", resource, HomesteadUnits.Format(MaxAmount));
            field.guiActive = MaxAmount > 0 && !IsConnectedToDepot;
            field.guiActiveEditor = MaxAmount > 0;
        }

        private void OnAmountChanged(BaseField field, object oldValue)
        {
            if (IsConnectedToDepot)
            {
                // The depot reserved the old amount; it can't change under a connected hopper.
                if (oldValue is float old)
                    Amount = old;
                return;
            }
            SavedAmount = Mathf.Round(Amount);
            SavedOption = InputResources;
            ParseHomesteadRecipe();
        }

        protected void ReleaseResources()
        {
            var depot = _registry.GetDepot(DepotBody, DepotBiome);
            if (depot != null && IsConnectedToDepot)
            {
                // Homestead: give back exactly what the depot reserved for this hopper (registry), not what the
                // part config says now.
                var reserved = ReservedAtDepot();
                if (reserved == null)
                    Debug.LogWarning($"[Homestead] hopper {HopperId}: its depot has no record of it — nothing to give back");
                else
                {
                    var resourcesToRelease = reserved.InputIngredients.ToDictionary(i => i.Key, i => -i.Value);
                    var result = depot.NegotiateConsumer(resourcesToRelease);
                    if (result is FailedNegotiationResult)
                    {
                        Debug.LogError("[Homestead] Could not release hopper resources back to depot.");
                    }
                }

                IsConnectedToDepot = false;
            }
            _registry.RemoveHopper(HopperId);
            UpdateAmountControl();
        }

        protected virtual void Update()
        {
            // Display current biome in PAW
            if (HighLogic.LoadedSceneIsFlight)
            {
                var now = Planetarium.GetUniversalTime();
                if (now >= _nextBiomeUpdate)
                {
                    _nextBiomeUpdate = now + 1d;  // wait one second between biome updates
                    CurrentBiome = Homestead_AbstractPartModule.GetVesselBiome(vessel);
                    if (!IsConnectedToDepot && IsActivated)
                    {
                        // it lost its depot running: docked to a heavier vessel (or saved so before 0.9.36)
                        Debug.LogWarning($"[Homestead] hopper of {vessel.vesselName} runs without a depot — stopped");
                        StopResourceConverter();
                        Messenger.DisplayMessage(LOST_CONNECTION_MESSAGE);
                    }
                    // a hopper keeps to its depot all the time — to a node's band (Б16), to the ground of a base or a biome; two checks in a row
                    bool otherBody = vessel.mainBody.name != DepotBody;
                    bool onGround = vessel.situation == Vessel.Situations.LANDED || vessel.situation == Vessel.Situations.SPLASHED
                                    || vessel.situation == Vessel.Situations.PRELAUNCH;
                    bool away = IsConnectedToDepot
                        && Homestead.Colonies.Core.HopperPlace.Left(DepotBiome, otherBody, CurrentBiome, onGround, vessel.radarAltitude);
                    _awayChecks = away ? _awayChecks + 1 : 0;
                    if (_awayChecks >= 2)
                    {
                        string here = otherBody ? "at " + vessel.mainBody.name
                            : CurrentBiome.Length > 0 ? CurrentBiome : $"{vessel.situation}, {vessel.radarAltitude:F0} m over the ground";
                        Debug.LogWarning($"[Homestead] hopper of {vessel.vesselName} left its depot {DepotBody}:{DepotBiome} ({here}) — disconnected, its share released");
                        StopResourceConverter();
                        ReleaseResources();
                        vessel.OnJustAboutToBeDestroyed -= OnVesselDestroyed;
                        GameEvents.OnVesselRecoveryRequested.Remove(OnVesselRecovered);
                        IsConnectedToDepot = false;
                        Events["DisconnectFromDepotEvent"].guiActive = false;
                        Events["ConnectToDepotEvent"].guiActive = true;
                        Messenger.DisplayMessage(LOST_CONNECTION_MESSAGE + (DepotBiome == "Orbit" ? Messenger.OrbitRefusal(DepotBody, otherBody ? "" : CurrentBiome) : ""));
                        _awayChecks = 0;
                    }
                }
            }
        }
    }
}
