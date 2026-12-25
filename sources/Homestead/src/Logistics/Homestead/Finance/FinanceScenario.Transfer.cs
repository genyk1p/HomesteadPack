using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The transfer of builders to space (ФН26; todo/finance-module-tz.md Ф-13): the button at the ship and construction
    /// departments. The rule and its numbers are <see cref="Transfers"/>; here the brigade is hired into the Astronaut
    /// Complex (seven kerbals 0★, free: the severance is the price) and the money moves. The kerbals come first: if the game
    /// refuses one, the ones made are taken back and nothing is charged.
    /// </summary>
    public partial class FinanceScenario
    {
        /// <summary>Free places in the Astronaut Complex now: the stock limit of its level − the active crew (the same check
        /// as the hiring window).</summary>
        public static int ComplexRoom()
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null || GameVariables.Instance == null) return 0;
            int limit = GameVariables.Instance.GetActiveCrewLimit(
                ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.AstronautComplex));
            return Math.Max(0, limit - roster.GetActiveCrewCount());
        }

        /// <summary>More crew than the Complex holds already: a guest counts in it, so his coming home asks this, not for a free place (rules_training.txt ТУ15, Br2-6).</summary>
        public static bool ComplexOver()
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            return roster != null && GameVariables.Instance != null
                   && roster.GetActiveCrewCount() > GameVariables.Instance.GetActiveCrewLimit(ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.AstronautComplex));
        }

        /// <summary>What «перевести в космос» would do now for this department (the window's grey button and its tip).</summary>
        public TransferResult TransferCheck(Dept d) =>
            Transfers.Check(Model, State(d), ComplexRoom(), Funding.Instance?.Funds ?? 0, WolfDebt, d == Dept.Ship ? ShipReserve() : 0);

        /// <summary>The brigade's traits the game does not have (a broken install: Homestead's Kolonists.cfg missing).</summary>
        public static List<string> MissingBrigadeTraits() =>
            Transfers.Brigade.Distinct()
                .Where(t => GameDatabase.Instance?.ExperienceConfigs?.GetExperienceTraitConfig(t) == null).ToList();

        /// <summary>
        /// «Перевести в космос» (ФН26) for "ship" or "construction": the department loses its points, the sum falls by the
        /// same share, the severance is charged at once (a line of the month, as a cut's severance) and seven kerbals 0★
        /// come to the Astronaut Complex. Returns "" when done, else why not (English, for KSP.log and MCP; the window
        /// checks first and says it in the player's language).
        /// </summary>
        public string TransferToSpace(string dept)
        {
            if (!Finances.Enabled) return "finance module off";
            if (Funding.Instance == null || HighLogic.CurrentGame?.CrewRoster == null) return "no Funding or crew roster in this game";
            var st = Depts.FirstOrDefault(x => Core.Depts.Id(x.Kind) == dept);
            if (st == null) return "unknown department " + dept;
            var missing = MissingBrigadeTraits();
            if (missing.Count > 0)
            {
                Debug.LogError($"[Homestead] finance: the brigade cannot be hired, the game has no traits {string.Join(", ", missing)}");
                return "no kerbal traits " + string.Join(", ", missing);
            }
            double now = Now();
            Grow(now);
            var r = Transfers.Check(Model, st, ComplexRoom(), Funding.Instance.Funds, WolfDebt,
                st.Kind == Dept.Ship ? ShipReserve() : 0);   // СЕР29
            if (!r.Allowed)
            {
                Debug.Log($"[Homestead] finance: transfer of {dept} refused: {r.Refusal} (output {r.PaidBefore:F2}, " +
                          $"Complex room {r.ComplexRoom}, funds + WOLF debt {r.Room:F0}, severance {r.Severance:F0})");
                return "refused: " + r.Refusal;
            }

            var roster = HighLogic.CurrentGame.CrewRoster;
            var hired = new List<ProtoCrewMember>();
            try
            {
                // «Kerbal experience» off in the difficulty settings: the game counts everyone as level 5 (as the hiring window).
                bool experience = HighLogic.CurrentGame.Parameters.CustomParams<GameParameters.AdvancedParams>()
                    .KerbalExperienceEnabled(HighLogic.CurrentGame.Mode);
                foreach (string trait in Transfers.Brigade)
                {
                    var k = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                    if (k == null) throw new InvalidOperationException("the roster gave no new kerbal");
                    hired.Add(k);
                    KerbalRoster.SetExperienceTrait(k, trait);
                    k.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                    k.experience = experience ? 0 : 9999;
                    k.experienceLevel = experience ? 0 : 5;
                }
            }
            catch (Exception e)
            {
                var stayed = new List<string>();
                foreach (var k in hired)
                {
                    bool removed = false;
                    try { removed = roster.Remove(k); }
                    catch (Exception e2) { Debug.LogError($"[Homestead] finance: {k?.name} of a failed transfer: {e2.Message}"); }
                    if (!removed) stayed.Add(k?.name);
                }
                Debug.LogError($"[Homestead] finance: transfer of {dept}: the brigade not hired, nothing charged: {e}" +
                               (stayed.Count > 0 ? $"; stayed in the roster for free: {string.Join(", ", stayed)}" : ""));
                return "the brigade not hired: " + e.Message + (stayed.Count > 0 ? "; stayed: " + string.Join(", ", stayed) : "");
            }

            // A guard only: the check keeps funds ≥ severance (the WOLF debt counts only against a minus WOLF lines made,
            // Payday.Debt), so the transfer itself never takes the account below zero.
            AllowNegativeAccount();
            OwnFunds(-r.Severance);
            var line = new MoneyLine { Time = now, Article = "transfer_" + dept, Amount = -r.Severance, Note = $"{st.Sum:F0} -> {r.SumAfter:F0}" };
            AddJournal(line);
            DuringMonth.Add(line);   // the next payday's report, as a cut's severance (ФН11)
            Debug.Log($"[Homestead] finance: {dept} builders to space: output {r.PaidBefore:F3} -> {r.PaidAfter:F3}, sum {st.Sum:F0} -> " +
                      $"{r.SumAfter:F0}, severance {r.Severance:F0}; brigade {string.Join(", ", hired.Select(k => $"{k.name} ({k.trait})"))}");
            double from = st.Sum;
            Diagnostics.CareerEvents.Fire("dept_transfer", () => Diagnostics.CareerEvents.F("dept", dept, "from", from,
                "to", r.SumAfter, "severance", r.Severance, "paid_before", r.PaidBefore, "paid_after", r.PaidAfter,
                "kerbals", hired.Select(k => (object)$"{k.name} ({k.trait})").ToList()));
            st.Paid = r.PaidAfter;
            st.Sum = r.SumAfter;
            return "";
        }
    }
}
