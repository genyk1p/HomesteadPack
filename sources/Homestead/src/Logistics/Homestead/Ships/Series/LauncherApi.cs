using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Homestead.Ships.Series
{
    /// <summary>
    /// LauncherRating's API (todo/serial-tz.md Н-1; rules СЕР31): Homestead needs LauncherRating 0.2.0 or newer for new launchers
    /// and the disposable route. Bound by name through reflection, as KerbinNuclearBan (NuclearCargo.cs): assembly
    /// «LauncherRating», type «LauncherRating.Api», field ApiVersion ≥ 1, the members by their exact signatures (only types of the
    /// game and .NET). Missing or older (0.1.1 has no ApiVersion) — <see cref="Available"/> false, a line in KSP.log, and the
    /// editor says once a game «new launchers and the disposable route are off»; the series of launchers already known goes on
    /// (the marks of a «Merge» are checked against the copies in the scenario, the folder is not needed).
    /// </summary>
    internal static class LauncherApi
    {
        const int MinVersion = 1;

        static bool looked;
        static Func<ShipConstruct, ICollection<Part>, int> rateCarried;
        static Func<string> lastWhy;
        static Action<string, Func<ShipConstruct, string>> addSaveCheck;
        static EventInfo launcherSaved;
        static Func<ConfigNode, uint, int, string, string> writeLauncher;
        static Func<string, int> tonnesOf;
        static Func<string> folder;

        /// <summary>What was found, for the message and the log: "" — all bound.</summary>
        public static string Missing { get; private set; } = "";

        public static bool Available
        {
            get
            {
                Bind();
                return Missing.Length == 0;
            }
        }

        static void Bind()
        {
            if (looked) return;
            looked = true;
            try
            {
                var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "LauncherRating")?.assembly;
                var type = assembly?.GetType("LauncherRating.Api");
                if (assembly == null) Missing = "not installed";
                else if (type == null) Missing = "no LauncherRating.Api (0.1.x)";
                else
                {
                    var versionField = type.GetField("ApiVersion", BindingFlags.Public | BindingFlags.Static);
                    int version = versionField?.IsLiteral == true ? Convert.ToInt32(versionField.GetRawConstantValue())
                        : versionField != null ? Convert.ToInt32(versionField.GetValue(null)) : 0;
                    if (version < MinVersion) Missing = $"ApiVersion {version} (need {MinVersion})";
                    else
                    {
                        rateCarried = Make<Func<ShipConstruct, ICollection<Part>, int>>(type, "RateCarried");
                        lastWhy = Make<Func<string>>(type, "LastWhy");
                        addSaveCheck = Make<Action<string, Func<ShipConstruct, string>>>(type, "AddSaveCheck");
                        writeLauncher = Make<Func<ConfigNode, uint, int, string, string>>(type, "WriteLauncher");
                        tonnesOf = Make<Func<string, int>>(type, "TonnesOf");
                        folder = Make<Func<string>>(type, "Folder");
                        launcherSaved = type.GetEvent("LauncherSaved", BindingFlags.Public | BindingFlags.Static);
                        if (launcherSaved?.EventHandlerType != typeof(Action<string, ShipConstruct, int>)) launcherSaved = null;
                        var lost = new List<string>();
                        if (rateCarried == null) lost.Add("RateCarried");
                        if (lastWhy == null) lost.Add("LastWhy");
                        if (addSaveCheck == null) lost.Add("AddSaveCheck");
                        if (writeLauncher == null) lost.Add("WriteLauncher");
                        if (tonnesOf == null) lost.Add("TonnesOf");
                        if (folder == null) lost.Add("Folder");
                        if (launcherSaved == null) lost.Add("LauncherSaved");
                        if (lost.Count > 0) Missing = "no " + string.Join(", ", lost) + " of the expected signature";
                    }
                }
            }
            catch (Exception e)
            {
                Missing = "not bound: " + e.Message;
                Debug.LogError($"[Homestead] series: LauncherRating's API not bound — new launchers and the disposable route are off: {e}");
            }
            if (Missing.Length == 0)
                Debug.Log("[Homestead] series: LauncherRating's API found — launchers saved by it get a series (todo/serial-tz.md)");
            else
                Debug.LogWarning($"[Homestead] series: LauncherRating 0.2.0 or newer is needed ({Missing}) — new launchers and the " +
                                 "disposable route are off; the series of known launchers goes on");
        }

        static T Make<T>(Type type, string name) where T : class
        {
            var invoke = typeof(T).GetMethod("Invoke");
            var args = invoke.GetParameters().Select(p => p.ParameterType).ToArray();
            var m = type.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, args, null);
            if (m == null || m.ReturnType != invoke.ReturnType) return null;
            return Delegate.CreateDelegate(typeof(T), m, false) as T;
        }

        /// <summary>Tonnes the editor's vessel lifts with <paramref name="carried"/> as its payload; −1 — refused (<see cref="LastWhy"/>)
        /// or no API.</summary>
        public static int RateCarried(ShipConstruct ship, ICollection<Part> carried) => Available ? rateCarried(ship, carried) : -1;

        public static string LastWhy() => Available ? lastWhy() ?? "" : "";

        public static void AddSaveCheck(string owner, Func<ShipConstruct, string> check)
        {
            if (Available) addSaveCheck(owner, check);
        }

        /// <summary>Listens to LauncherSaved; false — no API.</summary>
        public static bool ListenSaved(Action<string, ShipConstruct, int> handler)
        {
            if (!Available) return false;
            launcherSaved.AddEventHandler(null, handler);
            return true;
        }

        public static string WriteLauncher(ConfigNode craft, uint topPersistentId, int tonnes, string extraLine) =>
            Available ? writeLauncher(craft, topPersistentId, tonnes, extraLine) : null;

        /// <summary>Tonnes of a rating line in a description (−1 — none or no API).</summary>
        public static int TonnesOf(string description) => Available ? tonnesOf(description) : -1;

        /// <summary>saves/&lt;save&gt;/Ships/VAB/rocket; null — no API.</summary>
        public static string Folder() => Available ? folder() : null;
    }
}
