using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Colonies.Core;
using Homestead.Finance;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Colonies
{
    /// <summary>
    /// A crew settling into a node (todo/finance-module-tz.md, Ф-18): Homestead_ConverterModule.ConnectToDepot takes everyone
    /// aboard with <see cref="Capture"/> before anything changes (before the depot takes the recipes and Poof erases the crew from
    /// the game) and hands them to the depot with <see cref="Settle"/> after Poof, also when Poof failed half way — the node's list
    /// of names (ФН50) and the reputation «+1 на имя» of А6 / ФН52 with its mark (КРБ-7). The list must exist from the first
    /// settling of a new game (Ф13, ФН58): what Poof erases is not recoverable.
    /// </summary>
    public static class Residents
    {
        /// <summary>Everyone aboard as residents (<see cref="Of"/>).</summary>
        public static List<Resident> Capture(Vessel vessel, out string error) => Of(vessel.GetVesselCrew(), out error);

        /// <summary>These kerbals as residents: the stock roster node, Kerbalism's data, the finance module's service term.
        /// Null — with the reason in <paramref name="error"/> (shown to the player) and in KSP.log — when the roster node of
        /// someone cannot be taken: the settling must not go on and erase a kerbal it cannot keep. Kerbalism's data that cannot
        /// be copied only costs an error in KSP.log (the kerbal settles without it). <paramref name="keep"/> false — only to ask
        /// whether they may settle: without the two nodes.</summary>
        public static List<Resident> Of(IEnumerable<ProtoCrewMember> crew, out string error, bool keep = true)
        {
            error = null;
            var list = new List<Resident>();
            double now = Planetarium.GetUniversalTime();
            foreach (var k in crew)
            {
                if (k == null) continue;
                var r = new Resident
                {
                    Name = k.name,
                    Trait = k.trait,
                    Level = k.experienceLevel,
                    Crew = k.type == ProtoCrewMember.KerbalType.Crew,
                    SettledAt = now,
                };
                if (keep)
                {
                    try
                    {
                        var kn = new ConfigNode(Resident.KerbalNode);
                        k.Save(kn);
                        r.Kerbal = kn;
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] colonies: the roster node of {k.name} not saved — no settling: {e}");
                        error = Localizer.Format("#LOC_Homestead_Residents_CaptureFailed", k.displayName);
                        return null;
                    }
                    r.Kerbalism = KerbalismCopy(k.name);
                }
                var record = FinanceScenario.Instance?.Crew.Get(k.name);
                if (record != null)
                {
                    r.HiredAt = record.HiredAt;
                    r.RetireAt = record.RetireAt;
                    r.LengthenedAt = record.LengthenedAt;
                }
                list.Add(r);
            }
            return list;
        }

        /// <summary>The captured crew becomes the node's residents; a crew kerbal settling outside the home world gives
        /// <c>settle_rep_per_name</c> reputation (Model.cfg, balance.toml rep_rewards), exactly, without the stock curve
        /// (ФН52 «точным числом, SetReputation»), and keeps the amount as its mark. Called after Poof, also when Poof threw:
        /// only those Poof took (gone from the roster, or dead in it) become residents; one still alive in the roster stayed
        /// aboard and is only logged.</summary>
        public static void Settle(IDepot depot, List<Resident> residents, bool homeWorld)
        {
            if (residents == null || residents.Count == 0) return;
            var m = Finances.Model;
            double perName = m?.SettleRepPerName ?? 0, max = m?.RepMax ?? 0;
            string noRep = m == null ? "no finance model (GameData/Homestead/Finance/Model.cfg)"
                : Reputation.Instance == null ? "no reputation in this game" : null;
            if (noRep != null && !homeWorld && residents.Any(r => r.Crew) && HighLogic.CurrentGame?.Mode == Game.Modes.CAREER)
                Debug.LogError("[Homestead] colonies: " + noRep + " — the settling gives no reputation and keeps no mark");
            double given = 0;
            var roster = HighLogic.CurrentGame?.CrewRoster;
            foreach (var r in residents)
            {
                var left = roster?[r.Name];
                if (left != null && left.rosterStatus != ProtoCrewMember.RosterStatus.Dead)
                {
                    Debug.LogError($"[Homestead] colonies: {r.Name} is still in the roster ({left.rosterStatus}) after the settling — not a resident of {depot.Body}:{depot.Biome}");
                    continue;
                }
                r.Rep = 0;
                if (noRep == null)
                {
                    float before = Reputation.Instance.reputation;
                    try
                    {
                        double rep = ResidentRules.SettleRep(homeWorld, r.Crew, before, perName, max);
                        if (rep > 0)
                            Reputation.Instance.SetReputation((float)(before + rep), TransactionReasons.ContractReward);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] colonies: reputation for {r.Name}: {e}");
                    }
                    r.Rep = Math.Max(0, Reputation.Instance.reputation - before);   // what the game really added (float, clamp)
                    given += r.Rep;
                }
                try
                {
                    FinanceScenario.Instance?.Crew.Settle(r.Name);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] colonies: the finance record of {r.Name} not closed: {e}");
                }
                depot.AddResident(r);
                Debug.Log($"[Homestead] colonies: {r.Name} ({r.Trait} {r.Level}, {r.Points} crew points) settled at {depot.Body}:{depot.Biome}; " +
                          $"reputation +{r.Rep:0.###}{(noRep != null ? " (" + noRep + ")" : "")}, roster node kept, Kerbalism data " +
                          $"{(r.Kerbalism != null ? "kept" : "none")}, term {(double.IsNaN(r.RetireAt) ? "unknown" : "kept")}");
            }
            Settlements.Book(depot as Depot);   // А8: the needs of the settlement with them
            if (given > 0)
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Residents_Rep", given.ToString("0.##")));
        }

        static bool traitTitleFailed;

        /// <summary>A resident's trait as the game names it in the current language (Pilot -> «Пилот»); the raw trait if the
        /// game has no title for it.</summary>
        public static string TraitTitle(string trait)
        {
            try
            {
                var cfg = string.IsNullOrEmpty(trait) ? null : GameDatabase.Instance?.ExperienceConfigs?.GetExperienceTraitConfig(trait);
                if (cfg != null && !string.IsNullOrEmpty(cfg.Title)) return Localizer.Format(cfg.Title);
            }
            catch (Exception e)
            {
                if (!traitTitleFailed)   // drawn every frame: once is enough
                {
                    traitTitleFailed = true;
                    Debug.LogError($"[Homestead] colonies: trait title of «{trait}»: {e}");
                }
            }
            return trait ?? "";
        }

        // ------------------------------------------------------------------ Kerbalism's data of a kerbal, by name

        static bool kerbalismTried;
        static MethodInfo containsKerbal, kerbalData, kerbalSave;

        static void FindKerbalism()
        {
            kerbalismTried = true;
            try
            {
                var db = AccessTools.TypeByName("KERBALISM.DB");
                if (db == null)
                {
                    Debug.LogWarning("[Homestead] colonies: no Kerbalism — settled kerbals keep no copy of their health (ФН53)");
                    return;
                }
                containsKerbal = AccessTools.Method(db, "ContainsKerbal", new[] { typeof(string) });
                kerbalData = AccessTools.Method(db, "Kerbal", new[] { typeof(string) });
                var kd = AccessTools.TypeByName("KERBALISM.KerbalData");
                kerbalSave = kd == null ? null : AccessTools.Method(kd, "Save", new[] { typeof(ConfigNode) });
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] colonies: Kerbalism's kerbal data not reachable: {e}");
                containsKerbal = kerbalData = kerbalSave = null;
            }
            if (containsKerbal == null || kerbalData == null || kerbalSave == null || containsKerbal.ReturnType != typeof(bool))
            {
                containsKerbal = kerbalData = kerbalSave = null;
                Debug.LogWarning("[Homestead] colonies: Kerbalism's kerbal data (DB.ContainsKerbal, DB.Kerbal, KerbalData.Save) not " +
                                 "found — settled kerbals keep no copy of their health (ФН53)");
            }
        }

        /// <summary>Kerbalism's data of the kerbal (KERBALISM.DB.Kerbal(name).Save), null without Kerbalism or its data. Found by
        /// name at run time: a missing or changed Kerbalism gives one warning and no copies (the kerbal still settles).</summary>
        static ConfigNode KerbalismCopy(string name)
        {
            if (!kerbalismTried) FindKerbalism();
            if (containsKerbal == null) return null;
            try
            {
                if (!(bool)containsKerbal.Invoke(null, new object[] { name })) return null;
                var data = kerbalData.Invoke(null, new object[] { name });
                if (data == null) return null;
                var n = new ConfigNode(Resident.KerbalismNode);
                kerbalSave.Invoke(data, new object[] { n });
                return n;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] colonies: Kerbalism's data of {name} not copied — settles without it: {e.InnerException ?? e}");
                return null;
            }
        }
    }
}
