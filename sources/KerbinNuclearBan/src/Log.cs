using UnityEngine;

namespace KerbinNuclearBan
{
    internal static class Log
    {
        private const string Prefix = "[KerbinNuclearBan] ";

        public static void Info(string message) => Debug.Log(Prefix + message);

        public static void Warning(string message) => Debug.LogWarning(Prefix + message);

        public static void Error(string message) => Debug.LogError(Prefix + message);
    }
}
