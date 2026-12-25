using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Saves.Core;
using UnityEngine;

namespace Homestead.Saves
{
    /// <summary>A ConfigNode for the pure code that turns old saves over (Saves/Core).</summary>
    public sealed class ConfigSaveNode : SaveNode
    {
        readonly ConfigNode _node;

        public ConfigSaveNode(ConfigNode node) { _node = node; }

        public override string Name => _node.name;
        public override List<KeyValuePair<string, string>> Values =>
            _node.values.Cast<ConfigNode.Value>().Select(v => new KeyValuePair<string, string>(v.name, v.value)).ToList();
        public override List<SaveNode> Nodes => _node.GetNodes().Select(n => (SaveNode)new ConfigSaveNode(n)).ToList();

        public override void SetValues(IEnumerable<KeyValuePair<string, string>> values)
        {
            _node.ClearValues();
            foreach (var v in values) _node.AddValue(v.Key, v.Value);
        }

        public override void Remove(SaveNode child) => _node.RemoveNode(((ConfigSaveNode)child)._node);

        /// <summary>
        /// Turns a scenario over before anything of it is read. By a copy: one that throws half-way leaves the node as it was, whole. Never throws; false — nothing to turn over, or it failed
        /// (KSP.log says).
        /// </summary>
        public static bool Convert(ConfigNode scenario, string what, Func<SaveNode, string> how)
        {
            try
            {
                if (!Names(scenario, what == Colonies)) return false;
                var copy = scenario.CreateCopy();
                string done = how(new ConfigSaveNode(copy));
                if (done == null) return false;
                scenario.ClearData();
                copy.CopyTo(scenario);
                Debug.Log($"[Homestead] saves: {what}: {ReplacedResource.From} is {ReplacedResource.To} now, {ReplacedResource.Share.ToString(System.Globalization.CultureInfo.InvariantCulture)} " +
                          $"of a step a step: {done}");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] saves: {what}: {ReplacedResource.From} did not turn into {ReplacedResource.To} — all of it keeps the old name, " +
                               $"which nothing makes or prices any more: {e}");
                return false;
            }
        }

        public const string Colonies = "colonies";

        /// <summary>Whether the old resource is named in it at all; <paramref name="noVessels"/> — but for the ships kept whole in it.</summary>
        static bool Names(ConfigNode node, bool noVessels)
        {
            foreach (ConfigNode.Value v in node.values)
                if (v.name == ReplacedResource.From || v.value != null && v.value.IndexOf(ReplacedResource.From, StringComparison.Ordinal) >= 0) return true;
            foreach (ConfigNode n in node.nodes)
                if (!(noVessels && n.name == "VESSEL") && Names(n, noVessels)) return true;
            return false;
        }
    }
}
