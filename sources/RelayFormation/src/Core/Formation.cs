using System.Collections.Generic;

namespace RelayFormation.Core
{
    /// <summary>Why a relay cannot move itself (it then stays where it is: an anchor the others stand around).</summary>
    public enum Mobility
    {
        Free,
        NoEngine,
        NoFuel,
        NoPower,
        /// <summary>Its engines could not be read (an error, in KSP.log): left out of the formation, not taken for an anchor.</summary>
        Unknown,
    }

    /// <summary>One relay as the game gives it to the planner.</summary>
    public sealed class RelayInput
    {
        public string Id;
        public string Name;
        public Elements Orbit;
        /// <summary>The player's mark «in the formation»; off — left out entirely.</summary>
        public bool Included = true;
        /// <summary>On a closed orbit of the body (not landed, not escaping).</summary>
        public bool Orbiting = true;
        public Mobility Mobility = Mobility.Free;
        /// <summary>Δv it has, m/s.</summary>
        public double DvHave;
        /// <summary>Mass, kg; thrust of the engine the Δv is counted for, N; its specific impulse, s (burn times).</summary>
        public double Mass, Thrust, Isp;
    }

    public sealed class BodyInput
    {
        public double Mu;
        public double Radius;
        /// <summary>Lowest radius an orbit of the plan may touch (surface, atmosphere and a margin), m.</summary>
        public double SafeRadius;
        /// <summary>Highest radius an orbit of the plan may reach (well inside the sphere of influence), m.</summary>
        public double MaxRadius;
    }

    public sealed class Settings
    {
        /// <summary>Altitude of the formation above the surface, m; null — the mean semi-major axis of the relays.</summary>
        public double? Altitude;
        /// <summary>Inclination of the formation, degrees (90 — polar).</summary>
        public double Inclination = 90;
        /// <summary>A relay whose inclination is off the formation's by more than this share of it, % — an error.</summary>
        public double InclinationTolerancePct = 10;
        /// <summary>How far the formation may drift apart in a year, degrees.</summary>
        public double DriftPerYear = 5;
        /// <summary>Revolutions of the target orbit a phase shift may take.</summary>
        public int Revolutions = 3;
        /// <summary>Length of the game's year, s.</summary>
        public double Year = 9203545;
        /// <summary>Universal time of the count, s.</summary>
        public double Now;
        /// <summary>The formation written before (its orbit and places); counted again, the relays are led to it, not to a new
        /// one. Taken only when the relays of the formation are the same ones and none of them is an anchor.</summary>
        public FixedFormation Fixed;
        /// <summary>Planes of the formation (stage 2): one radius, one inclination, nodes <see cref="PlaneSpacingDeg"/> apart. 1 —
        /// one plane, as 0.2.0.</summary>
        public int Planes = 1;
        /// <summary>Angle between the nodes of neighbouring planes, degrees; null — 180 / planes for a polar formation (polar planes
        /// 180° apart are one plane), 360 / planes for others.</summary>
        public double? PlaneSpacingDeg;
        /// <summary>Phase of a plane's places ahead of the previous plane's, degrees; null — half of the gap in a full plane.</summary>
        public double? PlanePhaseDeg;
        /// <summary>The player's plane of a relay (by <see cref="RelayInput.Id"/>, 0-based), by the numbers of the formation counted
        /// without choices (the grid is not moved for them); the others go to the nearest plane.</summary>
        public readonly Dictionary<string, int> PlaneOf = new Dictionary<string, int>();
    }

    /// <summary>A formation as it was written: the orbit and the place of each relay.</summary>
    public sealed class FixedFormation
    {
        /// <summary>Semi-major axis, m; inclination and node, radians.</summary>
        public double A, Inc, Lan;
        /// <summary>Time the places are given for, s.</summary>
        public double Epoch;
        /// <summary>Place of each relay (by <see cref="RelayInput.Id"/>): phase from its plane's node at <see cref="Epoch"/>, radians.</summary>
        public readonly Dictionary<string, double> Slots = new Dictionary<string, double>();
        /// <summary>Nodes of the planes, radians (stage 2); empty — one plane at <see cref="Lan"/> (a formation of 0.2.0).</summary>
        public readonly List<double> Lans = new List<double>();
        /// <summary>Plane of each relay, 0-based (stage 2); a relay not here is in plane 0.</summary>
        public readonly Dictionary<string, int> PlaneOf = new Dictionary<string, int>();

        public int PlaneCount => System.Math.Max(1, Lans.Count);
    }

    public enum RowStatus
    {
        /// <summary>The player took it out of the formation.</summary>
        Excluded,
        NotOrbiting,
        /// <summary>Its inclination is too far from the formation's.</summary>
        OffPlane,
        /// <summary>Cannot move (no engine, fuel, power, or Δv for the plan): the others stand around it.</summary>
        Anchor,
        /// <summary>Already in its place: nothing to do.</summary>
        InFormation,
        Planned,
        /// <summary>A member of a formation that cannot be made (the verdict says why): no plan.</summary>
        NoPlan,
        /// <summary>Its engines could not be read: left out.</summary>
        Unreadable,
    }

    /// <summary>One plane of the formation as the plan made it.</summary>
    public sealed class PlaneResult
    {
        /// <summary>Its node, radians.</summary>
        public double Lan;
        /// <summary>Relays in it (with anchors).</summary>
        public int Count;
        /// <summary>Gaps between neighbours in it, degrees.</summary>
        public double MinGapDeg, MaxGapDeg;
    }

    public enum BurnKind
    {
        /// <summary>Turn the orbit into the formation's plane, at the node with it.</summary>
        Plane,
        /// <summary>Set the far apsis to the formation's radius.</summary>
        Shape,
        /// <summary>Make the orbit the formation's (circular at its radius, its period).</summary>
        Circularize,
        /// <summary>Into the phasing orbit (and out of the transfer orbit when it comes from one).</summary>
        PhaseIn,
        /// <summary>Out of the phasing orbit: the formation's period.</summary>
        PhaseOut,
        /// <summary>Only the period set to the formation's.</summary>
        Trim,
    }

    public sealed class Burn
    {
        public double Ut;
        /// <summary>Δv in the node frame of the game: x radial out, y normal, z prograde, m/s.</summary>
        public Vec3 Node;
        public double Dv;
        /// <summary>Burn time at full thrust, s (0 — unknown).</summary>
        public double Duration;
        public BurnKind Kind;
        /// <summary>The orbit before the burn and after it (checks; the game counts the same).</summary>
        public Elements Before, After;
        /// <summary>The body that seems to stand between the relay and home from its alarm to the end of the burn (the game fills it
        /// after the plan, RelayWindow), or null.</summary>
        public string Blocked;
    }

    public sealed class RelayResult
    {
        public RelayInput Input;
        public RowStatus Status;
        /// <summary>Why an anchor stands still (Free with <see cref="RowStatus.Anchor"/> — not enough Δv).</summary>
        public Mobility AnchorReason;
        /// <summary>Place in its plane, 0-based along the motion from the first place; -1 — none.</summary>
        public int Slot = -1;
        /// <summary>Its plane, 0-based (OffPlane — the plane it is far from); -1 — none.</summary>
        public int Plane = -1;
        /// <summary>Phase of its place, degrees from its plane's node at the time of the count.</summary>
        public double SlotPhaseDeg;
        /// <summary>Phase shift the plan gives it, degrees (plus — ahead).</summary>
        public double PhaseShiftDeg;
        /// <summary>Angle between its orbit plane and its plane of the formation, degrees.</summary>
        public double PlaneDeg;
        /// <summary>OffPlane: its inclination off the formation's (<see cref="Plane"/> -1), or the angle between its orbit and the
        /// plane it would be in (several planes), degrees.</summary>
        public double InclinationOffDeg;
        public double DvNeed;
        public readonly List<Burn> Burns = new List<Burn>();
        /// <summary>How fast it drifts from the formation now, degrees a year.</summary>
        public double DriftNowPerYear;
        /// <summary>Revolutions of the phasing orbit (0 — no phasing).</summary>
        public int PhasingRevolutions;
        /// <summary>The Δv the plan needed when it did not have it (it became an anchor), m/s.</summary>
        public double DvLacking;
    }

    public enum Verdict
    {
        Ok,
        /// <summary>Fewer than two relays in the formation.</summary>
        TooFew,
        /// <summary>Two anchors with different periods (names in A, B).</summary>
        AnchorsPeriod,
        /// <summary>Two anchors in different planes (names in A, B).</summary>
        AnchorsPlane,
        /// <summary>The formation's orbit is too low for the body.</summary>
        AltitudeLow,
        /// <summary>The formation's orbit is too high (sphere of influence).</summary>
        AltitudeHigh,
        /// <summary>Two anchors in different planes whose phases the shift between the planes does not match (names in A, B; the
        /// shift between them in Value, degrees).</summary>
        AnchorsPhase,
    }

    public sealed class FormationResult
    {
        public Verdict Verdict;
        public string A, B;
        public double Value;
        /// <summary>Target orbit: radius (semi-major axis), m; inclination and node, radians; period, s.</summary>
        public double TargetA, TargetInc, TargetLan, TargetPeriod;
        /// <summary>Name of the anchor the plane, radius and phases were taken from (null — none).</summary>
        public string AnchorName;
        /// <summary>The formation written before was kept (<see cref="Settings.Fixed"/>).</summary>
        public bool FromFixed;
        /// <summary>Time of the count, s (the places are given for it).</summary>
        public double Now;

        /// <summary>The formation of this plan to keep (orbit and places), or null: not a good plan, or one made around an
        /// anchor (anchors set it themselves).</summary>
        public FixedFormation ToFixed()
        {
            if (Verdict != Verdict.Ok || AnchorName != null) return null;
            var f = new FixedFormation { A = TargetA, Inc = TargetInc, Lan = TargetLan, Epoch = Now };
            if (Planes.Count > 1)
                foreach (var p in Planes) f.Lans.Add(p.Lan);
            foreach (var r in Rows)
                if (r.Slot >= 0 && r.Input.Id != null)
                {
                    f.Slots[r.Input.Id] = r.SlotPhaseDeg * System.Math.PI / 180;
                    if (Planes.Count > 1) f.PlaneOf[r.Input.Id] = r.Plane;
                }
            return f.Slots.Count >= 2 ? f : null;
        }
        public readonly List<RelayResult> Rows = new List<RelayResult>();
        /// <summary>Gaps between neighbours in a plane of the formation, degrees: the least and the most of all planes (equal without
        /// anchors).</summary>
        public double MinGapDeg, MaxGapDeg;
        /// <summary>The planes (one in a formation of one plane; empty when there is no plan).</summary>
        public readonly List<PlaneResult> Planes = new List<PlaneResult>();
        /// <summary>Angle between the nodes of neighbouring planes and the phase shift between their places, degrees (several planes).</summary>
        public double PlaneSpacingDeg, PlanePhaseDeg;
        /// <summary>Burns of different relays close in time: names and the time between them, s.</summary>
        public readonly List<(string a, string b, double ut, double apart)> Overlaps = new List<(string, string, double, double)>();
        public int InFormation, Planned, Anchors, Members;
    }
}
