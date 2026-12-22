using System;
using System.Linq;
using CommNet;
using KSP.Localization;
using RelayFormation.Core;

namespace RelayFormation
{
    /// <summary>
    /// The warning «no link at the burn» (the author's spec, stage 2, part 2; Mike S on the forum 2026-12-13: a relay behind its
    /// body at the time of a burn had no link home and could not turn to the burn). Only a warning, the plan is not changed. What
    /// is counted (the minimum of the spec): from the alarm to the end of each burn, the relay on the orbit it has then (the orbit
    /// before the burn, as the plan leaves it) and the home world on its own — is the straight line between them crossed by a body
    /// (CommNet's occluders: the radius times «occlusion» of the game's settings, with and without an atmosphere). The home world
    /// itself is not an occluder: the line ends at its centre, and the ground stations stand round it. Links through other relays
    /// and the range are not counted — so the text says «seems». No warning when control needs no link: CommNet off, «require
    /// signal for control» off, a crew that can fly it aboard (not tourists, in a part with a command module).
    /// </summary>
    internal static class Comms
    {
        /// <summary>The alarm rings this long before a burn starts, s (NodeWriter's lead).</summary>
        public const double AlarmLead = 300;
        /// <summary>A sample of the line every this many seconds, at least <see cref="MinSamples"/> and at most <see cref="MaxSamples"/>.</summary>
        const double Step = 30;
        const int MinSamples = 6, MaxSamples = 120;

        /// <summary>Control of a probe needs a link in this game: CommNet on and «require signal for control».</summary>
        public static bool ControlNeedsLink()
        {
            var game = HighLogic.CurrentGame;
            if (game?.Parameters == null || !game.Parameters.Difficulty.EnableCommNet) return false;
            var p = game.Parameters.CustomParams<CommNetParams>();
            return p != null && p.requireSignalForControl;
        }

        /// <summary>Kerbals that can fly the vessel without a link: not tourists, in a part with a command module that takes a crew
        /// (a passenger cabin is not a control source).</summary>
        static int Pilots(Vessel v)
        {
            bool Commands(Part prefab) => prefab != null && prefab.FindModulesImplementing<ModuleCommand>().Any(c => c.minimumCrew > 0);
            if (v.loaded)
                return v.parts.Where(p => Commands(p)).Sum(p => p.protoModuleCrew.Count(c => c.type != ProtoCrewMember.KerbalType.Tourist));
            return v.protoVessel?.protoPartSnapshots?.Where(s => Commands(s.partInfo?.partPrefab))
                .Sum(s => s.protoModuleCrew.Count(c => c.type != ProtoCrewMember.KerbalType.Tourist)) ?? 0;
        }

        /// <summary>Marks each burn of a relay's plan during which a body seems to stand between it and home (<see cref="Burn.Blocked"/>);
        /// returns how many. Nothing is marked when control needs no link or the relay has a crew.</summary>
        public static int Check(CelestialBody body, Vessel v, RelayResult row)
        {
            foreach (var b in row.Burns) b.Blocked = null;
            if (body == null || v == null || !ControlNeedsLink() || Pilots(v) > 0) return 0;
            var home = FlightGlobals.GetHomeBody();
            if (home == null || body == home) return 0;   // round home itself the ground stations see a relay from one side or another
            var p = HighLogic.CurrentGame.Parameters.CustomParams<CommNetParams>();
            var occluders = FlightGlobals.Bodies.Where(x => x != null && x != home)
                .Select(x => (body: x, r: x.Radius * (x.atmosphere ? p.occlusionMultiplierAtm : p.occlusionMultiplierVac))).ToList();
            int marked = 0;
            foreach (var b in row.Burns)
            {
                var el = b.Before;
                var orbit = new Orbit(Kepler.Deg(el.Inc), el.E, el.A, Kepler.Deg(el.Lan), Kepler.Deg(el.ArgPe), el.M0, el.Epoch, body);
                double from = b.Ut - b.Duration / 2 - AlarmLead, to = b.Ut + b.Duration / 2;
                int n = Math.Max(MinSamples, Math.Min(MaxSamples, (int)Math.Ceiling((to - from) / Step) + 1));
                for (int i = 0; i < n && b.Blocked == null; i++)
                {
                    double t = from + (to - from) * i / (n - 1);
                    Vector3d a = orbit.getTruePositionAtUT(t), h = home.getTruePositionAtUT(t);
                    foreach (var o in occluders)
                        if (Crosses(a, h, o.body.getTruePositionAtUT(t), o.r))
                        {
                            b.Blocked = o.body.displayName.LocalizeRemoveGender();
                            break;
                        }
                }
                if (b.Blocked != null) marked++;
            }
            return marked;
        }

        /// <summary>The segment from <paramref name="a"/> to <paramref name="b"/> passes closer than <paramref name="r"/> to <paramref name="c"/>.</summary>
        static bool Crosses(Vector3d a, Vector3d b, Vector3d c, double r)
        {
            Vector3d ab = b - a;
            double len2 = ab.sqrMagnitude;
            double k = len2 > 0 ? Math.Max(0, Math.Min(1, Vector3d.Dot(c - a, ab) / len2)) : 0;
            return (a + ab * k - c).sqrMagnitude < r * r;
        }
    }
}
