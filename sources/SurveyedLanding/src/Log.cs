using System.Collections.Generic;
using UnityEngine;

namespace SurveyedLanding
{
    internal static class Log
    {
        private const string Prefix = "[SurveyedLanding] ";
        private static readonly HashSet<string> Said = new HashSet<string>();

        public static void Info(string message) => Debug.Log(Prefix + message);

        public static void Warning(string message) => Debug.LogWarning(Prefix + message);

        public static void Error(string message) => Debug.LogError(Prefix + message);

        /// <summary>An error of code that runs every frame (the window, its checks): once per key, not hundreds of times a second.</summary>
        public static void ErrorOnce(string key, string message)
        {
            if (Said.Add(key))
                Error(message + " (said once)");
        }

        public static void WarningOnce(string key, string message)
        {
            if (Said.Add(key))
                Warning(message + " (said once)");
        }
    }
}
