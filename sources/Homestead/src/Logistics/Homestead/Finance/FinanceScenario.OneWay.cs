using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Ships.Series;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The drafts of one-way routes' rockets (todo/serial-tz.md Н-21, Cr2-15; СЕР17): what the VAB found of a cargo rocket at
    /// queueing, by the id of the ship of the list — the transporter reads it at A (СЕР15) and the scoring at B writes the
    /// launcher and the trip by it. A draft goes with its ship cancelled or scrapped, is counted again with an edit, and is
    /// dropped at a load when neither the list nor a vessel of the game has the ship any more.
    /// </summary>
    public partial class FinanceScenario
    {
        const string DraftsNode = "ROUTE_DRAFTS";
        readonly Dictionary<string, RouteDraft> routeDrafts = new Dictionary<string, RouteDraft>();
        /// <summary>DRAFT nodes that did not read: written back as they were (a fixed version may read them).</summary>
        readonly List<ConfigNode> unreadDrafts = new List<ConfigNode>();
        /// <summary>ROUTE_DRAFTS as read, while its reading failed as a whole: written back unchanged.</summary>
        ConfigNode draftsRead;

        /// <summary>The draft of the ship of the list <paramref name="shipId"/>, or null.</summary>
        public RouteDraft RouteDraftOf(string shipId) =>
            shipId != null && routeDrafts.TryGetValue(shipId, out var d) ? d : null;

        /// <summary>Н-21: the rocket just queued (or edited, <paramref name="ship"/> of the editor) as a one-way route's rocket —
        /// its draft, or none (not a cargo rocket, the SPH). A failure only costs the draft (KSP.log): the ship is queued.</summary>
        void NoteRouteDraft(string id, ShipConstruct ship, SeriesRegistry.Plan plan, bool sph)
        {
            routeDrafts.Remove(id);
            if (sph) return;   // СЕР14: the pad of the VAB only
            try
            {
                var d = RouteRockets.Analyze(ship, plan, out bool counting);
                if (d == null) return;
                d.ShipId = id;
                if (counting && !d.Good)
                    Debug.LogWarning($"[Homestead] one-way: «{ship.shipName}» queued while LauncherRating counted the stages — no rating, " +
                                     "queue it again for a one-way route");
                routeDrafts[id] = d;
                Debug.Log($"[Homestead] one-way: «{ship.shipName}» ({id}): {d.Verdict}{(d.Why.Length > 0 ? " — " + d.Why : "")}, " +
                          $"{d.Tonnes} t, launcher {(d.MatchKey.Length > 0 ? d.MatchKey + (d.Marked ? " (marked)" : "") : d.EditOf.Length > 0 ? "edit of " + d.EditOf : "new")}, " +
                          $"top {d.Top}, trip work {d.Trip.LauncherWork:F2} + {d.Trip.RestWork:F2} + {d.Trip.PadWork:F2} t, " +
                          $"{d.Trip.Containers} containers, stock {d.Trip.StockCost:F0}, fee {d.Trip.LaunchFee:F0}");
                var draft = d;
                Diagnostics.CareerEvents.Fire("route_draft", () => Diagnostics.CareerEvents.F("id", id, "name", draft.Name, "verdict",
                    draft.Verdict, "why", draft.Why, "tonnes", draft.Tonnes, "match", draft.MatchKey, "edit_of", draft.EditOf,
                    "marked", draft.Marked, "containers", draft.Trip.Containers, "launcher_work_t", draft.Trip.LauncherWork,
                    "rest_work_t", draft.Trip.RestWork, "pad_work_t", draft.Trip.PadWork, "stock", draft.Trip.StockCost));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] one-way: «{ship?.shipName}» ({id}): its draft as a one-way rocket failed — it cannot start " +
                               $"a one-way route until queued again: {e}");
            }
        }

        /// <summary>Drafts of edits queued, by ship (null — the edited rocket has none): they replace the ship's draft when the
        /// edit is done (Cr2-15 «при готовой правке»), a cancelled edit leaves the old one.</summary>
        readonly Dictionary<string, RouteDraft> pendingDrafts = new Dictionary<string, RouteDraft>();

        void NotePendingRouteDraft(string id, ShipConstruct ship, SeriesRegistry.Plan plan, bool sph)
        {
            var had = RouteDraftOf(id);
            NoteRouteDraft(id, ship, plan, sph);   // into routeDrafts for a moment: taken out at once, the old one back
            pendingDrafts[id] = RouteDraftOf(id);
            routeDrafts.Remove(id);
            if (had != null) routeDrafts[id] = had;
        }

        void ApplyPendingRouteDraft(string id)
        {
            if (id == null || !pendingDrafts.TryGetValue(id, out var d)) return;
            pendingDrafts.Remove(id);
            routeDrafts.Remove(id);
            if (d != null) routeDrafts[id] = d;
            Debug.Log($"[Homestead] one-way: the edit of ship {id} is done — its draft {(d != null ? d.Verdict : "gone (no cargo rocket)")}");
        }

        void DropPendingRouteDraft(string id)
        {
            if (id != null) pendingDrafts.Remove(id);
        }

        /// <summary>The draft goes with its ship (cancelled, scrapped, spent by a scoring).</summary>
        public void DropRouteDraft(string id)
        {
            if (id != null) pendingDrafts.Remove(id);
            if (id != null && routeDrafts.Remove(id))
                Debug.Log($"[Homestead] one-way: draft {id} dropped");
        }

        void LoadRouteDrafts(ConfigNode node)
        {
            routeDrafts.Clear();
            unreadDrafts.Clear();
            pendingDrafts.Clear();
            var dn = node.GetNode(DraftsNode);
            draftsRead = dn?.CreateCopy();   // cleared below once it has read: a failure keeps the save's drafts as they were
            if (dn == null) return;
            // the list not read: which ship is gone cannot be told — every draft is kept
            bool prune = unreadShipyard == null;
            // Cr2-15: a draft whose ship is neither in the list nor a vessel of the game (lost, recovered, back in the list under a
            // new id) is dropped: the save does not grow by a craft a queueing
            var flying = new HashSet<string>();
            foreach (var pv in HighLogic.CurrentGame?.flightState?.protoVessels ?? new List<ProtoVessel>())
            {
                string sid = Homestead.Ships.ShipCopies.ShipIdOf(pv);
                if (!string.IsNullOrEmpty(sid)) flying.Add(sid);
            }
            foreach (var n in dn.GetNodes("DRAFT"))
            {
                var d = RouteDraft.Load(n, out string error);
                if (d == null)
                {
                    unreadDrafts.Add(n.CreateCopy());
                    Debug.LogError($"[Homestead] one-way: a draft of ship {n.GetValue("ship")} not read ({error}) — kept in the save as it was; " +
                                   "its rocket cannot start or score a one-way route until it reads");
                    continue;
                }
                if (n.GetValue("pending") == "True")
                {
                    pendingDrafts[d.ShipId] = d;
                    continue;
                }
                if (prune && Yard.Find(d.ShipId) == null && !flying.Contains(d.ShipId))
                {
                    Debug.Log($"[Homestead] one-way: draft of «{d.Name}» ({d.ShipId}) dropped: no such ship in the list or in the game");
                    continue;
                }
                routeDrafts[d.ShipId] = d;
            }
            foreach (var n in dn.GetNodes("PENDING_NONE"))
                if (!string.IsNullOrEmpty(n.GetValue("ship"))) pendingDrafts[n.GetValue("ship")] = null;
            draftsRead = null;
        }

        void SaveRouteDrafts(ConfigNode node)
        {
            if (draftsRead != null)
            {
                node.AddNode(draftsRead.CreateCopy());   // its reading failed: as it was
                return;
            }
            if (routeDrafts.Count == 0 && unreadDrafts.Count == 0 && pendingDrafts.Count == 0) return;
            var dn = node.AddNode(DraftsNode);
            foreach (var d in routeDrafts.Values) d.Save(dn.AddNode("DRAFT"));
            foreach (var p in pendingDrafts)
            {
                if (p.Value == null)
                {
                    dn.AddNode("PENDING_NONE").AddValue("ship", p.Key);
                    continue;
                }
                var pn = dn.AddNode("DRAFT");
                p.Value.Save(pn);
                pn.AddValue("pending", "True");
            }
            foreach (var n in unreadDrafts) dn.AddNode(n.CreateCopy());
        }

        /// <summary>For the tests through MCP: the draft of a ship of the list (its id), one line; "" — all of them.</summary>
        public string McpRouteDraft(string shipId = "")
        {
            var list = string.IsNullOrEmpty(shipId) ? routeDrafts.Values.ToList()
                : routeDrafts.Values.Where(d => d.ShipId == shipId).ToList();
            if (list.Count == 0) return "no draft";
            return string.Join("\n", list.Select(d => string.Format(CultureInfo.InvariantCulture,
                "{0} «{1}»: {2}{3}, {4} t, match {5}{6}, editOf {7}, top {8}, rocket {9}, trip: launcher {10:0.###} t, rest {11:0.###} t, " +
                "pad {12:0.###} t, {13} containers, stock {14:0}, lift {15:0}, full {16:0.###} t, fee {17:0}, groups {18}, craft {19}",
                d.ShipId, d.Name, d.Verdict, d.Why.Length > 0 ? " (" + d.Why + ")" : "", d.Tonnes, d.MatchKey, d.Marked ? " marked" : "",
                d.EditOf, d.Top, d.RocketKey.Length > 8 ? d.RocketKey.Substring(0, 8) : d.RocketKey, d.Trip.LauncherWork, d.Trip.RestWork,
                d.Trip.PadWork, d.Trip.Containers, d.Trip.StockCost, d.Trip.Lift, d.Trip.FullMass, d.Trip.LaunchFee, d.Trip.Groups.Count,
                d.Craft?.GetNodes("PART").Length ?? 0)));
        }
    }
}
