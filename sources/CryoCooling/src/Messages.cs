using System;
using HarmonyLib;

namespace CryoCooling
{
    /// <summary>
    /// A message to the player through Kerbalism's Message.Post(text, subtext): shown on screen and added to Kerbalism's
    /// message history (only this overload and the Severity one record it; Post(string) only queues the screen entry),
    /// which matters for vessels the player is not looking at. Kerbalism drops it when its messages are muted.
    /// Without Kerbalism (or if that overload is gone) — a stock screen message, with one line in KSP.log saying so.
    /// </summary>
    internal static class Messages
    {
        private static Action<string, string> _kerbalismPost;
        private static bool _looked;

        public static void Post(string title, string text)
        {
            if (!_looked)
            {
                _looked = true;
                var post = AccessTools.Method("KERBALISM.Message:Post", new[] { typeof(string), typeof(string) });
                if (post != null)
                    _kerbalismPost = (Action<string, string>)Delegate.CreateDelegate(typeof(Action<string, string>), post);
                else
                    Log.Warning("KERBALISM.Message.Post(string, string) not found: messages go to the screen only");
            }
            try
            {
                if (_kerbalismPost != null)
                {
                    _kerbalismPost(title, text);
                    return;
                }
            }
            catch (Exception e)
            {
                Log.Warning($"Kerbalism message failed, shown on screen from now on: {e.Message}");
                _kerbalismPost = null;
            }
            ScreenMessages.PostScreenMessage(title + ": " + text, 8f, ScreenMessageStyle.UPPER_CENTER);
        }
    }
}
