using System;
using System.Collections.Generic;
using System.Reflection;
using Homestead.Finance.Core;
using HarmonyLib;
using KSP.Localization;
using KSP.UI;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The Astronaut Complex lists show each crew kerbal's wage and the time left to retirement (todo/finance-module-tz.md,
    /// Ф-7: Bureaucracy's AstronautComplexOverride labels moved here, morale gone; BureaucracyFix's fix kept — the dead are
    /// skipped and an error in one item does not stop the others). A kerbal on assignment of the passengers or routes — a guest
    /// of a node, a passenger in flight, of a route's crew — is grey and shows what he does instead (П41,
    /// Passengers.KerbalStatus; with the finances off too).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class AstronautComplexLabels : MonoBehaviour
    {
        const float Every = 0.5f;
        bool open, warned;
        float at = -100;

        void Start()
        {
            GameEvents.onGUIAstronautComplexSpawn.Add(OnSpawn);
            GameEvents.onGUIAstronautComplexDespawn.Add(OnDespawn);
        }

        void OnDestroy()
        {
            GameEvents.onGUIAstronautComplexSpawn.Remove(OnSpawn);
            GameEvents.onGUIAstronautComplexDespawn.Remove(OnDespawn);
        }

        void OnSpawn() => open = true;

        void OnDespawn()
        {
            open = false;
            stock.Clear();
        }

        /// <summary>The stock label of an item before a status replaced it: with the finances off nothing else would put it back
        /// when the assignment ends while the Complex is open (a flight lands home, a guest boards).</summary>
        readonly Dictionary<CrewListItem, string> stock = new Dictionary<CrewListItem, string>();

        static readonly FieldInfo labelField = AccessTools.Field(typeof(CrewListItem), "label");

        static string StockLabel(CrewListItem item) => (labelField?.GetValue(item) as TMPro.TextMeshProUGUI)?.text;

        /// <summary>While the Complex is open, relabel twice a second: the stock lists are filled some frames after it
        /// opens and rebuilt on a hire or a tab change (in the game 4 frames after the spawn event were not enough).</summary>
        void Update()
        {
            if (!open || Time.realtimeSinceStartup - at < Every) return;
            at = Time.realtimeSinceStartup;
            Relabel();
        }

        void Relabel()
        {
            var s = FinanceScenario.Instance;
            bool finance = Finances.Enabled && s != null;
            foreach (var item in FindObjectsOfType<CrewListItem>())
            {
                try
                {
                    var k = item.GetCrewRef();
                    if (k == null || k.type != ProtoCrewMember.KerbalType.Crew
                        || k.rosterStatus == ProtoCrewMember.RosterStatus.Dead || k.rosterStatus == ProtoCrewMember.RosterStatus.Missing)
                        continue;
                    string status = Passengers.KerbalStatus.Of(k);
                    Grey(item, status != null);
                    string was = null;
                    if (status != null && !stock.ContainsKey(item))
                        stock[item] = StockLabel(item);
                    else if (status == null && stock.TryGetValue(item, out was))
                        stock.Remove(item);
                    string label = status ?? (finance ? Label(s, k) : was);
                    if (label != null)
                        item.SetLabel(label);
                }
                catch (Exception e)
                {
                    if (!warned)
                        Debug.LogWarning($"[Homestead] finance: Astronaut Complex label failed, stock label kept: {e}");
                    warned = true;
                }
            }
        }

        /// <summary>П41: a kerbal on assignment is grey in the lists (the stock item shows him as any other available one).</summary>
        static void Grey(CrewListItem item, bool grey)
        {
            var group = item.GetComponent<CanvasGroup>();
            if (grey)
            {
                if (group == null)
                    group = item.gameObject.AddComponent<CanvasGroup>();
                group.alpha = GreyAlpha;
            }
            else if (group != null)
                group.alpha = 1f;
        }

        const float GreyAlpha = 0.55f;

        static string Label(FinanceScenario s, ProtoCrewMember k)
        {
            string wage = FinanceScenario.Money(Costs.Wage(s.Model, k.experienceLevel));
            double aevumin = s.AevuminPerKerbal();   // И15: «зарплата + Эвумин», two numbers
            if (aevumin > 0) wage = Localizer.Format("#LOC_Homestead_Finance_AcAevumin", wage, FinanceScenario.Money(aevumin));
            var r = s.Crew.Get(k.name);
            if (r == null) return Localizer.Format("#LOC_Homestead_Finance_AcWage", wage);
            double left = Math.Max(0, r.RetireAt - FinanceScenario.Now());
            var home = FlightGlobals.GetHomeBody();
            double year = home?.orbit?.period ?? 9203545, day = home?.solarDayLength ?? 21600;
            string term = left >= year
                ? Localizer.Format("#LOC_Homestead_Finance_AcYears", Math.Floor(left / year))
                : Localizer.Format("#LOC_Homestead_Finance_AcDays", Math.Floor(left / day));
            return Localizer.Format("#LOC_Homestead_Finance_AcLabel", wage, term);
        }
    }
}
