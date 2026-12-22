using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Homestead.Messages.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Homestead.Messages
{
    /// <summary>
    /// The screen messages log and its filter (todo/message-log-filter.md): every message of the screen's centre goes into
    /// the log of this session (MessageLog); a kind the player hid (MessageFilter, kept per saved game by MessageStore) is
    /// not shown.
    ///
    /// Two sources, both by Harmony, found by name (no Kerbalism — only the game's messages), each patch on its own (one
    /// that fails is named in KSP.log and in the window, the others work):
    /// - Kerbalism's Message.Post (its three overloads; the outermost call decides). A hidden message skips Post entirely:
    ///   not shown, not in Kerbalism's own log, and its warning or danger does not stop the time warp — as when the
    ///   vessel's message switches of Kerbalism («battery», «supply», «signal»...) are off.
    /// - The game's ScreenMessages.PostMessage, the method every PostScreenMessage ends in, styles UPPER_CENTER and
    ///   LOWER_CENTER. A hidden one is not made at all (no text object built and dropped every frame for a mod that posts
    ///   it every frame); the caller gets its own ScreenMessage back, or a new one not on the screen. Kerbalism's own
    ///   messages sent on to the game's (its setting «stock messages») are logged once, by Kerbalism's post.
    ///
    /// The vessel of a Kerbalism message: the vessel Kerbalism is stepping (Profile.Execute, Science.Update,
    /// Background.Update patched to say which), unless bold parts of the text name vessels and none of them is it; else the
    /// first vessel named in bold (text before explanation); with nothing stepped and nothing in bold, the longest vessel
    /// name (4 characters or more) standing whole in the plain text; else none (a message hidden without a vessel is hidden
    /// for every vessel: MessageFilter). The game's messages never have one.
    ///
    /// The kind (MessageKinds): the posts of Kerbalism's rules and supplies themselves by the rule's name or the resource
    /// (Rule.Execute and Supply.Execute patched to say which: one place posts the messages of every rule; what they call —
    /// a kerbal's breakdown, a part it breaks — keeps its own kind) and the severity; other Kerbalism
    /// messages by the place in the code that posted them (method and offset of the call) and the severity — Kerbalism's
    /// random wordings of one message are one kind; with the words of the text for Kerbalism's kerbal breakdowns (four
    /// events from one place) and other mods' calls. The game's messages: their words without numbers and vessel names.
    /// </summary>
    public static class MessageHub
    {
        public static readonly MessageLog Log = new MessageLog();
        public static MessageFilter Filter => MessageStore.Filter;

        /// <summary>The game's messages are caught.</summary>
        public static bool GamePatched { get; private set; }
        /// <summary>Kerbalism is installed (KERBALISM.Message found).</summary>
        public static bool KerbalismFound { get; private set; }
        /// <summary>Overloads of Kerbalism's Message.Post caught (of 3).</summary>
        public static int KerbalismPosts { get; private set; }
        /// <summary>Kerbalism's methods that say which vessel or rule is stepped, patched (of 5: Profile.Execute,
        /// Science.Update, Background.Update, Rule.Execute, Supply.Execute).</summary>
        public static int ContextPatched { get; private set; }
        /// <summary>Messages that failed to be logged this session (shown as usual; the first errors are in KSP.log).</summary>
        public static int FailedMessages { get; private set; }
        public const int ContextMethods = 5;

        static Type kerbalismMessage, kerbalismApi;
        static FieldInfo ruleName, supplyResource;
        static Func<bool> kerbalismMuted;
        static int kerbalismDepth;
        static Vessel stepping;
        /// <summary>The Kerbalism posts handled in this frame (their arguments and the stepped vessel) and what was decided: a
        /// post again in the same frame is decided the same at once. Kerbalism's TechResearched posts all its «now you have
        /// access to» lines again for every part of the game after the first match (its post loop is inside its loop over
        /// PartLoader.LoadedPartsList, KERBALISM.Callbacks, 3.43) — thousands of posts of a few texts, in turn, in one frame;
        /// each one's full handling (vessels, call site, the log) made a research in R&amp;D hang ~18 s (seen in the game
        /// 2026-11-14; 1 s without it).</summary>
        static int decidedFrame = -1;
        static readonly Dictionary<string, Decision> decided = new Dictionary<string, Decision>();

        /// <summary>What was decided of a Kerbalism post: hidden or not, and whose it is.</summary>
        struct Decision
        {
            public bool Hide;
            public MessageSeverity Severity;
            public uint Vessel;
            public string Text, Kind;
        }

        static Decision posting;
        /// <summary>Kerbalism's Message.Post runs now (a message shown): the stop of the time warp asked meanwhile is this message's
        /// (the acceptance of ships lets some of them go, Homestead.Acceptance).</summary>
        internal static bool KerbalismPosting => kerbalismDepth > 0;
        /// <summary>The severity of that message, and the vessel it is about (persistentId; 0 — none known).</summary>
        internal static MessageSeverity PostingSeverity => posting.Severity;
        internal static uint PostingVessel => posting.Vessel;
        /// <summary>Its words, plain.</summary>
        internal static string PostingText => posting.Text;
        /// <summary>Its kind (MessageKinds): «k:Supply:…» — a supply's, «k:KERBALISM.CommsMessages.…» — a link's.</summary>
        internal static string PostingKind => posting.Kind ?? "";
        /// <summary>The Rule or Supply of Kerbalism whose Execute runs now, or null.</summary>
        static object rule;
        static readonly HashSet<string> loggedErrors = new HashSet<string>();
        static readonly Assembly own = typeof(MessageHub).Assembly;
        const int PlainNameLength = 4, MaxLoggedErrors = 50;

        internal static void Patch()
        {
            var harmony = new Harmony("Homestead.Messages");
            try
            {
                var textType = AccessTools.TypeByName("ScreenMessagesText");
                var post = textType == null ? null : AccessTools.Method(typeof(ScreenMessages), "PostMessage", new[]
                {
                    typeof(ScreenMessage), typeof(string), textType, typeof(float), typeof(ScreenMessageStyle), typeof(Color),
                });
                if (post == null)
                    Debug.LogError("[Homestead] messages: ScreenMessages.PostMessage(6 arguments) not found, the game's messages are neither logged nor hidden");
                else
                {
                    harmony.Patch(post, prefix: new HarmonyMethod(typeof(MessageHub), nameof(GamePrefix)));
                    GamePatched = true;
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] messages: patch of the game's screen messages failed, they are neither logged nor hidden: " + e);
            }

            kerbalismMessage = AccessTools.TypeByName("KERBALISM.Message");
            if (kerbalismMessage == null)
            {
                Debug.Log("[Homestead] messages: no Kerbalism, only the game's screen messages are logged");
                return;
            }
            KerbalismFound = true;
            kerbalismApi = AccessTools.TypeByName("KERBALISM.API");
            try
            {
                var muted = AccessTools.Method(kerbalismMessage, "IsMuted", Type.EmptyTypes);
                if (muted != null && muted.ReturnType == typeof(bool))
                    kerbalismMuted = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), muted);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Homestead] messages: KERBALISM.Message.IsMuted not usable, messages Kerbalism mutes are logged anyway: " + e.Message);
            }

            foreach (var m in kerbalismMessage.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "Post" || m.ReturnType != typeof(void)) continue;
                var ps = m.GetParameters();
                bool known = ps.Length == 1 && ps[0].ParameterType == typeof(string)
                             || ps.Length == 2 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(string)
                             || ps.Length == 3 && ps[0].ParameterType.IsEnum && ps[1].ParameterType == typeof(string)
                                && ps[2].ParameterType == typeof(string);
                if (!known) continue;
                try
                {
                    harmony.Patch(m, prefix: new HarmonyMethod(typeof(MessageHub), nameof(KerbalismPrefix)),
                        finalizer: new HarmonyMethod(typeof(MessageHub), nameof(KerbalismFinalizer)));
                    KerbalismPosts++;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] messages: patch of {m} failed, its messages are neither logged nor hidden: {e}");
                }
            }
            if (KerbalismPosts != 3)
                Debug.LogError($"[Homestead] messages: {KerbalismPosts} of 3 overloads of KERBALISM.Message.Post patched (Kerbalism changed?)" +
                               " — messages of the others are neither logged nor hidden");

            // which vessel Kerbalism steps: its messages that do not name it (a rule of the active vessel, a science
            // transmission, an experiment in the background) belong to it
            foreach (var (typeName, method) in new[]
                     { ("KERBALISM.Profile", "Execute"), ("KERBALISM.Science", "Update"), ("KERBALISM.Background", "Update") })
                PatchContext(harmony, typeName, method, true, nameof(SteppingPrefix), nameof(SteppingFinalizer),
                    "its messages that do not name their vessel are logged without one (hidden for all vessels)");
            // which rule or supply: the kind of its messages
            var ruleType = AccessTools.TypeByName("KERBALISM.Rule");
            var supplyType = AccessTools.TypeByName("KERBALISM.Supply");
            ruleName = ruleType == null ? null : AccessTools.Field(ruleType, "name");
            supplyResource = supplyType == null ? null : AccessTools.Field(supplyType, "resource");
            if (ruleName != null)
                PatchContext(harmony, "KERBALISM.Rule", "Execute", false, nameof(RulePrefix), nameof(RuleFinalizer),
                    "rule messages get their kind by their words");
            else
                Debug.LogError("[Homestead] messages: KERBALISM.Rule.name not found — rule messages get their kind by their words");
            if (supplyResource != null)
                PatchContext(harmony, "KERBALISM.Supply", "Execute", false, nameof(RulePrefix), nameof(RuleFinalizer),
                    "supply messages get their kind by their words");
            else
                Debug.LogError("[Homestead] messages: KERBALISM.Supply.resource not found — supply messages get their kind by their words");
            Debug.Log($"[Homestead] messages: the game's screen messages {(GamePatched ? "caught" : "NOT caught")}; Kerbalism: " +
                      $"{KerbalismPosts} of 3 posts, {ContextPatched} of {ContextMethods} vessel and rule hints patched");
        }

        static void PatchContext(Harmony harmony, string typeName, string method, bool isStatic, string prefix, string finalizer, string without)
        {
            try
            {
                var t = AccessTools.TypeByName(typeName);
                MethodInfo target = null;
                if (t != null)
                    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | (isStatic ? BindingFlags.Static : BindingFlags.Instance)))
                    {
                        var ps = m.GetParameters();
                        if (m.Name == method && m.DeclaringType == t && ps.Length > 0 && ps[0].ParameterType == typeof(Vessel))
                            target = target == null ? m : throw new AmbiguousMatchException($"two {typeName}.{method}(Vessel, ...)");
                    }
                if (target == null)
                {
                    Debug.LogError($"[Homestead] messages: {typeName}.{method}(Vessel, ...) not found — {without}");
                    return;
                }
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(MessageHub), prefix),
                    finalizer: new HarmonyMethod(typeof(MessageHub), finalizer));
                ContextPatched++;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] messages: patch of {typeName}.{method} failed — {without}: {e}");
            }
        }

        // ---- Kerbalism

        public static void SteppingPrefix(Vessel __0, out Vessel __state)
        {
            __state = stepping;
            stepping = __0;
        }

        public static void SteppingFinalizer(Vessel __state) => stepping = __state;

        // Rule.Execute and Supply.Execute run for every vessel and rule many times a second: only the object is kept, its
        // name is read when it posts
        public static void RulePrefix(object __instance, out object __state)
        {
            __state = rule;
            rule = __instance;
        }

        public static void RuleFinalizer(object __state) => rule = __state;

        /// <summary>The outermost Post decides; false — the message is hidden (Post skipped).</summary>
        public static bool KerbalismPrefix(MethodBase __originalMethod, object[] __args, out bool __state)
        {
            __state = false;
            if (kerbalismDepth > 0) return true;
            var what = new Decision { Severity = MessageSeverity.None };
            if (Time.frameCount != decidedFrame)
            {
                decided.Clear();
                decidedFrame = Time.frameCount;
            }
            string key = PostKey(__args);
            if (key != null && decided.TryGetValue(key, out var was))
                what = was;   // the same post again in this frame: decided already, logged once
            else
            {
                try
                {
                    if (kerbalismMuted == null || !kerbalismMuted())
                        OnKerbalism(__originalMethod, __args, ref what);
                }
                catch (Exception e)
                {
                    FailedMessages++;
                    LogOnce("Kerbalism message not logged (shown as usual)", e);
                }
                if (key != null) decided[key] = what;
            }
            if (what.Hide) return false;
            posting = what;
            kerbalismDepth++;
            __state = true;
            return true;
        }

        public static void KerbalismFinalizer(bool __state)
        {
            if (__state) kerbalismDepth--;
        }

        /// <summary>A post's arguments and the vessel Kerbalism steps now, as one text; null — no arguments.</summary>
        static string PostKey(object[] args)
        {
            if (args == null) return null;
            var sb = new System.Text.StringBuilder();
            foreach (var a in args) sb.Append(a).Append('\u0001');
            return sb.Append(stepping != null ? stepping.persistentId : 0u).ToString();
        }

        static void OnKerbalism(MethodBase post, object[] args, ref Decision what)
        {
            MessageStore.Follow();
            var severity = MessageSeverity.None;
            string text, sub = "";
            var n = post.GetParameters().Length;
            if (n == 3)
            {
                severity = (MessageSeverity)Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
                text = args[1] as string;
                sub = args[2] as string;
            }
            else
            {
                text = args[0] as string;
                if (n == 2) sub = args[1] as string;
            }
            text = text ?? "";
            sub = sub ?? "";

            var vessel = KerbalismVessel(text, sub);
            var name = vessel != null ? (vessel.isEVA ? vessel.GetDisplayName() : vessel.vesselName) : "";
            var names = string.IsNullOrEmpty(name) ? null : new[] { name };
            string kind, loose = null;
            var (site, fromData) = CallSite();
            // the rule's name only for the rule's own posts: Rule.Execute also calls Misc.Breakdown (a kerbal's breakdown,
            // and a rage breaks a part — Reliability posts that), which must keep their own kinds
            var data = site != null && (site.StartsWith("KERBALISM.Rule.") || site.StartsWith("KERBALISM.Supply.")) ? RuleKey() : null;
            if (data != null)
                kind = MessageKinds.Kerbalism(data, false, severity, text, sub, names);
            else
            {
                kind = MessageKinds.Kerbalism(site, fromData, severity, text, sub, names);
                loose = MessageKinds.KerbalismLoose(site, severity, text, sub, names);
            }
            uint id = vessel != null ? vessel.persistentId : 0;
            what.Severity = severity;
            what.Vessel = id;
            what.Text = MessageText.Plain(text);
            what.Kind = kind;
            what.Hide = Record(kind, loose, id, name, MessageSource.Kerbalism, severity, MessageText.Plain(text), MessageText.Plain(sub));
        }

        /// <summary>«Rule:name» or «Supply:resource» of the Rule or Supply posting now, or null.</summary>
        static string RuleKey()
        {
            if (rule == null) return null;
            if (ruleName != null && ruleName.DeclaringType.IsInstanceOfType(rule))
                return "Rule:" + (ruleName.GetValue(rule) as string ?? "?");
            if (supplyResource != null && supplyResource.DeclaringType.IsInstanceOfType(rule))
                return "Supply:" + (supplyResource.GetValue(rule) as string ?? "?");
            return null;
        }

        /// <summary>See the class: the stepped vessel, the vessel in bold, the vessel in the plain text, or null.</summary>
        static Vessel KerbalismVessel(string text, string sub)
        {
            var bold = MessageText.BoldParts(text);
            bold.AddRange(MessageText.BoldParts(sub));
            var vessels = FlightGlobals.fetch != null ? FlightGlobals.Vessels : null;
            Vessel named = null;
            bool steppedNamed = false, anyNamed = false;
            if (vessels != null)
                foreach (var part in bold)
                {
                    Vessel found = null;
                    foreach (var v in vessels)
                    {
                        if (v == null || v.vesselName != part) continue;
                        if (found == null || v.loaded && !found.loaded) found = v;   // a loaded one sent it, likely
                    }
                    if (found == null) continue;
                    anyNamed = true;
                    if (stepping != null && stepping.vesselName == part) steppedNamed = true;
                    if (named == null) named = found;
                }
            if (stepping != null && (!anyNamed || steppedNamed)) return stepping;
            if (named != null || vessels == null || stepping != null) return named;
            // the longest name of at least PlainNameLength characters standing whole in the text (a short name could be
            // a word of the message); a loaded vessel first among those of one name
            var plain = MessageText.Plain(text) + "\n" + MessageText.Plain(sub);
            foreach (var v in vessels)
            {
                var n = v?.vesselName;
                if (n == null || n.Length < PlainNameLength || !MessageText.ContainsName(plain, n)) continue;
                if (named == null || n.Length > named.vesselName.Length || n == named.vesselName && v.loaded && !named.loaded)
                    named = v;
            }
            return named;
        }

        /// <summary>
        /// Method and offset of the call in the code that called Kerbalism's Post (frames of Harmony, of the reflection, of
        /// Kerbalism's Message and API and of this mod skipped). The game's Mono keeps no IL offsets (0 in every frame,
        /// seen in the game: two posts of one method with one severity would be one kind), so the offset of the call in the
        /// method's machine code tells the places of a method apart («n» before it). It was the same across a restart; it
        /// moves when Kerbalism is updated or a Harmony patch on the calling method comes or goes (a patched method is a
        /// new copy) — then a hidden kind is found again by its loose kind (MessageKinds.KerbalismLoose). fromData: the
        /// words of the text count — another mod (it may post all its messages from one helper), Kerbalism's kerbal
        /// breakdowns (Misc: four events from one place), its rules and supplies when Rule.Execute or Supply.Execute could
        /// not be patched, or no offset at all.
        /// </summary>
        static (string site, bool fromData) CallSite()
        {
            var trace = new StackTrace(1, false);
            for (int i = 0; i < trace.FrameCount; i++)
            {
                var frame = trace.GetFrame(i);
                if (frame == null) continue;
                // a method patched by Harmony runs as a generated copy: its frame is asked for the original
                MethodBase m;
                try
                {
                    m = Harmony.GetOriginalMethodFromStackframe(frame) ?? frame.GetMethod();
                }
                catch (Exception e)
                {
                    LogOnce("the original of a patched method in the stack not found (the kind may differ from usual)", e);
                    m = frame.GetMethod();
                }
                var t = m?.DeclaringType;
                if (t == null || t.Assembly == own || t.Assembly.IsDynamic || t == kerbalismMessage || t == kerbalismApi) continue;
                var ns = t.Namespace ?? "";
                if (ns.StartsWith("System") || ns.StartsWith("HarmonyLib") || ns.StartsWith("MonoMod")) continue;
                var il = frame.GetILOffset();
                var native = frame.GetNativeOffset();
                var at = il > 0 ? il.ToString(CultureInfo.InvariantCulture)
                    : native > 0 ? "n" + native.ToString(CultureInfo.InvariantCulture) : null;
                var kerbalism = ns == "KERBALISM";
                var fromData = !kerbalism || t.Name == "Misc" || t.Name == "Rule" || t.Name == "Supply" || at == null;
                return ($"{t.FullName}.{m.Name}@{at ?? "?"}", fromData);
            }
            return (null, true);
        }

        // ---- the game

        /// <summary>Set while the autopauses post their message: it goes into the log, but a kind hidden by the player does not
        /// keep it off the screen — a stop of the time warp is never silent (todo/autopause-tz.md).</summary>
        internal static bool NeverHide;

        /// <summary>A message of the game as it came, and what it is (a mod posting one text every frame asks once).</summary>
        sealed class GameMessage
        {
            public string Kind, Plain, Shape;
        }

        static readonly Dictionary<string, GameMessage> gameMessages = new Dictionary<string, GameMessage>();
        const int GameMessagesKept = 256;

        /// <summary>Before PostMessage(current, msg, textPrefab, duration, style, color): false — hidden, not posted; the
        /// caller gets <paramref name="__0"/> (taken off the screen if it was on it) or a new message not on the screen.</summary>
        public static bool GamePrefix(ScreenMessage __0, string __1, float __3, ScreenMessageStyle __4, Color __5, ref ScreenMessage __result)
        {
            if (kerbalismDepth > 0 || __4 != ScreenMessageStyle.UPPER_CENTER && __4 != ScreenMessageStyle.LOWER_CENTER
                || string.IsNullOrEmpty(__1)) return true;
            try
            {
                MessageStore.Follow();
                if (!gameMessages.TryGetValue(__1, out var g))
                {
                    if (gameMessages.Count >= GameMessagesKept) gameMessages.Clear();
                    var plain = MessageText.Plain(__1);
                    gameMessages[__1] = g = new GameMessage
                    {
                        Kind = MessageKinds.Game(plain, VesselNamesIn(plain)), Plain = plain, Shape = MessageLog.ShapeOf(plain, ""),
                    };
                }
                if (!Record(g.Kind, null, 0, "", MessageSource.Game, MessageSeverity.None, g.Plain, "", g.Shape, !NeverHide)) return true;
                if (__0 != null) ScreenMessages.RemoveMessage(__0);
                __result = __0 ?? new ScreenMessage(__1, __3, __4) { color = __5 };
                return false;
            }
            catch (Exception e)
            {
                FailedMessages++;
                LogOnce("game screen message not logged (shown as usual)", e);
                return true;
            }
        }

        /// <summary>Names of vessels (PlainNameLength characters or more) standing whole in the text.</summary>
        static List<string> VesselNamesIn(string plain)
        {
            var names = new List<string>();
            if (FlightGlobals.fetch == null) return names;
            foreach (var v in FlightGlobals.Vessels)
            {
                var n = v?.vesselName;
                if (n != null && n.Length >= PlainNameLength && MessageText.ContainsName(plain, n)) names.Add(n);
            }
            return names;
        }

        // ----

        /// <summary>Into the log; true — the kind is hidden for this vessel (the caller keeps it off the screen). A kind
        /// hidden before Kerbalism moved its code is found by its loose kind, and takes the new kind (saved, logged).</summary>
        static bool Record(string kind, string loose, uint vessel, string vesselName, MessageSource source, MessageSeverity severity,
                           string text, string sub, string shape = null, bool canHide = true)
        {
            if (text.Length == 0 && sub.Length == 0) return false;
            var hidden = canHide ? Filter.Find(kind, vessel) : null;
            if (hidden == null && loose != null && canHide)
            {
                hidden = Filter.FindLoose(loose, vessel);
                if (hidden != null)
                {
                    Debug.Log($"[Homestead] messages: hidden kind «{hidden.Kind}» found again as «{kind}» by its words (Kerbalism or " +
                              "a patch on its method moved the code); the hidden kind now has the new one");
                    Filter.Rekey(hidden, kind);
                    hidden = Filter.Find(kind, vessel);
                    MessageStore.Save();
                }
            }
            if (hidden != null) hidden.Count++;
            Log.Add(kind, loose, vessel, vesselName, source, severity, text, sub, Time.realtimeSinceStartup, hidden != null, shape);
            return hidden != null;
        }

        /// <summary>Hide or show again the kind of a row; the file is written at once (a failure: MessageStore.Failed,
        /// shown in the window).</summary>
        public static void SetHidden(LogRow row, bool hide)
        {
            if (row == null) return;
            if (hide) Filter.Hide(row.Kind, row.Loose, row.Vessel, row.VesselName, row.Text);
            else Filter.Show(row.Kind, row.Vessel);
            MessageStore.Save();
        }

        public static void Show(HiddenKind h)
        {
            if (h == null) return;
            Filter.Show(h.Kind, h.Vessel);
            MessageStore.Save();
        }

        static void LogOnce(string what, Exception e)
        {
            var key = what + "|" + e.GetType().FullName + "|" + e.Message + "|" + e.TargetSite;
            if (loggedErrors.Count < MaxLoggedErrors && loggedErrors.Add(key)) Debug.LogError($"[Homestead] messages: {what}: {e}");
        }
    }

    /// <summary>Patches once all mods are loaded (Kerbalism's types are there by the main menu).</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class MessageHubStart : MonoBehaviour
    {
        void Awake()
        {
            try
            {
                MessageHub.Patch();
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] messages: patching failed, the screen messages log is off: " + e);
            }
            finally
            {
                Destroy(this);
            }
        }
    }
}
