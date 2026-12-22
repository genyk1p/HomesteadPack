using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Passengers;
using Homestead.Routes;
using Homestead.UI;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Пассажиры» of the colonies window (the old window's Passengers.PassengersTab; ECONOMY.md Б20, порция 5-5б) in flight,
    /// at the space center and in the tracking station: the nodes that have anything of passengers — a terminal, guests, a passenger
    /// route's end, a flight on the way — and the active vessel's node in flight (first, picked by itself when the vessel comes to
    /// another node), as buttons three to a row; the node picked is shown by <see cref="NodeView"/> (its uGUI part, NodeViewUi).
    /// </summary>
    public class PassengersTab : ColonyTab
    {
        const int PerRow = 3;

        readonly NodeView view = new NodeView();
        TextMeshProUGUI none;
        RectTransform picker;
        List<string> nodes = new List<string>();
        string chosen, vesselNode, nodesSignature;
        string hereFailed;

        public override string Id => "passengers";
        public override string Name => Loc.T("#LOC_Homestead_PAX_Tab");

        public override void Build(Transform body)
        {
            var t = Section(body);
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(none, false);
            picker = (RectTransform)HsUi.Vertical(t, "nodes", HsStyle.Step).transform;
            HsUi.Layout(picker, -1, -1, 1);
            HsUi.Gap(t, HsStyle.Step);
            view.BuildUi(t);
        }

        public override bool Refresh()
        {
            bool changed = false;
            var reg = Fleets.Registry;
            string state = null;
            if (reg == null || !reg.IsLoaded || !PassengersScenario.IsLoaded)
            {
                state = Loc.T("#LOC_Homestead_PAX_NOT_LOADED");
                nodes = new List<string>();
            }
            else
            {
                nodes = Nodes(reg, out string here);
                // the vessel came to another node: show it
                if (here != null && here != vesselNode) chosen = here;
                vesselNode = here;
            }
            if (chosen == null || !nodes.Contains(chosen)) chosen = nodes.FirstOrDefault();
            if (state == null && nodes.Count == 0) state = Loc.T("#LOC_Homestead_PAX_TAB_NO_NODES");
            if (none.gameObject.activeSelf != (state != null))
            {
                HsUi.Show(none, state != null);
                changed = true;
            }
            HsUi.Set(none, state ?? "");

            string sig = chosen + "#" + string.Join("|", nodes.ToArray());
            if (sig != nodesSignature)
            {
                nodesSignature = null;
                BuildPicker();
                nodesSignature = sig;
                changed = true;
            }

            if (chosen == null) view.Show(null, null);
            else
            {
                int at = chosen.LastIndexOf(':');
                view.Show(chosen.Substring(0, at), chosen.Substring(at + 1));
            }
            view.Tick();
            changed |= view.RefreshUi();
            return changed;
        }

        void BuildPicker()
        {
            for (int i = picker.childCount - 1; i >= 0; i--)
            {
                var child = picker.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
            HsRow row = null;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (i % PerRow == 0) row = new HsRow(picker, false, HsStyle.ButtonHeight).FlushRight();
                string node = nodes[i];
                // the node shown is the main (Wheat) button
                var b = HsButton.Create(row.T, node, () => chosen = node, node == chosen, -1);
                HsUi.Layout(b, -1, HsStyle.ButtonHeight, 1);
            }
            // the last row's buttons keep the width of a third
            if (row != null)
                for (int i = nodes.Count % PerRow == 0 ? 0 : nodes.Count % PerRow; i % PerRow != 0; i++)
                    HsUi.Layout(HsUi.Node(row.T, "empty"), -1, HsStyle.ButtonHeight, 1);
        }

        /// <summary>The nodes with anything of passengers, by name; <paramref name="here"/> — the active vessel's node in flight
        /// (a node with a depot), first in the list (the old tab's Nodes).</summary>
        List<string> Nodes(ScenarioPersister reg, out string here)
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var t in PassengersScenario.AllTerminals) set.Add(Node(t.Body, t.Biome));
            foreach (var g in Guests.All) set.Add(Node(g.Body, g.Biome));
            foreach (var r in reg.SeatRoutes.Where(r => r.Fleet != null || r.HasUnreadShips))
            {
                set.Add(Node(r.OriginBody, r.OriginBiome));
                set.Add(Node(r.DestinationBody, r.DestinationBiome));
            }
            foreach (var t in Trips.All)
            {
                set.Add(Node(t.FromBody, t.FromBiome));
                set.Add(Node(t.ToBody, t.ToBiome));
            }
            here = VesselNode(reg);
            string first = here;
            var list = set.Where(n => n != first).ToList();
            if (first != null) list.Insert(0, first);
            return list;
        }

        /// <summary>The active vessel's node in flight; null — none (or not known: the list goes on without it, logged once).</summary>
        string VesselNode(ScenarioPersister reg)
        {
            try
            {
                var v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
                if (v == null || v.mainBody == null) return null;
                string biome = Homestead_AbstractPartModule.GetVesselBiome(v);
                hereFailed = null;
                return !string.IsNullOrEmpty(biome) && reg.HasEstablishedDepot(v.mainBody.name, biome) ? Node(v.mainBody.name, biome) : null;
            }
            catch (Exception e)
            {
                if (hereFailed != e.Message)
                {
                    hereFailed = e.Message;
                    Debug.LogError($"[Homestead] passengers: the node of the active vessel not known, the «Пассажиры» tab lists the others: {e}");
                }
                return null;
            }
        }

        static string Node(string body, string biome) => $"{body}:{biome}";

        public override string McpState() => "nodes: " + string.Join(", ", nodes.Select(n => n == chosen ? "*" + n : n).ToArray()) + "\n" + NodeView.McpState();

        /// <summary>«node» body:biome — its button; the view's words (NodeView.McpPress: exit, enter, route, pick, launch, cancel,
        /// dismiss, newpath, buy-open, buy-pick, buy-goal, buy), run at once (the view's Tick).</summary>
        public override string McpPress(string what, string arg)
        {
            if (what == "node")
            {
                if (!nodes.Contains(arg)) return "no node «" + arg + "» on the tab";
                chosen = arg;
                return null;
            }
            string r = NodeView.McpPress(what, arg);
            view.Tick();
            return r == "ok" ? null : r;
        }
    }
}
