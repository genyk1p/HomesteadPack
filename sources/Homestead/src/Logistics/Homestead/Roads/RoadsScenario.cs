using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>The energy a base without a yard keeps for the recharging of the machines (ТС43): POST { body; biome; kw } — what is taken of its Power now.</summary>
    public sealed class RoadPost
    {
        public const string NodeName = "POST";
        public string Body, Biome;
        public int Kw;
    }

    /// <summary>
    /// The roads and ropeways of the game (todo/roads-tz.md): the pieces, the hauls over them, the parcels' queue and the recharging posts, in the save, and once a second their clock (not in the editor: nothing
    /// is built or comes there). Loading takes nothing anew: the reserves are in the depots' streams, whose scenario may load later. A node that does not read is kept as
    /// it is, with what it holds.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.EDITOR)]
    public class RoadsScenario : ScenarioModule
    {
        public static RoadsScenario Instance { get; private set; }

        readonly List<RoadPiece> _pieces = new List<RoadPiece>();
        readonly List<RoadPost> _posts = new List<RoadPost>();
        readonly List<RoadHaul> _hauls = new List<RoadHaul>();
        readonly List<RoadQueued> _queue = new List<RoadQueued>();
        readonly List<ConfigNode> _broken = new List<ConfigNode>();

        public static bool IsLoaded => Instance != null;
        public static IReadOnlyList<RoadPiece> Pieces => Instance?._pieces ?? new List<RoadPiece>();
        public static IReadOnlyList<RoadPost> Posts => Instance?._posts ?? new List<RoadPost>();
        public static IReadOnlyList<RoadHaul> Hauls => Instance?._hauls ?? new List<RoadHaul>();
        internal static IReadOnlyList<RoadQueued> Queue => Instance?._queue ?? new List<RoadQueued>();
        internal static void Add(RoadQueued q) => Instance?._queue.Add(q);
        internal static void Remove(RoadQueued q) => Instance?._queue.Remove(q);
        public static RoadPiece Piece(int id) => Instance?._pieces.FirstOrDefault(p => p.Id == id);

        /// <summary>The nodes of the save that did not read, of one kind.</summary>
        internal static IEnumerable<ConfigNode> Broken(string name) => Instance?._broken.Where(n => n.name == name) ?? Enumerable.Empty<ConfigNode>();

        /// <summary>Adds the piece with an id of its own: never one a record that did not read or a queued work still names.</summary>
        internal static bool Add(RoadPiece p)
        {
            if (Instance == null) return false;
            int next = 1;
            void Past(string text)
            {
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) next = Math.Max(next, id + 1);
            }
            foreach (var x in Instance._pieces) next = Math.Max(next, x.Id + 1);
            foreach (var n in Broken(RoadPiece.NodeName)) Past(n.GetValue("id"));
            foreach (int id in Construction.ConstructionScenario.RoadPiecesOfJobs()) next = Math.Max(next, id + 1);
            foreach (var s in Instance._hauls.SelectMany(h => h.Way).Concat(Broken(RoadHaul.NodeName).SelectMany(n => Core.NetStep.Read(n.GetValue("pieces")) ?? new List<Core.NetStep>())))
                next = Math.Max(next, s.Piece + 1);
            p.Id = next;
            Instance._pieces.Add(p);
            return true;
        }

        internal static bool Remove(RoadPiece p) => Instance != null && Instance._pieces.Remove(p);

        internal static void Add(RoadHaul h)
        {
            if (Instance == null) return;
            int next = Instance._hauls.Select(x => x.Id).DefaultIfEmpty(0).Max() + 1;
            foreach (var n in Broken(RoadHaul.NodeName))
                if (int.TryParse(n.GetValue("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) next = Math.Max(next, id + 1);
            h.Id = next;
            Instance._hauls.Add(h);
        }

        internal static void Remove(RoadHaul h) => Instance?._hauls.Remove(h);

        internal static void Add(RoadPost p) => Instance?._posts.Add(p);
        internal static void Remove(RoadPost p) => Instance?._posts.Remove(p);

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
        /// <summary>Look now, not at the next second: a parcel has come — at a fast time warp a second is days.</summary>
        internal static void Poke()
        {
            if (Instance != null) Instance._next = 0;
        }

        string _failed;

        void Update()
        {
            if (HighLogic.LoadedSceneIsEditor || _pieces.Count == 0 && _posts.Count == 0 || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            try
            {
                RoadPosts.Tick();
                RoadParcels.Tick();
                _failed = null;
            }
            catch (Exception e)
            {
                // said once a message: it would repeat every second
                if (_failed == e.ToString()) return;
                _failed = e.ToString();
                Debug.LogError($"[Homestead] roads: not looked at: {e}");
            }
        }

        void Keep(ConfigNode n, string why)
        {
            _broken.Add(n.CreateCopy());
            Debug.LogError($"[Homestead] roads: a {n.name} of the save not read ({why}) — kept as it is, with what it holds of the depots: {n.GetValue("body")} " +
                           $"{n.GetValue("a") ?? n.GetValue("biome") ?? n.GetValue("from")} {n.GetValue("b") ?? n.GetValue("to")}");
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            Homestead.Saves.ConfigSaveNode.Convert(node, "roads", Homestead.Saves.Core.HydrazineSave.Roads);
            _pieces.Clear();
            _posts.Clear();
            _hauls.Clear();
            _queue.Clear();
            _broken.Clear();
            foreach (var n in node.GetNodes(RoadPiece.NodeName))
            {
                var p = RoadPiece.Load(n, out string why);
                if (p != null && _pieces.Any(x => x.Id == p.Id)) why = $"the id {p.Id} twice";
                if (why != null) Keep(n, why);
                else _pieces.Add(p);
            }
            foreach (var n in node.GetNodes(RoadPost.NodeName))
            {
                var p = new RoadPost { Body = n.GetValue("body"), Biome = n.GetValue("biome") };
                if (string.IsNullOrEmpty(p.Body) || string.IsNullOrEmpty(p.Biome) || !n.TryGetValue("kw", ref p.Kw) || p.Kw < 1 || _posts.Any(x => x.Body == p.Body && x.Biome == p.Biome))
                    Keep(n, "body, biome or kw");
                else _posts.Add(p);
            }
            foreach (var n in node.GetNodes(RoadHaul.NodeName))
            {
                var h = RoadHaul.Load(n, out string why);
                if (h != null && _hauls.Any(x => x.Id == h.Id)) why = $"the id {h.Id} twice";
                if (why != null)
                {
                    Keep(n, why);
                    continue;
                }
                _hauls.Add(h);
            }
            foreach (var n in node.GetNodes(RoadQueued.NodeName))
            {
                var q = RoadQueued.Load(n, out string why);
                if (q == null) Keep(n, why);
                else _queue.Add(q);
            }
            RoadPosts.Loaded();
            RoadParcels.Loaded();
            RoadNets.Loaded();
            RoadGroundMap.Clear();
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            foreach (var p in _pieces) p.Save(node);
            foreach (var p in _posts)
            {
                var n = node.AddNode(RoadPost.NodeName);
                n.AddValue("body", p.Body);
                n.AddValue("biome", p.Biome);
                n.AddValue("kw", p.Kw);
            }
            foreach (var h in _hauls) h.Save(node);
            foreach (var q in _queue) q.Save(node);
            foreach (var b in _broken) node.AddNode(b.CreateCopy());
        }
    }
}
