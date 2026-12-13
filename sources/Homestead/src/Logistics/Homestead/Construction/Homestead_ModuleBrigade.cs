using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// «Модуль стройбригады» (ECONOMY_draft.txt 24.3, Р11–Р19; stage 7, portion 7-1в): its numbers are the model's
    /// (Parts/BrigadeModule.cfg, tools/gen_construction.py); the player picks the power and the MaterialKits of the brigade here
    /// (Р17 а / б / в, Р19 а / б; in the VAB too) and connects it to the node (Р16) or disconnects it (Р23). Whether it is connected
    /// is the record of ConstructionScenario (Brigades), not this module. Not a module of a colony (Р12: no recipe, no depot of its
    /// own) — «Подключить» refuses a vessel carrying it (CampSites.EquipmentModules names this class). «Роботизированный строительный
    /// модуль» (8.6, И19; rules_radiation.txt РД29–РД31) is the same brigade whose crew stays inside: <see cref="drones"/>.
    /// </summary>
    public class Homestead_ModuleBrigade : PartModule
    {
        /// <summary>Р13: the points of each profession, «Mechanic 2 Technician 2 …».</summary>
        [KSPField] public string crewNeeds = "";
        /// <summary>Р15: CP of the brigade.</summary>
        [KSPField] public double points = 5;
        /// <summary>Р17: kW the brigade uses.</summary>
        [KSPField] public double powerKW = 20;
        /// <summary>Р19: MaterialKits, kg a day.</summary>
        [KSPField] public double kitsKgPerDay = 10;
        /// <summary>Р26: the brigade's own lift for the node's warehouse, kN.</summary>
        [KSPField] public double liftKN = 25;
        /// <summary>The module with drones (РД29): its crew works from the cabin, so the walls of its vessel act while it works too; an
        /// ordinary brigade at work is outside and switches them off for its whole vessel (В4-1 A, X20 A — Radiation/WallShips).</summary>
        [KSPField] public bool drones;

        /// <summary>The hatch: its height along the part's axis from the part's origin and its distance from the axis, m (the
        /// part's own model has no airlock — <see cref="PartHatch"/>).</summary>
        [KSPField] public float airlockHeight = -0.8f;
        [KSPField] public float airlockRadius = 1.25f;

        /// <summary>Р17: node | own | distributor (Core.EnergySources). A part saved before Homestead 0.8.95 has its toggle
        /// «energyFromNode» instead — <see cref="OnLoad"/> reads it.</summary>
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_Homestead_Brigade_Energy"),
         UI_ChooseOption(options = new[] { EnergySources.Node, EnergySources.Own, EnergySources.Distributor })]
        public string energySource = EnergySources.Node;

        /// <summary>The power chosen (an unknown word — the node's).</summary>
        public EnergySource Energy
        {
            get
            {
                EnergySources.TryParse(energySource, out var e);
                return e;
            }
        }

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_Homestead_Brigade_Kits"),
         UI_Toggle(enabledText = "#LOC_Homestead_Brigade_FromNode", disabledText = "#LOC_Homestead_Brigade_OwnKits")]
        public bool kitsFromNode = true;

        [KSPField(guiActive = true, guiName = "#LOC_Homestead_Brigade_Status")]
        public string status = "";

        const float Every = 0.5f;
        float _next;
        /// <summary>The window's failure was logged: it keeps trying (a connected brigade must keep its button), logged once.</summary>
        bool _failLogged;
        List<CrewNeed> _needs;
        string _needsError;

        /// <summary>The professions this module needs (crewNeeds); null with <paramref name="error"/> — the config does not read.</summary>
        public List<CrewNeed> Needs(out string error)
        {
            if (_needs == null && _needsError == null)
                _needs = BrigadeRules.ParseNeeds(crewNeeds, out _needsError);
            error = _needsError;
            return _needs;
        }

        [KSPEvent(guiActive = true, guiName = "#LOC_Homestead_Brigade_Connect")]
        public void ConnectBrigade()
        {
            Messenger.DisplayMessage(Brigades.Connect(this));
            Refresh();
        }

        [KSPEvent(guiActive = true, guiName = "#LOC_Homestead_Brigade_Disconnect", active = false)]
        public void DisconnectBrigade()
        {
            Messenger.DisplayMessage(Brigades.DisconnectByButton(part.persistentId));
            Refresh();
        }

        /// <summary>И8, И23: the window of the trip's dose and stress, in the VAB and in flight.</summary>
        [KSPEvent(guiActive = true, guiActiveEditor = true, guiName = "#LOC_Homestead_Trip_Button")]
        public void ShowTrip()
        {
            var why = TripWindow.Show(this);
            if (why != null) Messenger.DisplayMessage(why);
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            // a part of Homestead before 0.8.95: a toggle, node or own
            if (node != null && !node.HasValue(nameof(energySource)) && node.HasValue("energyFromNode"))
                energySource = node.GetValue("energyFromNode")?.Trim().ToLowerInvariant() == "false" ? EnergySources.Own : EnergySources.Node;
            else if (!EnergySources.TryParse(energySource, out _))
            {
                Debug.LogError($"[Homestead] brigades: {part?.partInfo?.name}: energySource «{energySource}» is not node, own or distributor — the node's");
                energySource = EnergySources.Node;
            }
            PartHatch.Add(part, airlockHeight, airlockRadius);
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            // the chooser's words are the player's language (the attribute holds the save's words)
            try
            {
                var words = new[]
                {
                    Localizer.Format("#LOC_Homestead_Brigade_FromNode"), Localizer.Format("#LOC_Homestead_Brigade_OwnPower"),
                    Localizer.Format("#LOC_Homestead_Brigade_FromDistributor"),
                };
                var f = Fields[nameof(energySource)];
                foreach (var c in new[] { f.uiControlEditor, f.uiControlFlight })
                    if (c is UI_ChooseOption o) o.display = words;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] brigades: {part?.partInfo?.name}: the power chooser's words not set (it shows node, own, distributor): {e}");
            }
        }

        public override string GetModuleDisplayName() => Localizer.Format("#LOC_Homestead_Brigade_ModuleName");

        // ------------------------------------------------------------------ the vessel's own power and kits with Kerbalism (Р18)

        static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>Once a kind: the place, the exception's type and the method it came from (a second, different failure at the
        /// same place is logged too).</summary>
        static void LogOnce(string key, Exception e)
        {
            if (Logged.Count < 50 && Logged.Add($"{key} {e.GetType().Name} {e.TargetSite}"))
                Debug.LogError($"[Homestead] brigades: {key} failed (logged once a kind): {e}");
        }

        /// <summary>The name Kerbalism shows for the brigade's rates.</summary>
        static string Broker => Localizer.Format("#LOC_Homestead_Brigade_ModuleName");

        /// <summary>Kerbalism, a loaded vessel, each of its steps (it finds this public method by name; its step on a loaded vessel
        /// is TimeWarp.fixedDeltaTime): Brigades.Step. Kerbalism's loop has no try/catch — nothing may escape.</summary>
        public string ResourceUpdate(Dictionary<string, double> availableResources, List<KeyValuePair<string, double>> resourceChangeRequest)
        {
            try
            {
                if (part != null && HighLogic.LoadedSceneIsFlight)
                    Brigades.Step(ConstructionScenario.BrigadeOf(part.persistentId), this, availableResources, resourceChangeRequest,
                                  TimeWarp.fixedDeltaTime);
            }
            catch (Exception e)
            {
                LogOnce("the loaded step", e);
            }
            return Broker;
        }

        /// <summary>Kerbalism, an unloaded vessel, each background step (by name, static; the parameters are KSP's types only, so
        /// there is no reference to Kerbalism): Brigades.Step with the prefab's numbers, over <paramref name="elapsed_s"/>.</summary>
        // ReSharper disable once UnusedMember.Global - called by Kerbalism through reflection
        public static string BackgroundUpdate(Vessel v, ProtoPartSnapshot part_snapshot, ProtoPartModuleSnapshot module_snapshot,
            PartModule proto_part_module, Part proto_part, Dictionary<string, double> availableResources,
            List<KeyValuePair<string, double>> resourceChangeRequest, double elapsed_s)
        {
            try
            {
                if (part_snapshot != null && proto_part_module is Homestead_ModuleBrigade numbers)
                    Brigades.Step(ConstructionScenario.BrigadeOf(part_snapshot.persistentId), numbers, availableResources,
                                  resourceChangeRequest, elapsed_s);
            }
            catch (Exception e)
            {
                LogOnce("the background step", e);
            }
            return Broker;
        }

        /// <summary>Kerbalism's planner in the VAB: what the brigade takes from the vessel at work (its own power or kits, as
        /// chosen in the part's window).</summary>
        public string PlannerUpdate(List<KeyValuePair<string, double>> resourceChangeRequest, CelestialBody body, Dictionary<string, double> environment)
        {
            try
            {
                // a distributor's power is its own vessel's, not this one's (Р17 в)
                if (Energy == EnergySource.Own)
                    resourceChangeRequest.Add(new KeyValuePair<string, double>("ElectricCharge", -powerKW));
                if (!kitsFromNode)
                {
                    double rate = Brigades.KitsPerSecond(kitsKgPerDay);
                    if (rate > 0) resourceChangeRequest.Add(new KeyValuePair<string, double>("MaterialKits", -rate));
                }
            }
            catch (Exception e)
            {
                LogOnce("the planner", e);
            }
            return Broker;
        }

        /// <summary>Without Kerbalism: the loaded vessel's brigade takes its own power and kits the stock way each physics frame.</summary>
        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || part == null || vessel == null || Brigades.KerbalismHere) return;
            try
            {
                Brigades.StockStep(ConstructionScenario.BrigadeOf(part.persistentId), this, TimeWarp.fixedDeltaTime);
            }
            catch (Exception e)
            {
                LogOnce("the stock step", e);
            }
        }

        public override string GetInfo()
        {
            var needs = Needs(out _);
            string crew = needs == null ? "?" : string.Join(", ", needs.Select(n => $"{TraitWord(n.Trait)} {n.Points}").ToArray());
            // HsText: Localizer.Format with arguments would collapse the items' indents
            string info = Homestead.UI.HsText.Format("#LOC_Homestead_Brigade_Info", crew, points.ToString("0.##"), powerKW.ToString("0.##"),
                                                     kitsKgPerDay.ToString("0.##"), liftKN.ToString("0.##"));
            return drones ? info + "\n\n" + Homestead.UI.HsText.Format("#LOC_Homestead_Brigade_InfoDrones") : info;
        }

        static string TraitWord(string trait)
        {
            var title = GameDatabase.Instance?.ExperienceConfigs?.GetExperienceTraitConfig(trait)?.Title;
            return string.IsNullOrEmpty(title) ? trait : Localizer.Format(title).ToLower();
        }

        public void Update()
        {
            if (!HighLogic.LoadedSceneIsFlight || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            Refresh();
        }

        void Refresh()
        {
            try
            {
                bool connected = part != null && ConstructionScenario.BrigadeOf(part.persistentId) != null;
                Events[nameof(ConnectBrigade)].active = !connected;
                Events[nameof(DisconnectBrigade)].active = connected;
                // the choice is the connection's: shown and changed only while not connected
                Fields[nameof(energySource)].guiActive = !connected;
                Fields[nameof(kitsFromNode)].guiActive = !connected;
                status = Brigades.Status(this);
            }
            catch (Exception e)
            {
                status = "?";
                // both buttons then: whichever the brigade needs is there
                Events[nameof(ConnectBrigade)].active = true;
                Events[nameof(DisconnectBrigade)].active = true;
                if (!_failLogged)
                {
                    _failLogged = true;
                    Debug.LogError($"[Homestead] brigades: {part?.partInfo?.name}: the window of the part not updated (logged once): {e}");
                }
            }
        }
    }
}
