using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction;
using Homestead.Roads.Core;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>
    /// The recharging posts (ТС43): a base without a freight yard where two ways or more meet — ready, ordered, or half-built with work in a queue — keeps postKW of its
    /// Power for the machines that stop there. Taken when the second way is ordered (RoadBuilds.Queue), given back when the base has one way again or a yard of its own. What is taken is
    /// the POST of the save; once a second it is brought in line with what is needed. No power for a needed post (a save was edited) stops nothing: the
    /// window says so, it is tried again every second, and no new way or haul goes through the base meanwhile.
    /// </summary>
    internal static class RoadPosts
    {
        internal const string Power = "Power";
        const string YardPart = "Homestead.FreightYard";
        static bool _checked;
        static readonly HashSet<string> _short = new HashSet<string>(StringComparer.Ordinal);

        internal static void Loaded()
        {
            _checked = false;
            _short.Clear();
            _failed.Clear();
        }

        internal static RoadPost Of(string body, string biome) => RoadsScenario.Posts.FirstOrDefault(p => p.Body == body && p.Biome == biome);

        /// <summary>What the post of the base holds of its Power, kW (the valve's list of who takes it, the planner).</summary>
        internal static int HeldAt(string body, string biome) => Of(body, biome)?.Kw ?? 0;

        /// <summary>A POST of the save that did not read: what it took is still taken of the base.</summary>
        static bool Unread(string body, string biome) => RoadsScenario.Broken(RoadPost.NodeName).Any(n => n.GetValue("body") == body && n.GetValue("biome") == biome);

        /// <summary>The base has a yard: a freight yard's stream comes there, one stands and waits for its berm (its stream is held back, РД6), or a brigade puts one up — its energy is
        /// taken for it already.</summary>
        internal static bool YardAt(string body, string biome) => YardAt(Valve.DebtValve.DepotOf(body, biome), body, biome);

        static bool YardAt(IDepot depot, string body, string biome) =>
            depot != null && depot.GetResources().Any(r => RoadRules.IsHaul(r.ResourceName) && r.Incoming > 0)
            || (depot as Depot)?.Modules.Any(m => m.Berm == Radiation.Core.Berm.Waiting && m.Held.Keys.Any(RoadRules.IsHaul)) == true
            || ConstructionScenario.AllJobs.Any(j => j.Started && j.Body == body && j.Biome == biome && j.Places.Any(p => p.PartName == YardPart));

        /// <summary>The ways that meet at the base: ready, or with work in a queue; a piece of the save that did not read counts too — the post must not go for it.</summary>
        internal static int WaysAt(string body, string biome) =>
            RoadsScenario.Pieces.Count(p => p.Body == body && p.Touches(biome) && (p.Ready || RoadBuilds.HasWork(p.Id)))
            + RoadsScenario.Broken(RoadPiece.NodeName).Count(n => n.GetValue("body") == body && (n.GetValue("a") == biome || n.GetValue("b") == biome));

        /// <summary>Does the base need a post, with so many ways more?</summary>
        internal static bool Needed(string body, string biome, int more = 0) => RoadNet.NeedsPost(YardAt(body, biome), WaysAt(body, biome) + more);

        /// <summary>The base would need a post with so many ways more, and nothing is taken for it.</summary>
        internal static bool Missing(string body, string biome, int more = 0) => Of(body, biome) == null && !Unread(body, biome) && Needed(body, biome, more);

        /// <summary>The base needs a post and has no energy for it (else it would be there within a second). In the editor it is not known — a brigade may be putting a yard up there: no.</summary>
        internal static bool IsShort(string body, string biome) => ConstructionScenario.IsLoaded && Missing(body, biome);

        internal static int FreePower(IDepot depot) => depot?.GetResources().Where(r => r.ResourceName == Power).Sum(r => r.Available) ?? 0;

        /// <summary>Takes the post's energy of the base, once; false — not free.</summary>
        internal static bool Take(IDepot depot)
        {
            if (Of(depot.Body, depot.Biome) != null) return true;
            int kw = RoadSites.Rules?.PostKW ?? 0;
            if (kw < 1 || FreePower(depot) < kw || depot.NegotiateConsumer(new Dictionary<string, int> { [Power] = kw }) is FailedNegotiationResult) return false;
            RoadsScenario.Add(new RoadPost { Body = depot.Body, Biome = depot.Biome, Kw = kw });
            Debug.Log($"[Homestead] roads: the recharging post of {depot.Body}:{depot.Biome} takes {kw} kW");
            return true;
        }

        internal static void Give(RoadPost p, IDepot depot, string why)
        {
            Brigades.Release(new Dictionary<string, int> { [Power] = p.Kw }, p.Body + ":" + p.Biome, "the recharging post", depot);
            RoadsScenario.Remove(p);
            Debug.Log($"[Homestead] roads: the recharging post of {p.Body}:{p.Biome} gives {p.Kw} kW back: {why}");
        }

        /// <summary>Once a second: what is needed is taken, what is not is given back.</summary>
        internal static void Tick()
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null || !ConstructionScenario.IsLoaded || RoadSites.Rules == null) return;
            if (!_checked)
            {
                _checked = true;
                foreach (var g in RoadsScenario.Posts)
                    if (reg.TryGetDepot(g.Body, g.Biome, out var d) && d != null && d.GetResources().Where(r => r.ResourceName == Power).Sum(r => r.Outgoing) < g.Kw)
                        Debug.LogError($"[Homestead] roads: the recharging post of {g.Body}:{g.Biome} holds {g.Kw} kW, but the stream's outgoing is less — the save's sums differ");
            }
            foreach (var p in RoadsScenario.Posts.ToList())
                Each(p.Body + ":" + p.Biome, () =>
                {
                    if (!Needed(p.Body, p.Biome) && reg.TryGetDepot(p.Body, p.Biome, out var depot) && depot != null)
                        Give(p, depot, YardAt(depot, p.Body, p.Biome) ? "a freight yard stands there" : "one way is left");
                });
            foreach (var end in RoadsScenario.Pieces.SelectMany(p => new[] { (p.Body, Biome: p.A), (p.Body, Biome: p.B) }).Distinct())
            {
                string key = end.Body + ":" + end.Biome;
                Each(key, () =>
                {
                    if (!Missing(end.Body, end.Biome) || !reg.TryGetDepot(end.Body, end.Biome, out var depot) || depot == null || Take(depot))
                        _short.Remove(key);
                    else if (_short.Add(key))
                        Debug.LogWarning($"[Homestead] roads: the recharging post of {key} needs {RoadSites.Rules.PostKW} kW, free {FreePower(depot)} — tried again every second");
                });
            }
        }

        /// <summary>A failure at one base does not leave the others without a look; each different one is said once.</summary>
        static void Each(string key, Action look)
        {
            try
            {
                look();
            }
            catch (Exception e)
            {
                if (_failed.Add(key + e)) Debug.LogError($"[Homestead] roads: the recharging post of {key} not looked at (said once): {e}");
            }
        }

        static readonly HashSet<string> _failed = new HashSet<string>(StringComparer.Ordinal);

        // ------------------------------------------------------------------ a yard comes to a base with a post (Br2-5)

        /// <summary>A work that put a yard up is cancelled: its base may need the post again — before the energy it gave back goes to another work.</summary>
        internal static void YardGone(JobRecord j)
        {
            if (j.Places.Any(p => p.PartName == YardPart) && Missing(j.Body, j.Biome) && Valve.DebtValve.DepotOf(j.Body, j.Biome) is Depot depot) Take(depot);
        }

        static bool GivesYard(IEnumerable<string> outputs) => outputs.Any(RoadRules.IsHaul);

        /// <summary>The energy of the post counts as free for a yard put up at its base: with it the base needs no post.</summary>
        internal static int SpareFor(IDepot depot, string resource, IEnumerable<string> outputs) =>
            resource == Power && RoadsScenario.IsLoaded && GivesYard(outputs) ? HeldAt(depot.Body, depot.Biome) : 0;

        /// <summary>A batch with a yard takes <paramref name="needs"/> of the depot now: the post gives its energy, if the batch lacks it. The batch refused all the same —
        /// the post is taken again within a second.</summary>
        internal static void YardComes(IDepot depot, IDictionary<string, int> needs, IEnumerable<string> outputs)
        {
            if (!RoadsScenario.IsLoaded || !needs.TryGetValue(Power, out int kw) || !GivesYard(outputs)) return;
            var post = Of(depot.Body, depot.Biome);
            int free = FreePower(depot);
            if (post != null && free < kw && free + post.Kw >= kw) Give(post, depot, "its freight yard takes the energy");
        }
    }
}
