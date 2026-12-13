using System.Collections.Generic;
using System.Linq;

namespace LauncherRating
{
    /// <summary>A payload on the launcher (todo/launcher-rating-tz.md, «Защита от чуши»): only a sure sign refuses. The
    /// payload decoupler is the stack decoupler fired last (radial ones drop boosters); of its two sides the launcher is
    /// the one with the engines that burn before it fires, the other is what it puts on orbit. A launcher saved as the
    /// task asks has nothing there (the free top of the decoupler) or a fairing; a pod, a probe core or crew seats there
    /// are a payload. An engine there is not a sign: a launcher without the free decoupler on top has its upper stage on
    /// that side (its engine fires after the interstage decoupler), and so does it when that stage carries a probe core —
    /// the refusal then says the launcher is rated with a free decoupler on top.</summary>
    static class PayloadCheck
    {
        public sealed class Found
        {
            /// <summary>The part that gave it away (title), and how many parts and tonnes the payload has.</summary>
            public string Part;
            public int Parts;
            public double Mass;
        }

        public static Found Find(ShipConstruct ship)
        {
            var parts = ship?.parts;
            if (parts == null || parts.Count == 0) return null;
            var decouplers = parts.Where(p => p.FindModuleImplementing<ModuleDecouple>() != null).ToList();
            if (decouplers.Count == 0) return null;
            int last = decouplers.Min(p => p.inverseStage);
            foreach (var d in decouplers.Where(p => p.inverseStage == last))
            {
                var below = new HashSet<Part>();
                foreach (var c in d.children) Collect(c, below);
                var above = new HashSet<Part>(parts.Where(p => p != d && !below.Contains(p)));
                int enginesBelow = below.Count(p => BurnsBefore(p, last)), enginesAbove = above.Count(p => BurnsBefore(p, last));
                if (enginesBelow == enginesAbove) continue;   // no side burns first (or both alike): nothing sure here
                var payload = enginesBelow > enginesAbove ? above : below;
                var sign = payload.FirstOrDefault(IsPayloadSign);
                if (sign != null)
                    return new Found
                    {
                        Part = sign.partInfo?.title ?? sign.name,
                        Parts = payload.Count,
                        Mass = payload.Sum(p => (double)p.mass + p.GetResourceMass()),
                    };
            }
            return null;
        }

        static void Collect(Part p, HashSet<Part> into)
        {
            if (p == null || !into.Add(p)) return;
            foreach (var c in p.children) Collect(c, into);
        }

        /// <summary>An engine fired before the payload decoupler (a larger stage number fires earlier).</summary>
        static bool BurnsBefore(Part p, int decouplerStage) =>
            p.inverseStage > decouplerStage && p.FindModuleImplementing<ModuleEngines>() != null;

        /// <summary>A pod or probe core, a crew seat — something a launcher does not carry above its payload decoupler.</summary>
        static bool IsPayloadSign(Part p) => p.FindModuleImplementing<ModuleCommand>() != null || p.CrewCapacity > 0;
    }
}
