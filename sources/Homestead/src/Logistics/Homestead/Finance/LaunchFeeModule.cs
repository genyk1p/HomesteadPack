using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// Launch fee per takeoff (rules Г1–Г9, logic in Core/LaunchFeeLogic.cs): on every physics frame of a loaded
    /// vessel over Kerbin, measures what the rules need (ground state, mass, speed, position, vertical lift) and
    /// feeds it to the logic; books what it returns. Its state is saved with the vessel.
    /// KSP adds this module to every vessel; it does nothing while <see cref="LaunchFees.Enabled"/> is false (the finance
    /// module off). Moved from BureaucracyFix 0.3.0 (Ф-8): the «deposit assumed» branch for vessels rolled out before
    /// 0.3.0 is gone (new game, no old vessels; it would have hidden a lost rollout fee), a rollout whose vessel had no
    /// module yet is caught up by LaunchFees.PendingRollout.
    /// </summary>
    public class LaunchFeeModule : VesselModule
    {
        internal readonly LaunchFeeLogic Logic = new LaunchFeeLogic(LaunchFees.Rates);

        /// <summary>A transfer below 1 km (reason for the log), applied on the next physics frame.</summary>
        internal string PendingTransfer;
        /// <summary>Separated on the ground from a vessel standing on the ground: 1 = the one that kept the root, 2 = the new one.</summary>
        internal int PendingSplit;
        /// <summary>Vessels that separated from this one after it left the ground and before its liftoff was confirmed (a
        /// booster, a stage, debris): they left the ground with it, so its confirmed liftoff marks their copies flown too
        /// (mark E1). Not saved: a save and load in those seconds forgets them. Cleared back on the ground.</summary>
        internal readonly List<Vessel> Companions = new List<Vessel>();

        private bool _stateKnown;
        /// <summary>The vessel was looked at while the finance module was off: what it did then is not known (review
        /// 2026-11-12). Saved with the vessel.</summary>
        private bool _pausedOff;
        private int _partCount = -1;
        private bool _hasCommand;
        private readonly List<ModuleLiftingSurface> _wings = new List<ModuleLiftingSurface>();
        private readonly List<Collider> _colliders = new List<Collider>();
        private readonly List<Part> _liftPartRefs = new List<Part>();
        private bool _liftRefsResolved;
        private double _heightAboveGround = double.MaxValue;
        private double _heightCheckedAt = double.MinValue;
        private double _transferLoggedAt = double.MinValue;

        private const double HeightCheckIntervalS = 0.25;
        private const double LiftBelowM = 1500;          // lift is measured only this low (Г6 needs the last second before leaving the ground; Г2 — below 1 km)
        private const double BodyLiftPartShare = 0.01;   // Г7: a part without wings counts as lifting if its body lift is at least this share of the weight

        internal bool HasCommand
        {
            get
            {
                RefreshParts();
                return _hasCommand;
            }
        }

        protected override void OnLoad(ConfigNode node)
        {
            _stateKnown = Logic.Load(node.GetValue);
            bool paused = false;
            node.TryGetValue("pausedOff", ref paused);
            _pausedOff = paused;
            _liftRefsResolved = false;
        }

        // KSP keeps the Vessel and its modules when a vessel unloads, and makes new Part objects when it loads again
        // (same part count): the cached wings, colliders and lifting parts would point at destroyed parts.
        public override void OnLoadVessel()
        {
            ForgetParts();
        }

        public override void OnUnloadVessel()
        {
            ForgetParts();
        }

        private void ForgetParts()
        {
            _partCount = -1;
            _liftRefsResolved = false;
            _liftPartRefs.Clear();
            _heightCheckedAt = double.MinValue;
        }

        protected override void OnSave(ConfigNode node)
        {
            // A rollout booked before this module's first physics frame goes into the save too (the point of «revert to launch»).
            try
            {
                if (vessel != null && LaunchFees.Enabled && LaunchFees.TakeRollout(vessel, this))
                    FinanceLog.Info($"launch fee: {vessel.vesselName}: rollout deposit {Logic.Deposit:N0} taken as the vessel is saved");
            }
            catch (Exception e)
            {
                LaunchFees.ModuleFailed(vessel, e);
            }
            // A vessel never looked at keeps no node: loaded later, it gets the same first look.
            if (!_stateKnown && Logic.Phase == Phase.Unknown && !Logic.Armed && Logic.Deposit == 0)
                return;
            Logic.Save((k, v) => node.SetValue(k, v, true));
            if (_pausedOff) node.SetValue("pausedOff", true, true);
        }

        internal void MarkKnown()
        {
            _stateKnown = true;
        }

        private void FixedUpdate()
        {
            try
            {
                if (!HighLogic.LoadedSceneIsFlight || vessel == null || !vessel.loaded || vessel.packed)
                    return;
                if (!LaunchFees.Enabled)
                {
                    if (LaunchFees.Ready) _pausedOff = true;   // finance module off: nothing counted, remember it
                    return;
                }
                if (!LaunchFees.Applies(vessel, this))
                    return;
                if (_pausedOff)
                {
                    // Back on: a vessel in the air may have taken off while it was off. Treat it as first seen in the air —
                    // nothing due for that takeoff (switching on charges nothing for the time off), no shared takeoff, no
                    // wing watch. On the ground its state is still right.
                    _pausedOff = false;
                    if (!vessel.LandedOrSplashed && vessel.situation != Vessel.Situations.PRELAUNCH)
                    {
                        Logic.Phase = Phase.Unknown;
                        Logic.Share = null;
                        Logic.WingWatch = false;
                        FinanceLog.Info($"launch fee: {vessel.vesselName} in the air after the finance module was off: no takeoff charged for that time");
                    }
                }
                LaunchFees.TakeRollout(vessel, this);

                Tick t = Measure();
                _stateKnown = true;
                if (PendingSplit != 0)
                {
                    Logic.SplitOnGround(t, PendingSplit == 2);
                    if (PendingSplit == 2)
                        FinanceLog.Info($"launch fee: {vessel.vesselName} separated from a vessel on the ground, its next takeoff is paid");
                    PendingSplit = 0;
                    if (Logic.JustAnchored)
                        RecordLiftParts(t);
                }
                if (PendingTransfer != null)
                {
                    Logic.Transfer(t);
                    if (t.Time - _transferLoggedAt > 10)
                    {
                        _transferLoggedAt = t.Time;
                        FinanceLog.Info($"launch fee: {vessel.vesselName}, {PendingTransfer} below 1 km over Kerbin -> counts as a landing, the next takeoff from here is paid");
                    }
                    PendingTransfer = null;
                    if (Logic.JustAnchored)
                        RecordLiftParts(t);
                }

                bool wasArmed = Logic.Armed;
                Charge charge = Logic.Step(t);
                if (Logic.JustFlew)
                    MarkFlown(Logic.JustConfirmed);
                else if (Logic.Phase == Phase.Ground && Companions.Count > 0)
                    Companions.Clear();
                if (!wasArmed && Logic.Armed)
                    FinanceLog.Info($"launch fee: {vessel.vesselName} landed on Kerbin ({vessel.situation}, {t.SrfSpeed:0.0} m/s): its next takeoff is paid");
                if (Logic.JustAnchored)
                    RecordLiftParts(t);
                if (charge != null)
                    LaunchFees.Report(vessel, charge);
                if (Logic.WingWatch && LiftPartLeft())
                {
                    charge = Logic.WingsDropped();
                    if (charge != null)
                        LaunchFees.Report(vessel, charge);
                }
            }
            catch (Exception e)
            {
                LaunchFees.ModuleFailed(vessel, e);
            }
        }

        /// <summary>Mark E1: every copy on the vessel (and on the vessels that left the ground with it) has flown — a recovery
        /// pays 25 % of its dry price from now on (ФН35). At a confirmed liftoff (<paramref name="confirmed"/>) the copies newly
        /// marked are its experience: their pieces go to the counters of their parts (step 3, ФН33), once — a copy marked flown
        /// is never counted again. A vessel first seen in the air or away from Kerbin (a contract's, one that flew while the
        /// module was off) is marked without experience.</summary>
        private void MarkFlown(bool confirmed)
        {
            var tally = confirmed ? new Ships.ShipCopies.PieceTally() : null;
            int n = Mark(vessel, tally);
            foreach (Vessel c in Companions)
                if (c != null && c != vessel && c.state != Vessel.State.DEAD)
                    n += Mark(c, tally);
            if (n > 0)
                FinanceLog.Info($"{vessel.vesselName} flew ({Logic.Phase}, {Companions.Count} separated on the way): {n} copies marked flown" +
                                (confirmed ? "" : ", no experience (not a confirmed liftoff)"));
            string shipId = MarkLiftoff(n, confirmed);
            Companions.Clear();
            if (tally != null && tally.Launchers.Count > 0) CountLaunchers(tally, shipId);
            if (tally == null || tally.Pieces.Count == 0) return;
            var sc = FinanceScenario.Instance;
            if (sc == null)
            {
                FinanceLog.Error($"{vessel.vesselName} flew: no finance scenario — the experience of {tally.Copies} copies is lost");
                return;
            }
            sc.AddPieces(tally.Pieces);
            Diagnostics.CareerEvents.Fire("experience", () => Diagnostics.CareerEvents.F("vessel", vessel.vesselName, "id", shipId,
                "copies", tally.Copies, "added", tally.Total,
                "parts", tally.Pieces.Select(kv => (object)Diagnostics.CareerEvents.F("key", kv.Key, "added", kv.Value,
                    "now", sc.Pieces(kv.Key))).ToList()));
            FinanceLog.Info($"experience: {vessel.vesselName}: +{tally.Total:0.###} pieces of {tally.Pieces.Count} parts from {tally.Copies} copies");
        }

        static bool warnedLiftoff;

        /// <summary>
        /// For the career log only: the vessel and those that left the ground with it are marked «left the ground»
        /// (Homestead_PartRecord.liftoff), and the log gets a line «liftoff»: at a confirmed takeoff from Kerbin (cause
        /// «takeoff»; also a second takeoff after a landing, and a commanded vessel that separated before the confirmation
        /// confirms on its own — one line each), and when the vessel is first seen in the air or away from Kerbin with copies
        /// not marked yet (cause «first_seen»: rolled out before Homestead 0.8.39, or the finance module was off). A vessel that
        /// separated or undocked from one already marked (its copies are «1») is first seen too, but gives no line: it is no
        /// takeoff. Returns the vessel's ship id of the list (null — none or not read). A failure loses the log's fields,
        /// nothing else: the line then carries «error».
        /// </summary>
        private string MarkLiftoff(int newlyFlown, bool confirmed)
        {
            string id = null, before = null, error = null;
            try
            {
                id = Ships.ShipCopies.ShipIdOf(vessel);
                before = Ships.ShipCopies.LiftoffOf(vessel);
            }
            catch (Exception e)
            {
                error = LiftoffFailed("not read", e);
            }
            var marked = new List<Vessel> { vessel };
            foreach (Vessel c in Companions)
                if (c != null && c != vessel && c.state != Vessel.State.DEAD)
                    marked.Add(c);
            foreach (Vessel v in marked)
            {
                try
                {
                    Ships.ShipCopies.MarkLiftoff(v);
                }
                catch (Exception e)
                {
                    error = error ?? LiftoffFailed("«" + v.vesselName + "» not marked", e);
                }
            }
            if (!confirmed && before == Ships.Core.LaunchMarks.Lifted) return id;
            string shipId = id, err = error;
            int companions = marked.Count - 1;
            Diagnostics.CareerEvents.Fire("liftoff", () =>
            {
                var f = Diagnostics.CareerEvents.F("vessel", vessel.vesselName, "id", shipId, "confirmed", confirmed,
                    "cause", confirmed ? "takeoff" : "first_seen", "newly_flown", newlyFlown, "companions", companions);
                if (err != null) f["error"] = err;
                return f;
            });
            return id;
        }

        /// <summary>A failure of the marks: KSP.log once per run of the game, the log's line every time (its «error»).</summary>
        private string LiftoffFailed(string what, Exception e)
        {
            if (!warnedLiftoff)
            {
                warnedLiftoff = true;
                Debug.LogWarning($"[Homestead] career log: the takeoff of «{vessel.vesselName}»: {what} (logged once; the career log's line says it each time; money and rules do not use it): {e}");
            }
            return what + ": " + e.GetType().Name + ": " + e.Message;
        }

        /// <summary>Круг «serial» (Н-13, СЕР4): each copy of a launcher whose copies first flew now — +1 to its launcher's series
        /// (several copies of one launcher on the ship — as many); a copy of which some copies had flown before (a ship of the store
        /// flying again, one part renewed in an edit) is no new one; a line of the career log per launcher.</summary>
        private void CountLaunchers(Ships.ShipCopies.PieceTally tally, string shipId)
        {
            var sc = FinanceScenario.Instance;
            if (sc == null)
            {
                FinanceLog.Error($"{vessel.vesselName} flew: no finance scenario — {tally.Launchers.Count} copies of launchers not counted in their series");
                return;
            }
            foreach (var g in tally.Launchers.Where(s => !tally.FlownLaunchers.Contains(s)).GroupBy(s => s.Substring(0, s.LastIndexOf('#'))))
            {
                var l = sc.SeriesLauncher(g.Key);
                if (l == null)
                {
                    FinanceLog.Warning($"{vessel.vesselName} flew: copies of launcher {g.Key}, not in the series (an old save?) — not counted");
                    continue;
                }
                sc.AddSeriesUnits(g.Key, g.Count());
                FinanceLog.Info($"series: {vessel.vesselName}: launcher «{l.Name}» +{g.Count()}, k {l.K:0.###}");
                Diagnostics.CareerEvents.Fire("launcher_series", () => Diagnostics.CareerEvents.F("vessel", vessel.vesselName, "id", shipId,
                    "key", l.Key, "name", l.Name, "added", g.Count(), "k", l.K));
            }
        }

        /// <summary>Marks a vessel's copies; what was marked before a failure is in the tally (it counts — the marks stay).</summary>
        private static int Mark(Vessel v, Ships.ShipCopies.PieceTally tally)
        {
            try
            {
                return Ships.ShipCopies.MarkFlown(v, tally);
            }
            catch (Exception e)
            {
                FinanceLog.Error($"{v.vesselName} flew, but not all its copies were marked flown (those recover as not flown and " +
                                 $"give their experience at the next liftoff): {e}");
                return 0;
            }
        }

        private Tick Measure()
        {
            CelestialBody body = vessel.mainBody;
            var t = new Tick
            {
                Time = Planetarium.GetUniversalTime(),
                OverKerbin = body != null && body == FlightGlobals.GetHomeBody(),
                SrfSpeed = vessel.srfSpeed,
                MassT = vessel.totalMass,
                Altitude = vessel.altitude,
                InAtmosphere = body != null && body.atmosphere && vessel.altitude < body.atmosphereDepth,
            };
            if (!t.OverKerbin)
                return t;

            double r = body.Radius + vessel.altitude;
            double lat = vessel.latitude * Math.PI / 180, lon = vessel.longitude * Math.PI / 180;
            t.Pos = new Vec3(r * Math.Cos(lat) * Math.Cos(lon), r * Math.Cos(lat) * Math.Sin(lon), r * Math.Sin(lat));

            bool landedLike = vessel.situation == Vessel.Situations.LANDED || vessel.situation == Vessel.Situations.SPLASHED
                              || vessel.situation == Vessel.Situations.PRELAUNCH;
            double height = double.MaxValue;
            if (!landedLike && t.SrfSpeed < LaunchFeeLogic.SlowMs)
                height = HeightAboveGround(t.Time);
            t.InGround = LaunchFeeLogic.IsGroundState(landedLike, height, t.SrfSpeed);

            double g = FlightGlobals.getGeeForceAtPosition(vessel.CoM).magnitude;
            t.Weight = t.MassT * g;
            if (t.InAtmosphere && (landedLike || vessel.radarAltitude < LiftBelowM))
                t.LiftUp = VerticalLift();
            return t;
        }

        /// <summary>Lowest point of the vessel above the terrain, buildings or sea (other vessels do not count).</summary>
        private double HeightAboveGround(double now)
        {
            if (now - _heightCheckedAt < HeightCheckIntervalS)
                return _heightAboveGround;
            _heightCheckedAt = now;
            RefreshParts();
            Vector3 up = vessel.upAxis;
            Vector3 refPos = vessel.vesselTransform.position;
            float lowest = 0;
            for (int i = 0; i < _colliders.Count; i++)
            {
                Collider c = _colliders[i];
                if (c == null || !c.enabled || c.isTrigger)
                    continue;
                Bounds b = c.bounds;
                Vector3 e = b.extents;
                float low = Vector3.Dot(b.center - refPos, up) - (Mathf.Abs(up.x) * e.x + Mathf.Abs(up.y) * e.y + Mathf.Abs(up.z) * e.z);
                if (low < lowest)
                    lowest = low;
            }
            // radarAltitude is measured from the same reference transform: terrain and buildings, or the sea surface.
            _heightAboveGround = vessel.radarAltitude + lowest;
            return _heightAboveGround;
        }

        private double VerticalLift()
        {
            RefreshParts();
            Vector3 up = vessel.upAxis;
            double lift = 0;
            for (int i = 0; i < _wings.Count; i++)
            {
                ModuleLiftingSurface w = _wings[i];
                if (w != null)
                    lift += Vector3.Dot(w.liftForce, up);
            }
            List<Part> parts = vessel.parts;
            for (int i = 0; i < parts.Count; i++)
                lift += BodyLiftUp(parts[i], up);
            return lift;
        }

        private static double BodyLiftUp(Part p, Vector3 up)
        {
            if (p == null || p.bodyLiftLocalVector == Vector3.zero || p.partTransform == null)
                return 0;
            return Vector3.Dot(p.partTransform.TransformDirection(p.bodyLiftLocalVector), up);
        }

        /// <summary>Г7: the parts that give lift at this takeoff — every wing, control surface or rotor blade, and
        /// parts whose body lift holds at least 1 % of the weight.</summary>
        private void RecordLiftParts(Tick t)
        {
            RefreshParts();
            Logic.LiftParts.Clear();
            _liftPartRefs.Clear();
            Vector3 up = vessel.upAxis;
            foreach (Part p in vessel.parts)
            {
                bool lifting = p.FindModuleImplementing<ModuleLiftingSurface>() != null
                               || (t.Weight > 0 && BodyLiftUp(p, up) >= BodyLiftPartShare * t.Weight);
                if (!lifting)
                    continue;
                Logic.LiftParts.Add(p.persistentId);
                _liftPartRefs.Add(p);
            }
            _liftRefsResolved = true;
        }

        /// <summary>A part recorded at the takeoff is now on another vessel (decoupled, undocked, broken off), or the
        /// separation event already said so. Destroyed parts do not count.</summary>
        private bool LiftPartLeft()
        {
            if (Logic.LiftPartsSeparated)
                return true;
            if (!_liftRefsResolved)
            {
                _liftPartRefs.Clear();
                var ids = new HashSet<uint>(Logic.LiftParts);
                foreach (Part p in vessel.parts)
                    if (ids.Contains(p.persistentId))
                        _liftPartRefs.Add(p);
                _liftRefsResolved = true;
            }
            for (int i = 0; i < _liftPartRefs.Count; i++)
            {
                Part p = _liftPartRefs[i];
                if (p != null && p.vessel != null && p.vessel != vessel)
                    return true;
            }
            return false;
        }

        private void RefreshParts()
        {
            List<Part> parts = vessel.parts;
            if (parts.Count == _partCount)
                return;
            _partCount = parts.Count;
            _wings.Clear();
            _colliders.Clear();
            _hasCommand = false;
            foreach (Part p in parts)
            {
                if (p == null)
                    continue;
                // A kerbal in a command seat is a part of the vessel (KerbalEVA): a vessel flown from a seat has a command.
                if (p.FindModuleImplementing<ModuleCommand>() != null || p.FindModuleImplementing<KerbalEVA>() != null)
                    _hasCommand = true;
                foreach (ModuleLiftingSurface w in p.FindModulesImplementing<ModuleLiftingSurface>())
                    _wings.Add(w);
                _colliders.AddRange(p.GetComponentsInChildren<Collider>(false));
            }
        }
    }
}
