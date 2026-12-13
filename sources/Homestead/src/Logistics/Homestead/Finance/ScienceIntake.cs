using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// Science goes to the science department's queue instead of R&amp;D (todo/finance-module-tz.md, Ф-5; rules_finance.txt
    /// ФН14; as Bureaucracy 1.8.14 did, Bureaucracy.decompiled.cs:1838-1845 and 2783-2830, MIT, Finance/NOTICE.txt):
    /// stock science (OnScienceRecieved, 0.1 and more — Kerbalism fires 0.01 for a finished subject when it does not credit) is
    /// taken back from R&amp;D and queued; Kerbalism is told not to credit science (KERBALISM.API.preventScienceCrediting) and
    /// to report it (subjectsReceivedEventEnabled, onSubjectsReceived), which is queued too. The queue credits R&amp;D as the
    /// department studies (FinanceScenario). With the finance module off, Kerbalism credits as usual again. Kerbalism is found
    /// by assembly name at run time: without it only the stock path works, with a warning in KSP.log. Handlers are instance
    /// methods: KSP's EventData.Add throws on a static one (memory: GameEvents — instance methods only).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class ScienceIntake : MonoBehaviour
    {
        static FieldInfo preventCrediting, eventEnabled;
        EventData<List<ScienceSubject>, List<double>> kerbalismEvent;
        bool kerbalismTried, kerbalismHooked;
        bool? applied;
        float checkedAt = -100;

        void Awake()
        {
            DontDestroyOnLoad(this);
            GameEvents.OnScienceRecieved.Add(OnScience);
            GameEvents.onGameStateLoad.Add(OnGameLoad);
        }

        /// <summary>A game was loaded: set Kerbalism's crediting for it on the next frame (not a second later, when Kerbalism
        /// may already have credited R&amp;D itself), and forget science buffered for another game.</summary>
        void OnGameLoad(ConfigNode _)
        {
            checkedAt = -100;
            applied = null;
            pending.Clear();
        }

        void OnDestroy()
        {
            GameEvents.OnScienceRecieved.Remove(OnScience);
            GameEvents.onGameStateLoad.Remove(OnGameLoad);
            if (kerbalismHooked) kerbalismEvent.Remove(OnKerbalismScience);
        }

        /// <summary>Keep Kerbalism's crediting in step with the switch of the loaded game (checked once a second).</summary>
        void Update()
        {
            if (Time.realtimeSinceStartup - checkedAt < 1f) return;
            checkedAt = Time.realtimeSinceStartup;
            bool want = HighLogic.LoadedScene != GameScenes.MAINMENU && HighLogic.LoadedScene != GameScenes.LOADING && Finances.Enabled;
            if (applied == want) return;
            applied = want;
            SetKerbalism(want);
        }

        void SetKerbalism(bool take)
        {
            if (!kerbalismTried)
            {
                kerbalismTried = true;
                try
                {
                    var asm = AssemblyLoader.loadedAssemblies.FirstOrDefault(a =>
                        a.name == "Kerbalism" || a.name.StartsWith("Kerbalism1", StringComparison.Ordinal));
                    var api = asm?.assembly.GetType("KERBALISM.API");
                    preventCrediting = api?.GetField("preventScienceCrediting", BindingFlags.Static | BindingFlags.Public);
                    eventEnabled = api?.GetField("subjectsReceivedEventEnabled", BindingFlags.Static | BindingFlags.Public);
                    kerbalismEvent = api?.GetField("onSubjectsReceived", BindingFlags.Static | BindingFlags.Public)?.GetValue(null)
                        as EventData<List<ScienceSubject>, List<double>>;
                    if (asm == null)
                        Debug.Log("[Homestead] finance: no Kerbalism, science comes the stock way only");
                    else if (preventCrediting == null || eventEnabled == null || kerbalismEvent == null)
                        Debug.LogWarning("[Homestead] finance: Kerbalism found without its science API (KERBALISM.API) — " +
                                         "Kerbalism science goes to R&D directly, not to the science department");
                    else
                    {
                        kerbalismEvent.Add(OnKerbalismScience);
                        kerbalismHooked = true;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] finance: Kerbalism science API not reachable ({e.Message}) — its science goes to R&D directly");
                }
            }
            if (!kerbalismHooked) return;
            try
            {
                preventCrediting.SetValue(null, take);
                eventEnabled.SetValue(null, take);
                Debug.Log($"[Homestead] finance: Kerbalism science {(take ? "goes to the science department" : "credited by Kerbalism")}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: cannot switch Kerbalism science crediting: {e.Message}");
            }
        }

        void OnScience(float science, ScienceSubject subject, ProtoVessel vessel, bool reverseEngineered)
        {
            if (!Finances.Enabled || science < 0.1f || subject == null) return;
            var s = FinanceScenario.Instance;
            if (s == null || ResearchAndDevelopment.Instance == null) return;
            ResearchAndDevelopment.Instance.AddScience(-science, TransactionReasons.ScienceTransmission);
            // ПИ15 (todo/trials-tz.md, Т7): a reactor license's experiment has its own negligible science — not queued; the
            // license's science comes by the share of its data home (Trials.ReactorTrials)
            if (IsTrialSubject(subject)) return;
            s.AddScience(subject.id, Discovery.DiscoveryScience.TopicTitle(subject.id, subject.title), science);
        }

        /// <summary>Kerbalism science that came while no FinanceScenario was loaded (a scene change): Kerbalism did not credit
        /// it, so it waits here for the next scene's scenario instead of being lost.</summary>
        static readonly List<KeyValuePair<ScienceSubject, double>> pending = new List<KeyValuePair<ScienceSubject, double>>();

        void OnKerbalismScience(List<ScienceSubject> subjects, List<double> values)
        {
            if (subjects == null || values == null) return;
            if (!Finances.Enabled)
            {
                // The switch went off within the second before Kerbalism's flags follow it: Kerbalism did not credit this
                // science, so R&D gets it directly instead of losing it.
                double sum = 0;
                for (int i = 0; i < values.Count; i++) sum += Math.Max(0, values[i]);
                if (sum > 0 && ResearchAndDevelopment.Instance != null)
                    ResearchAndDevelopment.Instance.AddScience((float)sum, TransactionReasons.ScienceTransmission);
                return;
            }
            for (int i = 0; i < subjects.Count && i < values.Count; i++)
                if (subjects[i] != null && !IsTrialSubject(subjects[i]))   // ПИ15: see OnScience
                    pending.Add(new KeyValuePair<ScienceSubject, double>(subjects[i], values[i]));
            Flush();
        }

        static bool IsTrialSubject(ScienceSubject subject) =>
            subject.id != null && subject.id.StartsWith(Trials.FieldTrials.ScienceIdPrefix, StringComparison.Ordinal);

        static void Flush()
        {
            var s = FinanceScenario.Instance;
            if (s == null || pending.Count == 0) return;
            foreach (var p in pending) s.AddScience(p.Key.id, Discovery.DiscoveryScience.TopicTitle(p.Key.id, p.Key.title), p.Value);
            pending.Clear();
        }

        void LateUpdate()
        {
            if (pending.Count > 0 && Finances.Enabled) Flush();
        }
    }
}
