using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Discovery.Core
{
    /// <summary>How a body came to be known.</summary>
    public enum OpenHow { Start, Telescope, Near, Transfer }

    /// <summary>A body opened in this game (the ones known from the start are not recorded).</summary>
    public sealed class OpenBody
    {
        public string Name;
        public OpenHow How;
        public double Ut;
    }

    /// <summary>A telescope part (its flightID — it stays the part's through docking and undocking): how long it has watched the
    /// star, s, and the body it writes the data of now.</summary>
    public sealed class ScopeRecord
    {
        public uint PartId;
        public string Star = "", Target = "";
        public double WatchedS;
        /// <summary>When it last observed (game time, s): a telescope silent for long holds no planet (<see cref="DiscoveryStore.SilentDays"/>).</summary>
        public double LastUt;
    }

    /// <summary>ОНВ22: the close-up observation of a star's bodies — one for all the vessels there: who leads it and of what.</summary>
    public sealed class NearRecord
    {
        public string Star = "", Vessel = "", Body = "";
    }

    /// <summary>A vessel there with the hidden bodies it may observe now, in their order (ОН7 а–в).</summary>
    public sealed class NearShip
    {
        public string Id;
        public List<string> Candidates = new List<string>();
        /// <summary>No room for the data on its drives.</summary>
        public bool Full;
    }

    /// <summary>What the game keeps of the discoveries, and the choices over it (pure: the save's nodes are the scenario's).</summary>
    public sealed class DiscoveryStore
    {
        public readonly Dictionary<string, OpenBody> Open = new Dictionary<string, OpenBody>(StringComparer.Ordinal);
        public readonly Dictionary<uint, ScopeRecord> Scopes = new Dictionary<uint, ScopeRecord>();
        public readonly Dictionary<string, NearRecord> Near = new Dictionary<string, NearRecord>(StringComparer.Ordinal);
        /// <summary>Without Kerbalism (ДС-12): the share of a body's data gathered, 0–1.</summary>
        public readonly Dictionary<string, double> Progress = new Dictionary<string, double>(StringComparer.Ordinal);

        public ScopeRecord Scope(uint partId)
        {
            if (!Scopes.TryGetValue(partId, out var r)) Scopes[partId] = r = new ScopeRecord { PartId = partId };
            return r;
        }

        /// <summary>Less science than this is none (Kerbalism's own threshold).</summary>
        public const double Eps = 0.01;

        /// <summary>The share of a body's science that may be lost on the way (Kerbalism credits a transmitted file by crumbs, R&amp;D keeps
        /// a float): come home all but this — the body is open.</summary>
        public const double HomeEps = 0.005;

        /// <summary>A telescope that has not observed for so long (lost, recovered, broken, switched off) does not keep its planet from
        /// the others, game days. Not less than a background step of Kerbalism at ×100 000 with a hundred vessels (some days).</summary>
        public const double SilentDays = 30;

        /// <summary>The telescope writes its target's data now (game time <paramref name="now"/>).</summary>
        public static bool Writes(ScopeRecord r, double daySeconds, double now) =>
            !string.IsNullOrEmpty(r.Target) && now - r.LastUt <= SilentDays * daySeconds;

        /// <summary>
        /// ДС-4: what a telescope writes now. Its target stays while it is hidden with data left to write; else the planet found
        /// sooner, hidden, with data left, not the target of another telescope at work; "" — nothing found yet (or all of it taken).
        /// <paramref name="found"/> — the hidden planets of the star with the days this instrument needs to find them;
        /// <paramref name="left"/> — the science of a body not yet written anywhere.
        /// </summary>
        public string PickTarget(ScopeRecord r, IEnumerable<KeyValuePair<string, double>> found, double daySeconds, Func<string, double> left, double now)
        {
            double days = r.WatchedS / daySeconds;
            var seen = found.Where(f => days >= f.Value && left(f.Key) > Eps).OrderBy(f => f.Value).Select(f => f.Key).ToList();
            if (seen.Contains(r.Target)) return r.Target;
            var taken = new HashSet<string>(Scopes.Values.Where(x => x != r && Writes(x, daySeconds, now)).Select(x => x.Target));
            return seen.FirstOrDefault(b => !taken.Contains(b)) ?? "";
        }

        /// <summary>
        /// ДС-5 (ОНВ22): who observes a star's bodies close up now, and which: the vessel that leads goes on with its body while it
        /// may observe it and data is left; else its next body; a vessel gone, with none or with full drives — the next vessel with one
        /// (the ones with room first). Null — nobody.
        /// </summary>
        public static NearRecord PickNear(NearRecord now, string star, IList<NearShip> ships, Func<string, double> left)
        {
            string First(NearShip s) => s.Candidates.FirstOrDefault(b => left(b) > Eps);
            var lead = now == null ? null : ships.FirstOrDefault(s => s.Id == now.Vessel);
            if (lead != null && !(lead.Full && ships.Any(s => !s.Full && First(s) != null)))
            {
                if (lead.Candidates.Contains(now.Body) && left(now.Body) > Eps) return now;
                string next = First(lead);
                if (next != null) return new NearRecord { Star = star, Vessel = lead.Id, Body = next };
            }
            foreach (var s in ships.OrderBy(s => s.Full))
            {
                string body = First(s);
                if (body != null) return new NearRecord { Star = star, Vessel = s.Id, Body = body };
            }
            return null;
        }

        /// <summary>ОН18: the science of a body not yet written anywhere — both its subjects' rest less one body's whole
        /// (<paramref name="whole"/> — each subject is worth the whole).</summary>
        public static double Left(double telescopeLeft, double nearLeft, double whole) => Math.Max(0, telescopeLeft + nearLeft - whole);

        /// <summary>ОН18: the body is open — what has come home by both ways is its whole (<see cref="HomeEps"/>).</summary>
        public static bool Delivered(double telescopeHome, double nearHome, double whole) =>
            whole > 0 && telescopeHome + nearHome >= whole - Math.Max(Eps, HomeEps * whole);
    }
}
