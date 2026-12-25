using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The models of the buildings of the bases in flight (todo/base-look-tz.md, Вид-2, Вид-3; todo/base-look-2-tz.md): the list of the
    /// config HOMESTEAD_BUILDINGS, copies of the game's models without colliders, their windows lit or dark; the pieces of a camp — frames,
    /// legs, pipes (<see cref="Camp"/>); what stands round the buildings (<see cref="Depot"/>, <see cref="Pad"/>, <see cref="Tower"/>,
    /// <see cref="Line"/>). A copy is only a look: no part, no physics, nothing in the save. The same buildings share their
    /// materials, two sets a model — lit and dark. Lives with <see cref="SitePlanes"/>, which says where they stand.
    /// </summary>
    internal sealed class SiteBuildings
    {
        const string ListNode = "HOMESTEAD_BUILDINGS", Glow = "_EmissiveColor";

        static BuildingList _list;
        static string _slab, _camp;
        static BuildingLook _depot, _pad, _concrete, _mark, _tower, _mast, _end, _wire;
        /// <summary>The pieces of the roads and the ropeways: «ROAD/GATE», «ROPEWAY/MAST»…</summary>
        static readonly Dictionary<string, BuildingLook> Ways = new Dictionary<string, BuildingLook>(StringComparer.Ordinal);
        /// <summary>Models said to be missing in KSP.log already.</summary>
        static readonly HashSet<string> Missing = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Every module the loaded parts may be: its key, title, mass and part.</summary>
        static List<(string Key, string Title, double MassT, string Part)> _modules;

        /// <summary>The config, read once.</summary>
        static BuildingList List
        {
            get
            {
                if (_list != null) return _list;
                var list = new BuildingList();
                var problems = new List<string>();
                foreach (var n in GameDatabase.Instance.GetConfigNodes(ListNode))
                {
                    _slab = n.GetValue("slab") ?? _slab;
                    _camp = n.GetValue("camp") ?? _camp;
                    foreach (var b in n.GetNodes("BUILDING")) list.Add(BuildingLook.Read(b.GetValues, problems), problems);
                    BuildingLook One(string node) => n.HasNode(node) ? BuildingLook.Read(n.GetNode(node).GetValues, problems, node) : null;
                    _depot = One("DEPOT") ?? _depot;
                    _pad = One("PAD") ?? _pad;
                    _concrete = One("CONCRETE_PAD") ?? _concrete;
                    _mark = One("MARK") ?? _mark;
                    _tower = One("TOWER") ?? _tower;
                    BuildingLook OfLine(string node) => n.GetNode("LINE")?.GetNode(node) is ConfigNode l ? BuildingLook.Read(l.GetValues, problems, node) : null;
                    _mast = OfLine("MAST") ?? _mast;
                    _end = OfLine("END") ?? _end;
                    _wire = OfLine("WIRE") ?? _wire;
                    foreach (string way in new[] { "ROAD", "ROPEWAY" })
                        foreach (ConfigNode piece in n.GetNode(way)?.nodes ?? new ConfigNode.ConfigNodeList())
                            if (BuildingLook.Read(piece.GetValues, problems, piece.name) is BuildingLook look) Ways[way + "/" + piece.name] = look;
                }
                foreach (string piece in new[] { "ROAD/GATE", "ROAD/MARK", "ROAD/STRIP", "ROAD/PORTAL", "ROAD/BRIDGE", "ROAD/TRUCK", "ROAD/POST", "ROPEWAY/MAST", "ROPEWAY/CABLE", "ROPEWAY/CAR", "ROPEWAY/STATION" })
                {
                    Ways.TryGetValue(piece, out var way);
                    string lacks = way == null ? "record" : (piece == "ROPEWAY/MAST" || piece == "ROPEWAY/STATION") && !way.HasRope ? "rope"
                        : (piece == "ROAD/STRIP" || piece == "ROAD/BRIDGE" || piece == "ROPEWAY/CABLE") && !(way.LengthM > 0) ? "length" : null;
                    if (lacks != null) problems.Add($"{piece} has no {lacks}: not shown");
                }
                foreach (var p in problems) Debug.LogError($"[Homestead] buildings: {ListNode}: {p}");
                Debug.Log($"[Homestead] buildings: {list.Models.Count()} models for {list.Recipes} recipes");
                return _list = list;
            }
        }

        /// <summary>The picture of the slabs' concrete (4 × 4 m); null — none, the slab is of one colour.</summary>
        internal static Texture2D SlabTexture
        {
            get
            {
                _ = List;
                var t = string.IsNullOrEmpty(_slab) ? null : GameDatabase.Instance.GetTexture(_slab, false);
                if (t == null && Missing.Add("slab")) Debug.LogError($"[Homestead] buildings: no picture «{_slab}» for the slabs — they are shown in one colour");
                return t;
            }
        }

        /// <summary>What stands round the buildings (todo/look-around-tz.md); null — the mod has no record of it or no model: not shown.</summary>
        internal static BuildingLook Depot => There(List == null ? null : _depot);
        internal static BuildingLook Pad => There(List == null ? null : _pad);
        /// <summary>The pad of concrete; null — it is a plain slab.</summary>
        internal static BuildingLook ConcretePad => There(List == null ? null : _concrete);
        /// <summary>The pad of concrete at a stage of its building: the forms on the soil, the wet concrete in them; null — no model for it, the soil alone
        /// is seen (cast — the pad itself). Its top is <see cref="ConcretePad"/>'s.</summary>
        internal static string ConcretePadAt(PadStage stage)
        {
            string model = stage == PadStage.Forms ? ConcretePad?.Forms : stage == PadStage.Wet ? ConcretePad?.Wet : null;
            return model == null || Missing.Contains(model) ? null : model;
        }
        /// <summary>A stake of a mark, one of four; null — plain ones.</summary>
        internal static BuildingLook Stake => There(List == null ? null : _mark);
        internal static BuildingLook Tower => There(List == null ? null : _tower);
        /// <summary>The station at an end of a power line.</summary>
        internal static BuildingLook LineEnd => There(List == null ? null : _end);

        /// <summary>A piece of a road or of a ropeway («ROAD/GATE»); null — the mod has no record of it or no model: not shown.</summary>
        internal static BuildingLook OfWay(string piece) => There(List != null && Ways.TryGetValue(piece, out var look) ? look : null);

        /// <summary>The freight yard whose front the ropes of a ropeway come out of; null — no such record or model.</summary>
        internal static BuildingLook Yard => There(List.Looks.FirstOrDefault(l => l.HasRope));

        static BuildingLook There(BuildingLook look) => look == null || Missing.Contains(look.Model) ? null : look;

        /// <summary>The records of the node's modules by their cells (ModuleRecord).</summary>
        internal static Dictionary<int, Valve.Core.ModuleRecord> RecordsOf(string body, string biome) =>
            (Valve.DebtValve.DepotOf(body, biome)?.Modules ?? new List<Valve.Core.ModuleRecord>()).Where(r => r.CellId > 0)
                .GroupBy(r => r.CellId).ToDictionary(g => g.Key, g => g.First());

        /// <summary>How the cell's module is shown; null — no module there, or no model is made for its recipe. A module with no record
        /// (joined before 0.8.136) is told by its title on the plan, as in BaseZones. The record names no part: where a recipe is of two of
        /// them that look apart (a drill), it is the one whose module weighs nearest to the record's.</summary>
        internal static BuildingLook LookOf(PlanCell c, Dictionary<int, Valve.Core.ModuleRecord> records)
        {
            if (!c.HasModule) return null;
            string key, part = null;
            if (records.TryGetValue(c.Id, out var r))
            {
                key = r.Key;
                if (List.ByPart(key)) part = Modules.Where(m => m.Key == key).OrderBy(m => Math.Abs(m.MassT - r.MassT)).FirstOrDefault().Part;
            }
            else (key, _, _, part) = Modules.FirstOrDefault(m => m.Title == c.Module);
            var look = List.LookOf(key, part);
            return There(look);
        }

        /// <summary>How a module of the recipe is shown that stands on no plan (a station of a field); null — no model is made for it.</summary>
        internal static BuildingLook LookOfRecipe(string recipeKey) => There(List.LookOf(recipeKey));

        static List<(string Key, string Title, double MassT, string Part)> Modules =>
            _modules ?? (_modules = PartLoader.LoadedPartsList.Where(p => p?.partPrefab != null)
                .SelectMany(p => JoiningModule.VariantsOf(p.partPrefab).Where(m => !string.IsNullOrEmpty(m.Key)).Select(m => (m.Key, m.LongTitle, m.MassT, p.name))).ToList());

        // ------------------------------------------------------------------ the copies of a flight

        /// <summary>A model as it is copied: no colliders, the materials of every renderer of it lit and dark.</summary>
        sealed class Look
        {
            public GameObject Template;
            public Material[][] Lit, Dark;
        }

        /// <summary>The pieces of a camp by their names in its folder: what is put together into one mesh a base (SiteFrames), their common
        /// material lit and dark.</summary>
        internal sealed class CampPieces
        {
            public readonly Dictionary<string, (Mesh Mesh, Matrix4x4 Own)> Of = new Dictionary<string, (Mesh, Matrix4x4)>(StringComparer.Ordinal);
            public Material Lit, Dark;
        }

        internal static readonly string[] CampNames = { "camp_frame", "camp_leg", "camp_foot", "line_span", "line_stand", "line_node", "line_end", "line_dive" };
        CampPieces _pieces;

        /// <summary>The pieces of a camp; null — the mod has none, or one of them is missing (KSP.log says which, once): the buildings stand
        /// without them.</summary>
        internal CampPieces Camp
        {
            get
            {
                if (_pieces != null) return _pieces;
                _ = List;
                if (string.IsNullOrEmpty(_camp) || Missing.Contains(_camp)) return null;
                var pieces = new CampPieces();
                foreach (var name in CampNames)
                {
                    var look = LookOf(_camp + "/" + name);
                    if (!(MeshOf(look) is ValueTuple<Mesh, Matrix4x4> mesh))
                    {
                        Missing.Add(_camp);
                        Debug.LogError($"[Homestead] buildings: the piece «{_camp}/{name}» {(look == null ? "is not there" : "has no mesh to read")} — the bases without slabs are shown without frames, legs and pipes");
                        return null;
                    }
                    pieces.Of[name] = mesh;
                    if (pieces.Lit != null) continue;
                    pieces.Lit = look.Lit[0][0];
                    pieces.Dark = look.Dark[0][0];
                }
                return _pieces = pieces;
            }
        }

        /// <summary>The one mesh of a model, the way from it to the model's own place; null — none that reads.</summary>
        static (Mesh Mesh, Matrix4x4 Own)? MeshOf(Look look)
        {
            var filter = look?.Template.GetComponentInChildren<MeshFilter>(true);
            if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable) return null;
            var root = look.Template.transform;
            return (filter.sharedMesh, Matrix4x4.Scale(root.localScale) * root.worldToLocalMatrix * filter.transform.localToWorldMatrix);
        }

        /// <summary>The one mesh of a model with its material, lit and dark — for what is drawn many times or laid on the ground; null — no such model, or
        /// its mesh does not read (KSP.log says so, once).</summary>
        internal (Mesh Mesh, Matrix4x4 Own, Material Lit, Material Dark)? PieceOf(string model)
        {
            var look = LookOf(model);
            if (look == null) return null;
            if (MeshOf(look) is ValueTuple<Mesh, Matrix4x4> m) return (m.Item1, m.Item2, look.Lit[0][0], look.Dark[0][0]);
            if (Missing.Add(model)) Debug.LogError($"[Homestead] buildings: the model «{model}» has no mesh to read — what it shows is not seen");
            return null;
        }

        /// <summary>The mast and the wires of a power line, put together by ten (SiteLines); their common material lit and dark.</summary>
        internal sealed class LinePieces
        {
            public (Mesh Mesh, Matrix4x4 Own) Mast, Wire;
            public BuildingLook MastLook;
            /// <summary>The length of the wires' model, m.</summary>
            public double WireM;
            public Material Lit, Dark;
        }

        LinePieces _line;

        /// <summary>The pieces of a power line; null — the mod has none, or one of them is missing (KSP.log says so, once): no line is seen.</summary>
        internal LinePieces Line
        {
            get
            {
                if (_line != null) return _line;
                if (List == null || _mast == null || _wire == null || Missing.Contains("line")) return null;
                var mast = LookOf(_mast.Model);
                if (MeshOf(mast) is ValueTuple<Mesh, Matrix4x4> m && MeshOf(LookOf(_wire.Model)) is ValueTuple<Mesh, Matrix4x4> w && _wire.LengthM > 0)
                    return _line = new LinePieces { Mast = m, Wire = w, MastLook = _mast, WireM = _wire.LengthM, Lit = mast.Lit[0][0], Dark = mast.Dark[0][0] };
                Missing.Add("line");
                Debug.LogError($"[Homestead] buildings: «{_mast.Model}» or «{_wire.Model}» is not there, has no mesh to read or no length — the power lines are not seen");
                return null;
            }
        }

        readonly Dictionary<string, Look> _looks = new Dictionary<string, Look>(StringComparer.Ordinal);
        readonly List<Material> _own = new List<Material>();

        Look LookOf(string model)
        {
            if (_looks.TryGetValue(model, out var look)) return look;
            var prefab = GameDatabase.Instance.GetModelPrefab(model);
            if (prefab == null)
            {
                if (Missing.Add(model)) Debug.LogError($"[Homestead] buildings: no model «{model}» in the game — what it shows is not seen");
                return null;
            }
            look = new Look { Template = UnityEngine.Object.Instantiate(prefab) };
            look.Template.name = "HomesteadBuilding";
            look.Template.SetActive(false);
            foreach (var c in look.Template.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
            // real light is dear: off until it is asked for (SiteAround), the best the game draws then
            foreach (var l in look.Template.GetComponentsInChildren<Light>(true))
            {
                l.enabled = false;
                l.shadows = LightShadows.None;
                l.renderMode = LightRenderMode.ForcePixel;
            }
            var dark = new Dictionary<Material, Material>();
            Material Dark(Material m)
            {
                if (m == null || !m.HasProperty(Glow)) return m;
                if (dark.TryGetValue(m, out var d)) return d;
                d = new Material(m);
                d.SetColor(Glow, Color.black);
                _own.Add(d);
                return dark[m] = d;
            }
            var renderers = look.Template.GetComponentsInChildren<Renderer>(true);
            look.Lit = renderers.Select(r => r.sharedMaterials).ToArray();
            if (_depot?.Flag != null && model == _depot.Model) Fly(_depot.Flag, renderers, look.Lit);
            look.Dark = look.Lit.Select(set => set.Select(Dark).ToArray()).ToArray();
            return _looks[model] = look;
        }

        /// <summary>The player's flag on the sheet <paramref name="node"/> of the model; the game has none such — the model's own stays.</summary>
        void Fly(string node, Renderer[] renderers, Material[][] materials)
        {
            string url = HighLogic.CurrentGame?.flagURL;
            var flag = string.IsNullOrEmpty(url) ? null : GameDatabase.Instance.GetTexture(url, false);
            int at = Array.FindIndex(renderers, r => r.name == node);
            if (flag == null || at < 0)
            {
                if (Missing.Add("flag " + url)) Debug.LogWarning($"[Homestead] buildings: {(at < 0 ? $"no node «{node}» for the flag on the depot" : $"no picture of the flag «{url}»")} — the depot is shown with the model's own");
                return;
            }
            var m = new Material(materials[at][0]) { mainTexture = flag };
            _own.Add(m);
            materials[at] = new[] { m };
        }

        /// <summary>A building of the model: its floor at the parent's place, its long side along the parent's z; dark. Null — no such model in
        /// the game.</summary>
        internal GameObject Make(string model, Transform slab, bool turned)
        {
            var look = LookOf(model);
            if (look == null) return null;
            var go = UnityEngine.Object.Instantiate(look.Template, slab, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = turned ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;
            Light(go, model, false);
            go.SetActive(true);
            return go;
        }

        /// <summary>The windows and the lamps of a building of the model on or off.</summary>
        internal void Light(GameObject building, string model, bool lit)
        {
            if (building == null || !_looks.TryGetValue(model, out var look)) return;
            var renderers = building.GetComponentsInChildren<Renderer>(true);
            var sets = lit ? look.Lit : look.Dark;
            for (int i = 0; i < renderers.Length && i < sets.Length; i++) renderers[i].sharedMaterials = sets[i];
        }

        internal void Destroy()
        {
            foreach (var l in _looks.Values)
                if (l.Template != null) UnityEngine.Object.Destroy(l.Template);
            foreach (var m in _own)
                if (m != null) UnityEngine.Object.Destroy(m);
            _looks.Clear();
            _own.Clear();
            _pieces = null;
            _line = null;
        }
    }
}
