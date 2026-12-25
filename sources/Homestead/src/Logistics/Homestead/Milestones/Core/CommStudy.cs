using System;
using System.Collections.Generic;
using System.Linq;

// The whole count of one body for the tab «Связь» and the reason why its network holds no more (todo/comm-milestones-tz.md СВЗ-1, СВЗ-5; rules_comm.txt СЗ14).
namespace Homestead.Milestones.Core
{
    /// <summary>Why the next level is not held, in the order they are looked for (СЗ14).</summary>
    public enum CommWhy
    {
        /// <summary>All three are held.</summary>
        None,
        NoOwn,
        TooFar,
        OneGate,
        Drift,
        WeakAntenna,
        TooHigh,
        TooLow,
        FewSatellites,
    }

    public sealed class CommReason
    {
        public CommWhy Why;
        /// <summary>The relay of the text (the scene's index), −1 — none.</summary>
        public int Relay = -1;
        /// <summary>TooFar: the share of the year its signal reaches home. Drift: the share over 30 days.</summary>
        public double Share;
        /// <summary>Drift: the same share over the year.</summary>
        public double YearShare;
        /// <summary>WeakAntenna, TooHigh: the greatest height it is heard from, m; null — not heard at all. TooLow: the height of the highest of them.</summary>
        public double? Height;

        /// <summary>The 30 days are better than the year by so much, or it is the grid's own error, not a formation that drifts. Of the code, not of the model.</summary>
        const double Drifts = 0.02;

        /// <summary>The satellites of the body itself that count, on orbits.</summary>
        public static List<int> InOrbit(CommScene s, int body) =>
            Enumerable.Range(0, s.Relays.Count).Where(k => s.Relays[k].Body == body && s.Relays[k].Orbit != null).ToList();

        static double? Top(CommScene s, CommNumbers n, int relay) =>
            SignalMath.TopHeight(s.Bodies[s.Relays[relay].Body], s.PointPower, s.Relays[relay].Power, n.MinSignal);

        static bool Weak(CommScene s, CommNumbers n, int relay)
        {
            var body = s.Bodies[s.Relays[relay].Body];
            return !(Top(s, n, relay) >= SignalMath.HintAxis(body, n) - body.Radius);
        }

        /// <summary>The satellites whose antenna is strong enough for the height of the hint but that fly over the height it is heard from.</summary>
        public static List<int> OverTop(CommScene s, CommNumbers n, int body) =>
            InOrbit(s, body).Where(k => !Weak(s, n, k) && s.Relays[k].Orbit.Apoapsis - s.Bodies[body].Radius > Top(s, n, k).Value).ToList();

        /// <param name="year">The year ahead as it is.</param>
        /// <param name="month">The next 30 days; null — not counted, as the two below.</param>
        /// <param name="anyRange">The year with no limit of the distance between the relays and to the stations.</param>
        /// <param name="loud">The year in which the satellites of <see cref="OverTop"/> are heard from the surface at any distance.</param>
        public static CommReason Find(CommScene s, CommNumbers n, CommResult year, CommResult month, CommResult anyRange, CommResult loud)
        {
            int level = year.Level(n), body = year.Body;
            if (level == 3) return new CommReason { Why = CommWhy.None };
            var own = Enumerable.Range(0, s.Relays.Count).Where(k => s.Relays[k].Body == body).ToList();
            if (own.Count == 0) return new CommReason { Why = CommWhy.NoOwn };
            bool Holds(CommResult r) => r != null && r.Level(n) > level;

            if (Holds(anyRange))
            {
                int far = own.OrderBy(k => year.RangeShare[k]).First();
                return year.RangeShare[far] < 1
                    ? new CommReason { Why = CommWhy.TooFar, Relay = far, Share = year.RangeShare[far] }
                    : new CommReason { Why = CommWhy.OneGate, Relay = year.HoldsOn };
            }
            var orbit = InOrbit(s, body);
            if (orbit.Count > 1 && Holds(month) && month.Deciding(level + 1) - year.Deciding(level + 1) >= Drifts)
                return new CommReason { Why = CommWhy.Drift, Share = month.Deciding(level + 1), YearShare = year.Deciding(level + 1) };
            if (orbit.Count > 0 && orbit.All(k => Weak(s, n, k)))
            {
                int best = orbit.OrderByDescending(k => s.Relays[k].Power).First();
                return new CommReason { Why = CommWhy.WeakAntenna, Relay = best, Height = Top(s, n, best) };
            }
            if (Holds(loud)) return new CommReason { Why = CommWhy.TooHigh, Height = OverTop(s, n, body).Min(k => Top(s, n, k)) };
            var b = s.Bodies[body];
            if (orbit.Count > 0 && b.AtmosphereTop <= 0 && orbit.All(k => s.Relays[k].Orbit.A < n.HintRadii / 2 * b.Radius))
                return new CommReason { Why = CommWhy.TooLow, Height = orbit.Max(k => s.Relays[k].Orbit.A) - b.Radius };
            return new CommReason { Why = CommWhy.FewSatellites };
        }
    }

    /// <summary>One body for the tab: the year, what the reason needs, the longest time without a link at the worst place.</summary>
    public sealed class CommStudy : CommWork
    {
        public const double MonthDays = 30;
        readonly CommScene _scene;
        readonly CommNumbers _n;
        readonly int _body;
        readonly double _day;
        readonly CommVec[] _points;
        readonly CommArrays _keep, _other;

        public int Body => _body;
        /// <summary>The year; ready before the rest (<see cref="CommWork.Done"/>).</summary>
        public CommResult Year { get; private set; }
        public CommReason Reason { get; private set; }
        /// <summary>The longest time without a link at the worst place, s; NaN — not counted yet.</summary>
        public double Gap { get; private set; } = double.NaN;

        /// <param name="day">A day of the home world, s.</param>
        public CommStudy(CommScene scene, CommNumbers n, int body, double day, CommArrays keep, CommArrays other)
        {
            _scene = scene;
            _n = n;
            _body = body;
            _day = day;
            _points = CommGrid.Of(n.SurfacePoints);
            _keep = keep;
            _other = other;
        }

        protected override IEnumerable<bool> Run()
        {
            var me = new[] { _body };
            double seconds = _n.HorizonDays * _day, step = CommSpan.Golden;
            var span = new CommSpan(_scene, _n, seconds, step, me, _keep, ranges: true);
            foreach (bool x in span.Network()) yield return x;
            var year = new CommResult();
            foreach (bool x in span.Places(_body, _points, year)) yield return x;
            bool own = _scene.Relays.Any(r => r.Body == _body);
            CommResult month = null, anyRange = null, loud = null;
            if (year.Level(_n) < 3 && own)
            {
                var span2 = new CommSpan(_scene, _n, seconds, CommSpan.Silver, me, _other, ranges: true);
                foreach (bool x in span2.Network()) yield return x;
                var year2 = new CommResult();
                foreach (bool x in span2.Places(_body, _points, year2)) yield return x;
                if (CommResult.Better(year, year2, _n) == year2)
                {
                    year = year2;
                    span = span2;
                    step = CommSpan.Silver;
                }
            }
            Year = year;
            int level = year.Level(_n);
            if (level < 3 && own)
            {
                var over = CommReason.OverTop(_scene, _n, _body);
                if (over.Count > 0)
                {
                    loud = new CommResult();
                    foreach (bool x in span.Places(_body, _points, loud, Enumerable.Range(0, _scene.Relays.Count).Select(over.Contains).ToArray())) yield return x;
                }
                // from here the arrays of the year are free: its results are kept
                span = new CommSpan(_scene, _n, seconds, step, me, _keep, unlimited: true);
                foreach (bool x in span.Network()) yield return x;
                anyRange = new CommResult();
                foreach (bool x in span.Places(_body, _points, anyRange)) yield return x;
                if (CommReason.InOrbit(_scene, _body).Count > 1)
                {
                    span = new CommSpan(_scene, _n, MonthDays * _day, step, me, _keep);
                    foreach (bool x in span.Network()) yield return x;
                    month = new CommResult();
                    foreach (bool x in span.Places(_body, _points, month)) yield return x;
                }
            }
            Reason = CommReason.Find(_scene, _n, year, month, anyRange, loud);
            if (year.Worst >= 1)
            {
                Gap = 0;
                yield break;
            }
            var gap = CommPlace.LongestGap(_scene, _n, year, seconds);
            while (!gap.Step(0)) yield return true;
            Gap = gap.Gap;
        }
    }
}
