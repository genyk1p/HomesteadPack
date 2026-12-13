using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.Finance;
using Homestead.Radiation.Core;
using Homestead.UI.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// «Толстая защита» of a cabin (этап 8.7, И25–И28; rules_radiation.txt РД39–РД45): a wall of real mass over Kerbalism's Shielding —
    /// its material and thickness chosen in the VAB, kept for good (in flight it does not change). Its mass and price are counted in
    /// the editor only, from the cabin's surface and volume as Kerbalism has them now (so TweakScale and any part are right), and kept in
    /// the part: an update of Kerbalism or of the part's model changes no standing wall. The drones' module and the crane operator's
    /// cab have a closed wall instead, a cylinder of their own size (<see cref="wallDiameter"/> × <see cref="wallLength"/>). The module
    /// is on every visible cabin by Patches/HabitatWall.cfg (<see cref="patched"/>). What it does to the dose — WallPatch. The part looks
    /// thicker too: an object between «model» and what is in it, scaled across the axis (РД43); never «model» itself (KSP mirrors it,
    /// TweakScale keeps its scale in the craft).
    /// </summary>
    public class HomesteadWall : PartModule, IPartMassModifier, IPartCostModifier
    {
        const string Group = "HomesteadWall", GroupTitle = "#LOC_Homestead_Wall_Group";

        [KSPField(isPersistant = true, guiName = "#LOC_Homestead_Wall_Sigma", guiFormat = "0", guiActiveEditor = true,
                  groupName = Group, groupDisplayName = GroupTitle, groupStartCollapsed = true),
         UI_FloatRange(minValue = 0f, maxValue = 60f, stepIncrement = 1f, scene = UI_Scene.Editor, affectSymCounterparts = UI_Scene.Editor)]
        public float sigma;

        [KSPField(isPersistant = true, guiName = "#LOC_Homestead_Wall_Material", guiActiveEditor = true, groupName = Group, groupDisplayName = GroupTitle),
         UI_ChooseOption(scene = UI_Scene.Editor, affectSymCounterparts = UI_Scene.Editor)]
        public string material = "polyethylene";

        /// <summary>The wall's mass, t, and price as counted in the editor; below 0 — not counted yet (РАД5-C6 г).</summary>
        [KSPField(isPersistant = true)] public float wallMass = -1;
        [KSPField(isPersistant = true)] public float wallCost = -1;

        /// <summary>Set only by Patches/HabitatWall.cfg: the switch «Толстая защита жилья» hides the choice of these parts alone.</summary>
        [KSPField] public bool patched;
        /// <summary>A closed wall round a cylinder of this size, m (the drones' module, the cab); 0 — the open shell of any cabin.</summary>
        [KSPField] public float wallDiameter, wallLength;

        [KSPField(guiName = "#LOC_Homestead_Wall_Is", guiActive = true, guiActiveEditor = true, groupName = Group, groupDisplayName = GroupTitle)]
        public string wallText = "";
        [KSPField(guiName = "#LOC_Homestead_Wall_Costs", guiActiveEditor = true, groupName = Group, groupDisplayName = GroupTitle)]
        public string costText = "";
        [KSPField(guiName = "#LOC_Homestead_Wall_Passes", guiActiveEditor = true, groupName = Group, groupDisplayName = GroupTitle)]
        public string passText = "";
        /// <summary>In flight: what the walls of the whole vessel let through now (WallShips).</summary>
        [KSPField(guiName = "#LOC_Homestead_Wall_Ship", guiActive = true, groupName = Group, groupDisplayName = GroupTitle)]
        public string shipText = "";

        bool Closed => wallDiameter > 0 && wallLength > 0;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Wall_" + key, args);
        static bool Comma => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string N(double v, int decimals) => NumberFormat.Number(v, decimals, Comma);

        // ------------------------------------------------------------ mass and price

        public float GetModuleMass(float defaultMass, ModifierStagingSituation sit) => wallMass > 0 ? wallMass : 0;
        public ModifierChangeWhen GetModuleMassChangeWhen() => ModifierChangeWhen.FIXED;
        public float GetModuleCost(float defaultCost, ModifierStagingSituation sit) => wallCost > 0 ? wallCost : 0;
        public ModifierChangeWhen GetModuleCostChangeWhen() => ModifierChangeWhen.FIXED;

        static readonly HashSet<string> Said = new HashSet<string>();

        void SayOnce(string what, string text)
        {
            if (Said.Count < 100 && Said.Add((part?.partInfo?.name ?? part?.name) + " " + what))
                Debug.LogError($"[Homestead] walls: {part?.partInfo?.name ?? part?.name}: {text} (logged once a part)");
        }

        /// <summary>The thickness and the material of the mass kept now: what the choice goes back to when a new one cannot be counted.</summary>
        [SerializeField] float _countedSigma;
        [SerializeField] string _countedMaterial = "";

        /// <summary>Counts the wall's mass and price by the cabin now; true — they changed. Not countable (the cabin's size or the materials
        /// not readable) — the wall stays what it was, its thickness too: no wall without its mass (KSP.log says why).</summary>
        bool Count()
        {
            if (!CountNow(out bool changed))
            {
                sigma = wallMass > 0 ? _countedSigma : 0;
                if (wallMass > 0 && _countedMaterial.Length > 0) material = _countedMaterial;
                return false;
            }
            _countedSigma = sigma;
            _countedMaterial = material;
            return changed;
        }

        bool CountNow(out bool changed)
        {
            changed = false;
            var math = Walls.Math;
            double tonnes = 0;
            double s = WallMath.Clean(sigma);
            if (s > 0)
            {
                if (math == null) return false;
                if (Closed)
                    tonnes = math.ClosedCylinderT(s, math.Material(material), wallDiameter, wallLength);
                else if (Walls.Size(part, out double volume, out double surface))
                    tonnes = math.OpenShellT(s, math.Material(material), volume, surface);
                else
                {
                    SayOnce("size", "the cabin's volume and surface (Kerbalism's Habitat) not readable — its wall is not counted, the choice goes back");
                    return false;
                }
            }
            float mass = (float)tonnes, cost = math == null ? 0 : (float)(tonnes * math.PricePerT);
            changed = Math.Abs(mass - wallMass) > 1e-5f || Math.Abs(cost - wallCost) > 0.01f;
            wallMass = mass;
            wallCost = cost;
            return true;
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            sigma = (float)WallMath.Clean(sigma);
            // the prefab (the Habitat before this module is loaded already): the part's mass and price in the VAB's list
            if (HighLogic.LoadedScene != GameScenes.LOADING || part == null || part.partInfo != null) return;
            try
            {
                Count();
            }
            catch (Exception e)
            {
                SayOnce("prefab", $"the wall of the new part not counted: {e}");
            }
        }

        // ------------------------------------------------------------ the life of the part

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            try
            {
                var math = Walls.Math;
                if (math != null && Fields[nameof(material)].uiControlEditor is UI_ChooseOption choice)
                {
                    choice.options = math.Materials.Select(m => m.Key).ToArray();
                    choice.display = math.Materials.Select(m => Walls.MaterialTitle(m.Key)).ToArray();
                    material = math.Material(material).Key;
                }
                foreach (var name in new[] { nameof(sigma), nameof(material) })
                {
                    Fields[name].uiControlEditor.onFieldChanged = OnChosen;
                    Fields[name].uiControlEditor.onSymmetryFieldChanged = OnChosen;
                }
                bool editor = HighLogic.LoadedSceneIsEditor;
                // the mass kept is of the choice kept
                _countedSigma = sigma;
                _countedMaterial = material;
                // a part of a .craft without the counted mass (made by hand, or of another version) — once, in flight too
                if (editor || (sigma > 0 && wallMass <= 0)) Count();
                if (editor) GameEvents.onEditorShipModified.Add(OnShipModified);
                ShowFields();
                Texts();
                LookAgain();
                if (sigma > 0) Invoke(nameof(LookAgain), 1f);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] walls: {part?.partInfo?.name}: the wall not set up: {e}");
            }
        }

        public void OnDestroy()
        {
            GameEvents.onEditorShipModified.Remove(OnShipModified);
        }

        void ShowFields()
        {
            bool choice = (!patched || Walls.ChoiceOn) && Walls.Math != null, wall = sigma > 0;
            Fields[nameof(sigma)].guiActiveEditor = choice;
            Fields[nameof(material)].guiActiveEditor = choice && wall;
            Fields[nameof(wallText)].guiActiveEditor = wall;
            Fields[nameof(wallText)].guiActive = wall;
            Fields[nameof(costText)].guiActiveEditor = wall;
            Fields[nameof(passText)].guiActiveEditor = wall;
            Fields[nameof(shipText)].guiActive = wall;
        }

        /// <summary>The slider or the material moved in the editor (this part, or its twin by symmetry).</summary>
        void OnChosen(BaseField field, object was)
        {
            try
            {
                sigma = (float)WallMath.Clean(sigma);
                Changed(true);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] walls: {part?.partInfo?.name}: the choice of the wall not applied: {e}");
            }
        }

        void Changed(bool say)
        {
            bool changed = Count();
            ShowFields();
            Texts();
            if (changed) part.UpdateMass();
            // the look after the numbers: its failure must not leave the old mass in the VAB
            TryLook(true);
            if (changed && say && HighLogic.LoadedSceneIsEditor && EditorLogic.fetch?.ship != null)
                GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship);
        }

        /// <summary>Something of the ship changed in the editor: a variant or TweakScale may have changed this cabin's surface.</summary>
        void OnShipModified(ShipConstruct ship)
        {
            if (!(sigma > 0)) return;
            try
            {
                // no event of its own: this is the answer to one
                Changed(false);
            }
            catch (Exception e)
            {
                SayOnce("modified", $"the wall not counted again: {e}");
            }
        }

        /// <summary>TweakScale says so by name (Part.SendEvent): the part was scaled.</summary>
        [KSPEvent(guiActive = false, guiActiveEditor = false, active = true)]
        public void OnPartScaleChanged(BaseEventDetails data)
        {
            try
            {
                Changed(false);
            }
            catch (Exception e)
            {
                SayOnce("scaled", $"the wall of the scaled part not counted: {e}");
            }
        }

        float _next;
        /// <summary>One for all: the twins by symmetry change together, and «undo» must take one step for them.</summary>
        static float _backupAt = -1;

        public void Update()
        {
            if (_backupAt >= 0 && Time.unscaledTime >= _backupAt)
            {
                // parts moved with the wall: the craft's state is kept anew as after a stock variant (else KSP-Recall puts them back at
                // the next load where the last snapshot had them — the lesson of UniAdapter 0.6.3)
                _backupAt = -1;
                if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null) EditorLogic.fetch.SetBackup();
            }
            if (!(sigma > 0) || !HighLogic.LoadedSceneIsFlight || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1;
            if (part != null && part.PartActionWindow != null) shipText = WallShips.Text(vessel);
        }

        // ------------------------------------------------------------ words

        void Texts()
        {
            var math = Walls.Math;
            if (!(sigma > 0))
            {
                wallText = costText = passText = "";
                return;
            }
            string why = WallPatch.WhyNot(HighLogic.LoadedSceneIsFlight ? vessel : null);
            if (math == null)
            {
                wallText = costText = "?";
                passText = why;
                return;
            }
            var m = math.Material(material);
            string cm = N(math.ThicknessM(sigma, m) * 100, 0);
            // the material has a row of its own in the editor
            wallText = HighLogic.LoadedSceneIsFlight ? L("IsFlight", cm, Walls.MaterialTitle(m.Key), N(sigma, 0)) : L("IsEditor", cm);
            double mass = Math.Max(0, wallMass), fee = LaunchFees.Enabled ? LaunchFees.Rates.VabPerTonne * mass : 0;
            costText = L("CostsIs", N(mass, 2), N(Math.Max(0, wallCost), 0)) + (fee > 0 ? L("CostsFee", N(fee, 0)) : "");
            passText = why ?? L("PassesIs", N(math.PassBelt(sigma) * 100, 1), N(math.PassStorm(sigma) * 100, 1));
        }

        public override string GetModuleDisplayName() => L("ModuleName");

        public override string GetInfo()
        {
            var math = Walls.Math;
            if (math == null) return "";
            double s = WallMath.StandardSigma;
            var text = new StringBuilder(UI.HsText.Format(Closed ? "#LOC_Homestead_Wall_InfoClosed" : "#LOC_Homestead_Wall_Info",
                                                          N(WallMath.MaxSigma, 0), N(s, 0), N(math.PassBelt(s) * 100, 0)));
            double t = Closed ? math.ClosedCylinderT(s, math.Materials[0], wallDiameter, wallLength)
                : Walls.Size(part, out double v, out double a) ? math.OpenShellT(s, math.Materials[0], v, a) : 0;
            if (t > 0)
                text.Append("\n\n").Append(UI.HsText.Format("#LOC_Homestead_Wall_InfoMass", N(s, 0), N(t, 1), N(t * math.PricePerT, 0)));
            return text.ToString();
        }

        // ------------------------------------------------------------ the look (И26)

        public const string ScaleName = "HomesteadWallScale";
        /// <summary>The width of the part's own model, m, by the part's name (from the prefab).</summary>
        static readonly Dictionary<string, float> Widths = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>The factor the model is shown with now (a copy made in the editor is a clone: it has it too).</summary>
        [SerializeField] float _shown = 1;

        /// <summary>At the start, and a second later: the cubes may have come anew after it (the game's own loading of the part, a variant
        /// switch of another module).</summary>
        void LookAgain() => TryLook(false);

        void TryLook(bool move)
        {
            try
            {
                Look(move);
            }
            catch (Exception e)
            {
                SayOnce("look", $"the thicker look not set: {e}");
            }
        }

        double Width()
        {
            var prefab = part.partInfo?.partPrefab;
            if (prefab == null) return 0;
            if (!Widths.TryGetValue(part.partInfo.name, out float w))
                Widths[part.partInfo.name] = w = (float)WidthOf(prefab, false);
            // TweakScale scales the part's rescaleFactor with its model
            return prefab.rescaleFactor > 0 ? w * (part.rescaleFactor / prefab.rescaleFactor) : w;
        }

        /// <summary>The wider of the model's sizes across the part's axis, m; only of what is shown now, if <paramref name="shownOnly"/>.</summary>
        static double WidthOf(Part p, bool shownOnly)
        {
            var model = p.transform.Find("model");
            if (model == null) return 0;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = -min;
            bool any = false;
            void Add(Transform t, Mesh mesh)
            {
                if (mesh == null) return;
                var b = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? 1 : -1, (i & 2) == 0 ? 1 : -1, (i & 4) == 0 ? 1 : -1));
                    var q = p.transform.InverseTransformPoint(t.TransformPoint(corner));
                    min = Vector3.Min(min, q);
                    max = Vector3.Max(max, q);
                    any = true;
                }
            }
            foreach (var f in model.GetComponentsInChildren<MeshFilter>(true))
            {
                var r = f.GetComponent<MeshRenderer>();
                if (r != null && (!shownOnly || (r.enabled && f.gameObject.activeInHierarchy))) Add(f.transform, f.sharedMesh);
            }
            foreach (var s in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (!shownOnly || (s.enabled && s.gameObject.activeInHierarchy)) Add(s.transform, s.sharedMesh);
            return any ? Math.Max(max.x - min.x, max.z - min.z) : 0;
        }

        /// <summary>Makes the part look as thick as its wall; <paramref name="move"/> — the parts on its side (and the part itself on the
        /// side of another) move out with the wall, as TweakScale does: only on a change in the editor, a loaded craft has them there.</summary>
        void Look(bool move)
        {
            var math = Walls.Math;
            if (part == null || part.partInfo?.partPrefab == null) return;
            bool wall = math != null && sigma > 0;
            float k = wall ? (float)math.LookFactor(sigma, math.Material(material), Width()) : 1;
            var model = part.transform.Find("model");
            if (model == null) return;
            var scale = model.Find(ScaleName);
            if (scale == null)
            {
                if (k == 1) return;   // no wall, never had one: the part is not touched at all
                scale = new GameObject(ScaleName) { layer = model.gameObject.layer }.transform;
                var inside = new List<Transform>();
                foreach (Transform child in model) inside.Add(child);
                scale.SetParent(model, false);
                foreach (var child in inside) child.SetParent(scale, false);
            }
            scale.localScale = new Vector3(k, 1, k);
            float was = _shown;
            _shown = k;
            var back = SideNode(was, k);
            if (move && Math.Abs(k - was) > 1e-5f) MoveOut(was, k, back);
            MoveHatch(wall ? (float)math.ThicknessM(sigma, math.Material(material)) : 0);
            Cubes(was, k);
        }

        /// <summary>
        /// The point this part is put on another's side with (its surface node) stands on the wall, not inside it: × k across the axis. The
        /// node is kept in the craft and loaded with it, and TweakScale sets it anew — so it is asked whether the wall is in it, by the
        /// prefab's (× TweakScale). In the editor only. Returns how far it moved, in the part's own axes.
        /// </summary>
        Vector3 SideNode(float was, float k)
        {
            var node = part.srfAttachNode;
            var own = part.partInfo.partPrefab.srfAttachNode;
            if (!HighLogic.LoadedSceneIsEditor || node == null || own == null) return Vector3.zero;
            float scale = part.partInfo.partPrefab.rescaleFactor > 0 ? part.rescaleFactor / part.partInfo.partPrefab.rescaleFactor : 1;
            float bare = new Vector2(own.position.x, own.position.z).magnitude * scale;
            // a node at the axis, or moved by another module (a variant): left as it is
            float had = Had(new Vector2(node.position.x, node.position.z).magnitude, bare, was, k, 0.01f);
            if (had < 0 || Math.Abs(k / had - 1) < 1e-5f) return Vector3.zero;
            var before = node.position;
            node.position = new Vector3(before.x * k / had, before.y, before.z * k / had);
            // SetMirror writes position from the original one
            node.originalPosition = new Vector3(node.originalPosition.x * k / had, node.originalPosition.y, node.originalPosition.z * k / had);
            return node.position - before;
        }

        /// <summary>The parts on this one's side keep their place on it, farther from the axis; this part on another's side — away from it, by
        /// as much as its surface node moved (<paramref name="node"/>).</summary>
        void MoveOut(float was, float now, Vector3 node)
        {
            if (!HighLogic.LoadedSceneIsEditor || !(was > 0)) return;
            bool moved = false;
            foreach (var child in part.children)
            {
                if (child == null || child.attachMode != AttachModes.SRF_ATTACH || child.srfAttachNode == null || child.srfAttachNode.attachedPart != part) continue;
                var at = part.transform.InverseTransformPoint(child.transform.TransformPoint(child.srfAttachNode.position));
                float f = now / was - 1;
                moved |= Shift(child, part.transform.TransformVector(new Vector3(at.x * f, 0, at.z * f)));
            }
            if (part.parent != null && part.attachMode == AttachModes.SRF_ATTACH && part.srfAttachNode != null && part.srfAttachNode.attachedPart == part.parent)
                moved |= Shift(part, part.transform.TransformVector(-node));
            if (moved) _backupAt = Time.unscaledTime + 0.5f;
        }

        static bool Shift(Part p, Vector3 world)
        {
            if (world.sqrMagnitude < 1e-10f) return false;
            var before = p.transform.localPosition;
            p.transform.position += world;
            // the editor's offset tool keeps the attach point apart from the player's offset: both stay right
            p.attPos0 += p.transform.localPosition - before;
            return true;
        }

        /// <summary>The hatch of the construction's own cabins stands outside the hull (Construction/PartHatch): out by the wall.</summary>
        void MoveHatch(float thickness)
        {
            var hatch = part.transform.Find(Construction.PartHatch.Name);
            var own = hatch == null ? null : part.partInfo.partPrefab.transform.Find(Construction.PartHatch.Name);
            if (hatch != null && own != null) hatch.localPosition = own.localPosition + Vector3.forward * thickness;
        }

        /// <summary>
        /// The air's drag of the wider part (РД43): the sides × k, the ends × k². The cubes are the game's: it clones them with the part,
        /// may load them anew from the prefab after this module has started, and a variant switch renders them from the part as it is
        /// shown — so each cube is asked by its width whether the wall is in it: as the prefab's of the same name (× TweakScale), else as
        /// the model shown now. <paramref name="was"/> — the factor shown before this change.
        /// </summary>
        void Cubes(float was, float k)
        {
            var list = part.DragCubes;
            if (list == null || list.Cubes == null || list.None || list.Procedural) return;
            var prefab = part.partInfo.partPrefab;
            float scale = prefab.rescaleFactor > 0 ? part.rescaleFactor / prefab.rescaleFactor : 1;
            double bare = -1;
            bool changed = false;
            foreach (var cube in list.Cubes)
            {
                if (cube == null) continue;
                var own = prefab.DragCubes?.Cubes?.Find(c => c != null && c.Name == cube.Name);
                float had = own == null ? -1 : Had(cube.Size.x, own.Size.x * scale, was, k, 0.01f);
                if (had < 0)
                {
                    if (bare < 0) bare = WidthOf(part, true) / k;
                    had = bare > 0 ? Had(Math.Max(cube.Size.x, cube.Size.z), (float)bare, was, k, float.MaxValue) : 1;
                }
                float f = k / had;
                if (Math.Abs(f - 1) < 1e-4f) continue;
                cube.Size = new Vector3(cube.Size.x * f, cube.Size.y, cube.Size.z * f);
                for (int face = 0; face < 6; face++)
                {
                    bool end = face == (int)DragCube.DragFace.YP || face == (int)DragCube.DragFace.YN;
                    cube.Area[face] *= end ? f * f : f;
                    if (!end) cube.Depth[face] *= f;
                }
                changed = true;
            }
            if (changed) list.ForceUpdate(true, true, false);
        }

        /// <summary>The factor of the wall a width has in it — none (1), the one shown before, the one now; below 0 — none of them fits within
        /// <paramref name="tolerance"/> (a share of the width).</summary>
        static float Had(float width, float bare, float was, float now, float tolerance)
        {
            if (!(bare > 0)) return -1;
            float best = -1, least = float.MaxValue;
            foreach (float f in new[] { now, was, 1f })
            {
                float off = Math.Abs(width / bare - f);
                if (off < least - 1e-6f)
                {
                    least = off;
                    best = f;
                }
            }
            return least <= tolerance ? best : -1;
        }

        // ------------------------------------------------------------ tests (MCP)

        static List<HomesteadWall> Shown()
        {
            var parts = HighLogic.LoadedSceneIsEditor ? EditorLogic.fetch?.ship?.parts : FlightGlobals.ActiveVessel?.parts;
            return (parts ?? new List<Part>()).Where(p => p != null).Select(p => p.FindModuleImplementing<HomesteadWall>()).Where(w => w != null).ToList();
        }

        /// <summary>Test (MCP): the walls of the editor's ship (of the active vessel) — mass, price, look, drag cubes, place.</summary>
        public static string McpList()
        {
            var lines = new List<string>();
            foreach (var w in Shown())
            {
                var p = w.part;
                Walls.Size(p, out double v, out double s);
                var cube = p.DragCubes?.Cubes?.FirstOrDefault();
                var model = p.transform.Find("model");
                var scale = model == null ? null : model.Find(ScaleName);
                lines.Add($"{p.partInfo.name} [{p.persistentId}] sigma={w.sigma:0.##} {w.material} wallMass={w.wallMass:0.######} wallCost={w.wallCost:0.##} " +
                          $"part.mass={p.mass:0.######} V={v:0.###} S={s:0.###} patched={w.patched} choice={w.Fields[nameof(sigma)].guiActiveEditor} " +
                          $"k={(scale == null ? "-" : scale.localScale.ToString("0.0000"))} width={w.Width():0.###} model={model?.localScale.ToString("0.###")} " +
                          $"last={p.Modules.IndexOf(w)}/{p.Modules.Count - 1} " +
                          (cube == null ? "" : $"cube {cube.Name} size={cube.Size.ToString("0.000")} area=[{string.Join(" ", cube.Area.Select(a => a.ToString("0.###")).ToArray())}]") +
                          $" at={p.transform.position.ToString("0.000")} | {w.wallText} | {w.costText} | {w.passText} | {w.shipText}");
            }
            return lines.Count == 0 ? "no walls" : string.Join("\n", lines.ToArray());
        }

        /// <summary>Test (MCP): sets the wall of every part named <paramref name="partName"/> ("" — all) of the editor's ship, as the
        /// part's window does.</summary>
        public static string McpSet(string partName, double sigma, string material)
        {
            if (!HighLogic.LoadedSceneIsEditor) return "not in the editor";
            int n = 0;
            foreach (var w in Shown())
            {
                if (!string.IsNullOrEmpty(partName) && w.part.partInfo.name != partName) continue;
                w.sigma = (float)sigma;
                if (!string.IsNullOrEmpty(material)) w.material = material;
                w.OnChosen(null, null);
                n++;
            }
            return $"{n} walls set\n" + McpList();
        }
    }
}
