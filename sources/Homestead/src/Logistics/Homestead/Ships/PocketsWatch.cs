using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Ships.Core;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// Ф32 Г (todo/finance-module-tz.md, Д-fin-7): an item in a kerbal's pockets is bought once and stays the kerbal's. Taken
    /// out of the pockets in the VAB/SPH (put on the ship, into a container, or thrown away) it is sold as a part recovered
    /// at the Space Center (ФН35: not flown — what was paid for it, flown — 25 % of today's price, not above what was paid).
    /// The bought items (with «paid») in the pockets of the kerbals at the Space Center are read from the roster when the
    /// editor starts and again in the Space Center (or the tracking station) after it, from the save the game made on
    /// leaving the editor — the money goes in there, with the scenario loaded, so it reaches the next save (paid while
    /// leaving, it was lost: the game saves before the scene changes and the next scene loads that save). An item moved
    /// from one kerbal to another is in both lists and costs nothing. A kerbal that died or left an item at a base is not
    /// at the Space Center: nothing is paid. Leaving the editor for a flight (a launch past the list) pays nothing.
    /// Ф-К2 (Д-fin-18): pieces added in the editor to a bought stack (a stack keeps one «paid» for all its pieces) are marked
    /// «unpaid» on leaving it — the next rollout with the kerbal pays them (ShipCopies.PocketsToBuy, PocketsMarkup). Pieces
    /// taken out go first from those not paid; a stack that grew in flight (repair kits taken from the ship's container) is
    /// not marked: those were paid with their ship.
    /// Also: a ship loaded into the editor (from a file, or by a revert) has its copies' marks cleared — every copy in the
    /// editor is new; a copy with an old «paid» moved into a pocket would pass for a bought item.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class PocketsWatch : MonoBehaviour
    {
        /// <summary>The bought items when the editor started, and the save they belong to.</summary>
        static Dictionary<string, List<RecoveryCopy>> pending;
        /// <summary>The pieces of the bought stacks when the editor started: key → kerbal → pieces (Ф-К2).</summary>
        static Dictionary<string, Dictionary<string, int>> pendingTotals;
        static string pendingSave;

        void Start()
        {
            if (HighLogic.LoadedSceneIsEditor)
            {
                try
                {
                    var crew = AtSpaceCenter().ToList();
                    pending = Finances.Enabled ? ShipCopies.BoughtPockets(crew, true) : null;
                    pendingTotals = pending != null ? ShipCopies.BoughtTotals(crew) : null;
                    pendingSave = HighLogic.SaveFolder;
                }
                catch (Exception e)
                {
                    pending = null;
                    pendingTotals = null;
                    Debug.LogError($"[Homestead] ships: the crew's pockets not read on entering the editor — items taken out now are not paid back, items added to bought stacks are not marked to pay: {e}");
                }
                GameEvents.onEditorLoad.Add(OnEditorLoad);
                StartCoroutine(ClearStartupShip());
                return;
            }
            if (pending == null) return;
            var was = pending;
            var wasTotals = pendingTotals ?? new Dictionary<string, Dictionary<string, int>>();
            string save = pendingSave;
            pending = null;
            pendingTotals = null;
            if (save != HighLogic.SaveFolder) return;   // another game was loaded meanwhile
            if (HighLogic.LoadedScene != GameScenes.SPACECENTER && HighLogic.LoadedScene != GameScenes.TRACKSTATION)
            {
                Debug.Log($"[Homestead] ships: left the editor for {HighLogic.LoadedScene} — items taken out of the pockets there are not paid back, items added to bought stacks there are not marked to pay (Ф-К2)");
                return;
            }
            StartCoroutine(Settle(was, wasTotals));
        }

        void OnDestroy() => GameEvents.onEditorLoad.Remove(OnEditorLoad);

        /// <summary>The kerbals at the Space Center: available, or assigned by the editor to its ship's crew (the editor marks
        /// them so, and the save made on leaving it may keep that) but on no vessel of the game.</summary>
        static IEnumerable<ProtoCrewMember> AtSpaceCenter()
        {
            var game = HighLogic.CurrentGame;
            if (game?.CrewRoster == null) return Enumerable.Empty<ProtoCrewMember>();
            var flying = new HashSet<string>();
            if (game.flightState?.protoVessels != null)
                foreach (var pv in game.flightState.protoVessels)
                    foreach (var k in pv.GetVesselCrew())
                        if (k != null) flying.Add(k.name);
            return game.CrewRoster.Crew.Where(k => k.rosterStatus == ProtoCrewMember.RosterStatus.Available
                || (k.rosterStatus == ProtoCrewMember.RosterStatus.Assigned && !flying.Contains(k.name))).ToList();
        }

        IEnumerator Settle(Dictionary<string, List<RecoveryCopy>> was, Dictionary<string, Dictionary<string, int>> wasTotals)
        {
            for (int i = 0; i < 600 && FinanceScenario.Instance == null; i++) yield return null;
            yield return null;
            var finance = FinanceScenario.Instance;
            var model = Finances.Model;
            if (finance == null || model == null || !Finances.Enabled)
            {
                Debug.LogWarning("[Homestead] ships: no finance module after the editor — items taken out of the pockets there are not paid back, items added to bought stacks there are not marked to pay (Ф-К2)");
                yield break;
            }
            List<ProtoCrewMember> crew;
            Dictionary<string, Dictionary<string, int>> now;
            try
            {
                crew = AtSpaceCenter().ToList();
                now = ShipCopies.BoughtTotals(crew);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the crew's pockets not read after the editor — items taken out are not paid back, items added to bought stacks are not marked to pay (Ф-К2): {e}");
                yield break;
            }
            // By key (part|paid|flown|refit|paidRes; moved between kerbals — the same key): the paid pieces before, all its pieces
            // now. Taken out go first from those not paid; what is left over the paid ones is not paid (Ф-К2).
            var sold = new List<RecoveryCopy>();
            var names = new List<string>();
            int unpaid = 0, unpaidBefore = 0;
            foreach (string key in was.Keys.Union(now.Keys).ToList())
            {
                int paidBefore = was.TryGetValue(key, out var list) ? list.Count : 0;
                now.TryGetValue(key, out var after);
                wasTotals.TryGetValue(key, out var before);
                int piecesNow = after?.Values.Sum() ?? 0;
                int paidNow = Math.Min(paidBefore, piecesNow);
                int gone = paidBefore - paidNow;
                for (int i = 0; i < gone; i++) sold.Add(list[i]);
                if (gone > 0) names.Add($"{key.Split('|')[0]} x{gone}");
                unpaidBefore += Math.Max(0, (before?.Values.Sum() ?? 0) - paidBefore);
                if (after == null) continue;
                try
                {
                    var grown = after.ToDictionary(x => x.Key, x => x.Value - (before != null && before.TryGetValue(x.Key, out int b) ? b : 0));
                    unpaid += ShipCopies.MarkUnpaid(crew, key, piecesNow - paidNow, grown);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] ships: {key.Split('|')[0]}: the pieces of bought stacks not paid yet ({piecesNow - paidNow}) not marked — added ones ride free at the next rollout (Ф-К2): {e}");
                }
            }
            if (unpaid > 0 || unpaidBefore > 0)
                Debug.Log($"[Homestead] ships: pieces of bought stacks in the crew's pockets waiting for payment at the next rollout with them: {unpaid} (before the editor {unpaidBefore}) (Ф-К2)");
            if (sold.Count == 0) yield break;
            try
            {
                double money = ShipMoney.RecoveryValue(ShipRules.From(model), sold, 1, out _, out _);
                finance.PocketsSold(money, names);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: items taken out of the crew's pockets in the editor not paid back ({string.Join(", ", names)}): {e}");
            }
        }

        IEnumerator ClearStartupShip()
        {
            // A revert to the editor loads its ship at the editor's start, without onEditorLoad.
            yield return null;
            ClearMarks(EditorLogic.fetch?.ship);
        }

        void OnEditorLoad(ShipConstruct ship, KSP.UI.Screens.CraftBrowserDialog.LoadType type) => ClearMarks(ship);

        static void ClearMarks(ShipConstruct ship)
        {
            if (ship == null) return;
            try
            {
                int n = ShipCopies.ClearMarks(ship);
                if (n > 0) Debug.Log($"[Homestead] ships: {n} copies loaded into the editor had marks of an old ship — cleared (every copy here is new)");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the marks of copies loaded into the editor not cleared: {e}");
            }
        }
    }
}
