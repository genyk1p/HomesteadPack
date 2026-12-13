using UnityEngine;

namespace ClearAlarmNames
{
    internal static class Log
    {
        private const string Prefix = "[ClearAlarmNames] ";

        public static void Info(string message) => Debug.Log(Prefix + message);

        public static void Warning(string message) => Debug.LogWarning(Prefix + message);

        public static void Error(string message) => Debug.LogError(Prefix + message);
    }
}
