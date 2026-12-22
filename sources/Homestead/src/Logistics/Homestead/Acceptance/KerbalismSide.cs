using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Acceptance.Core;
using UnityEngine;

namespace Homestead.Acceptance
{
    /// <summary>
    /// Kerbalism for the acceptance of ships (todo/accept-tz.md, Д8-1), by name, without a reference: the brokers of a resource, the
    /// radiation and the storms, the doses of the crew — and two Harmony patches: the step of a vessel's resources
    /// (VesselResources.Sync, a postfix: the brokers and the amounts are of one step) and the stop of the time warp by its messages
    /// (Lib.StopWarp called from Message.Post, Cr2-6). Any of it missing — the acceptance is not offered (<see cref="Missing"/> says
    /// why), the rest of the game goes on.
    /// </summary>
    internal static class KerbalismSide
    {
        const string RadiationRule = "radiation";

        /// <summary>Why the acceptance cannot work with this Kerbalism; null — it can.</summary>
        internal static string Missing { get; private set; } = "not started";

        static Func<Vessel, string, List<KeyValuePair<string[], double>>> brokers;
        static Func<Vessel, double> habitatRadiation, shielding;
        static Func<Vessel, bool> magnetosphere, stormIncoming, stormInProgress, stormAhead, stormHere;
        static MethodInfo kerbal;
        static MethodInfo ruleOf;
        static FieldInfo problem;
        static FieldInfo rules, processes;

        internal static void Patch()
        {
            try
            {
                var api = AccessTools.TypeByName("KERBALISM.API");
                if (api == null)
                {
                    Missing = "Kerbalism is not installed";
                    Debug.Log("[Homestead] acceptance: no Kerbalism — ships are not accepted into nodes");
                    return;
                }
                brokers = Call<Func<Vessel, string, List<KeyValuePair<string[], double>>>>(api, "ResourceBrokers", typeof(Vessel), typeof(string));
                habitatRadiation = Call<Func<Vessel, double>>(api, "HabitatRadiation", typeof(Vessel));
                shielding = Call<Func<Vessel, double>>(api, "Shielding", typeof(Vessel));
                magnetosphere = Call<Func<Vessel, bool>>(api, "Magnetosphere", typeof(Vessel));
                stormIncoming = Call<Func<Vessel, bool>>(api, "StormIncoming", typeof(Vessel));
                stormInProgress = Call<Func<Vessel, bool>>(api, "StormInProgress", typeof(Vessel));
                stormAhead = Call<Func<Vessel, bool>>(Type("KERBALISM.Storm"), "Incoming", typeof(Vessel));
                stormHere = Call<Func<Vessel, bool>>(Type("KERBALISM.Storm"), "InProgress", typeof(Vessel));
                kerbal = Method(Type("KERBALISM.DB"), "Kerbal", typeof(string));
                ruleOf = Method(Type("KERBALISM.KerbalData"), "Rule", typeof(string));
                problem = Field(Type("KERBALISM.RuleData"), "problem");
                var profile = Type("KERBALISM.Profile");
                rules = Field(profile, "rules");
                processes = Field(profile, "processes");

                var harmony = new Harmony("Homestead.Acceptance");
                harmony.Patch(Method(Type("KERBALISM.VesselResources"), "Sync", typeof(Vessel), Type("KERBALISM.VesselData"), typeof(double)),
                    postfix: new HarmonyMethod(typeof(KerbalismSide), nameof(SyncPostfix)));
                harmony.Patch(Method(Type("KERBALISM.Lib"), "StopWarp", typeof(double)),
                    prefix: new HarmonyMethod(typeof(KerbalismSide), nameof(StopWarpPrefix)));
                Missing = null;
                Debug.Log("[Homestead] acceptance: Kerbalism's resource step and warp stops patched");
            }
            catch (Exception e)
            {
                Missing = e.Message;
                Debug.LogError($"[Homestead] acceptance: Kerbalism changed — ships are not accepted into nodes: {e}");
            }
        }

        static Type Type(string name) => AccessTools.TypeByName(name) ?? throw new TypeLoadException(name + " not found");

        static MethodInfo Method(Type t, string name, params Type[] args) =>
            AccessTools.Method(t, name, args) ?? throw new MissingMethodException(t.FullName, name);

        static FieldInfo Field(Type t, string name) =>
            AccessTools.Field(t, name) ?? throw new MissingFieldException(t.FullName, name);

        static T Call<T>(Type t, string name, params Type[] args) where T : Delegate =>
            (T)Delegate.CreateDelegate(typeof(T), Method(t, name, args));

        static void SyncPostfix(Vessel v, double elapsed_s) => AcceptanceRun.Stepped(v, elapsed_s);

        /// <summary>False — the stop asked by a message of Kerbalism is let go (AcceptanceRun.KeepsWarp); any other stop goes on.</summary>
        static bool StopWarpPrefix() => !Messages.MessageHub.KerbalismPosting || !AcceptanceRun.KeepsWarp();

        // ------------------------------------------------------------------ reading

        internal static List<KeyValuePair<string[], double>> Brokers(Vessel v, string resource) => brokers(v, resource);

        /// <summary>The dose a kerbal gets aboard, a second (the units of the rule «radiation»: rad).</summary>
        internal static double DoseRate(Vessel v) => Math.Max(0, habitatRadiation(v) * (1 - shielding(v)));

        /// <summary>A solar storm reaches the ship, or is on its way: outside a magnetosphere (Br2-1).</summary>
        internal static bool Storm(Vessel v, bool incomingToo) =>
            !magnetosphere(v) && (stormInProgress(v) || incomingToo && stormIncoming(v));

        /// <summary>A storm was announced where the vessel is, or has begun (by the storm itself: the vessel's own data may be a step
        /// behind the message).</summary>
        internal static bool StormAt(Vessel v) => stormAhead(v) || stormHere(v);

        static bool noRadiation;

        /// <summary>The thresholds of the rule «radiation» (warning, danger, death), low to high; empty — the profile has no such rule.</summary>
        static double[] Thresholds(out double variance)
        {
            variance = 0;
            var rule = (rules.GetValue(null) as IEnumerable)?.Cast<object>().FirstOrDefault(r => Text(r, "name") == RadiationRule);
            if (rule == null)
            {
                if (!noRadiation) Debug.LogError("[Homestead] acceptance: Kerbalism's profile has no rule «radiation» — the dose of the crew is not watched during a measurement");
                noRadiation = true;
                return new double[0];
            }
            variance = Number(rule, "variance");
            return new[] { Number(rule, "warning_threshold"), Number(rule, "danger_threshold"), Number(rule, "fatal_threshold") };
        }

        static string Text(object o, string field) => Field(o.GetType(), field).GetValue(o) as string;
        static double Number(object o, string field) => Convert.ToDouble(Field(o.GetType(), field).GetValue(o));

        static double Dose(ProtoCrewMember c) => (double)problem.GetValue(ruleOf.Invoke(kerbal.Invoke(null, new object[] { c.name }), new object[] { RadiationRule }));

        /// <summary>The next threshold over the dose of every kerbal aboard, by name: what must not be passed (Br2-1).</summary>
        internal static Dictionary<string, double> DoseLimits(Vessel v)
        {
            var limits = new Dictionary<string, double>(StringComparer.Ordinal);
            var levels = Thresholds(out _);
            foreach (var c in v.GetVesselCrew())
            {
                double dose = Dose(c);
                double next = levels.Where(t => t > dose).DefaultIfEmpty(double.PositiveInfinity).Min();
                limits[c.name] = next;
            }
            return limits;
        }

        /// <summary>The kerbal whose dose passes a limit of <paramref name="limits"/> after <paramref name="seconds"/> more here (0 —
        /// has passed it); null — none. The dose then and the limit are told.</summary>
        internal static ProtoCrewMember OverDose(Vessel v, Dictionary<string, double> limits, double seconds, out double dose, out double limit)
        {
            dose = limit = 0;
            double variance = 0;
            if (seconds > 0) Thresholds(out variance);
            double more = seconds > 0 ? DoseRate(v) * seconds * (1 + variance) : 0;
            ProtoCrewMember worst = null;
            foreach (var c in v.GetVesselCrew())
            {
                if (!limits.TryGetValue(c.name, out double l)) continue;
                double d = Dose(c) + more;
                if (d < l || worst != null && d - l <= dose - limit) continue;
                worst = c;
                dose = d;
                limit = l;
            }
            return worst;
        }

        /// <summary>A process of Kerbalism as it calls it in the game's language, with a capital; null — it has no such name.</summary>
        internal static string ProcessTitle(string name)
        {
            var process = (processes?.GetValue(null) as IEnumerable)?.Cast<object>().FirstOrDefault(p => Text(p, "name") == name);
            string title = process == null ? null : KSP.Localization.Localizer.Format(Text(process, "title") ?? "");
            return string.IsNullOrEmpty(title) || title.StartsWith("#") ? null : char.ToUpper(title[0]) + title.Substring(1);
        }

        /// <summary>The names of Kerbalism's processes (its profile).</summary>
        internal static List<string> Processes() =>
            (processes.GetValue(null) as IEnumerable)?.Cast<object>().Select(p => Text(p, "name")).ToList() ?? new List<string>();
    }
}
