using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Colonies.Core;
using Homestead.Finance;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using Homestead.Routes;
using HarmonyLib;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Colonies
{
    /// <summary>
    /// Ф-20 (rules_finance.txt ФН48–ФН56): a resident leaves his node, and a kerbal of the Space Center settles into a node on Kerbin's
    /// surface without a ship.
    /// Leaving: only one whose crew points no working module uses; his points go, the point of reputation his settling gave goes back, his
    /// wages are booked up to now, his service term goes on from where it stood. The kerbal comes back into the roster as he was kept
    /// (Resident.Kerbal). From a node on Kerbin's surface he is at the Space Center at once (a free place in the Astronaut Complex), his
    /// bed and life support free; from any other he is a guest of the node (Passengers.Guests) on the same bed and life support: he leaves on a
    /// ticket or aboard a ship, and his health is a guest's: reset after 30 days of rest in the node, else the copy kept when he settled (at the
    /// Space Center Kerbalism's own data stay: it resets whoever is at home).
    /// </summary>
    public static class Unsettling
    {
        const string Habitation = "Habitation", LifeSupport = "LifeSupport";

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Live_" + key, args);

        static KerbalRoster Roster => HighLogic.CurrentGame?.CrewRoster;

        /// <summary>The node is on Kerbin's surface: who leaves it is at the Space Center at once.</summary>
        public static bool AtHome(IDepot depot) => Places.IsHomeSurfaceDepot(depot.Body, depot.Biome);

        static int Free(IDepot depot, string resource) => Math.Max(0, depot.GetResources().FirstOrDefault(r => r.ResourceName == resource)?.Available ?? 0);

        // ------------------------------------------------------------ leaving

        /// <summary>Why he cannot leave the node now, for the player; null — he can. <paramref name="asGuest"/> — he stays in the node as a
        /// guest (always so away from Kerbin's surface).</summary>
        public static string LeaveRefusal(Depot depot, Resident r, bool asGuest)
        {
            if (!r.Crew) return L("NotCrew");
            if (r.Kerbal == null || !r.Whole) return L("Unread");
            string points = r.Trait + Homestead_CrewModule.CREW_RESOURCE_SUFFIX;
            // А8, ФН57: a medic's points held for the settlement's needs do not hold him
            int lack = UnsettleRules.Lacking(r.Points, Free(depot, points) + Settlements.Lets(depot, points));
            if (lack > 0) return L("NeedPoints", lack, Residents.TraitTitle(r.Trait));
            var same = Roster?[r.Name];
            if (same != null && same.type != ProtoCrewMember.KerbalType.Applicant) return L("SameName", r.Name);
            if (asGuest)
            {
                if (!PassengersScenario.IsLoaded) return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
                // at home a guest is only a way round a full Complex: without a terminal he would sit there with no way off (the Space Center
                // itself has no guests at all)
                if (AtHome(depot) && (depot.Biome == "KSC" || !PassengersScenario.HasTerminal(depot.Body, depot.Biome))) return L("NoRoom");
                if (r.NoLifeSupport && Free(depot, LifeSupport) < 1) return L("NoLife");
            }
            else if (FinanceScenario.ComplexRoom() < 1)
                return depot.Biome != "KSC" && PassengersScenario.HasTerminal(depot.Body, depot.Biome) ? L("NoRoomGuest") : L("NoRoom");
            return null;
        }

        /// <summary>He leaves the node. Null — done (<paramref name="said"/> — what to tell the player), else why not: nothing changed.</summary>
        public static string Leave(Depot depot, Resident r, bool asGuest, out string said)
        {
            said = null;
            asGuest |= !AtHome(depot);
            string why = LeaveRefusal(depot, r, asGuest);
            if (why != null) return why;
            double now = Planetarium.GetUniversalTime();
            bool homeWorld = depot.Body == FlightGlobals.GetHomeBodyName();
            string node = depot.Body + ":" + depot.Biome, points = r.Trait + Homestead_CrewModule.CREW_RESOURCE_SUFFIX;
            ProtoCrewMember k;
            try
            {
                k = new ProtoCrewMember(HighLogic.CurrentGame.Mode, r.Kerbal.CreateCopy(), ProtoCrewMember.KerbalType.Crew);
                if (k.name != r.Name) throw new InvalidOperationException($"the kept node is of «{k.name}»");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] colonies: {r.Name} of {node} could not be made anew from his kept node, he stays: {e}");
                return L("Unread");
            }
            FinanceScenario.Instance?.BookDepotWages(now, true);   // what he has earned so far, before he is off the list
            Settlements.LetGo(depot, points, r.Points);
            if (!(depot.NegotiateProvider(new Dictionary<string, int> { [points] = -r.Points }) is OkNegotiationResult))
            {
                Settlements.Book(depot);
                return L("NeedPoints", r.Points, Residents.TraitTitle(r.Trait));
            }
            var need = new Dictionary<string, int>();
            if (!asGuest)
            {
                need[Habitation] = -1;
                if (!r.NoLifeSupport) need[LifeSupport] = -1;
            }
            else if (r.NoLifeSupport) need[LifeSupport] = 1;   // a guest holds both
            if (need.Count > 0 && !(depot.NegotiateConsumer(need) is OkNegotiationResult))
            {
                depot.NegotiateProvider(new Dictionary<string, int> { [points] = r.Points });
                Settlements.Book(depot);
                Debug.LogError($"[Homestead] colonies: {r.Name} of {node}: his bed and life support not changed, he stays");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            var roster = Roster;
            var namesake = roster[r.Name];
            if (namesake != null) roster.Remove(namesake);   // an applicant the game gave the free name: not hired, nobody misses him
            k.rosterStatus = ProtoCrewMember.RosterStatus.Available;
            k.seat = null;
            k.seatIdx = -1;
            // the term before the roster takes him: the finance module gives a term of its own to whoever it does not know
            double retireAt = UnsettleRules.RetireAt(r.RetireAt, r.SettledAt, now, homeWorld);
            var fin = FinanceScenario.Instance;
            if (fin != null && !double.IsNaN(retireAt))
                fin.Crew.Records[r.Name] = new CrewRecord
                {
                    Name = r.Name, HiredAt = double.IsNaN(r.HiredAt) ? now : UnsettleRules.HiredAt(r.HiredAt, r.RetireAt, retireAt), RetireAt = retireAt, LengthenedAt = r.LengthenedAt,
                };
            Enroll(roster, k);
            depot.RemoveResident(r);
            Settlements.Book(depot);   // another medic of the settlement may be free for the needs
            if (fin != null && !r.NoLifeSupport) fin.FedByNode(r.Name, r.SettledAt, now);
            CrewBook.StartFlight(r.Name);   // the flight that brought him is long over: the years in the node are none
            if (asGuest)
            {
                RouteCrew.OnAssignment(k);
                // his 30 days of rest go from the settling (ФН53)
                var guest = new Guest { Name = r.Name, Body = depot.Body, Biome = depot.Biome, SinceUT = r.SettledAt, RestSinceUT = r.SettledAt, Health = r.Kerbalism };
                // a building bare now held the rest since it stands (bare times already over are recorded nowhere)
                if (Radiation.BermSites.HoldsRest(depot.Body, depot.Biome))
                    guest.RestHeldUT = UnsettleRules.RestHeldAt(r.SettledAt, depot.Modules.Where(m => m.Berm == Radiation.Core.Berm.Unshielded).Min(m => m.Ut));
                PassengersScenario.Instance.GuestList.Add(guest);
            }
            else RouteCrew.OffAssignment(k);
            if (r.Rep > 0 && Reputation.Instance != null)
                Reputation.Instance.SetReputation((float)UnsettleRules.RepAfter(Reputation.Instance.reputation, r.Rep), TransactionReasons.None);
            Debug.Log($"[Homestead] colonies: {r.Name} ({r.Trait} {r.Level}, {r.Points} crew points) left {node} after " +
                      $"{(now - r.SettledAt) / Fleets.DaySeconds:F1} days {(asGuest ? "as its guest" : "for the Space Center")}; reputation −{r.Rep:0.###}, term " +
                      $"{(double.IsNaN(retireAt) ? "unknown" : $"ends at UT {retireAt:F0}")}, health {(!asGuest ? "as Kerbalism has it" : r.Kerbalism != null ? "kept" : "none")}");
            Diagnostics.CareerEvents.Fire("unsettle", () => Diagnostics.CareerEvents.F("kerbal", r.Name, "node", node, "points", r.Points, "guest", asGuest));
            said = asGuest ? L("LeftGuest", k.displayName, node) : L("LeftHome", k.displayName, node);
            return null;
        }

        /// <summary>Into the roster under his own name. The stock AddCrewMember refuses a first name that any other name holds («Bob» beside
        /// «Bobby»): then as it does, by hand.</summary>
        static void Enroll(KerbalRoster roster, ProtoCrewMember k)
        {
            if (roster.AddCrewMember(k)) return;
            var kerbals = AccessTools.Field(typeof(KerbalRoster), "kerbals")?.GetValue(roster) as DictionaryValueList<string, ProtoCrewMember>
                ?? throw new MissingFieldException("KerbalRoster", "kerbals");
            KerbalRoster.SetExperienceTrait(k);
            GameEvents.onKerbalAdded.Fire(k);
            kerbals.Add(k.name, k);
            GameEvents.onKerbalAddComplete.Fire(k);
        }

        // ------------------------------------------------------------ settling

        /// <summary>ФН54: why someone of these may not settle by his service term, for the player; null — all may.</summary>
        public static string TermRefusal(IEnumerable<Resident> crew)
        {
            var m = Finances.Model;
            if (m == null || !Finances.Enabled) return null;
            double now = Planetarium.GetUniversalTime(), year = KSPUtil.dateTimeFormatter.Year;
            bool aevumin = Aevumin.AevuminRules.Active;
            var old = crew.Where(r => r.Crew && !UnsettleRules.TermAllows(now, r.HiredAt, r.RetireAt, aevumin, m.SettleMinTermShare, m.SettleMinYears, year))
                .Select(r => r.Name).ToList();
            if (old.Count == 0) return null;
            return aevumin ? L("TermYears", string.Join(", ", old.ToArray()), m.SettleMinYears.ToString("0.#")) : L("TermShare", string.Join(", ", old.ToArray()), (m.SettleMinTermShare * 100).ToString("0"));
        }

        /// <summary>ФН49: the kerbals at the Space Center free to settle.</summary>
        public static List<ProtoCrewMember> AtSpaceCenter() =>
            Roster == null ? new List<ProtoCrewMember>()
                : Roster.Crew.Where(k => k.rosterStatus == ProtoCrewMember.RosterStatus.Available && !k.inactive).OrderBy(k => k.trait, StringComparer.Ordinal)
                    .ThenByDescending(k => k.experienceLevel).ThenBy(k => k.name, StringComparer.Ordinal).ToList();

        /// <summary>ФН48: on Kerbin's surface a resident needs a bed only; life support is booked where the node has it free.</summary>
        static bool TakesLife(IDepot depot) => Free(depot, LifeSupport) > 0;

        /// <summary>Why the kerbal of the Space Center cannot settle into this node of Kerbin's surface now; null — he can.</summary>
        public static string JoinRefusal(Depot depot, ProtoCrewMember k)
        {
            if (!AtHome(depot)) return L("NotHome");
            if (Free(depot, Habitation) < 1) return L("NoBed");
            var one = Residents.Of(new[] { k }, out string failed, false);
            if (one == null) return failed;
            one[0].NoLifeSupport = !TakesLife(depot);
            return TermRefusal(one) ?? FinanceScenario.SettleRefusal(one, true);   // asked twice a second for everyone in the window
        }

        /// <summary>ФН49: a kerbal of the Space Center settles into the node at once, without a ship. Null — done.</summary>
        public static string Join(Depot depot, ProtoCrewMember k, out string said)
        {
            said = null;
            if (k == null || !AtSpaceCenter().Contains(k)) return L("NotFree", k?.displayName ?? "?");
            string why = JoinRefusal(depot, k);
            if (why != null) return why;
            var one = Residents.Of(new[] { k }, out string failed);
            if (one == null) return failed;
            var r = one[0];
            r.NoLifeSupport = !TakesLife(depot);
            var need = new Dictionary<string, int> { [Habitation] = 1 };
            if (!r.NoLifeSupport) need[LifeSupport] = 1;
            if (!(depot.Negotiate(need, new Dictionary<string, int> { [r.Trait + Homestead_CrewModule.CREW_RESOURCE_SUFFIX] = r.Points }) is OkNegotiationResult))
                return L("NoBed");
            string title = k.displayName;
            try
            {
                Poof.Expunge(k);
            }
            finally
            {
                // the same as a ship's crew, also when the erasing failed half way (Settle looks whether he is gone); no reputation on Kerbin
                Residents.Settle(depot, one, true);
            }
            said = L("Joined", title, depot.Body + ":" + depot.Biome);
            return null;
        }
    }
}
