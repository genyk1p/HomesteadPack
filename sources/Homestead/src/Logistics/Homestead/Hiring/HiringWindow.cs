using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;

// Ported from the colony plugin of the original pack (KolonyTools.AC.CustomAstronautComplexUI,
// (c) 2016 Robert Palmer, GPL v3; borrowed there from The Read Panda's TRP-Hire, with permission).
namespace Homestead.Hiring
{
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

        private Rect _areaRect;
        private float _bulk = 1;
        private int _bulkCount = 1;
        private int _crewWeCanHire = 10;
        private static float _stupidity = 50;
        private static float _courage = 50;
        private static bool _fearless;
        private static int _career;
        private static int _gender;
        private string[] _recruitable;
        /// <summary>The grid's buttons for <see cref="_recruitable"/>: the profession's title in the game's language, its
        /// description as the tooltip (Kolonists.cfg, #LOC_Homestead_Trait_*).</summary>
        private GUIContent[] _recruitableShown;
        private GUIContent[] _genders;
        private Color _baseColor;
        private double _dead;
        private bool _canHire = true;
        private bool _hasFunds = true;
        private bool _experienceEnabled;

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
            _areaRect = new Rect(-500f, -500f, 200f, 200f);
            _genders = new[]
            {
                new GUIContent(L("Random"), L("RandomTip")),
                new GUIContent(L("Male"), AssetBase.GetTexture("kerbalicon_recruit")),
                new GUIContent(L("Female"), AssetBase.GetTexture("kerbalicon_recruit_female")),
            };
            _baseColor = GUI.color;
            _experienceEnabled = HighLogic.CurrentGame.Parameters.CustomParams<GameParameters.AdvancedParams>()
                .KerbalExperienceEnabled(HighLogic.CurrentGame.Mode);
        }

        public void Initialize(Rect guiRect)
        {
            _areaRect = new Rect(guiRect.x, guiRect.y, guiRect.width, guiRect.height);
            enabled = true;

            if (!HiringOptions.CustomKerbonautsEnabled)
            {
                _stupidity = 50;
                _courage = 50;
            }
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

        private static GUIStyle _reasonStyle;

        /// <summary>The reason line: the game's label, wrapped and centred, in the colour of a warning.</summary>
        private static GUIStyle ReasonStyle => _reasonStyle ?? (_reasonStyle = new GUIStyle(HighLogic.Skin.label)
        {
            wordWrap = true,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = Homestead.UI.HsStyle.Ember },
        });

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

        private void OnGUI()
        {
            GUI.skin = HighLogic.Skin;
            _hasFunds = HighLogic.CurrentGame.Mode == Game.Modes.CAREER;

            GUILayout.BeginArea(_areaRect);
            GUILayout.Label(L("Title"));

            GUILayout.BeginHorizontal("box");
            _gender = GUILayout.Toolbar(_gender, _genders);
            GUILayout.EndHorizontal();

            GUILayout.BeginVertical("box");
            var count = HiringOptions.KolonistHiringEnabled ? Professions.Length : 3;
            if (_recruitable == null || _recruitable.Length != count)
            {
                _recruitable = Professions.Take(count).Select(p => p.Name).ToArray();
                _recruitableShown = _recruitable.Select(Shown).ToArray();
            }
            if (_career >= _recruitable.Length)
                _career = 0;
            _career = GUILayout.SelectionGrid(_career, _recruitableShown, 4);

            if (BulkLimit() < 1)
            {
                GUILayout.Label(L("BulkNone"));
            }
            else
            {
                GUILayout.Label(L("Bulk", _bulkCount));
                _bulk = GUILayout.HorizontalSlider(_bulk, 1, BulkLimit());
                _bulkCount = Convert.ToInt32(_bulk);
            }

            GUI.contentColor = _baseColor;
            GUILayout.EndVertical();

            if (HiringOptions.CustomKerbonautsEnabled)
            {
                GUILayout.BeginVertical("box");
                GUILayout.Label(L("Courage", Math.Truncate(_courage)));
                _courage = GUILayout.HorizontalSlider(_courage, 0, 100);
                GUILayout.Label(L("Stupidity", Math.Truncate(_stupidity)));
                _stupidity = GUILayout.HorizontalSlider(_stupidity, 0, 100);
                GUILayout.BeginHorizontal();
                GUILayout.Label(L("FearlessQ"));
                _fearless = GUILayout.Toggle(_fearless, L("Fearless"));
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }

            if (_hasFunds)
            {
                GUILayout.BeginHorizontal("window");
                GUILayout.BeginVertical();
                if (CostMath() <= Funding.Instance.Funds)
                {
                    GUILayout.Label(HsImguiHint.Label(L("Cost", Finance.FinanceScenario.Money(CostMath())), "Hire_Cost"),
                        HighLogic.Skin.textField);
                }
                else
                {
                    GUI.color = Color.red;
                    GUILayout.Label(HsImguiHint.Label(L("CostNoFunds", Finance.FinanceScenario.Money(CostMath())), "Hire_Cost"),
                        HighLogic.Skin.textField);
                    GUI.color = _baseColor;
                }
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
            }

            string why = HireRefusal();
            if (why != null)
                GUILayout.Label(why, ReasonStyle);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            bool was = GUI.enabled;
            GUI.enabled = was && _canHire;
            if (GUILayout.Button(L("Hire"), GUILayout.Width(200f)) && _canHire)
                Hire();
            GUI.enabled = was;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            HsImguiHint.Draw(new Rect(0f, 0f, _areaRect.width, _areaRect.height));
            GUILayout.EndArea();
        }

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Hire_" + key, args);

        /// <summary>A profession as the grid shows it: the title the game gives the trait (localized at load), the description
        /// as the tooltip; the trait name if the game has no such trait.</summary>
        private static GUIContent Shown(string trait)
        {
            var cfg = GameDatabase.Instance?.ExperienceConfigs?.GetExperienceTraitConfig(trait);
            return cfg == null ? new GUIContent(trait) : new GUIContent(Localizer.Format(cfg.Title), Localizer.Format(cfg.Description));
        }

        private void Update()
        {
            var ac = FindObjectOfType<AstronautComplex>();
            if (ac != null && ac.ScrollListApplicants.Count > 0)
                ac.ScrollListApplicants.Clear(true);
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
    }
}
