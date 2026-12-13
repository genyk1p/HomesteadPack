using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.UI;
using Upgradeables;

namespace Homestead.Finance
{
    /// <summary>
    /// Space Center buildings under the finance module (todo/finance-module-tz.md, Ф-6; rules_finance.txt ФН15, ФН17).
    /// The upgrade button of a building's menu puts the upgrade into the construction department's queue instead of buying
    /// it (as Bureaucracy's FacilityMenuOverride, Bureaucracy.decompiled.cs:2462-2520, MIT, Finance/NOTICE.txt); finished
    /// upgrades are set here, when the buildings are loaded. If the menu's button is not found (another KSP version), the
    /// stock upgrade stays, with an error in KSP.log.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class FacilityUpgradeButton : MonoBehaviour
    {
        static readonly FieldInfo HostField = typeof(KSCFacilityContextMenu).GetField("host", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo ButtonField = typeof(KSCFacilityContextMenu).GetField("UpgradeButton", BindingFlags.Instance | BindingFlags.NonPublic);
        static bool warned;

        void Start()
        {
            GameEvents.onFacilityContextMenuSpawn.Add(OnMenu);
            StartCoroutine(ApplyWhenLoaded());
        }

        void OnDestroy() => GameEvents.onFacilityContextMenuSpawn.Remove(OnMenu);

        IEnumerator ApplyWhenLoaded()
        {
            for (int i = 0; i < 20; i++)
            {
                yield return new WaitForSeconds(0.5f);
                if (FinanceScenario.Instance != null && Finances.Enabled && FacilityLevels.LearnLoaded() > 0)
                {
                    FinanceScenario.Instance.ApplyFinishedUpgrades();
                    yield break;
                }
            }
        }

        void OnMenu(KSCFacilityContextMenu menu)
        {
            if (Finances.Enabled && menu != null) StartCoroutine(Override(menu));
        }

        IEnumerator Override(KSCFacilityContextMenu menu)
        {
            yield return new WaitForFixedUpdate();   // the menu fills its fields after the spawn event
            if (menu == null) yield break;
            var host = HostField?.GetValue(menu) as SpaceCenterBuilding;
            var button = ButtonField?.GetValue(menu) as Button;
            if (host == null || button == null || host.Facility == null)
            {
                if (!warned)
                    Debug.LogError("[Homestead] finance: the upgrade button of the building menu was not found — upgrades are bought at once (stock)");
                warned = true;
                yield break;
            }
            UpgradeableFacility facility = host.Facility;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() =>
            {
                string answer = FinanceScenario.Instance != null ? FinanceScenario.Instance.QueueUpgrade(facility) : "finance module off";
                ScreenMessages.PostScreenMessage(answer.Length == 0
                    ? Localizer.Format("#LOC_Homestead_Finance_UpgradeQueued", FinanceScenario.FacilityTitle(facility.id))
                    : Localizer.Format("#LOC_Homestead_Finance_UpgradeRefused", answer), 6f, ScreenMessageStyle.UPPER_CENTER);
                if (menu != null) menu.Dismiss(KSCFacilityContextMenu.DismissAction.None);
            });
        }
    }

    /// <summary>
    /// ФН17: with the department sums at zero and the account below zero, the Astronaut Complex, SPH and VAB are closed until
    /// the next payday (as Bureaucracy's PayFacilityDebt): no hiring (the stock hire is refunded and undone, the Homestead
    /// hiring window refuses), and the third and later launch of the month from a closed VAB/SPH goes up with empty
    /// propellant tanks (as Bureaucracy's SabotageLaunch, stage 1889-1909, 5607-5617, but life support stays). Duty shifts keep
    /// working.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class FacilityClosure : MonoBehaviour
    {
        void Awake()
        {
            DontDestroyOnLoad(this);
            GameEvents.OnCrewmemberHired.Add(OnHired);
            GameEvents.OnVesselRollout.Add(OnRollout);
        }

        void OnDestroy()
        {
            GameEvents.OnCrewmemberHired.Remove(OnHired);
            GameEvents.OnVesselRollout.Remove(OnRollout);
        }

        public static bool Closed => Finances.Enabled && FinanceScenario.Instance != null && FinanceScenario.Instance.FacilitiesClosed;

        void OnHired(ProtoCrewMember kerbal, int activeCount)
        {
            if (!Closed || kerbal == null) return;
            try
            {
                // The stock hire charged GetRecruitHireCost(activeCount) (Funding.onCrewHired; the count does not include the
                // new kerbal yet: the event fires before its type becomes Crew).
                double cost = GameVariables.Instance.GetRecruitHireCost(activeCount);
                Funding.Instance?.AddFunds(cost, TransactionReasons.CrewRecruited);
                HighLogic.CurrentGame.CrewRoster.Remove(kerbal);
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Finance_ClosedNoHire"), 8f, ScreenMessageStyle.UPPER_CENTER);
                Debug.Log($"[Homestead] finance: hire of {kerbal.name} undone, {cost:F0} back: the Astronaut Complex is closed (ФН17)");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: hire in a closed Astronaut Complex not undone: {e}");
            }
        }

        void OnRollout(ShipConstruct ship)
        {
            var s = FinanceScenario.Instance;
            if (!Closed || ship == null || s == null) return;
            int n = ++s.LaunchesWhileClosed;
            if (n <= 2) return;
            var v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            // Propellants only (what the vessel's engines and RCS burn): Bureaucracy emptied every resource, and with
            // Kerbalism that is oxygen, food, water and EC — the crew would die (review 2026-11-12).
            var propellants = new HashSet<string>();
            foreach (var p in v.Parts)
                foreach (var pm in p.Modules)
                {
                    if (pm is ModuleEngines e) foreach (var pr in e.propellants) propellants.Add(pr.name);
                    else if (pm is ModuleRCS rcs) foreach (var pr in rcs.propellants) propellants.Add(pr.name);
                }
            foreach (var p in v.Parts)
                foreach (var r in p.Resources)
                    if (propellants.Contains(r.resourceName)) r.amount = 0;
            ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Finance_ClosedNoLaunch"), 10f, ScreenMessageStyle.UPPER_CENTER);
            Debug.Log($"[Homestead] finance: launch {n} of the month from a closed VAB/SPH — tanks emptied (ФН17)");
        }
    }
}
