using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

// The measure of the relay networks' milestones (todo/comm-milestones-tz.md СВЗ-1; rules_comm.txt СЗ1–СЗ9, СЗ13): the share of the time a simple probe at any place of
// a body has a way to a ground station of the home world, a year ahead on the present orbits. No KSP or Unity types here: compiled into Homestead.Tests too.
namespace Homestead.Milestones.Core
{
    /// <summary>Work in portions. Of a count one moment is a portion that is not divided.</summary>
    public abstract class CommWork
    {
        IEnumerator<bool> _run;
        Exception _failed;
        public bool Done { get; private set; }
        /// <summary>Time spent, ms (the log).</summary>
        public double Ms { get; private set; }

        protected abstract IEnumerable<bool> Run();

        /// <summary>Works for about so many ms; true — done. A count that has failed throws every time: an iterator that threw would say «no more» and pass for a finished one.</summary>
        public bool Step(double ms)
        {
            if (_failed != null) throw new InvalidOperationException("the count failed before", _failed);
            if (Done) return true;
            if (_run == null) _run = Run().GetEnumerator();
            long start = Stopwatch.GetTimestamp();
            double spent = 0;
            try
            {
                do
                {
                    if (!_run.MoveNext()) Done = true;
                    spent = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                } while (!Done && spent < ms);
            }
            catch (Exception e)
            {
                _failed = e;
                throw;
            }
            Ms += spent;
            return Done;
        }
    }

    /// <summary>The network at a moment: where everything is and who has a way home. Counts nothing over the time.</summary>
    public sealed class CommSky
    {
        const double Tau = 2 * Math.PI;
        static readonly int[] Tz = TzTable();

        public readonly CommScene Scene;
        public readonly int Bodies, Relays;
        /// <summary>Words of a set of relays: 64 in each.</summary>
        public readonly int Words;
        /// <summary>The share of the greatest range with the least signal that counts.</summary>
        public readonly double Share;
        readonly bool _unlimited, _ranges;

        readonly bool[] _used;
        /// <summary>The planet (with its moons) or the star a body belongs to; the bodies that may shut a link between two of them off.</summary>
        readonly int[] _system;
        readonly int[][][] _between;
        readonly CommVec[] _homeDir, _relayDir, _homeAt;
        readonly double[] _homeR, _relayR;
        readonly double[] _home2, _link2, _point2, _pointHome2;
        /// <summary>Bodies a relay may come into (СЗ3 в): the children of its own body whose spheres reach its heights.</summary>
        internal readonly int[][] Meets;
        readonly ulong[] _home, _adj, _homeIn, _adjIn;
        readonly int[] _stack;

        /// <param name="targets">Bodies whose surface will be asked.</param>
        /// <param name="unlimited">Between relays and to the stations any distance is good (the reason TooFar); a place still hears only as far as it does.</param>
        /// <param name="ranges">Also count the ways by the distance only, nothing in between.</param>
        public CommSky(CommScene scene, double minSignal, IEnumerable<int> targets, bool unlimited = false, bool ranges = false)
        {
            scene.Check();
            Scene = scene;
            Bodies = scene.Bodies.Count;
            Relays = scene.Relays.Count;
            Words = Math.Max(1, (Relays + 63) / 64);
            Share = SignalMath.ShareOf(minSignal);
            _unlimited = unlimited;
            _ranges = ranges;
            var b = scene.Bodies;
            _system = new int[Bodies];
            for (int i = 0; i < Bodies; i++)
            {
                if (b[i].Orbit != null) b[i].Orbit.Prepare(b[b[i].Parent].Mu);
                int p = b[i].Parent;
                _system[i] = p < 0 || Shines(p) || Shines(i) ? i : _system[p];
            }
            foreach (var r in scene.Relays) r.Orbit?.Prepare(b[r.Body].Mu);

            var asked = new HashSet<int> { _system[scene.HomeBody] };
            foreach (int t in targets) asked.Add(_system[t]);
            foreach (var r in scene.Relays) asked.Add(_system[r.Body]);
            _between = new int[Bodies][][];
            _used = new bool[Bodies];
            foreach (int s in asked)
            {
                _between[s] = new int[Bodies][];
                foreach (int q in asked)
                {
                    var one = Family(s);
                    _between[s][q] = s == q ? one : one.Concat(Family(q)).Distinct().ToArray();
                    foreach (int x in _between[s][q]) _used[x] = true;
                }
            }
            Meets = new int[Relays][];
            for (int k = 0; k < Relays; k++)
            {
                var r = scene.Relays[k];
                Meets[k] = r.Orbit == null ? new int[0] : Enumerable.Range(0, Bodies).Where(i => b[i].Parent == r.Body && i != r.Body && b[i].Orbit != null
                    && b[i].Orbit.Periapsis - b[i].Soi <= r.Orbit.Apoapsis && b[i].Orbit.Apoapsis + b[i].Soi >= r.Orbit.Periapsis).ToArray();
                foreach (int x in Meets[k]) _used[x] = true;
            }
            for (int i = Bodies - 1; i >= 0; i--)
                if (_used[i] && b[i].Parent >= 0) _used[b[i].Parent] = true;

            _homeDir = scene.Homes.Select(h => CommVec.Of(h.Lat, h.Lon)).ToArray();
            _homeR = scene.Homes.Select(h => b[scene.HomeBody].Radius + h.Alt).ToArray();
            _homeAt = new CommVec[_homeDir.Length];
            _relayDir = scene.Relays.Select(r => r.Orbit == null ? CommVec.Of(r.Lat, r.Lon) : default).ToArray();
            _relayR = scene.Relays.Select(r => b[r.Body].Radius + r.Alt).ToArray();
            double q2 = Share * Share;
            _home2 = new double[Relays * _homeDir.Length];
            _link2 = new double[Relays * Relays];
            _point2 = new double[Relays];
            _pointHome2 = scene.Homes.Select(h => q2 * scene.PointPower * h.Power).ToArray();
            for (int k = 0; k < Relays; k++)
            {
                double p = scene.Relays[k].Power;
                _point2[k] = q2 * scene.PointPower * p;
                for (int h = 0; h < _homeDir.Length; h++) _home2[k * _homeDir.Length + h] = q2 * p * scene.Homes[h].Power;
                for (int m = 0; m < Relays; m++) _link2[k * Relays + m] = q2 * p * scene.Relays[m].Power;
            }
            _home = new ulong[Words];
            _homeIn = new ulong[Words];
            _adj = new ulong[Relays * Words];
            _adjIn = new ulong[Relays * Words];
            _stack = new int[Relays + 1];
            _near = new int[Relays];
            _nearOcc = new int[Relays * Bodies];
            _nearCount = new int[Relays];
            _homeOcc = new int[Bodies];
            Sees = new ulong[Words];
        }

        bool Shines(int i) => Scene.Bodies[i].Parent < 0 || Scene.Bodies[i].Star;

        /// <summary>The bodies of a system and the stars it goes round.</summary>
        int[] Family(int system)
        {
            var l = Enumerable.Range(0, Bodies).Where(i => _system[i] == system).ToList();
            for (int p = Scene.Bodies[system].Parent; p >= 0; p = Scene.Bodies[p].Parent) l.Add(p);
            return l.ToArray();
        }

        static int[] TzTable()
        {
            var t = new int[64];
            for (int i = 0; i < 64; i++) t[(0x07EDD5E59A4E28C2UL * (1UL << i)) >> 58] = i;
            return t;
        }

        static int Lowest(ulong x) => Tz[(0x07EDD5E59A4E28C2UL * (x & (~x + 1))) >> 58];

        static double D2(in CommVec a, in CommVec b)
        {
            double x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
            return x * x + y * y + z * z;
        }

        /// <summary>The angle a body has turned to: longitudes are counted from the same direction as the nodes of the orbits.</summary>
        double Turned(int body, double t)
        {
            var b = Scene.Bodies[body];
            return b.Period == 0 ? b.Angle0 : b.Angle0 + Tau * (t / b.Period % 1.0);
        }

        static CommVec Turn(in CommVec v, double c, double s, double r, in CommVec o) =>
            new CommVec((v.X * c - v.Y * s) * r + o.X, (v.X * s + v.Y * c) * r + o.Y, v.Z * r + o.Z);

        /// <summary>Where the bodies (from <paramref name="bo"/>) and the relays (from <paramref name="ro"/>) are.</summary>
        public void Place(double t, CommVec[] bodyAt, int bo, CommVec[] relayAt, int ro)
        {
            var b = Scene.Bodies;
            for (int i = 0; i < Bodies; i++)
            {
                if (!_used[i]) continue;
                if (b[i].Orbit == null)
                {
                    bodyAt[bo + i] = default;
                    continue;
                }
                var q = b[i].Orbit.At(t);
                ref var o = ref bodyAt[bo + b[i].Parent];
                bodyAt[bo + i] = new CommVec(q.X + o.X, q.Y + o.Y, q.Z + o.Z);
            }
            for (int k = 0; k < Relays; k++)
            {
                var r = Scene.Relays[k];
                ref var o = ref bodyAt[bo + r.Body];
                if (r.Orbit != null)
                {
                    var q = r.Orbit.At(t);
                    relayAt[ro + k] = new CommVec(q.X + o.X, q.Y + o.Y, q.Z + o.Z);
                }
                else
                {
                    double g = Turned(r.Body, t);
                    relayAt[ro + k] = Turn(_relayDir[k], Math.Cos(g), Math.Sin(g), _relayR[k], o);
                }
            }
        }

        /// <summary>Is the relay inside another body's sphere of influence?</summary>
        public bool Met(int relay, CommVec[] bodyAt, int bo, in CommVec at)
        {
            foreach (int x in Meets[relay])
                if (D2(at, bodyAt[bo + x]) < Scene.Bodies[x].Soi * Scene.Bodies[x].Soi) return true;
            return false;
        }

        /// <summary>The game's OccluderHorizonCulling.Raycast for a sphere: num and num2 of the game, not divided by the radius (Ф4).</summary>
        static bool Shut(in CommVec p, in CommVec q, in CommVec c, double r)
        {
            double ax = p.X - c.X, ay = p.Y - c.Y, az = p.Z - c.Z, bx = q.X - c.X, by = q.Y - c.Y, bz = q.Z - c.Z;
            double na = ax * ax + ay * ay + az * az, nb = bx * bx + by * by + bz * bz, ab = ax * bx + ay * by + az * bz, m = na < nb ? na : nb;
            double num = m - r * r, num2 = m - ab;
            return num < 0 ? num2 > 0 : num2 > num && num2 * num2 > num * (na + nb - 2 * ab);
        }

        bool Shut(in CommVec p, in CommVec q, int[] occ, CommVec[] bodyAt, int bo)
        {
            for (int i = 0; i < occ.Length; i++)
                if (Shut(p, q, bodyAt[bo + occ[i]], Scene.Bodies[occ[i]].Occluder)) return true;
            return false;
        }

        void PlaceHomes(double t, CommVec[] bodyAt, int bo)
        {
            double g = Turned(Scene.HomeBody, t), c = Math.Cos(g), s = Math.Sin(g);
            for (int h = 0; h < _homeDir.Length; h++) _homeAt[h] = Turn(_homeDir[h], c, s, _homeR[h], bodyAt[bo + Scene.HomeBody]);
        }

        /// <summary>
        /// Who has a way home at that moment: into <paramref name="alive"/> from <paramref name="ao"/> — the whole network and (<paramref name="losses"/>) the
        /// same without each relay, <see cref="Words"/> words each; into <paramref name="inRange"/> — by the distance only.
        /// </summary>
        /// <param name="leaves">A relay counts before this time only; null — always.</param>
        public void Graph(double t, CommVec[] bodyAt, int bo, CommVec[] relayAt, int ro, double[] leaves, ulong[] alive, int ao, bool losses, ulong[] inRange, int io)
        {
            PlaceHomes(t, bodyAt, bo);
            int n = Relays, w = Words, hs = _homeDir.Length;
            var relays = Scene.Relays;
            Array.Clear(_home, 0, w);
            Array.Clear(_adj, 0, n * w);
            if (_ranges)
            {
                Array.Clear(_homeIn, 0, w);
                Array.Clear(_adjIn, 0, n * w);
            }
            int home = _system[Scene.HomeBody];
            for (int k = 0; k < n; k++)
            {
                if (leaves != null && t >= leaves[k]) continue;
                ref var at = ref relayAt[ro + k];
                int sk = _system[relays[k].Body], kw = k >> 6;
                ulong kb = 1UL << (k & 63);
                var occ = _between[home][sk];
                for (int h = 0; h < hs; h++)
                {
                    if (!_unlimited && D2(at, _homeAt[h]) > _home2[k * hs + h]) continue;
                    if (_ranges) _homeIn[kw] |= kb;
                    if (Shut(at, _homeAt[h], occ, bodyAt, bo)) continue;
                    _home[kw] |= kb;
                    break;
                }
                for (int m = k + 1; m < n; m++)
                {
                    if (leaves != null && t >= leaves[m] || !_unlimited && D2(at, relayAt[ro + m]) > _link2[k * n + m]) continue;
                    int mw = m >> 6;
                    ulong mb = 1UL << (m & 63);
                    if (_ranges)
                    {
                        _adjIn[k * w + mw] |= mb;
                        _adjIn[m * w + kw] |= kb;
                    }
                    if (Shut(at, relayAt[ro + m], _between[sk][_system[relays[m].Body]], bodyAt, bo)) continue;
                    _adj[k * w + mw] |= mb;
                    _adj[m * w + kw] |= kb;
                }
            }
            Reach(_home, _adj, -1, alive, ao);
            if (losses)
                for (int l = 0; l < n; l++)
                {
                    int to = ao + (l + 1) * w;
                    if ((alive[ao + (l >> 6)] >> (l & 63) & 1) != 0) Reach(_home, _adj, l, alive, to);
                    else Array.Copy(alive, ao, alive, to, w);   // it has no way itself: nothing changes without it
                }
            if (_ranges) Reach(_homeIn, _adjIn, -1, inRange, io);
        }

        void Reach(ulong[] home, ulong[] adj, int without, ulong[] into, int o)
        {
            int w = Words, top = 0;
            for (int i = 0; i < w; i++)
            {
                ulong x = home[i];
                if (without >> 6 == i && without >= 0) x &= ~(1UL << (without & 63));
                into[o + i] = x;
                for (; x != 0; x &= x - 1) _stack[top++] = (i << 6) + Lowest(x);
            }
            while (top > 0)
            {
                int k = _stack[--top] * w;
                for (int i = 0; i < w; i++)
                {
                    ulong x = adj[k + i] & ~into[o + i];
                    if (without >> 6 == i && without >= 0) x &= ~(1UL << (without & 63));
                    into[o + i] |= x;
                    for (; x != 0; x &= x - 1) _stack[top++] = (i << 6) + Lowest(x);
                }
            }
        }

        // ---------------------------------------------------------------- a body's places at one moment

        readonly int[] _near, _nearOcc, _nearCount, _homeOcc;
        int _nearN, _homeOccN, _bo, _ro;
        double _c, _s, _r;
        CommVec _centre;
        CommVec[] _relayAt, _bodyAt;
        bool[] _loud;
        bool _canHome;
        /// <summary>The relays with a way home that the last place asked sees.</summary>
        public readonly ulong[] Sees;

        /// <summary>Before the places of a body at a moment: which relays with a way home (<paramref name="alive"/>) any of them may hear, and what may stand between.</summary>
        /// <param name="loud">Relays heard at any distance (the reason TooHigh); null — none.</param>
        public void Look(int body, double t, CommVec[] bodyAt, int bo, CommVec[] relayAt, int ro, ulong[] alive, int ao, bool[] loud)
        {
            _bodyAt = bodyAt;
            _bo = bo;
            _relayAt = relayAt;
            _ro = ro;
            _loud = loud;
            _r = Scene.Bodies[body].Radius;
            _centre = bodyAt[bo + body];
            double g = Turned(body, t);
            _c = Math.Cos(g);
            _s = Math.Sin(g);
            _nearN = 0;
            int me = _system[body];
            for (int k = 0; k < Relays; k++)
            {
                if ((alive[ao + (k >> 6)] >> (k & 63) & 1) == 0) continue;
                double far = Math.Sqrt(_point2[k]) + _r;
                if ((loud == null || !loud[k]) && D2(_centre, relayAt[ro + k]) > far * far) continue;
                _near[_nearN] = k;
                _nearCount[_nearN] = Between(me, _system[Scene.Relays[k].Body], relayAt[ro + k], body, _nearOcc, _nearN * Bodies);
                _nearN++;
            }
            _canHome = false;
            for (int h = 0; h < _pointHome2.Length && !_canHome; h++)
                _canHome = Math.Sqrt(D2(_centre, bodyAt[bo + Scene.HomeBody])) - _r - _homeR[h] <= Math.Sqrt(_pointHome2[h]);
            if (!_canHome) return;
            PlaceHomes(t, bodyAt, bo);
            var occ = _between[me][_system[Scene.HomeBody]];
            _homeOccN = occ.Length;
            Array.Copy(occ, _homeOcc, occ.Length);
        }

        /// <summary>Of the bodies of both systems — those that come near enough to the links «any place of the body — this point»: such a link is within the body's
        /// radius of the line from its centre.</summary>
        int Between(int a, int b, in CommVec to, int body, int[] into, int o)
        {
            var occ = _between[a][b];
            int n = 0;
            double x = to.X - _centre.X, y = to.Y - _centre.Y, z = to.Z - _centre.Z, d2 = x * x + y * y + z * z;
            into[o + n++] = body;
            for (int i = 0; i < occ.Length; i++)
            {
                if (occ[i] == body) continue;
                ref var c = ref _bodyAt[_bo + occ[i]];
                double cx = c.X - _centre.X, cy = c.Y - _centre.Y, cz = c.Z - _centre.Z;
                double q = d2 > 0 ? Math.Max(0, Math.Min(1, (cx * x + cy * y + cz * z) / d2)) : 0;
                cx -= q * x;
                cy -= q * y;
                cz -= q * z;
                double reach = _r + Scene.Bodies[occ[i]].Occluder;
                if (cx * cx + cy * cy + cz * cz <= reach * reach) into[o + n++] = occ[i];
            }
            return n;
        }

        /// <summary>A place of the body of <see cref="Look"/>: 2 — it reaches a station itself, 1 — through the relays <see cref="Sees"/>, 0 — no link.</summary>
        public int At(in CommVec dir)
        {
            var p = Turn(dir, _c, _s, _r, _centre);
            if (_canHome)
                for (int h = 0; h < _pointHome2.Length; h++)
                {
                    if (D2(p, _homeAt[h]) > _pointHome2[h]) continue;
                    bool shut = false;
                    for (int i = 0; i < _homeOccN && !shut; i++) shut = Shut(p, _homeAt[h], _bodyAt[_bo + _homeOcc[i]], Scene.Bodies[_homeOcc[i]].Occluder);
                    if (!shut) return 2;
                }
            Array.Clear(Sees, 0, Words);
            bool any = false;
            for (int z = 0; z < _nearN; z++)
            {
                int k = _near[z];
                ref var q = ref _relayAt[_ro + k];
                if ((_loud == null || !_loud[k]) && D2(p, q) > _point2[k]) continue;
                bool shut = false;
                for (int i = z * Bodies, e = i + _nearCount[z]; i < e && !shut; i++) shut = Shut(p, q, _bodyAt[_bo + _nearOcc[i]], Scene.Bodies[_nearOcc[i]].Occluder);
                if (shut) continue;
                Sees[k >> 6] |= 1UL << (k & 63);
                any = true;
            }
            return any ? 1 : 0;
        }
    }

    /// <summary>Arrays kept between counts: a count of 14 relays wants 2 MB of them.</summary>
    public sealed class CommArrays
    {
        internal CommVec[] BodyAt = new CommVec[0], RelayAt = new CommVec[0];
        internal ulong[] Alive = new ulong[0], InRange = new ulong[0];

        internal static T[] Of<T>(ref T[] a, int n) => a.Length >= n ? a : a = new T[n];
    }

    /// <summary>The network over the time ahead: the moments, where everything is at each, who has a way home. Then any body's places over the same.</summary>
    public sealed class CommSpan
    {
        /// <summary>Steps of the two sets of moments (СЗ4): each has rare resonances with a satellite's period, not the same.</summary>
        public const double Golden = 0.6180339887498949, Silver = 0.4142135623730951;

        public readonly CommSky Sky;
        public readonly int Moments;
        readonly double[] _t;
        readonly bool _ranges;
        readonly CommVec[] _bodyAt, _relayAt;
        readonly ulong[] _alive, _inRange;

        /// <summary>From this time the relay does not count: it is inside another body's sphere of influence (СЗ3 в); infinity — it stays.</summary>
        public readonly double[] Leaves;
        /// <summary>The share of the moments the relay itself has a way home; the same by the distance only.</summary>
        public readonly double[] LinkShare, RangeShare;

        public CommSpan(CommScene scene, CommNumbers n, double seconds, double step, IEnumerable<int> targets, CommArrays keep, bool unlimited = false, bool ranges = false)
        {
            Sky = new CommSky(scene, n.MinSignal, targets, unlimited, ranges);
            Moments = n.TimeSamples;
            _ranges = ranges;
            _t = new double[Moments];
            for (int i = 0; i < Moments; i++) _t[i] = scene.Ut + seconds * ((i + 0.5) * step % 1.0);
            int r = Sky.Relays;
            _bodyAt = CommArrays.Of(ref keep.BodyAt, Moments * Sky.Bodies);
            _relayAt = CommArrays.Of(ref keep.RelayAt, Moments * r);
            _alive = CommArrays.Of(ref keep.Alive, Moments * (r + 1) * Sky.Words);
            _inRange = CommArrays.Of(ref keep.InRange, ranges ? Sky.Words : 0);
            Leaves = Enumerable.Repeat(double.PositiveInfinity, r).ToArray();
            LinkShare = new double[r];
            RangeShare = new double[r];
        }

        public IEnumerable<bool> Network()
        {
            int b = Sky.Bodies, r = Sky.Relays, w = Sky.Words;
            for (int i = 0; i < Moments; i++)
            {
                Sky.Place(_t[i], _bodyAt, i * b, _relayAt, i * r);
                yield return true;
            }
            for (int k = 0; k < r; k++)
            {
                if (Sky.Meets[k].Length == 0) continue;
                for (int i = 0; i < Moments; i++)
                    if (_t[i] < Leaves[k] && Sky.Met(k, _bodyAt, i * b, _relayAt[i * r + k])) Leaves[k] = _t[i];
                yield return true;
            }
            for (int i = 0; i < Moments; i++)
            {
                int ao = i * (r + 1) * w;
                Sky.Graph(_t[i], _bodyAt, i * b, _relayAt, i * r, Leaves, _alive, ao, true, _inRange, 0);
                for (int k = 0; k < r; k++)
                {
                    if ((_alive[ao + (k >> 6)] >> (k & 63) & 1) != 0) LinkShare[k]++;
                    if (_ranges && (_inRange[k >> 6] >> (k & 63) & 1) != 0) RangeShare[k]++;
                }
                yield return true;
            }
            for (int k = 0; k < r; k++)
            {
                LinkShare[k] /= Moments;
                RangeShare[k] /= Moments;
            }
        }

        /// <summary>The places of a body over the moments of <see cref="Network"/>, which goes first.</summary>
        public IEnumerable<bool> Places(int body, CommVec[] points, CommResult into, bool[] loud = null)
        {
            int b = Sky.Bodies, r = Sky.Relays, w = Sky.Words, n = points.Length;
            var full = new int[n];
            var lost = new int[r * n];
            var sees = Sky.Sees;
            for (int i = 0; i < Moments; i++)
            {
                int ao = i * (r + 1) * w;
                Sky.Look(body, _t[i], _bodyAt, i * b, _relayAt, i * r, _alive, ao, loud);
                for (int p = 0; p < n; p++)
                {
                    int how = Sky.At(points[p]);
                    if (how == 0) continue;
                    full[p]++;
                    if (how == 2) continue;
                    for (int l = 0; l < r; l++)
                    {
                        if ((_alive[ao + (l >> 6)] >> (l & 63) & 1) == 0) continue;
                        int o = ao + (l + 1) * w, q = 0;
                        while (q < w && (sees[q] & _alive[o + q]) == 0) q++;
                        if (q == w) lost[l * n + p]++;
                    }
                }
                yield return true;
            }
            into.Fill(Sky.Scene, body, points, Moments, full, lost, LinkShare, RangeShare, Leaves);
        }
    }

    /// <summary>What the count says of a body.</summary>
    public sealed class CommResult
    {
        public int Body = -1;
        public CommVec[] Points;
        /// <summary>The share of the time with a link, by the places; the worst of them and which it is; the mean over the surface (without the poles).</summary>
        public double[] Shares;
        public double Worst, Mean;
        public int WorstPoint;
        /// <summary>The worst place when the one relay is lost whose loss is the worst (СЗ9), and which it is — of equal ones that without which the whole surface has the
        /// least; no relays — as the whole network, −1.</summary>
        public double WithoutOne;
        public int HoldsOn = -1;
        /// <summary>Per relay: the worst place without it; some place's share changes without it.</summary>
        public double[] Without;
        public bool[] Participates;
        public double[] LinkShare, RangeShare, Leaves;
        /// <summary>The body has a relay of its own with a way home for at least some of the time (СЗ8).</summary>
        public bool Own;

        internal void Fill(CommScene scene, int body, CommVec[] points, int moments, int[] full, int[] lost, double[] link, double[] range, double[] leaves)
        {
            int n = points.Length, r = scene.Relays.Count;
            Body = body;
            Points = points;
            Shares = full.Select(f => f / (double)moments).ToArray();
            WorstPoint = 0;
            for (int p = 1; p < n; p++)
                if (full[p] < full[WorstPoint]) WorstPoint = p;
            Worst = Shares[WorstPoint];
            Mean = Shares.Take(Math.Max(1, n - CommGrid.Poles)).Average();
            Without = new double[r];
            Participates = new bool[r];
            WithoutOne = Worst;
            HoldsOn = -1;
            long leastOfAll = 0;
            for (int l = 0; l < r; l++)
            {
                int least = int.MaxValue;
                long all = 0;
                for (int p = 0; p < n; p++)
                {
                    int left = full[p] - lost[l * n + p];
                    least = Math.Min(least, left);
                    all += left;
                    Participates[l] |= lost[l * n + p] > 0;
                }
                Without[l] = least / (double)moments;
                if (HoldsOn >= 0 && (Without[l] > WithoutOne || Without[l] == WithoutOne && all >= leastOfAll)) continue;
                WithoutOne = Without[l];
                leastOfAll = all;
                HoldsOn = l;
            }
            LinkShare = link.ToArray();
            RangeShare = range.ToArray();
            Leaves = leaves.ToArray();
            Own = Enumerable.Range(0, r).Any(k => scene.Relays[k].Body == body && link[k] > 0);
        }

        /// <summary>The level the network holds, 0…3 (СЗ6, СЗ8).</summary>
        public int Level(CommNumbers n) =>
            !Own ? 0 : Worst < n.Level2Share - 1e-9 ? Worst >= n.Level1Share - 1e-9 ? 1 : 0 : WithoutOne >= n.Level2Share - 1e-9 ? 3 : 2;

        /// <summary>The share that decides that level: of the worst place, of the third — the same without one.</summary>
        public double Deciding(int level) => level >= 3 ? WithoutOne : Worst;

        /// <summary>The better of two counts by different sets of moments (СЗ4): a resonance only takes away.</summary>
        public static CommResult Better(CommResult a, CommResult b, CommNumbers n)
        {
            int la = a.Level(n), lb = b.Level(n);
            if (la != lb) return la > lb ? a : b;
            return a.Deciding(la + 1) >= b.Deciding(la + 1) ? a : b;
        }
    }

    /// <summary>The places the count asks: a spiral, even by the area, and both poles (СЗ4).</summary>
    public static class CommGrid
    {
        public const int Poles = 2;

        public static CommVec[] Of(int spiral)
        {
            var p = new CommVec[spiral + Poles];
            for (int k = 0; k < spiral; k++)
            {
                double f = Math.Acos(1 - 2 * (k + 0.5) / spiral), a = Math.PI * (1 + Math.Sqrt(5)) * (k + 0.5);
                p[k] = new CommVec(Math.Cos(a) * Math.Sin(f), Math.Sin(a) * Math.Sin(f), Math.Cos(f));
            }
            p[spiral] = new CommVec(0, 0, 1);
            p[spiral + 1] = new CommVec(0, 0, -1);
            return p;
        }
    }

    /// <summary>Several bodies over one snapshot, for the milestones: each by the first set of moments, those that do not hold all three levels — by the second too.</summary>
    public sealed class CommCheck : CommWork
    {
        readonly CommScene _scene;
        readonly CommNumbers _n;
        readonly double _seconds;
        readonly List<int> _bodies;
        readonly CommVec[] _points;
        readonly CommArrays _keep;
        /// <summary>By body, as they become ready.</summary>
        public readonly Dictionary<int, CommResult> Ready = new Dictionary<int, CommResult>();

        public CommCheck(CommScene scene, CommNumbers n, double seconds, IEnumerable<int> bodies, CommArrays keep)
        {
            _scene = scene;
            _n = n;
            _seconds = seconds;
            _bodies = bodies.ToList();
            _points = CommGrid.Of(n.SurfacePoints);
            _keep = keep;
        }

        protected override IEnumerable<bool> Run()
        {
            var again = new List<CommResult>();
            if (_bodies.Count == 0) yield break;
            var span = new CommSpan(_scene, _n, _seconds, CommSpan.Golden, _bodies, _keep);
            foreach (bool x in span.Network()) yield return x;
            foreach (int b in _bodies)
            {
                var r = new CommResult();
                foreach (bool x in span.Places(b, _points, r)) yield return x;
                if (r.Level(_n) == 3) Ready[b] = r;
                else again.Add(r);
            }
            if (again.Count == 0) yield break;
            span = new CommSpan(_scene, _n, _seconds, CommSpan.Silver, again.Select(r => r.Body), _keep);
            foreach (bool x in span.Network()) yield return x;
            foreach (var first in again)
            {
                var r = new CommResult();
                foreach (bool x in span.Places(first.Body, _points, r)) yield return x;
                Ready[first.Body] = CommResult.Better(first, r, _n);
            }
        }
    }

    /// <summary>One place, moment after moment: the share with a link and the longest time without one. The whole network only.</summary>
    public sealed class CommPlace : CommWork
    {
        readonly CommSky _sky;
        readonly int _body;
        readonly CommVec _dir;
        readonly double _seconds, _step;
        readonly double[] _leaves;
        readonly bool _fixed;

        public double Share { get; private set; }
        /// <summary>The longest time without a link, s; a step's length is its accuracy.</summary>
        public double Gap { get; private set; }

        /// <param name="leaves">When each relay leaves, as a <see cref="CommSpan"/> found it; null — looked for on the way.</param>
        public CommPlace(CommScene scene, CommNumbers n, int body, CommVec dir, double seconds, double step, double[] leaves = null)
        {
            _sky = new CommSky(scene, n.MinSignal, new[] { body });
            _body = body;
            _dir = dir;
            _seconds = seconds;
            _step = step;
            _fixed = leaves != null;
            _leaves = leaves ?? Enumerable.Repeat(double.PositiveInfinity, scene.Relays.Count).ToArray();
        }

        /// <summary>The worst place of a count over its own year, every quarter of an hour (СВЗ-1): only the relays that ever have a way home.</summary>
        public static CommPlace LongestGap(CommScene scene, CommNumbers n, CommResult r, double seconds)
        {
            var keep = Enumerable.Range(0, scene.Relays.Count).Where(k => r.LinkShare[k] > 0).ToList();
            return new CommPlace(scene.With(keep.Select(k => scene.Relays[k])), n, r.Body, r.Points[r.WorstPoint], seconds, 900, keep.Select(k => r.Leaves[k]).ToArray());
        }

        protected override IEnumerable<bool> Run()
        {
            int moments = (int)Math.Ceiling(_seconds / _step - 1e-9), with = 0, gap = 0, run = 0;
            var bodyAt = new CommVec[_sky.Bodies];
            var relayAt = new CommVec[_sky.Relays];
            var alive = new ulong[_sky.Words];
            for (int i = 0; i < moments; i++)
            {
                double t = _sky.Scene.Ut + i * _step;
                _sky.Place(t, bodyAt, 0, relayAt, 0);
                if (!_fixed)
                    for (int k = 0; k < _sky.Relays; k++)
                        if (t < _leaves[k] && _sky.Met(k, bodyAt, 0, relayAt[k])) _leaves[k] = t;
                _sky.Graph(t, bodyAt, 0, relayAt, 0, _leaves, alive, 0, false, null, 0);
                _sky.Look(_body, t, bodyAt, 0, relayAt, 0, alive, 0, null);
                if (_sky.At(_dir) > 0)
                {
                    with++;
                    run = 0;
                }
                else gap = Math.Max(gap, ++run);
                yield return true;
            }
            Share = moments == 0 ? 0 : with / (double)moments;
            Gap = gap * _step;
        }
    }
}
