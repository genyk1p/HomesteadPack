using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// Д-fin-14 (todo/finance-module-tz.md; Э9в, T19, ИГР-2): no money for a ship that will not leave Kerbin. KerbinNuclearBan
    /// locks the engines and RCS of a vessel on Kerbin's surface with radioactive cargo or antimatter aboard; the list must not
    /// take the price of a queueing, a maintenance, a top-up or a launch for such a ship. Its own rule is asked
    /// (KerbinNuclearBan.LaunchCheck, 0.4.0+: kinds that block, minAmount, sealed fuel, items at any depth, the crew's
    /// pockets), by name through reflection — Homestead does not depend on it: without it (or with an older one) nothing blocks a
    /// ship or a passenger. A parcel of a warehouse place leaving Kerbin's surface (7.4) is the other way: without the check
    /// (0.5.2+) it does not leave (ИГР-2).
    /// A virtual flight of passengers (П37, порция 5-4б) asks about a kerbal's personal inventory (0.5.0+): from Kerbin's surface
    /// nothing that blocks a launch, down to it nothing a landing is punished for.
    /// </summary>
    internal static class NuclearCargo
    {
        const int Lines = 6;
        static bool looked, lookedKerbal;
        static Func<IEnumerable<Part>, IEnumerable<ProtoCrewMember>, int, string> ofParts;
        static Func<ConfigNode, IEnumerable<ProtoCrewMember>, int, string> ofCraft;
        static Func<ProtoCrewMember, int, string> kerbalOut, kerbalIn;
        /// <summary>Kerbals whose check failed, logged once each: the routes window asks twice a second.</summary>
        static readonly HashSet<string> kerbalFailed = new HashSet<string>();

        static bool Available
        {
            get
            {
                if (looked) return ofParts != null && ofCraft != null;
                looked = true;
                try
                {
                    var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "KerbinNuclearBan")?.assembly;
                    var type = assembly?.GetType("KerbinNuclearBan.LaunchCheck");
                    var p = type?.GetMethod("BlockingParts", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(IEnumerable<Part>), typeof(IEnumerable<ProtoCrewMember>), typeof(int) }, null);
                    var c = type?.GetMethod("BlockingCraft", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(ConfigNode), typeof(IEnumerable<ProtoCrewMember>), typeof(int) }, null);
                    if (p != null && c != null)
                    {
                        ofParts = (Func<IEnumerable<Part>, IEnumerable<ProtoCrewMember>, int, string>)Delegate.CreateDelegate(
                            typeof(Func<IEnumerable<Part>, IEnumerable<ProtoCrewMember>, int, string>), p);
                        ofCraft = (Func<ConfigNode, IEnumerable<ProtoCrewMember>, int, string>)Delegate.CreateDelegate(
                            typeof(Func<ConfigNode, IEnumerable<ProtoCrewMember>, int, string>), c);
                    }
                    if (assembly == null)
                        Debug.Log("[Homestead] ships: KerbinNuclearBan not installed — no cargo check before the list takes money");
                    else if (type == null)
                        Debug.LogWarning("[Homestead] ships: KerbinNuclearBan without LaunchCheck (older than 0.4.0) — no cargo check before the list takes money");
                    else if (ofParts == null || ofCraft == null)
                        Debug.LogWarning("[Homestead] ships: KerbinNuclearBan's LaunchCheck has no BlockingParts / BlockingCraft of the expected " +
                                         "signature (another version) — no cargo check before the list takes money");
                    else
                        Debug.Log("[Homestead] ships: KerbinNuclearBan found — a ship it would keep on Kerbin is refused before the list takes money (Д-fin-14)");
                }
                catch (Exception e)
                {
                    ofParts = null;
                    ofCraft = null;
                    Debug.LogError($"[Homestead] ships: KerbinNuclearBan's LaunchCheck not bound — no cargo check: {e}");
                }
                return ofParts != null && ofCraft != null;
            }
        }

        static bool KerbalAvailable
        {
            get
            {
                if (lookedKerbal) return kerbalOut != null && kerbalIn != null;
                lookedKerbal = true;
                try
                {
                    var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "KerbinNuclearBan")?.assembly;
                    var type = assembly?.GetType("KerbinNuclearBan.LaunchCheck");
                    var o = type?.GetMethod("BlockingKerbal", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(ProtoCrewMember), typeof(int) }, null);
                    var i = type?.GetMethod("LandingKerbal", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(ProtoCrewMember), typeof(int) }, null);
                    if (o != null && i != null && o.ReturnType == typeof(string) && i.ReturnType == typeof(string))
                    {
                        kerbalOut = (Func<ProtoCrewMember, int, string>)Delegate.CreateDelegate(typeof(Func<ProtoCrewMember, int, string>), o);
                        kerbalIn = (Func<ProtoCrewMember, int, string>)Delegate.CreateDelegate(typeof(Func<ProtoCrewMember, int, string>), i);
                    }
                    if (assembly == null)
                        Debug.Log("[Homestead] passengers: KerbinNuclearBan not installed — no inventory check of passengers to and from Kerbin");
                    else if (kerbalOut == null || kerbalIn == null)
                        Debug.LogWarning("[Homestead] passengers: KerbinNuclearBan without LaunchCheck.BlockingKerbal / LandingKerbal (older than " +
                                         "0.5.0, or another signature) — no inventory check of passengers to and from Kerbin (П37)");
                    else
                        Debug.Log("[Homestead] passengers: KerbinNuclearBan found — a passenger's inventory is checked on flights from and to Kerbin's surface (П37)");
                }
                catch (Exception e)
                {
                    kerbalOut = kerbalIn = null;
                    Debug.LogError($"[Homestead] passengers: KerbinNuclearBan's kerbal check not bound — no inventory check of passengers: {e}");
                }
                return kerbalOut != null && kerbalIn != null;
            }
        }

        /// <summary>П37: what of <paramref name="kerbal"/>'s personal inventory may not leave Kerbin (<paramref name="leaving"/>) or
        /// come down to it, as lines; null — nothing, KerbinNuclearBan not there (or older), or the check failed: <paramref
        /// name="failed"/> then (logged) — a flight must not go unchecked.</summary>
        public static string OfKerbal(ProtoCrewMember kerbal, bool leaving, out bool failed)
        {
            failed = false;
            if (kerbal == null || !KerbalAvailable) return null;
            try
            {
                return (leaving ? kerbalOut : kerbalIn)(kerbal, 3);
            }
            catch (Exception e)
            {
                failed = true;
                if (kerbalFailed.Add(kerbal.name))
                    Debug.LogError($"[Homestead] passengers: KerbinNuclearBan's check of {kerbal.name}'s inventory failed — his flights are " +
                                   $"refused (logged once): {e}");
                return null;
            }
        }

        static bool lookedSnapshot;
        static Func<ConfigNode, int, int, string> ofSnapshot;
        static readonly HashSet<string> snapshotFailed = new HashSet<string>();

        /// <summary>
        /// 7.4 (todo/pieces-tz.md П6, ИГР-2): what of a warehouse place (its snapshot, items at any depth) may not leave Kerbin as a
        /// parcel (a stack of <paramref name="quantity"/> copies), as lines; null — nothing. <paramref name="missing"/> —
        /// KerbinNuclearBan is not there or older than 0.5.2; <paramref name="failed"/> — its check threw (logged): the parcel must
        /// not leave Kerbin either way (the check is mandatory, ИГР-2).
        /// </summary>
        public static string OfSnapshot(ConfigNode part, int quantity, out bool missing, out bool failed)
        {
            missing = failed = false;
            if (!lookedSnapshot)
            {
                lookedSnapshot = true;
                try
                {
                    var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "KerbinNuclearBan")?.assembly;
                    var m = assembly?.GetType("KerbinNuclearBan.LaunchCheck")?.GetMethod("BlockingSnapshot", BindingFlags.Public | BindingFlags.Static,
                        null, new[] { typeof(ConfigNode), typeof(int), typeof(int) }, null);
                    if (m != null && m.ReturnType == typeof(string))
                        ofSnapshot = (Func<ConfigNode, int, int, string>)Delegate.CreateDelegate(typeof(Func<ConfigNode, int, int, string>), m);
                    if (ofSnapshot == null)
                        Debug.LogWarning("[Homestead] parcels: KerbinNuclearBan " + (assembly == null ? "not installed" : "without LaunchCheck.BlockingSnapshot (older than 0.5.2)") +
                                         " — no parcel leaves Kerbin's surface (its cargo cannot be checked, ИГР-2)");
                }
                catch (Exception e)
                {
                    ofSnapshot = null;
                    Debug.LogError($"[Homestead] parcels: KerbinNuclearBan's snapshot check not bound — no parcel leaves Kerbin's surface: {e}");
                }
            }
            if (ofSnapshot == null)
            {
                missing = true;
                return null;
            }
            try
            {
                return ofSnapshot(part, Math.Max(1, quantity), Lines);
            }
            catch (Exception e)
            {
                failed = true;
                // the parcels' window asks twice a second: said once a part and error
                if (snapshotFailed.Add((part?.GetValue("name") ?? "?") + "|" + e.Message))
                    Debug.LogError($"[Homestead] parcels: KerbinNuclearBan's check of {part?.GetValue("name")} failed — it does not leave Kerbin (logged once): {e}");
                return null;
            }
        }

        /// <summary>The editor's ship (its parts; the crew goes with it only at the launch, ФН37): the cargo that keeps it on
        /// Kerbin as lines, or null. A check that throws is logged and lets the ship pass: the lock on the pad stays.</summary>
        public static string OfParts(IEnumerable<Part> parts) => Ask("the editor's ship", () => ofParts(parts, null, Lines));

        /// <summary>A ship of the list (its craft) and, at the launch, its crew: as <see cref="OfParts"/>.</summary>
        public static string OfCraft(ConfigNode craft, IEnumerable<ProtoCrewMember> crew = null) =>
            Ask("a ship of the list", () => ofCraft(craft, crew, Lines));

        static string Ask(string what, Func<string> check)
        {
            if (!Available) return null;
            try
            {
                return check();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: KerbinNuclearBan's cargo check of {what} failed — it passes (the lock on the pad stays): {e}");
                return null;
            }
        }

        /// <summary>One line for a refusal in the list's window (the cargo lines joined).</summary>
        public static string Short(string blocking) =>
            Localizer.Format("#LOC_Homestead_Ships_NuclearShort", blocking.Replace("\n", "; "));

        /// <summary>The cargo as one of the game's pre-flight tests: a failed test that may not be passed (no proceed option).</summary>
        public static PreFlightTests.IPreFlightTest Test(string blocking) => new CargoTest(blocking);

        sealed class CargoTest : PreFlightTests.IPreFlightTest
        {
            readonly string blocking;

            public CargoTest(string blocking) => this.blocking = blocking;

            public bool Test() => blocking == null;
            public string GetWarningTitle() => Localizer.Format("#LOC_Homestead_Ships_NuclearTitle");
            public string GetWarningDescription() => Localizer.Format("#LOC_Homestead_Ships_NuclearText", blocking ?? "");
            public string GetProceedOption() => null;
            public string GetAbortOption() => Localizer.Format("#LOC_Homestead_Ships_AskClose");
        }
    }
}
