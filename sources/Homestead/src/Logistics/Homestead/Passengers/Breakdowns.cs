using System;
using System.Linq;
using Homestead.Passengers.Core;
using Homestead.Routes.Core;
using HarmonyLib;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// The breakdowns of passengers (ECONOMY.md Б11, П22; порция 5-3): a Harmony postfix on Kerbalism's Misc.Breakdown(Vessel,
    /// ProtoCrewMember) — the stress rule calls it for a random breakdown or an overload, on a loaded vessel or in the background.
    /// A kerbal who is a passenger of a sample on its way to B (its recorder's sample «Out», his name among its passengers; read
    /// from the modules of a loaded vessel or from the saved module of an unloaded one) gets the breakdown into the scenario's log
    /// (PassengersScenario.Breakdowns) when it counts — the stress was at or above the warning threshold (SeatRules.BreakdownCounts,
    /// the threshold read from the rule). The sample counts its passengers' entries at B. Without Kerbalism nothing is patched.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class Breakdowns : MonoBehaviour
    {
        const string RecorderModule = "Homestead_TransporterModule";

        void Start()
        {
            try
            {
                var misc = AccessTools.TypeByName("KERBALISM.Misc");
                if (misc == null)
                {
                    Debug.Log("[Homestead] passengers: no Kerbalism — breakdowns of passengers are not counted");
                    return;
                }
                var breakdown = AccessTools.Method(misc, "Breakdown", new[] { typeof(Vessel), typeof(ProtoCrewMember) });
                if (breakdown == null)
                {
                    Debug.LogWarning("[Homestead] passengers: Kerbalism's Misc.Breakdown(Vessel, ProtoCrewMember) not found — breakdowns of " +
                                     "passengers are not counted");
                    return;
                }
                new Harmony("Homestead.Passengers.Breakdowns").Patch(breakdown, postfix: new HarmonyMethod(typeof(Breakdowns), nameof(Postfix)));
                Debug.Log("[Homestead] passengers: breakdowns of passengers on the way to B are counted (Kerbalism's Misc.Breakdown)");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: Kerbalism's Misc.Breakdown not patched — breakdowns of passengers are not counted: {e}");
            }
        }

        static void Postfix(object[] __args)
        {
            try
            {
                var v = __args.Length > 0 ? __args[0] as Vessel : null;
                var c = __args.Length > 1 ? __args[1] as ProtoCrewMember : null;
                if (v == null || c == null || c.type != ProtoCrewMember.KerbalType.Crew || !PassengerOnTheWay(v, c.name))
                    return;
                var rules = KerbalismHealth.Rules(c.name, true, out bool failed);
                double now = Planetarium.GetUniversalTime();
                if (rules == null || rules.Count == 0)
                {
                    // the breakdown came from a rule: unreadable now — counted, as it cannot be judged in his favour
                    Debug.LogError($"[Homestead] passengers: a breakdown of the passenger {c.name} aboard {v.vesselName}: his stress not " +
                                   $"read ({(failed ? "failed" : "no rule that makes breakdowns")}) — counted");
                    Record(v, c, now, double.NaN);
                    return;
                }
                bool counts = rules.Any(r => SeatRules.BreakdownCounts(r.Problem, r.Warning));
                double stress = rules.Max(r => r.Problem);
                Debug.Log($"[Homestead] passengers: a breakdown of the passenger {c.name} aboard {v.vesselName} at stress {stress:F3} " +
                          $"(warning {string.Join("/", rules.Select(r => r.Warning.ToString("F2")).ToArray())}): " +
                          (counts ? "counted — the sample opens no seats" : "forgiven (below the warning threshold)"));
                if (counts)
                    Record(v, c, now, stress);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: a breakdown not checked for passengers: {e}");
            }
        }

        static void Record(Vessel v, ProtoCrewMember c, double now, double stress)
        {
            var scenario = PassengersScenario.Instance;
            if (scenario == null)
            {
                Debug.LogError($"[Homestead] passengers: PassengersScenario not loaded — the breakdown of {c.name} is not recorded");
                return;
            }
            scenario.Breakdowns.Add(c.name, now, double.IsNaN(stress) ? 0 : stress);
            if (v.loaded)
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_PAX_BREAKDOWN_COUNTED", c.displayName, v.vesselName),
                    8f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>The kerbal is a passenger of a sample of this vessel on its way to B (its recorder's sample «Out»).</summary>
        public static bool PassengerOnTheWay(Vessel v, string name)
        {
            if (v.loaded)
                return v.FindPartModulesImplementing<Homestead_TransporterModule>()
                    .Any(m => m != null && m.RecordsSample && m.Sample.Phase == SamplePhase.Out && m.Pax.Passengers.Contains(name));
            var pv = v.protoVessel;
            if (pv == null)
                return false;
            foreach (var part in pv.protoPartSnapshots)
                foreach (var module in part.modules)
                {
                    if (module.moduleName != RecorderModule)
                        continue;
                    var sample = module.moduleValues?.GetNode("SAMPLE");
                    if (sample == null || sample.GetValue("phase") != SamplePhase.Out.ToString())
                        continue;
                    var passengers = (sample.GetValue("paxPassengers") ?? "").Split('|');
                    if (passengers.Contains(name))
                        return true;
                }
            return false;
        }

        // ------------------------------------------------------------ MCP (tests)

        /// <summary>Tests: Kerbalism's own breakdown of the kerbal aboard the active vessel (Misc.Breakdown — the postfix runs).
        /// «ok» or why not.</summary>
        public static string McpBreakdown(string name) => McpBreakdownOn(null, name);

        /// <summary>Tests: as <see cref="McpBreakdown"/> aboard the vessel with the id (Guid "N"; null or "" — the active one),
        /// loaded or not.</summary>
        public static string McpBreakdownOn(string vesselId, string name)
        {
            var v = string.IsNullOrEmpty(vesselId) ? FlightGlobals.ActiveVessel
                : FlightGlobals.Vessels.FirstOrDefault(x => x != null && x.id.ToString("N") == vesselId);
            var k = v?.GetVesselCrew().FirstOrDefault(c => c.name == name);
            if (k == null)
                return v == null ? "no such vessel" : $"not aboard {v.vesselName} (loaded {v.loaded})";
            var m = AccessTools.Method(AccessTools.TypeByName("KERBALISM.Misc"), "Breakdown", new[] { typeof(Vessel), typeof(ProtoCrewMember) });
            if (m == null)
                return "no Misc.Breakdown";
            try
            {
                m.Invoke(null, new object[] { v, k });
                return "ok";
            }
            catch (Exception e)
            {
                return "failed: " + (e.InnerException ?? e).Message;
            }
        }

        /// <summary>Tests: the log of counted breakdowns, «name UT stress».</summary>
        public static string McpLog()
        {
            var s = PassengersScenario.Instance;
            if (s == null)
                return "no scenario";
            return s.Breakdowns.Entries.Count == 0 ? "none"
                : string.Join("; ", s.Breakdowns.Entries.Select(e => $"{e.Name} {e.UT:F0} {e.Stress:F3}").ToArray());
        }
    }
}
