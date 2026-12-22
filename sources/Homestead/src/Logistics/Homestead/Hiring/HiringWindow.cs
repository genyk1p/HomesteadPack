using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI;
using KSP.Localization;
using KSP.UI.Screens;
using TMPro;
using UnityEngine;

// Ported from the colony plugin of the original pack (KolonyTools.AC.CustomAstronautComplexUI,
// (c) 2016 Robert Palmer, GPL v3; borrowed there from The Read Panda's TRP-Hire, with permission).
namespace Homestead.Hiring
{
    /// <summary>
    /// The hiring panel of the Astronaut Complex, in the place of the stock applicants' list (EditACPrefab): the kerbal's gender,
    /// the profession (the three base ones, or all twelve with «Enable Kolonist Hiring»; the description as a tooltip), how many at
    /// once (up to the free places, at most 10), with «Custom kerbonauts» the courage, the stupidity and «fearless», the price with
    /// its «?» hint and «Нанять» — grey with the reason above it (the complex full or closed, no money). On the new interface since
    /// Homestead 0.9.15 (roadmap item 36, step 7): uGUI built inside the complex's own dialog, so it moves and scales with it and
    /// nothing is drawn over the other windows. A choice of gender or profession, «fearless» or a change of the free places rebuilds
    /// the panel; «-» / «+» and the price and the reason only rewrite its texts (twice a second, and at once after a button).
    /// </summary>
    class HiringWindow : MonoBehaviour
    {
        private struct Profession
        {
            public string Name;
            public bool IsBase;
        }

        // Pilot / Engineer / Scientist first: with "Enable Kolonist Hiring" off only these three are offered.
        private static readonly Profession[] Professions =
        {
            new Profession { Name = "Pilot", IsBase = true },
            new Profession { Name = "Scientist", IsBase = true },
            new Profession { Name = "Engineer", IsBase = true },
            new Profession { Name = "Kolonist" },
            new Profession { Name = "Miner" },
            new Profession { Name = "Technician" },
            new Profession { Name = "Mechanic" },
            new Profession { Name = "Biologist" },
            new Profession { Name = "Geologist" },
            new Profession { Name = "Farmer" },
            new Profession { Name = "Medic" },
            new Profession { Name = "Quartermaster" },
            // No Scout (stage 1 of the WOLF economy, А9; r3-Q8 A): the trait stays for kerbals who have it, it is not hired.
        };

        private const string RECRUIT_LEVEL = "RecruitementLevel";
        /// <summary>Professions a row; the step of courage and stupidity.</summary>
        private const int PerRow = 3, TraitStep = 10;
        private const float SmallButton = 26;

        private int _bulkCount = 1;
        private int _crewWeCanHire = 10;
        private static float _stupidity = 50;
        private static float _courage = 50;
        private static bool _fearless;
        private static int _career;
        private static int _gender;
        private string[] _recruitable;
        private double _dead;
        private bool _canHire = true;
        private bool _experienceEnabled;

        private static HiringWindow _instance;
        private RectTransform _root;
        private string _signature;
        private TextMeshProUGUI _bulkText, _courageText, _stupidityText, _cost, _reason;
        private HsButton _hire, _less, _more;
        private float _refreshedAt = -100;
        /// <summary>The last refresh error, logged once a kind.</summary>
        private string _failed;

        /// <summary>Flight log entries that give veteran rescued kerbals their stars (see RescueKerbalFilter).</summary>
        [KSPAddon(KSPAddon.Startup.Instantly, true)]
        public class StaticLoader : MonoBehaviour
        {
            public StaticLoader()
            {
                for (int level = 1; level <= 5; level++)
                {
                    KerbalRoster.AddExperienceType(RECRUIT_LEVEL + level, "Recruited at level " + level + " on",
                        0.0f, GetExperienceNeededFor(level));
                }
            }
        }

        private void Awake()
        {
            _experienceEnabled = HighLogic.CurrentGame.Parameters.CustomParams<GameParameters.AdvancedParams>()
                .KerbalExperienceEnabled(HighLogic.CurrentGame.Mode);
            if (!HiringOptions.CustomKerbonautsEnabled)
            {
                _stupidity = 50;
                _courage = 50;
                // «fearless» left ticked from before the setting was switched off would add its 10 000 to the price unseen
                _fearless = false;
            }
        }

        private void Start()
        {
            _instance = this;
            try
            {
                Build();
                Refresh(true);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] hiring panel of the Astronaut Complex not built: {e}");
            }
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Hire()
        {
            double cost = HighLogic.CurrentGame.Mode == Game.Modes.CAREER ? CostMath() : 0;
            if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER)
                Funding.Instance.AddFunds(-cost, TransactionReasons.CrewRecruited);
            var hiredNames = new List<object>();

            for (int i = 0; i < _bulkCount; i++)
            {
                ProtoCrewMember.Gender? gender = null;
                if (_gender == 1)
                    gender = ProtoCrewMember.Gender.Male;
                else if (_gender == 2)
                    gender = ProtoCrewMember.Gender.Female;

                var kerbal = SpawnKerbal(gender);
                hiredNames.Add(kerbal.name);
                KerbalRoster.SetExperienceTrait(kerbal, _recruitable[_career]);
                kerbal.rosterStatus = ProtoCrewMember.RosterStatus.Available;

                // Homestead: recruits always start at level 0 (decision of the player, 2026-11-01).
                // Upstream let the player buy level 1-2 recruits; stars come only from flying and training.
                kerbal.experience = 0;
                kerbal.experienceLevel = 0;

                if (HiringOptions.CustomKerbonautsEnabled)
                {
                    kerbal.courage = _courage / 100;
                    kerbal.stupidity = _stupidity / 100;
                    if (_fearless)
                        kerbal.isBadass = true;
                }

                // "Kerbal experience" turned off in the difficulty settings: stock treats everyone as level 5.
                if (!_experienceEnabled)
                {
                    kerbal.experience = 9999;
                    kerbal.experienceLevel = 5;
                }
            }

            Diagnostics.CareerEvents.Fire("hire", () => Diagnostics.CareerEvents.F("count", _bulkCount, "trait", _recruitable[_career],
                "cost", cost, "cap_on", HiringOptions.CostCapEnabled, "cap", HiringOptions.GetMaxCost, "kerbals", hiredNames));

            // Refresh the Astronaut Complex so the new kerbals show in the available roster.
            GameEvents.onGUIAstronautComplexDespawn.Fire();
            GameEvents.onGUIAstronautComplexSpawn.Fire();
        }

        private static ProtoCrewMember SpawnKerbal(ProtoCrewMember.Gender? gender)
        {
            var roster = HighLogic.CurrentGame.CrewRoster;
            for (int attempt = 0; attempt < 100; attempt++)
            {
                var kerbal = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                if (!gender.HasValue || gender.Value == kerbal.gender)
                    return kerbal;
                roster.Remove(kerbal);
            }
            Debug.LogError("[Homestead] Failed spawning a kerbal with the wanted gender");
            return roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
        }

        /// <summary>The price of the whole hire: each kerbal paid for, each at most the cap «Hire costs at most» (decision of the
        /// player Ф35 = А, 2026-11-14 — before it the cap stood on the whole batch and N kerbals at the game's price cost as one).
        /// The game's price grows with the active crew, so the i-th kerbal of the batch is priced at active + i, as if hired one
        /// by one; the own price is the same for each of the batch.</summary>
        private double CostMath()
        {
            var profession = Professions[_career];
            bool own = profession.IsBase ? HiringOptions.AlternateCoreCostEnabled : HiringOptions.AlternateKolonistCostEnabled;
            if (!own)
            {
                int active = HighLogic.CurrentGame.CrewRoster.GetActiveCrewCount();
                double sum = 0;
                for (int i = 0; i < _bulkCount; i++)
                    sum += Capped((int)GameVariables.Instance.GetRecruitHireCost(active + i));
                return sum;
            }

            CountDead();
            float baseCost = profession.IsBase ? HiringOptions.GetCoreCost : HiringOptions.GetKolonistCost;
            float fearlessCost = _fearless ? 10000 : 0;
            float courageCost = _courage * 150;
            float stupidRebate = _stupidity * 150;
            float difficulty = HighLogic.CurrentGame.Parameters.Career.FundsLossMultiplier;
            double deadFactor = 1 + _dead * 0.1;

            double minCost = 0.1d * baseCost;
            double attribsCost = Math.Max(minCost, baseCost + courageCost - stupidRebate);
            int one = Convert.ToInt32((attribsCost + fearlessCost) * deadFactor * difficulty);
            return (double)Capped(one) * _bulkCount;
        }

        private static int Capped(int cost) => HiringOptions.CostCapEnabled ? Math.Min(cost, HiringOptions.GetMaxCost) : cost;

        /// <summary>Why no kerbal can be hired now, or null (sets <see cref="_canHire"/>). The reason is a line over the
        /// button, the button always says «Нанять» and is grey: «Комплекс астронавтов заполнен» did not fit into the 200 px
        /// button (player's screenshot 2026-11-15, kerbalizm2).</summary>
        private string HireRefusal()
        {
            string why = null;
            if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER)
            {
                if (HighLogic.CurrentGame.CrewRoster.GetActiveCrewCount() >= ActiveCrewLimit())
                    why = L("Full");
                else if (Finance.FacilityClosure.Closed)
                    why = L("Closed");   // ФН17: the Astronaut Complex is closed until the next payday (finance module)
                else if (CostMath() > Funding.Instance.Funds)
                    why = L("NoFunds");
            }
            _canHire = why == null;
            return why;
        }

        private static int ActiveCrewLimit()
        {
            return GameVariables.Instance.GetActiveCrewLimit(
                ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.AstronautComplex));
        }

        private int BulkLimit()
        {
            if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER)
            {
                _crewWeCanHire = Mathf.Clamp(
                    ActiveCrewLimit() - HighLogic.CurrentGame.CrewRoster.GetActiveCrewCount(), 0, 10);
            }
            return _crewWeCanHire;
        }

        /// <summary>+10 % per dead and +5 % per missing kerbal of the chosen profession.</summary>
        private void CountDead()
        {
            _dead = 0;
            // Homestead: compare the trait name, not the title. Titles of the stock traits are localized,
            // so on a non-English game the surcharge never applied to pilots, engineers and scientists.
            var trait = Professions[_career].Name;
            foreach (ProtoCrewMember kerbal in HighLogic.CurrentGame.CrewRoster.Crew)
            {
                if (kerbal.trait != trait)
                    continue;
                if (kerbal.rosterStatus == ProtoCrewMember.RosterStatus.Dead)
                    _dead += 1;
                else if (kerbal.rosterStatus == ProtoCrewMember.RosterStatus.Missing)
                    _dead += 0.5;
            }
        }

        // ------------------------------------------------------------------ the panel

        private void Build()
        {
            // the tooltips need the Homestead canvas (it makes HsTooltip): outside career no other window may have made it yet
            HsCanvas.Get();
            var v = HsUi.Vertical(transform, "HomesteadHiring", HsStyle.Step, new RectOffset(HsStyle.Pad, HsStyle.Pad, HsStyle.Pad, HsStyle.Pad));
            v.gameObject.AddComponent<CanvasRenderer>();
            v.gameObject.AddComponent<UnityEngine.UI.Image>().color = HsStyle.Pine;
            var le = HsUi.Layout(v, -1, -1, 1);
            le.flexibleHeight = 1;
            _root = (RectTransform)v.transform;
            // stretched over the place of the stock list, whatever lays the complex's dialog out
            _root.anchorMin = Vector2.zero;
            _root.anchorMax = Vector2.one;
            _root.offsetMin = _root.offsetMax = Vector2.zero;
            _root.gameObject.SetLayerRecursive(5, 0);
        }

        /// <summary>The panel's rows for the choice now (rebuilt when a choice changes what is shown), then the texts.</summary>
        private void Refresh(bool force)
        {
            _refreshedAt = Time.realtimeSinceStartup;
            if (_root == null) return;
            try
            {
                var count = HiringOptions.KolonistHiringEnabled ? Professions.Length : 3;
                if (_recruitable == null || _recruitable.Length != count)
                    _recruitable = Professions.Take(count).Select(p => p.Name).ToArray();
                if (_career >= _recruitable.Length)
                    _career = 0;
                int limit = BulkLimit();
                _bulkCount = Mathf.Clamp(_bulkCount, 1, Math.Max(1, limit));
                string sig = $"{_gender}|{_career}|{count}|{limit > 0}|{HiringOptions.CustomKerbonautsEnabled}|{_fearless}";
                if (force || sig != _signature)
                {
                    _signature = null;
                    Rebuild(limit);
                    _signature = sig;
                }
                Texts(limit);
                _failed = null;
            }
            catch (Exception e)
            {
                if (_failed != e.ToString())
                {
                    _failed = e.ToString();
                    Debug.LogError($"[Homestead] hiring panel not refreshed: {e}");
                }
                // the panel must not look working: no price seen, no hire
                string failed = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
                _hire?.SetEnabled(false, failed);
                if (_reason != null)
                {
                    HsUi.Set(_reason, failed);
                    HsUi.Show(_reason, true);
                }
            }
        }

        private void Rebuild(int limit)
        {
            for (int i = _root.childCount - 1; i >= 0; i--)
            {
                var child = _root.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
            var t = _root.transform;
            new HsRow(t, false).Label(L("Title"), -1, HsStyle.SizeHeader, HsStyle.Birch, true);

            // gender: the choice now is the main (Wheat) button
            var genders = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
            Choice(genders.T, L("Random"), _gender == 0, () => _gender = 0, L("RandomTip"));
            Choice(genders.T, L("Male"), _gender == 1, () => _gender = 1, null);
            Choice(genders.T, L("Female"), _gender == 2, () => _gender = 2, null);

            // professions, PerRow to a row; the description of each as its tooltip
            HsRow row = null;
            for (int i = 0; i < _recruitable.Length; i++)
            {
                if (i % PerRow == 0) row = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
                int at = i;
                Shown(_recruitable[i], out string title, out string tip);
                Choice(row.T, title, _career == i, () => _career = at, tip);
            }
            if (row != null)
                for (int i = _recruitable.Length % PerRow; i % PerRow != 0; i++)
                    HsUi.Layout(HsUi.Node(row.T, "empty"), -1, HsStyle.ButtonHeight, 1);

            HsUi.Gap(t, HsStyle.Step);
            if (limit < 1)
            {
                _bulkText = HsUi.Text(t, L("BulkNone"), HsStyle.SizeLabel, HsStyle.Lichen);
                _less = _more = null;
            }
            else
            {
                var bulk = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
                _bulkText = bulk.Label("", -1);
                _less = HsButton.Create(bulk.T, "-", () => Change(ref _bulkCount, -1, 1, BulkLimit()), false, SmallButton);
                _more = HsButton.Create(bulk.T, "+", () => Change(ref _bulkCount, 1, 1, BulkLimit()), false, SmallButton);
            }

            _courageText = _stupidityText = null;
            if (HiringOptions.CustomKerbonautsEnabled)
            {
                _courageText = Stepper(t, v => _courage = v, () => _courage);
                _stupidityText = Stepper(t, v => _stupidity = v, () => _stupidity);
                var fearless = new HsRow(t, false, HsStyle.ButtonHeight);
                fearless.Label(L("FearlessQ"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
                var toggle = HsToggle.Create(fearless.T, L("Fearless"), () => _fearless, on =>
                {
                    _fearless = on;
                    Refresh(false);
                });
                HsUi.Layout(toggle, -1, HsStyle.RowHeight, -1);
            }

            HsUi.Gap(t, HsStyle.Step);
            _cost = HsUi.Text(t, "", HsStyle.SizeTable, HsStyle.Birch);
            HsUi.Show(_cost, HighLogic.CurrentGame.Mode == Game.Modes.CAREER);
            _reason = HsUi.Text(t, "", HsStyle.SizeTable, HsStyle.Ember, false, TextAlignmentOptions.Center);
            var hire = new HsRow(t, false, HsStyle.ButtonHeight);
            hire.Label("", -1);
            _hire = HsButton.Create(hire.T, L("Hire"), PressHire, true, 160);
            hire.Label("", -1);
        }

        /// <summary>A button of a choice (gender, profession): the one chosen now is the main (Wheat) one; a click rebuilds.</summary>
        private void Choice(Transform row, string label, bool chosen, Action pick, string tip)
        {
            var b = HsButton.Create(row, label, () =>
            {
                pick();
                Refresh(false);
            }, chosen, -1);
            HsUi.Layout(b, -1, HsStyle.ButtonHeight, 1);
            if (!string.IsNullOrEmpty(tip)) b.SetTip(tip);
        }

        /// <summary>Courage or stupidity: its line and «-» / «+» by <see cref="TraitStep"/>, 0 to 100.</summary>
        private TextMeshProUGUI Stepper(Transform t, Action<float> set, Func<float> get)
        {
            var row = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
            var text = row.Label("", -1);
            HsButton.Create(row.T, "-", () => { set(Mathf.Clamp(get() - TraitStep, 0, 100)); Refresh(false); }, false, SmallButton);
            HsButton.Create(row.T, "+", () => { set(Mathf.Clamp(get() + TraitStep, 0, 100)); Refresh(false); }, false, SmallButton);
            return text;
        }

        private void Change(ref int value, int by, int min, int max)
        {
            value = Mathf.Clamp(value + by, min, Math.Max(min, max));
            Refresh(false);
        }

        private void Texts(int limit)
        {
            if (limit >= 1)
            {
                HsUi.Set(_bulkText, L("Bulk", _bulkCount));
                _less?.SetEnabled(_bulkCount > 1, L("Bulk", _bulkCount));
                _more?.SetEnabled(_bulkCount < limit, L("Bulk", _bulkCount));
            }
            if (_courageText != null) HsUi.Set(_courageText, L("Courage", Math.Truncate(_courage)));
            if (_stupidityText != null) HsUi.Set(_stupidityText, L("Stupidity", Math.Truncate(_stupidity)));
            if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER)
            {
                double cost = CostMath();
                bool enough = cost <= Funding.Instance.Funds;
                HsHint.Set(_cost, L(enough ? "Cost" : "CostNoFunds", Finance.FinanceScenario.Money(cost)), "Hire_Cost");
                _cost.color = enough ? HsStyle.Birch : HsStyle.Ember;
            }
            string why = HireRefusal();
            HsUi.Set(_reason, why ?? "");
            HsUi.Show(_reason, why != null);
            _hire.SetEnabled(_canHire, why);
        }

        private void PressHire()
        {
            // checked again at the click: the money or the free places may have gone since the last refresh
            _bulkCount = Mathf.Clamp(_bulkCount, 1, Math.Max(1, BulkLimit()));
            if (HireRefusal() != null)
            {
                Refresh(false);
                return;
            }
            Hire();
            Refresh(false);
        }

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Hire_" + key, args);

        /// <summary>A profession as the panel shows it: the title the game gives the trait (localized at load) and the description
        /// for the tooltip; the trait name if the game has no such trait.</summary>
        private static void Shown(string trait, out string title, out string tip)
        {
            var cfg = GameDatabase.Instance?.ExperienceConfigs?.GetExperienceTraitConfig(trait);
            title = cfg == null ? trait : Localizer.Format(cfg.Title);
            tip = cfg == null ? null : Localizer.Format(cfg.Description);
        }

        private void Update()
        {
            var ac = FindObjectOfType<AstronautComplex>();
            if (ac != null && ac.ScrollListApplicants.Count > 0)
                ac.ScrollListApplicants.Clear(true);
            if (Time.realtimeSinceStartup - _refreshedAt >= HsStyle.RefreshSeconds) Refresh(false);
        }

        public static float GetExperienceNeededFor(int level)
        {
            switch (level)
            {
                case 1: return 2;
                case 2: return 8;
                case 3: return 16;
                case 4: return 32;
                case 5: return 64;
                default: return 0;
            }
        }

        // ------------------------------------------------------------------ MCP

        /// <summary>Test (MCP): what the panel shows (the Astronaut Complex open: GameEvents.onGUIAstronautComplexSpawn).</summary>
        public static string McpState()
        {
            var w = _instance;
            if (w == null || w._root == null) return "no hiring panel (the Astronaut Complex is not open)";
            w.Refresh(false);
            return $"gender {_gender}; trait {w._recruitable[_career]} ({_career} of {w._recruitable.Length}); bulk {w._bulkCount} of {w.BulkLimit()}; " +
                   $"courage {_courage}; stupidity {_stupidity}; fearless {_fearless}; cost «{w._cost?.text}»; reason «{w._reason?.text}»; hire on {w._canHire}";
        }

        /// <summary>Test (MCP): «gender» 0-2, «trait» name, «bulk» +1/-1, «courage» / «stupidity» +1/-1 (a step of 10), «fearless»,
        /// «hire» — as the buttons do. The panel's state after it.</summary>
        public static string McpPress(string what, string arg)
        {
            var w = _instance;
            if (w == null || w._root == null) return "no hiring panel (the Astronaut Complex is not open)";
            int.TryParse(arg, out int n);
            switch (what)
            {
                case "gender": _gender = Mathf.Clamp(n, 0, 2); break;
                case "trait":
                    int i = Array.IndexOf(w._recruitable, arg);
                    if (i < 0) return "no trait «" + arg + "» offered";
                    _career = i;
                    break;
                case "bulk": w._bulkCount = Mathf.Clamp(w._bulkCount + n, 1, Math.Max(1, w.BulkLimit())); break;
                case "courage": _courage = Mathf.Clamp(_courage + n * TraitStep, 0, 100); break;
                case "stupidity": _stupidity = Mathf.Clamp(_stupidity + n * TraitStep, 0, 100); break;
                case "fearless": _fearless = !_fearless; break;
                case "hire": w.PressHire(); break;
                default: return "no such word «" + what + "» (gender, trait, bulk, courage, stupidity, fearless, hire)";
            }
            w.Refresh(false);
            return McpState();
        }
    }
}
