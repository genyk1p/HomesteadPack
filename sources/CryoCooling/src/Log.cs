using System.Collections.Generic;
using UnityEngine;

namespace CryoCooling
{
    internal static class Log
    {
        private const string Prefix = "[CryoCooling] ";

        public static void Info(string message) => Debug.Log(Prefix + message);

        public static void Warning(string message) => Debug.LogWarning(Prefix + message);

        public static void Error(string message) => Debug.LogError(Prefix + message);

        private static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>
        /// An error from code that runs every physics frame (Kerbalism callbacks, Harmony patches): each distinct
        /// <paramref name="key"/> is logged once per game session, so KSP.log is not flooded. At most 100 keys.
        /// </summary>
        public static void WarningOnce(string key, string message)
        {
            if (Logged.Count >= 100 || !Logged.Add(key))
                return;
            Warning(message);
        }

        public static void ErrorOnce(string key, string message)
        {
            if (Logged.Count >= 100 || !Logged.Add(key))
                return;
            Error(message + " (further errors of this kind are not logged)");
        }
    }
}
