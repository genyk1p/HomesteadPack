using System;
using System.Collections.Generic;
using Homestead.Departments.Core;
using UnityEngine;

namespace Homestead.Departments
{
    /// <summary>
    /// D-3 (todo/departments-tz.md; ОТ2, ОТ3, ОТ14, ОТ35): which industrial departments a body has — a department's stream
    /// (DeptHeavy, DeptPrecision, DeptNuclear) with Incoming above 0 at any node of it in the registry — and whether it is the
    /// home body, by the node's body name (FlightGlobals.GetBodyByName(...).isHomeWorld: the window and the yard call it from the
    /// Space Center and the tracking station too, where the current main body is always Kerbin). Counted when asked — opening a
    /// window, placing an order, a step of a job — not every frame. Called by a module's build (D-4: its placing and its work in
    /// the queue), the yard's lock (D-7: an order's placing and its work) and MCP; the window (D-8) will.
    /// </summary>
    public static class DepartmentPresence
    {
        static bool errorTold;

        /// <summary>The departments on <paramref name="body"/>; None without a registry (no Homestead scenario in this scene) or
        /// when the nodes cannot be read (told once: a missing department refuses rather than lets through).</summary>
        public static DeptSet On(string body, IDepotRegistry registry = null)
        {
            if (string.IsNullOrEmpty(body))
                return DeptSet.None;
            try
            {
                registry = registry ?? Routes.Fleets.Registry;
                if (registry == null)
                    return DeptSet.None;
                var streams = new List<KeyValuePair<string, int>>();
                foreach (var d in registry.GetDepots())
                {
                    if (d == null || d.Body != body)
                        continue;
                    foreach (var r in d.GetResources() ?? new List<IResourceStream>())
                        if (r != null)
                            streams.Add(new KeyValuePair<string, int>(r.ResourceName, r.Incoming));
                }
                return DepartmentRules.Present(streams);
            }
            catch (Exception e)
            {
                if (!errorTold)
                {
                    errorTold = true;
                    Debug.LogError($"[Homestead] departments: the nodes of {body} not read — no department counted there (told once): {e}");
                }
                return DeptSet.None;
            }
        }

        /// <summary>ОТ3: the home body (Kerbin and its low orbit are always open) — by name; an unknown name is not home.</summary>
        public static bool IsHome(string body)
        {
            var b = string.IsNullOrEmpty(body) ? null : FlightGlobals.GetBodyByName(body);
            return b != null && b.isHomeWorld;
        }

        /// <summary>ОТ35: what <paramref name="body"/> lacks of <paramref name="needed"/> (nothing at home).</summary>
        public static DeptSet Missing(string body, DeptSet needed, IDepotRegistry registry = null) =>
            DepartmentRules.Check(IsHome(body), On(body, registry), needed);

        /// <summary>MCP (Т1, test saves only): the node <paramref name="body"/>:<paramref name="biome"/> gets one department's
        /// stream as its module would give it (NegotiateProvider, Incoming +1). Returns what happened.</summary>
        public static string McpGive(string body, string biome, string letter)
        {
            if (!DepartmentRules.TryParse(letter, out var set) || DepartmentRules.StreamOf(set) == null)
                return $"not one department: «{letter}»";
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(body, biome, out var depot) || depot == null)
                return $"no node {body}:{biome}";
            var result = depot.NegotiateProvider(new Dictionary<string, int> { { DepartmentRules.StreamOf(set), 1 } });
            return $"{body}:{biome} +{DepartmentRules.StreamOf(set)}: {result?.GetType().Name ?? "null"}; {McpShow(body)}";
        }

        /// <summary>MCP: a body's departments, whether it is home, what it lacks of H + N + P.</summary>
        public static string McpShow(string body) =>
            $"{body}: home {IsHome(body)}, present «{DepartmentRules.Letters(On(body))}», lacks of HNP " +
            $"«{DepartmentRules.Letters(Missing(body, DeptSet.H | DeptSet.N | DeptSet.P))}»";
    }
}
