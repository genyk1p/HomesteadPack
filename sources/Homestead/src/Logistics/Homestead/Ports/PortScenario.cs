using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Homestead.Ports
{
    /// <summary>
    /// The ships filling at fuel ports, in the save (Ф4-3), and once a second their clock (<see cref="PortFills.Tick"/>): in flight, at the Space Center and in
    /// the tracking station. In the editor the orders lie in the save as they are. A FILL that does not read is kept as it is: its reserve is in the
    /// depot's stream.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
    public class PortScenario : ScenarioModule
    {
        public static PortScenario Instance { get; private set; }

        readonly List<PortFill> _fills = new List<PortFill>();
        readonly List<ConfigNode> _broken = new List<ConfigNode>();

        public IList<PortFill> Fills => _fills.AsReadOnly();

        internal void Add(PortFill f) => _fills.Add(f);
        internal void Remove(PortFill f)
        {
            f.Over = true;
            _fills.Remove(f);
        }

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        float _next;
        string _failed;

        void Update()
        {
            if (_fills.Count == 0 || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            try
            {
                PortFills.Tick(this);
            }
            catch (Exception e)
            {
                // said once a message: it would repeat every second
                if (_failed != e.Message)
                {
                    _failed = e.Message;
                    Debug.LogError($"[Homestead] ports: the refuelling not counted: {e}");
                }
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            Homestead.Saves.ConfigSaveNode.Convert(node, "ports", Homestead.Saves.Core.HydrazineSave.Ports);
            _fills.Clear();
            _broken.Clear();
            foreach (var n in node.GetNodes(PortFill.NodeName))
            {
                PortFill f = null;
                string why;
                try
                {
                    f = PortFill.Load(n, out why);
                }
                catch (Exception e)
                {
                    why = e.ToString();
                }
                if (f == null || _fills.Any(x => x.Id == f.Id))
                {
                    _broken.Add(n.CreateCopy());
                    Debug.LogError($"[Homestead] ports: a refuelling of the save not read ({why ?? "the id twice"}) — kept as it is, its reserve stays in the stream: " +
                                   $"«{n.GetValue("ship")}» at {n.GetValue("body")}:{n.GetValue("biome")}");
                    continue;
                }
                _fills.Add(f);
            }
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            foreach (var f in _fills)
                f.Save(node.AddNode(PortFill.NodeName));
            foreach (var b in _broken)
                node.AddNode(b.CreateCopy());
        }
    }
}
