using System;
using System.Collections.Generic;
using CommNet;
using Homestead.Bases;
using Homestead.Finance.Core;
using KSP.Localization;
using UnityEngine;
using USITools;

namespace Homestead.Finance
{
    /// <summary>
    /// The settings the start window checks (todo/finance-module-tz.md, Ф-22; the list — todo/new-build-kerbalism.md,
    /// «Настройки новой игры»; recommendations — Ф34): how each is read, shown and set. A setting of a mod that is not in the
    /// game is left out. «Allow negative currency» is not a line: the finance module turns it on itself (ФН18).
    /// </summary>
    public sealed class StartSetting
    {
        public string Id;
        public StartCheckKind Kind;
        /// <summary>Recommendations come in groups with one phrase why: comm, plasma, heat.</summary>
        public string Group;
        /// <summary>The setting exists in this game (its mod is here; the funds line only until anything is bought).</summary>
        public Func<bool> Available = () => true;
        public Func<bool> IsOk;
        /// <summary>The value now and the value wanted, as the line writes them.</summary>
        public Func<string> Now;
        public Func<string> Want;
        /// <summary>Sets the wanted value; null when the game cannot (then <see cref="Manual"/> says where to change it).</summary>
        public Action Fix;
        /// <summary>Whether <see cref="Fix"/> can work now (the finance model may be missing).</summary>
        public Func<bool> CanFix = () => true;
        public Func<string> Manual = () => "";

        public string Name => StartSettings.L("Name_" + Id);

        public StartCheckLine Check()
        {
            try
            {
                return new StartCheckLine { Id = Id, Kind = Kind, Ok = IsOk(), CanFix = Fix != null && CanFix() };
            }
            catch (Exception e)
            {
                // Not read: neither «as needed» nor offered to «fix» — the line says so and the message at a load names it.
                StartSettings.Warn(Id, e);
                return new StartCheckLine { Id = Id, Kind = Kind, Ok = false, CanFix = false, Unread = true };
            }
        }
    }

    public static class StartSettings
    {
        public static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Start_" + key, args);

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string OnOff(bool on) => L(on ? "On" : "Off");
        static string Num(double v, int decimals) => UI.Core.NumberFormat.Number(v, decimals, Ru) ?? "-";
        static string Percent(double share) => L("Percent", Num(share * 100, 0));

        static GameParameters P => HighLogic.CurrentGame?.Parameters;
        static FinanceParameters Fin => P?.CustomParams<FinanceParameters>();
        static Homestead.Trials.TrialsParameters TrialsOpt => P?.CustomParams<Homestead.Trials.TrialsParameters>();
        static CommNetParams Comm => P?.CustomParams<CommNetParams>();
        static BasesOptions Bases => P?.CustomParams<BasesOptions>();

        static USI_ConverterOptions Usi
        {
            get
            {
                try
                {
                    return P?.CustomParams<USI_ConverterOptions>();
                }
                catch (Exception)
                {
                    return null;   // USITools missing or changed: no line
                }
            }
        }

        static readonly HashSet<string> warned = new HashSet<string>();

        internal static void Warn(string id, Exception e)
        {
            if (warned.Add(id))
                Debug.LogError($"[Homestead] start window: setting «{id}» not read (its line says «not read», no «Fix»; logged once a session): {e}");
        }

        /// <summary>The account is being set by the window itself (the start scenario does not count it as spending).</summary>
        internal static bool SettingFunds { get; private set; }

        public static List<StartSetting> All()
        {
            var list = new List<StartSetting>
            {
                new StartSetting
                {
                    Id = "finance", Kind = StartCheckKind.Required,
                    IsOk = () => Fin?.ModuleEnabled == true && Finances.Model != null,
                    Now = () => Finances.Model == null ? L("ModelMissing") : OnOff(Fin?.ModuleEnabled == true),
                    Want = () => OnOff(true),
                    Fix = () => Fin.ModuleEnabled = true,
                    CanFix = () => Fin != null && Finances.Model != null,
                    Manual = () => Finances.Model == null ? L("Manual_Model") : L("Manual_Difficulty"),
                },
                new StartSetting
                {
                    // todo/trials-tz.md Т8: «в новой игре включена»
                    Id = "trials", Kind = StartCheckKind.Required,
                    IsOk = () => TrialsOpt?.TrialsEnabled == true,
                    Now = () => OnOff(TrialsOpt?.TrialsEnabled == true),
                    Want = () => OnOff(true),
                    Fix = () => TrialsOpt.TrialsEnabled = true,
                    CanFix = () => TrialsOpt != null,
                    Manual = () => L("Manual_Difficulty"),
                },
                new StartSetting
                {
                    Id = "inventories", Kind = StartCheckKind.Required,
                    IsOk = () => P.Difficulty.persistKerbalInventories,
                    Now = () => OnOff(P.Difficulty.persistKerbalInventories),
                    Want = () => OnOff(true),
                    Fix = () => P.Difficulty.persistKerbalInventories = true,
                },
                new StartSetting
                {
                    Id = "kits", Kind = StartCheckKind.Required,
                    Available = () => Ships.FlightRepair.Kerbalism.RequireKitsSetting() != null,
                    IsOk = () => Ships.FlightRepair.Kerbalism.RequireKitsSetting() == true,
                    Now = () => OnOff(Ships.FlightRepair.Kerbalism.RequireKitsSetting() == true),
                    Want = () => OnOff(true),
                    Fix = () =>
                    {
                        if (!Ships.FlightRepair.Kerbalism.SetRequireKits(true))
                            throw new InvalidOperationException("Kerbalism's PreferencesReliability.requireRepairKits not found");
                    },
                },
                new StartSetting
                {
                    Id = "usiSwap", Kind = StartCheckKind.Required,
                    Available = () => Usi != null,
                    IsOk = () => StartChecks.Same(Usi.ConverterSwapCostMultiplier, 0),
                    Now = () => Num(Usi.ConverterSwapCostMultiplier, 2),
                    Want = () => Num(0, 0),
                    Fix = () => Usi.ConverterSwapCostMultiplier = 0,
                },
                new StartSetting
                {
                    Id = "scan", Kind = StartCheckKind.Required,
                    Available = () => Bases != null,
                    IsOk = () => Bases.RequireScan && Bases.ScanCoverage == StartChecks.ScanCoverage,
                    Now = () => Bases.RequireScan ? L("ScanOn", Bases.ScanCoverage) : OnOff(false),
                    Want = () => L("ScanOn", StartChecks.ScanCoverage),
                    Fix = () =>
                    {
                        Bases.RequireScan = true;
                        Bases.ScanCoverage = StartChecks.ScanCoverage;
                    },
                },
                new StartSetting
                {
                    Id = "funds", Kind = StartCheckKind.Required,
                    Available = () => Funding.Instance != null && Finances.Model != null
                                      && StartChecks.FundsLineShown(StartScenario.Instance?.Spent ?? true),
                    IsOk = () => StartChecks.Same(Funding.Instance.Funds, Finances.Model.StartFunds),
                    Now = () => L("Funds", FinanceScenario.Money(Funding.Instance.Funds)),
                    Want = () => L("Funds", FinanceScenario.Money(Finances.Model.StartFunds)),
                    Fix = SetStartFunds,
                },

                // Ф34: recommended, never in the message at a load.
                new StartSetting
                {
                    Id = "signal", Kind = StartCheckKind.Recommended, Group = "comm",
                    Available = () => Comm != null,
                    IsOk = () => Comm.requireSignalForControl,
                    Now = () => OnOff(Comm.requireSignalForControl),
                    Want = () => OnOff(true),
                    Fix = () => Comm.requireSignalForControl = true,
                },
                new StartSetting
                {
                    Id = "range", Kind = StartCheckKind.Recommended, Group = "comm",
                    Available = () => Comm != null,
                    IsOk = () => StartChecks.Same(Comm.rangeModifier, StartChecks.RangeModifier),
                    Now = () => Num(Comm.rangeModifier, 2),
                    Want = () => Num(StartChecks.RangeModifier, 2),
                    Fix = () => Comm.rangeModifier = (float)StartChecks.RangeModifier,
                },
                new StartSetting
                {
                    Id = "dsn", Kind = StartCheckKind.Recommended, Group = "comm",
                    Available = () => Comm != null,
                    IsOk = () => StartChecks.Same(Comm.DSNModifier, StartChecks.DsnModifier),
                    Now = () => Num(Comm.DSNModifier, 2),
                    Want = () => Num(StartChecks.DsnModifier, 2),
                    Fix = () => Comm.DSNModifier = (float)StartChecks.DsnModifier,
                },
                new StartSetting
                {
                    Id = "plasma", Kind = StartCheckKind.Recommended, Group = "plasma",
                    Available = () => Comm != null,
                    IsOk = () => Comm.plasmaBlackout,
                    Now = () => OnOff(Comm.plasmaBlackout),
                    Want = () => OnOff(true),
                    Fix = () => Comm.plasmaBlackout = true,
                },
                new StartSetting
                {
                    Id = "heat", Kind = StartCheckKind.Recommended, Group = "heat",
                    IsOk = () => StartChecks.Same(P.Difficulty.ReentryHeatScale, StartChecks.ReentryHeat),
                    Now = () => Percent(P.Difficulty.ReentryHeatScale),
                    Want = () => Percent(StartChecks.ReentryHeat),
                    Fix = () => P.Difficulty.ReentryHeatScale = (float)StartChecks.ReentryHeat,
                },
            };
            return list;
        }

        /// <summary>The settings this game has now, checked (an unreadable one is a red line «not read», no fix offered, one line in KSP.log).</summary>
        public static List<(StartSetting setting, StartCheckLine line)> CheckAll() => CheckAll(out _);

        /// <param name="whole">false — a setting did not say whether the game has it: its line is left out, the others say nothing of it.</param>
        public static List<(StartSetting setting, StartCheckLine line)> CheckAll(out bool whole)
        {
            whole = P != null;
            var result = new List<(StartSetting, StartCheckLine)>();
            if (P == null) return result;
            foreach (var s in All())
            {
                bool available;
                try
                {
                    available = s.Available();
                }
                catch (Exception e)
                {
                    // Its mod is here but did not answer (or is not here at all): the line is left out.
                    if (warned.Add("available " + s.Id))
                        Debug.LogError($"[Homestead] start window: whether the game has setting «{s.Id}» not known — its line left out: {e}");
                    available = whole = false;
                }
                if (available) result.Add((s, s.Check()));
            }
            return result;
        }

        /// <summary>
        /// Not in flight: the game's parameters live in the save, and a revert to the editor writes the pre-launch save back
        /// over persistent.sfs — a value set in flight would silently come back wrong. The window's buttons are grey there
        /// with this reason.
        /// </summary>
        public static string WhyNotHere() => HighLogic.LoadedSceneIsFlight ? L("NotInFlight") : null;

        /// <summary>Set one setting as wanted and save the game (the parameters live in the save). Returns false when it failed
        /// (logged, said on screen).</summary>
        public static bool Apply(StartSetting s) => Apply(new[] { s });

        public static bool Apply(IEnumerable<StartSetting> settings)
        {
            string why = WhyNotHere();
            if (why != null)
            {
                ScreenMessages.PostScreenMessage(why, 8f, ScreenMessageStyle.UPPER_CENTER);
                return false;
            }
            bool all = true;
            var done = new List<string>();
            foreach (var s in settings)
            {
                if (s?.Fix == null) continue;
                try
                {
                    // Checked again now: the window may show a state half a second old (a purchase since hides the funds line).
                    if (!s.Available() || !s.CanFix()) continue;
                    s.Fix();
                    done.Add(s.Id);
                }
                catch (Exception e)
                {
                    all = false;
                    Debug.LogError($"[Homestead] start window: setting «{s.Id}» not set: {e}");
                    ScreenMessages.PostScreenMessage(L("FixFailed", s.Name), 8f, ScreenMessageStyle.UPPER_CENTER);
                }
            }
            if (done.Count == 0) return all;
            Debug.Log("[Homestead] start window: set " + string.Join(", ", done));
            Finances.Invalidate();   // the switch is cached a frame: the toolbar button and the window read it now
            if (done.Contains("finance")) FinanceWindow.Instance?.AddButtonNow();
            // The difficulty parameters are saved with the game: without this a quit before the next save would lose them.
            string saved = null;
            try
            {
                saved = GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] start window: saving the game failed: {e}");
            }
            if (string.IsNullOrEmpty(saved))
            {
                Debug.LogWarning($"[Homestead] start window: the game not saved after setting {string.Join(", ", done)} — set, saved with the next save");
                ScreenMessages.PostScreenMessage(L("NotSaved"), 8f, ScreenMessageStyle.UPPER_CENTER);
            }
            return all;
        }

        static void SetStartFunds()
        {
            // Only while nothing was bought nor launched (Ф-22): never over an account the player has used.
            if (StartScenario.Instance == null || StartScenario.Instance.Spent)
                throw new InvalidOperationException("the career has spent already — the starting funds are not set");
            double want = Finances.Model.StartFunds;
            SettingFunds = true;
            try
            {
                Funding.Instance.SetFunds(want, TransactionReasons.None);
                // The career's own «starting funds» too, so the difficulty settings show what the game started with.
                P.Career.StartingFunds = (float)want;
            }
            finally
            {
                SettingFunds = false;
            }
        }

        /// <summary>For the log and the message at a load: the names of these lines.</summary>
        public static string Names(IEnumerable<StartCheckLine> lines)
        {
            var names = new List<string>();
            foreach (var l in lines) names.Add(L("Name_" + l.Id));
            return string.Join(", ", names);
        }
    }
}
