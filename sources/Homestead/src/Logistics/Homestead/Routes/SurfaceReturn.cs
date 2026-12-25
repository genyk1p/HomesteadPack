using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Finance;
using Homestead.Routes.Core;
using Homestead.Ships;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// A ship of a surface depot back from its route (ВЭ5, the player's answer А of 2026-11-27; todo/wolf-economy-implementation.md
    /// Д-route-2): a depot on the home world's ground — into the VAB's or the SPH's list, as a ship put there from flight (its craft is
    /// made when its sample is scored and the vessel stands loaded, <see cref="KeepCraft"/>: a craft is saved from live parts); any
    /// other body — on the ground where it was scored, or, when a base or a vessel stands there now, at the nearest free level place
    /// round it (<see cref="GroundSpot"/>); where a landing pad was laid under its place since — on the pad. Moved, it is set by the game itself
    /// on what is under it. A ship without a kept craft (scored before Homestead 0.8.145, the finances off then or
    /// now) stands on the home world's ground the same way.
    /// </summary>
    internal static class SurfaceReturn
    {
        /// <summary>The node of a ship's snapshot with its craft for the list; the game does not know it — taken out before the vessel
        /// is made.</summary>
        public const string CraftNode = "HOMESTEAD_STORE_CRAFT";

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>A disc of so many metres round a part's place is the part (as the base's plan counts, BasePlan).</summary>
        const double PartM = 2.5;
        /// <summary>Clear ground between two vessels, m; a vessel without a recorded size is a disc of 5 m.</summary>
        const double ClearM = 2, UnknownM = 5;
        /// <summary>Set this much above the ground at a new place: it settles on its legs, not into the ground (as «Отнести»).</summary>
        const double LiftM = 0.3;

        public static bool OnGround(ConfigNode snapshot) =>
            Enum.TryParse(snapshot?.GetValue("sit"), true, out Vessel.Situations s)
            && (s == Vessel.Situations.LANDED || s == Vessel.Situations.SPLASHED || s == Vessel.Situations.PRELAUNCH);

        static CelestialBody BodyOf(ConfigNode snapshot)
        {
            int i = -1;
            snapshot?.GetNode("ORBIT")?.TryGetValue("REF", ref i);
            var bodies = FlightGlobals.Bodies;
            return bodies != null && i >= 0 && i < bodies.Count ? bodies[i] : null;
        }

        // ------------------------------------------------------------------ the home world: the list

        /// <summary>
        /// The craft of the vessel for the list, kept in its snapshot — when it stands on the home world's ground. Its tanks are empty, as
        /// the snapshot's (8.9; the radiation shielding stays); of the life support nothing is left either: no crew comes with it.
        /// A failure is said in KSP.log and the ship comes back onto the ground instead; a kerbal in an outside seat too: in a craft they
        /// would be a part of the ship (as «to the list» refuses such a ship, StorageRecovery.StoreRefusal).
        /// </summary>
        public static void KeepCraft(Vessel v, ConfigNode snapshot)
        {
            snapshot?.RemoveNodes(CraftNode);
            if (v == null || snapshot == null || !v.mainBody.isHomeWorld || !OnGround(snapshot) || !Finances.Enabled) return;
            if (v.parts.Any(p => p != null && p.FindModuleImplementing<KerbalEVA>() != null))
            {
                Debug.LogWarning($"[Homestead] routes: {v.vesselName}: a kerbal in an outside seat — no craft for the list, taken out of the route it " +
                                 "will stand on the ground where it was scored");
                return;
            }
            try
            {
                var craft = StorageRecovery.CraftOfScored(v, out bool sph, out double dry);
                ShipCopies.ResourceMass(craft, out _, out double storedBefore);
                int emptied = Fleets.EmptyTanks(craft);
                // the live vessel's dry mass holds the fuel of the tanks in its containers; full — with what is left (the shielding)
                ShipCopies.ResourceMass(craft, out double ownLeft, out double storedLeft);
                dry = Math.Max(0, dry - (storedBefore - storedLeft));
                double full = dry + ownLeft;
                double factor = RecoveryFactor(v);
                craft.SetValue(ShipCopies.RecoveryFactorKey, factor.ToString("R", Inv), true);
                // Ф29 А, as a ship put into the list from flight (RecoveryRefund): what was paid for the fuel now gone leaves the ceiling
                double carried = ShipCopies.CarryResourceCeiling(craft, factor);
                var keep = snapshot.AddNode(CraftNode);
                keep.AddValue("sph", sph);
                keep.AddValue("dry", dry.ToString("R", Inv));
                keep.AddValue("full", full.ToString("R", Inv));
                keep.AddNode("CRAFT", craft);
                Debug.Log($"[Homestead] routes: {v.vesselName}: its craft kept for the {(sph ? "SPH" : "VAB")} list (dry {dry:F3} t, full {full:F3} t, {emptied} " +
                          $"resources emptied, recovery factor {factor:0.000}, ceiling of its resources {carried:F0})");
            }
            catch (Exception e)
            {
                snapshot.RemoveNodes(CraftNode);
                Debug.LogError($"[Homestead] routes: {v.vesselName}: its craft for the list not made — taken out of the route it will stand on " +
                               $"the ground where it was scored: {e}");
            }
        }

        /// <summary>The share of a ship's price its recovery at the place brings, as the stock counts it (VesselRecovery: 1 on the pad and
        /// the runway, 0,98 at the Space Center, down to 0,1 on the far side).</summary>
        static double RecoveryFactor(Vessel v)
        {
            string at = v.landedAt ?? "";
            if (at.Contains("LaunchPad") || at.Contains("Runway")) return 1;
            if (at.Contains("KSC") || SpaceCenter.Instance == null) return 0.98;
            double far = SpaceCenter.Instance.GreatCircleDistance(v.mainBody.GetRelSurfaceNVector(v.latitude, v.longitude));
            return Mathf.Lerp(0.98f, 0.1f, (float)(far / (v.mainBody.Radius * Math.PI)));
        }

        /// <summary>Does the ship go into the list (a craft kept, the finances on).</summary>
        public static bool ToList(ConfigNode snapshot) =>
            snapshot?.GetNode(CraftNode)?.GetNode("CRAFT") != null && Finances.Enabled && FinanceScenario.Instance != null;

        /// <summary>Why the list does not take it now, or null.</summary>
        public static string ListRefusal() => FinanceScenario.Instance?.StoreRefusal();

        /// <summary>The ship into the list, as <paramref name="id"/> of it. Null — there, else why not (nothing changed).</summary>
        public static string Store(ConfigNode snapshot, string name, out string id)
        {
            id = null;
            var keep = snapshot.GetNode(CraftNode);
            bool sph = false;
            double dry = 0;
            keep.TryGetValue("sph", ref sph);
            keep.TryGetValue("dry", ref dry);
            double full = dry;
            keep.TryGetValue("full", ref full);
            var craft = keep.GetNode("CRAFT").CreateCopy();
            var missing = FinanceScenario.MissingParts(craft);
            if (missing.Count > 0)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_PARTS_MISSING", name, string.Join(", ", missing.ToArray()));
            return FinanceScenario.Instance.StoreFlown(name, sph, craft, dry, full, out id);
        }

        // ------------------------------------------------------------------ the ground

        /// <summary>
        /// Puts the place the ship may stand at now into <paramref name="copy"/> of its snapshot (latitude, longitude, altitude): its own,
        /// as it stood, or the nearest free one. Null — set (<paramref name="movedM"/> — how far from its own, m, <paramref name="reachM"/> —
        /// how far the ship reaches from its point), else why not, for the player.
        /// </summary>
        public static string Place(ConfigNode copy, string name, out double movedM, out double reachM)
        {
            movedM = reachM = 0;
            var body = BodyOf(copy);
            double lat = double.NaN, lon = double.NaN, alt = double.NaN;
            copy.TryGetValue("lat", ref lat);
            copy.TryGetValue("lon", ref lon);
            copy.TryGetValue("alt", ref alt);
            if (body == null || double.IsNaN(lat) || double.IsNaN(lon) || double.IsNaN(alt))
            {
                Debug.LogError($"[Homestead] routes: ship «{name}»: its place on the ground did not read (body {body?.name ?? "none"}, {lat}, {lon}, alt {alt})");
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_BACK_FAILED");
            }
            double r = reachM = Radius(copy, body, lat, lon);
            bool afloat = string.Equals(copy.GetValue("sit"), Vessel.Situations.SPLASHED.ToString(), StringComparison.OrdinalIgnoreCase);
            var vessels = Vessels(body);
            var bases = BasesScenario.Catalog.Bases.Where(b => b.Body == body.name
                    && BaseGeometry.SurfaceDistance(lat, lon, b.Latitude, b.Longitude, body.Radius) < b.Radius + r + GroundSpot.Rings.Last())
                .Select(b => (Site: b, Taken: BasePlan.TakenOf(b.Body, b.Name, b, body))).ToList();
            string ownBy = null;
            var height = Bases.Terrain.Height(body);
            // its own place on a hard pad is free: the pad is there for ships to stand on
            var pad = Passengers.PassengersScenario.AllPads.FirstOrDefault(p => p.Body == body.name && p.HasTop && !p.Soft && Passengers.Core.TerminalRules.OnPad(p, lat, lon, body.Radius));
            bool Free(double d, double bearing)
            {
                double la = lat, lo = lon;
                if (d > 0) FlatSites.Offset(lat, lon, bearing, d, body.Radius, out la, out lo);
                // its own place is its own on a mark too; it is not moved onto one
                string by = TakenBy(body, la, lo, r, vessels, bases, d > 0 ? null : pad, d > 0);
                if (d <= 0)
                {
                    ownBy = by;
                    return by == null;   // its own ground: it stood there, whatever its slope
                }
                if (by != null) return false;
                double h = height(la, lo);
                if (double.IsNaN(h) || double.IsInfinity(h)) return false;
                if (body.ocean && h < 0 != afloat) return false;
                return afloat || FlatSites.Slope(height, la, lo, body.Radius, Math.Max(5, r)) <= BasesOptions.MaxSlope;
            }
            var spot = GroundSpot.Pick(Free);
            if (spot == null)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_GROUND_TAKEN", name, ownBy, ((int)GroundSpot.Rings.Last()).ToString());
            movedM = spot.Value.Distance;
            if (movedM <= 0)
            {
                // a pad laid under it since: on its top (the height of the snapshot — to the ground there was)
                float hgt = -1;
                if (pad == null || !copy.TryGetValue("hgt", ref hgt) || !(hgt >= 0)) return null;
                copy.SetValue("alt", (pad.Top + hgt + LiftM).ToString("R", Inv), true);
                SettleItself(copy);
                Debug.Log($"[Homestead] routes: ship «{name}»: its place is on the pad {pad.Id} of {pad.Body}:{pad.Biome} — alt {alt:F2} -> {pad.Top + hgt + LiftM:F2}");
                return null;
            }
            FlatSites.Offset(lat, lon, spot.Value.Bearing, movedM, body.Radius, out double toLat, out double toLon);
            if (!afloat) alt += Rise(height, body, lat, lon, toLat, toLon, r) + LiftM;
            copy.SetValue("lat", toLat.ToString("R", Inv), true);
            copy.SetValue("lon", toLon.ToString("R", Inv), true);
            copy.SetValue("alt", alt.ToString("R", Inv), true);
            if (!afloat) SettleItself(copy);
            Debug.Log($"[Homestead] routes: ship «{name}»: its place at {body.name} {lat:F4}, {lon:F4} is taken by {ownBy} — {movedM:F0} m aside, {toLat:F4}, {toLon:F4}");
            return null;
        }

        /// <summary>The snapshot is set by the game itself on what is under it as it comes off the rails (as BasePlan.Carry).</summary>
        static void SettleItself(ConfigNode copy)
        {
            copy.SetValue("PQSMin", 0, true);
            copy.SetValue("PQSMax", 0, true);
            copy.SetValue("skipGroundPositioning", false, true);
        }

        /// <summary>How much higher the ground is at the new place, m — the most over the ship's middle and four sides, so that no leg
        /// goes into another slope (as BasePlan.Carry).</summary>
        static double Rise(Func<double, double, double> height, CelestialBody body, double lat0, double lon0, double lat1, double lon1, double r)
        {
            double rise = height(lat1, lon1) - height(lat0, lon0);
            for (int i = 0; i < 4; i++)
            {
                FlatSites.Offset(lat0, lon0, 90 * i, r, body.Radius, out double a0, out double o0);
                FlatSites.Offset(lat1, lon1, 90 * i, r, body.Radius, out double a1, out double o1);
                rise = Math.Max(rise, height(a1, o1) - height(a0, o0));
            }
            return rise;
        }

        /// <summary>What stands within <paramref name="r"/> m of the point, for the player; null — nothing. <paramref name="marks"/> — the marks of landing
        /// places count too; the cells of the pad <paramref name="own"/> do not.</summary>
        static string TakenBy(CelestialBody body, double lat, double lon, double r, List<(string Name, double Lat, double Lon, double R)> vessels,
                              List<(BaseSite Site, BasePlan.Taken Taken)> bases, Passengers.Core.Pad own, bool marks)
        {
            foreach (var v in vessels)
                if (BaseGeometry.SurfaceDistance(lat, lon, v.Lat, v.Lon, body.Radius) < r + v.R + ClearM)
                    return "«" + v.Name + "»";
            foreach (var b in bases)
            {
                var (e, n) = PlanGrid.Local(b.Site.Latitude, b.Site.Longitude, lat, lon, body.Radius);
                if (double.IsNaN(e)) continue;
                var mine = own == null || own.Biome != b.Site.Name ? new List<GridCell>() : own.Cells;
                if (PlanGrid.Covered(e, n, r).Any(c => !b.Taken.Free(c) && !mine.Contains(c) || marks && b.Taken.Marks.Contains(c)))
                    return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_GROUND_BASE", b.Site.Name);
            }
            return null;
        }

        /// <summary>The vessels on the ground of the body (no flags, no kerbals outside) and how far each reaches, m: the size the base's
        /// plan recorded, else 5 m. Where the game has live vessels a snapshot of the save is not read: it may be of one gone.</summary>
        static List<(string, double, double, double)> Vessels(CelestialBody body)
        {
            double Reach(Guid id) => ConstructionScenario.SizeOf(id) is Footprint f
                ? Math.Max(Math.Max(Math.Abs(f.E0), Math.Abs(f.E1)), Math.Max(Math.Abs(f.N0), Math.Abs(f.N1))) : UnknownM;
            bool Counts(VesselType t, Vessel.Situations s) => t != VesselType.Flag && t != VesselType.EVA
                && (s == Vessel.Situations.LANDED || s == Vessel.Situations.SPLASHED || s == Vessel.Situations.PRELAUNCH);
            var list = new List<(string, double, double, double)>();
            if (FlightGlobals.fetch != null && (FlightGlobals.Vessels?.Count ?? 0) > 0)
            {
                foreach (var v in FlightGlobals.Vessels)
                {
                    if (v == null || v.mainBody != body || !Counts(v.vesselType, v.situation)) continue;
                    if (v.loaded) BasePlan.Record(v);
                    list.Add((v.vesselName ?? "", v.latitude, v.longitude, Reach(v.id)));
                }
                return list;
            }
            int index = body.flightGlobalsIndex;
            foreach (var pv in HighLogic.CurrentGame?.flightState?.protoVessels ?? new List<ProtoVessel>())
                if (pv != null && (pv.orbitSnapShot?.ReferenceBodyIndex ?? -1) == index && Counts(pv.vesselType, pv.situation))
                    list.Add((pv.vesselName ?? "", pv.latitude, pv.longitude, Reach(pv.vesselID)));
            return list;
        }

        /// <summary>How far the ship reaches from its point along the ground, m: its parts' places in the snapshot, turned as it stood
        /// («rot» — against the body's surface), flattened onto the ground; a disc of <see cref="PartM"/> round each.</summary>
        static double Radius(ConfigNode snapshot, CelestialBody body, double lat, double lon)
        {
            double most = 0;
            try
            {
                Quaternion rot = KSPUtil.ParseQuaternion(snapshot.GetValue("rot"));
                // the body's own frame: «rot» is the vessel's rotation against it
                Vector3 up = Quaternion.Inverse(body.bodyTransform.rotation) * (Vector3)body.GetSurfaceNVector(lat, lon);
                foreach (var p in snapshot.GetNodes("PART"))
                {
                    if (!p.HasValue("position")) continue;
                    most = Math.Max(most, Vector3.ProjectOnPlane(rot * KSPUtil.ParseVector3(p.GetValue("position")), up).magnitude);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] routes: ship «{snapshot.GetValue("name")}»: its size did not read — a disc of {UnknownM} m taken: {e.Message}");
                return UnknownM;
            }
            return most + PartM;
        }
    }
}
