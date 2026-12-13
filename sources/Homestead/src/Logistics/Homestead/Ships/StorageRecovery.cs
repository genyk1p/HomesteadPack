using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Homestead.Finance;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Ships
{
    /// <summary>
    /// A flown ship back into the list (todo/finance-module-tz.md Ф-12; rules ФН37: «вернувшийся летавший кладётся в список без
    /// денег»). With the finance module on, the flight scene's recovery button asks: recover (the money by copies, ФН35) or put
    /// the ship into the VAB's or the SPH's list. The list takes a craft made from the vessel as it stands (Kerbal Construction
    /// Time's FromInFlightVessel: the vessel turned upright for the editor while its craft is saved; KCT is GPL-3 —
    /// GameData/Homestead/Finance/NOTICE.txt), cleaned (<see cref="ShipCopies.Sanitize"/>); the game's recovery then runs as
    /// usual (crew, science), and RecoveryRefund puts the ship into the list instead of paying for it. (KCT, which replaced
    /// the same button with its own storage, left the modpack in 0.6.6, Ф-14.)
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class StorageRecovery : MonoBehaviour
    {
        /// <summary>A vessel on its way into the list: its recovery is matched by the vessel's id.</summary>
        internal sealed class Stored
        {
            public Guid VesselId;
            public string Name;
            public bool Sph;
            public ConfigNode Craft;
            public double Dry, Full;
        }

        static Stored pending;
        AltimeterSliderButtons buttons;
        Button.ButtonClickedEvent original;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Ships_" + key, args);

        void Start() => StartCoroutine(Bind());

        IEnumerator Bind()
        {
            for (int i = 0; i < 300 && buttons == null; i++)
            {
                buttons = FindObjectOfType<AltimeterSliderButtons>();
                if (buttons == null) yield return null;
            }
            if (buttons == null || buttons.vesselRecoveryButton == null)
            {
                Debug.LogWarning("[Homestead] ships: no recovery button in the flight scene — a flown ship cannot go into the list from here");
                buttons = null;
                yield break;
            }
            original = buttons.vesselRecoveryButton.onClick;
            buttons.vesselRecoveryButton.onClick = new Button.ButtonClickedEvent();
            buttons.vesselRecoveryButton.onClick.AddListener(OnRecover);
        }

        void OnDestroy()
        {
            if (buttons != null && original != null)
                buttons.vesselRecoveryButton.onClick = original;
        }

        void OnRecover()
        {
            var v = FlightGlobals.ActiveVessel;
            if (v == null || FinanceScenario.Instance == null || !Finances.Enabled)
            {
                original?.Invoke();
                return;
            }
            string why = StoreRefusal(v);
            pending = null;
            var options = new List<DialogGUIBase> { new DialogGUIButton(L("RecoverSell"), () => original?.Invoke()) };
            if (why == null)
            {
                options.Add(new DialogGUIButton(L("RecoverVab"), () => Say(Store(v, false))));
                options.Add(new DialogGUIButton(L("RecoverSph"), () => Say(Store(v, true))));
            }
            options.Add(new DialogGUIButton(L("RecoverCancel"), () => { }));
            string text = Homestead.UI.HsText.Format("#LOC_Homestead_Ships_RecoverText") + (why != null ? "\n\n" + why : "");
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadRecover", text, L("RecoverTitle", v.vesselName), HighLogic.UISkin, options.ToArray()),
                false, HighLogic.UISkin);
        }

        static void Say(string why)
        {
            if (why != null) ScreenMessages.PostScreenMessage(why, 6f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>Why the vessel cannot go into the list, or null.</summary>
        public static string StoreRefusal(Vessel v)
        {
            if (v == null) return L("NotInList");
            if (!Finances.Enabled || FinanceScenario.Instance == null) return L("Off");
            if (!RecoveryRefund.Patched) return L("StoreNoPatch");
            if (v.isEVA) return L("StoreEva");
            if (!v.IsRecoverable) return L("StoreNotRecoverable");
            if (v.IsClearToSave() != ClearToSaveStatus.CLEAR || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter)
                return L("StoreNotNow");
            if (v.parts.Any(p => p != null && p.FindModuleImplementing<KerbalEVA>() != null)) return L("StoreSeat");
            return FinanceScenario.Instance.StoreRefusal();
        }

        /// <summary>Put the vessel into the list: its craft is made now, the game's recovery is asked for, and the recovery
        /// (RecoveryRefund) puts it into the list without money. Null when asked, else why not.</summary>
        public static string Store(Vessel v, bool sph)
        {
            string why = StoreRefusal(v);
            if (why != null) return why;
            ConfigNode craft;
            double dry = 0, full = 0;
            try
            {
                craft = CraftOf(v, sph);
                ShipCopies.Sanitize(craft);
                int staged = ShipCopies.RestoreLaunchStages(craft, out int kept);
                Debug.Log($"[Homestead] ships: {v.vesselName}: staging of {staged} parts back as on the launch site, {kept} keep " +
                          "the vessel's (another launch or no record)");
                var missing = FinanceScenario.MissingParts(craft);
                if (missing.Count > 0) return L("MissingParts", string.Join(", ", missing));
                foreach (Part p in v.parts)
                {
                    dry += p.mass;
                    full += p.mass + p.GetResourceMass();
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the craft of {v.vesselName} for the list not made: {e}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            pending = new Stored { VesselId = v.id, Name = v.vesselName, Sph = sph, Craft = craft, Dry = dry, Full = full };
            Debug.Log($"[Homestead] ships: {v.vesselName} goes into the {(sph ? "SPH" : "VAB")} list ({v.parts.Count} parts, dry {dry:F3} t)");
            GameEvents.OnVesselRecoveryRequested.Fire(v);
            return null;
        }

        /// <summary>ВЭ5 (Routes/SurfaceReturn): the craft of a vessel leaving the home world's ground for its route, as
        /// <see cref="Store"/> makes it — for the editor its root was built in (the VAB when not known). The vessel stays as it is.</summary>
        internal static ConfigNode CraftOfScored(Vessel v, out bool sph, out double dry)
        {
            sph = v.parts.Select(p => p.Modules.GetModule<Homestead_PartRecord>()?.editorRot)
                .Where(r => !string.IsNullOrEmpty(r)).Select(r => TryEditorRot(r, out _, out bool s, out _) && s).FirstOrDefault();
            var craft = CraftOf(v, sph);
            ShipCopies.Sanitize(craft);
            int staged = ShipCopies.RestoreLaunchStages(craft, out int kept);
            Debug.Log($"[Homestead] ships: {v.vesselName}: staging of {staged} parts back as on the launch site, {kept} keep the vessel's");
            dry = v.parts.Sum(p => (double)p.mass);
            return craft;
        }

        /// <summary>Height of the craft's lowest point over the floor of the editor (y = 0), m.</summary>
        const float OverFloor = 2f;

        /// <summary>The layer of the parts' trigger colliders (airlocks, ladders); the game's PutShipToGround skips it.</summary>
        const int TriggerLayer = 21;

        /// <summary>The vessel's craft as the editor would save it: the vessel is turned as it was built (<see cref="Upright"/>:
        /// by its parts' editor rotation kept at the rollout, else by the ground; before 0.8.108 the root was set upright, and a
        /// ship whose root stood otherwise in the editor came upside down — todo/storage-upside-down-tz.md) and moved so that its lowest point is <see cref="OverFloor"/> above the editor's floor while its parts are saved,
        /// then put back (after KCT's FromInFlightVessel). The lowest point is measured after the turn, in the world's axes
        /// the craft is saved in: KCT's lift by CalculateCraftSize measured the vessel as it lay in the world of the flight
        /// (axes not tied to the ground), and with the root on top «Изменить» opened the ship half under the floor (the
        /// player's report 2026-11-15, kerbalizm2: root 3.99 m up, the ship ~12 m below it). The craft's «size» (the launch
        /// site's size test of a ship launched from the list) is written over with the size of the same box: the game's own
        /// (SaveShip -> CalculateCraftSize, renderers) counts the engines' plumes too (<see cref="BodyBounds"/>; «танкер»
        /// 107 × 164 × 107 m).</summary>
        static ConfigNode CraftOf(Vessel v, bool sph)
        {
            var ship = new ShipConstruct(v.vesselName, "", v.rootPart ?? v.parts[0]);
            Quaternion rot = v.vesselTransform.rotation;
            Vector3 pos = v.vesselTransform.position;
            try
            {
                Quaternion upright = Upright(v, sph, out string how);
                v.SetRotation(upright);
                v.SetPosition(Vector3.zero);
                Bounds body = BodyBounds(v.parts);
                v.SetPosition(new Vector3(0f, OverFloor - body.min.y, 0f));
                var craft = ship.SaveShip();
                Debug.Log($"[Homestead] ships: {v.vesselName}: turned {how}; lowest point at y {body.min.y:F2} m from the root, size {KSPUtil.WriteVector(body.size)} " +
                          $"by colliders (the game's by renderers: {craft.GetValue("size")})");
                craft.SetValue("size", KSPUtil.WriteVector(body.size), true);
                return craft;
            }
            finally
            {
                v.SetRotation(rot);
                v.SetPosition(pos);
            }
        }

        /// <summary>The SPH's turn against the VAB: a ship upright in the VAB lies in the SPH with its «up» (a pod's nose, the
        /// parts' +Y) along the hangar's +Z — 90° about X. A craft keeps the world rotations of its parts in the editor it was
        /// built in, so a part built in one and stored into the other is turned by it.</summary>
        static readonly Quaternion SphTurn = new Quaternion(Mathf.Sqrt(0.5f), 0f, 0f, Mathf.Sqrt(0.5f));

        /// <summary>The rotation to give the vessel (its root: Vessel.SetRotation, which puts every part at rotation · orgRot)
        /// so that it comes into the editor as it was built (todo/storage-upside-down-tz.md):
        /// 1. a part with its rotation in the editor (Homestead_PartRecord.editorRot, kept at the rollout) of the root's own
        ///    launch (the value's launch = the part's launchID = the root's) — the root first, then the others in the vessel's
        ///    order: the vessel is turned so that this part stands as it stood there: R = R_editor(p) · orgRot(p)⁻¹. A value of
        ///    another launch (an inventory item put on in flight, a docked ship) does not lead: it would turn the vessel by
        ///    an editor it was never built in;
        /// 2. none — by the ground, in whole turns: the ground's up, in the root's axes as the old rule (root upright) puts
        ///    them in the VAB, is snapped to the nearest axis. +Y (a ship standing as built: a pod as its root) or −Z (a plane
        ///    of the SPH: its cockpit's «up» there) — the old rule is kept, the heading too; another axis (a root put upside
        ///    down or on its side in the editor) — the whole turn of 180° or 90° that brings it up. Whole turns only: a ship on
        ///    a slope or rocking on the water comes level, as before, not tilted by the ground. The SPH's turn on top for the
        ///    SPH — as for a VAB part stored into it in 1., so both ways agree.
        /// <paramref name="how"/> — for the log.</summary>
        static Quaternion Upright(Vessel v, bool sph, out string how)
        {
            Part root = v.rootPart;
            var order = new List<Part>();
            if (root != null) order.Add(root);
            order.AddRange(v.parts.Where(p => p != null && p != root));
            foreach (Part p in order)
            {
                var rec = p.Modules.GetModule<Homestead.Ships.Homestead_PartRecord>();
                if (rec == null || string.IsNullOrEmpty(rec.editorRot)) continue;
                if (!TryEditorRot(rec.editorRot, out Quaternion built, out bool builtSph, out uint launch))
                {
                    Debug.LogWarning($"[Homestead] ships: {v.vesselName}: a broken editor rotation «{rec.editorRot}» of {p.partInfo?.name} — not used");
                    continue;
                }
                if (launch != p.launchID || (root != null && p.launchID != root.launchID)) continue;   // another launch's value
                if (builtSph != sph) built = sph ? SphTurn * built : Quaternion.Inverse(SphTurn) * built;
                how = $"as in the {(builtSph ? "SPH" : "VAB")} at its rollout (by {(p == root ? "the root" : p.partInfo?.name)})";
                return built * Quaternion.Inverse(p.orgRot);
            }
            Vector3 groundUp = FlightGlobals.getUpAxis(v.mainBody, v.vesselTransform.position);
            Vector3 axis = NearestAxis(Quaternion.Inverse(v.vesselTransform.rotation) * groundUp);   // the root upright in the VAB
            Quaternion vab;
            if (axis == Vector3.up || axis == Vector3.back)
            {
                vab = Quaternion.identity;
                how = $"root upright (no editor rotation of this launch kept; the ground's up along the root's {AxisName(axis)})";
            }
            else
            {
                vab = axis == Vector3.down ? Quaternion.AngleAxis(180f, Vector3.right) : Quaternion.FromToRotation(axis, Vector3.up);
                how = $"by the ground (no editor rotation of this launch kept; the ground's up along the root's {AxisName(axis)} — turned it up)";
            }
            return sph ? SphTurn * vab : vab;
        }

        /// <summary>The axis (±X, ±Y, ±Z) nearest to the direction.</summary>
        static Vector3 NearestAxis(Vector3 d)
        {
            float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
            if (ay >= ax && ay >= az) return d.y >= 0 ? Vector3.up : Vector3.down;
            if (ax >= az) return d.x >= 0 ? Vector3.right : Vector3.left;
            return d.z >= 0 ? Vector3.forward : Vector3.back;
        }

        static string AxisName(Vector3 a) => a == Vector3.up ? "+Y" : a == Vector3.down ? "-Y" : a == Vector3.right ? "+X"
                                           : a == Vector3.left ? "-X" : a == Vector3.forward ? "+Z" : "-Z";

        /// <summary>«x,y,z,w,VAB|SPH,launch» of Homestead_PartRecord.editorRot.</summary>
        static bool TryEditorRot(string text, out Quaternion q, out bool sph, out uint launch)
        {
            q = Quaternion.identity;
            sph = false;
            launch = 0;
            var v = (text ?? "").Split(',');
            if (v.Length != 6 || !uint.TryParse(v[5], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out launch))
                return false;
            var f = new float[4];
            for (int i = 0; i < 4; i++)
                if (!float.TryParse(v[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f[i]))
                    return false;
            q = new Quaternion(f[0], f[1], f[2], f[3]);
            float norm = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (!(norm >= 0.5f && norm <= 1.5f)) return false;   // not a rotation: a broken value (NaN fails both tests)
            q = new Quaternion(q.x / norm, q.y / norm, q.z / norm, q.w / norm);
            sph = v[4] == "SPH";
            return true;
        }

        /// <summary>The world box of the parts as they stand now, by their colliders, the way the game measures a ship it puts
        /// on the launch site (ShipConstruction.PutShipToGround: enabled colliders, not those of the triggers' layer; here
        /// other triggers are skipped too — nothing rests on them); a part without such a collider counts by its position.
        /// Not by renderers (PartGeometryUtil.GetPartRendererBounds, as before 0.8.51): an engine's plume meshes (Waterfall,
        /// built in flight only) are renderers of the part's model even with the engine off, and those of Bluedog's F-1 reach
        /// ~110 m below its nozzle — «танкер» of kerbalizm2, stored that way, stood ~110 m over the floor of the VAB, above
        /// its roof (2026-11-21). The visible bell of an engine may stand out of its collider by some tenths of a metre: well
        /// within <see cref="OverFloor"/>.</summary>
        static Bounds BodyBounds(IEnumerable<Part> parts)
        {
            Physics.SyncTransforms();   // the colliders where the parts have just been moved (CraftOf, PutOverFloor)
            // Launch clamps do not count (as in the game's CalculateCraftSize): in the editor a clamp stretches its base down to
            // y = 0 every frame (LaunchClamp.Update), so a clamped ship would be lifted 2 m by each edit, and its size would take
            // in the clamps' spread. A collider is the clamp's by its own part: in the editor the parts are nested, and a hull
            // part's GetComponentsInChildren holds its child clamps' colliders too.
            var clamps = new HashSet<Part>(parts.Where(p => p != null && p.FindModuleImplementing<LaunchClamp>() != null));
            var box = new Bounds();
            bool any = false;
            foreach (Part p in parts)
            {
                if (p == null || clamps.Contains(p)) continue;
                bool counted = false;
                foreach (var c in p.GetComponentsInChildren<Collider>())
                {
                    if (c == null || !c.enabled || c.isTrigger || c.gameObject.layer == TriggerLayer) continue;
                    if (clamps.Count > 0 && clamps.Contains(c.GetComponentInParent<Part>())) continue;
                    Encapsulate(ref box, ref any, c.bounds);
                    counted = true;
                }
                if (!counted) Encapsulate(ref box, ref any, new Bounds(p.transform.position, Vector3.zero));
            }
            return box;
        }

        static void Encapsulate(ref Bounds box, ref bool any, Bounds b)
        {
            if (any) box.Encapsulate(b);
            else box = b;
            any = true;
        }

        /// <summary>A ship of the store opened in the editor for an edit is put with its lowest point <see cref="OverFloor"/>
        /// over the floor, wherever it stood: under the floor (stored before Homestead 0.8.34) or high above it (stored before
        /// 0.8.51 with an engine's plume measured as the ship, <see cref="BodyBounds"/>: «танкер» ~110 m up, above the
        /// roof of the VAB); a ship built in the editor comes down from its 3–12 m too (decided by the developer
        /// 2026-11-21: one rule for every edit). The root is moved, the parts follow it, and the camera is put on the ship
        /// again. Called when the ship has settled (RefitEditor.Take): moved right after the loading, it stood back where it
        /// was loaded. True when moved.</summary>
        internal static bool PutOverFloor(ShipConstruct ship)
        {
            var root = EditorLogic.RootPart ?? (ship?.parts.Count > 0 ? ship.parts[0] : null);
            if (root == null) return false;
            float bottom = BodyBounds(ship.parts).min.y;
            float move = OverFloor - bottom;
            if (Mathf.Abs(move) < 0.05f) return false;
            root.transform.position += Vector3.up * move;
            Debug.Log($"[Homestead] refit: «{ship.shipName}» stood with its lowest point {bottom:F2} m over the floor of the editor " +
                      $"— moved to {OverFloor:F0} m");
            CameraOnShip();
            return true;
        }

        /// <summary>The editor's undo starts from the ship as put over the floor (call when its launch clamps have stretched to
        /// the floor again — RefitEditor.Take, a frame or two after <see cref="PutOverFloor"/>): the game took its first undo
        /// state (EditorLogic.SetBackup) right after the loading, before the move, and Ctrl+Z after the player's first change
        /// would put the ship back where it was stored — and the edit would no longer be «no changes» (its snapshot is taken
        /// after the move). ResetBackup replaces the last state with the ship as it stands (it fires onEditorShipModified).</summary>
        internal static void UndoFromHere(ShipConstruct ship)
        {
            try
            {
                if (ShipConstruction.backups.Count > 0) EditorLogic.fetch.ResetBackup();
                else EditorLogic.fetch.SetBackup();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] refit: the editor's undo not reset — Ctrl+Z may put «{ship.shipName}» back where it was stored: {e}");
            }
        }

        /// <summary>The editor's camera on the ship where it stands now: the camera's own placement for a loaded ship
        /// (VABCamera / SPHCamera.SetInitialCameraPosition, private; the game runs it on onEditorLoad, before the ship was put
        /// over the floor). Without it the camera stays at the old height: «танкер» put from 112 m down to 2 m, the camera
        /// looked at the roof of the VAB.</summary>
        static void CameraOnShip()
        {
            const string stays = " — the camera stays where it was, the ship may be out of sight";
            var cam = EditorLogic.fetch?.editorCamera;
            if (cam == null)
            {
                Debug.LogWarning("[Homestead] refit: the editor has no camera (EditorLogic.editorCamera)" + stays);
                return;
            }
            var vab = cam.GetComponent<VABCamera>();
            var sph = cam.GetComponent<SPHCamera>();
            MonoBehaviour driver = vab != null && vab.enabled ? vab : sph != null && sph.enabled ? (MonoBehaviour)sph : null;
            if (driver == null)
            {
                Debug.LogWarning("[Homestead] refit: neither VABCamera nor SPHCamera drives the editor's camera (another camera mod?)" + stays);
                return;
            }
            var place = AccessTools.Method(driver.GetType(), "SetInitialCameraPosition");
            if (place == null)
            {
                Debug.LogWarning($"[Homestead] refit: {driver.GetType().Name}.SetInitialCameraPosition not found (the game changed?)" + stays);
                return;
            }
            try
            {
                place.Invoke(driver, null);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] refit: {driver.GetType().Name}.SetInitialCameraPosition failed{stays}: {e.InnerException ?? e}");
            }
        }

        /// <summary>The vessel of this recovery is going into the list: its entry, taken once; else null.</summary>
        internal static Stored Take(ProtoVessel pv)
        {
            var p = pending;
            if (p == null || pv == null || pv.vesselID != p.VesselId) return null;
            pending = null;
            return p;
        }
    }
}
