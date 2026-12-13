using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Routes;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// «Пассажиры» tab of the Homestead window (ECONOMY.md Б20, passenger_proposals_r4.txt 1.13; порция 5-5б) in flight, at the
    /// space center and in the tracking station: the nodes that have anything of passengers — a terminal, guests, a passenger
    /// route's end, a flight on the way — and the active vessel's node in flight (first, picked by itself when the vessel comes to
    /// another node); the picked one is shown by <see cref="NodeView"/>.
    /// </summary>
    public class PassengersTab
    {
        const float Every = 0.5f;

        readonly NodeView _view = new NodeView();
        Vector2 _scroll = Vector2.zero;
        List<string> _nodes = new List<string>();
        string[] _labels = new string[0];
        string _chosen, _vesselNode;
        /// <summary>Why the nodes cannot be listed (not loaded, failed); null — listed.</summary>
        string _state;
        // logged once a kind: the tick runs twice a second, the drawing every frame — each its own
        string _tickFailed, _drawFailed, _hereFailed;
        float _at = -1f;

        /// <summary>The nodes and the view are worked out at the layout pass, before anything is drawn: every pass of the frame
        /// then sees the same controls (a click only records the choice).</summary>
        void Tick()
        {
            if (_at < 0f || Time.realtimeSinceStartup - _at >= Every)
            {
                _at = Time.realtimeSinceStartup;
                var reg = Fleets.Registry;
                if (reg == null || !reg.IsLoaded || !PassengersScenario.IsLoaded)
                {
                    _state = Loc.T("#LOC_Homestead_PAX_NOT_LOADED");
                    _nodes = new List<string>();
                }
                else
                {
                    _nodes = Nodes(reg, out string here);
                    _state = null;
                    // the vessel came to another node: show it
                    if (here != null && here != _vesselNode)
                        _chosen = here;
                    _vesselNode = here;
                }
                _labels = _nodes.ToArray();
            }
            if (_chosen == null || !_nodes.Contains(_chosen))
                _chosen = _nodes.FirstOrDefault();
            if (_chosen == null)
                _view.Show(null, null);
            else
            {
                int at = _chosen.LastIndexOf(':');
                _view.Show(_chosen.Substring(0, at), _chosen.Substring(at + 1));
            }
            _view.Tick();
        }

        public void Draw()
        {
            if (Event.current.type == EventType.Layout)
            {
                try
                {
                    Tick();
                    _tickFailed = null;
                }
                catch (Exception e)
                {
                    _state = Loc.T("#LOC_Homestead_UI_ActionFailedPlain");
                    _nodes = new List<string>();
                    _labels = new string[0];
                    if (_tickFailed != e.Message)
                    {
                        _tickFailed = e.Message;
                        Debug.LogError($"[Homestead] passengers: the «Пассажиры» tab not worked out: {e}");
                    }
                }
            }
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Width(680), GUILayout.Height(760));
            GUILayout.BeginVertical();
            try
            {
                if (_state != null || _labels.Length == 0)
                {
                    GUILayout.Label(_state ?? Loc.T("#LOC_Homestead_PAX_TAB_NO_NODES"), UIHelper.whiteLabelStyle);
                    return;
                }
                int shown = Array.IndexOf(_labels, _chosen);
                int picked = GUILayout.SelectionGrid(shown, _labels, 3, UIHelper.buttonStyle);
                if (picked != shown && picked >= 0 && picked < _labels.Length)
                    _chosen = _labels[picked];   // shown from the next layout pass
                GUILayout.Space(6f);
                _view.Draw();
                _drawFailed = null;
            }
            catch (Exception e)
            {
                if (_drawFailed != e.Message)
                {
                    _drawFailed = e.Message;
                    Debug.LogError($"[Homestead] passengers: the «Пассажиры» tab failed: {e}");
                }
                GUILayout.Label(Loc.T("#LOC_Homestead_UI_ActionFailedPlain"), UIHelper.whiteLabelStyle);
            }
            finally
            {
                // the groups are closed whatever happens inside: an open one would make Unity complain every frame
                GUI.enabled = true;
                GUILayout.EndVertical();
                GUILayout.EndScrollView();
            }
        }

        /// <summary>The nodes with anything of passengers, by name; <paramref name="here"/> — the active vessel's node in flight
        /// (a node with a depot), first in the list. A route whose ships did not load still names its ends (the view says so).</summary>
        List<string> Nodes(ScenarioPersister reg, out string here)
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var t in PassengersScenario.AllTerminals)
                set.Add(Node(t.Body, t.Biome));
            foreach (var g in Guests.All)
                set.Add(Node(g.Body, g.Biome));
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
            if (first != null)
                list.Insert(0, first);
            return list;
        }

        /// <summary>The active vessel's node in flight; null — none (or not known: the list goes on without it, logged once).</summary>
        string VesselNode(ScenarioPersister reg)
        {
            try
            {
                var v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
                if (v == null || v.mainBody == null)
                    return null;
                string biome = Homestead_AbstractPartModule.GetVesselBiome(v);
                _hereFailed = null;
                return !string.IsNullOrEmpty(biome) && reg.HasEstablishedDepot(v.mainBody.name, biome) ? Node(v.mainBody.name, biome) : null;
            }
            catch (Exception e)
            {
                if (_hereFailed != e.Message)
                {
                    _hereFailed = e.Message;
                    Debug.LogError($"[Homestead] passengers: the node of the active vessel not known, the «Пассажиры» tab lists the others: {e}");
                }
                return null;
            }
        }

        static string Node(string body, string biome) => $"{body}:{biome}";
    }
}
