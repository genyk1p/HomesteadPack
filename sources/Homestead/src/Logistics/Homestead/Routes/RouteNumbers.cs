using System;
using System.Globalization;
using Homestead.Routes.Core;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// The model's numbers of routes from the game database: the HOMESTEAD_ROUTES node of Economy/Routes.cfg
    /// (tools/gen_economy.py from balance.toml [service]), read once. A missing node, class or number — one error in
    /// KSP.log and <see cref="Rules"/> is null: the cycle is not shown (no number is made up).
    /// </summary>
    public static class RouteNumbers
    {
        public const string NodeName = "HOMESTEAD_ROUTES";

        public const string NoWindowNode = "NOWINDOW";

        static bool _read, _readNoWindow;
        static RouteRules _rules;
        static NoWindowRules _noWindow;

        /// <summary>The numbers of «без окон» (node NOWINDOW of Economy/Routes.cfg: the ideal ascent and landing, the low orbits);
        /// null — missing or broken (one error in KSP.log): every route of a pair with a window keeps its windows.</summary>
        public static NoWindowRules NoWindow
        {
            get
            {
                if (!_readNoWindow)
                {
                    _readNoWindow = true;
                    _noWindow = LoadNoWindow();
                }
                return _noWindow;
            }
        }

        static NoWindowRules LoadNoWindow()
        {
            try
            {
                var nodes = GameDatabase.Instance.GetConfigNodes(NodeName);
                var n = nodes != null && nodes.Length == 1 ? nodes[0].GetNode(NoWindowNode) : null;
                if (n == null)
                {
                    Debug.LogError($"[Homestead] routes: no {NodeName}/{NoWindowNode} node (Economy/Routes.cfg): every route keeps its launch windows");
                    return null;
                }
                var r = new NoWindowRules();
                if (!Number(n, "landingK", out r.LandingK, NoWindowNode) || !Number(n, "landingAddMs", out r.LandingAddMs, NoWindowNode)
                    || !Number(n, "lowOrbitMarginM", out r.LowOrbitMarginM, NoWindowNode))
                    return null;
                if (!(r.LandingK > 0) || !(r.LandingAddMs >= 0) || !(r.LowOrbitMarginM >= 0) || double.IsInfinity(r.LandingK)
                    || double.IsInfinity(r.LandingAddMs) || double.IsInfinity(r.LowOrbitMarginM))
                {
                    Debug.LogError($"[Homestead] routes: {NoWindowNode}: landingK {r.LandingK}, landingAddMs {r.LandingAddMs}, lowOrbitMarginM " +
                                   $"{r.LowOrbitMarginM} — need K > 0, the rest ≥ 0: every route keeps its launch windows");
                    return null;
                }
                foreach (var p in n.GetNodes("PARK"))
                {
                    string body = p.GetValue("body");
                    if (string.IsNullOrEmpty(body) || !Number(p, "radiusM", out double radius, NoWindowNode) || !(radius > 0)
                        || double.IsInfinity(radius))
                    {
                        Debug.LogError($"[Homestead] routes: {NoWindowNode}: a PARK without body or radiusM: every route keeps its launch windows");
                        return null;
                    }
                    r.Park[body] = radius;
                }
                return r;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: reading {NoWindowNode} failed, every route keeps its launch windows: {e}");
                return null;
            }
        }

        public static RouteRules Rules
        {
            get
            {
                if (!_read)
                {
                    _read = true;
                    _rules = Load();
                }
                return _rules;
            }
        }

        static RouteRules Load()
        {
            try
            {
                var nodes = GameDatabase.Instance.GetConfigNodes(NodeName);
                if (nodes == null || nodes.Length != 1)
                {
                    Debug.LogError($"[Homestead] routes: {nodes?.Length ?? 0} {NodeName} nodes (Economy/Routes.cfg, need one): " +
                                   "no route cycle shown");
                    return null;
                }
                var n = nodes[0];
                var rules = new RouteRules();
                if (!Number(n, "servicePerTonneDays", out rules.ServiceDaysPerTonne))
                    return null;
                foreach (var c in n.GetNodes("CLASS"))
                {
                    string name = c.GetValue("name");
                    if (!Enum.TryParse(name ?? "", out ShipClass sc) || !Enum.IsDefined(typeof(ShipClass), sc))
                    {
                        Debug.LogError($"[Homestead] routes: {NodeName}: unknown CLASS «{name}»: no route cycle shown");
                        return null;
                    }
                    if (!Number(c, "baseDays", out double days) || !Number(c, "spareShare", out double share))
                        return null;
                    rules.Service[sc] = new ClassService { BaseDays = days, SpareShare = share };
                }
                if (!rules.Complete)
                {
                    Debug.LogError($"[Homestead] routes: {NodeName}: a ship class has no CLASS node: no route cycle shown");
                    return null;
                }
                return rules;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: reading {NodeName} failed, no route cycle shown: {e}");
                return null;
            }
        }

        static bool Number(ConfigNode n, string key, out double v, string node = null)
        {
            if (double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return true;
            Debug.LogError(node == null
                ? $"[Homestead] routes: {NodeName}: «{key}» missing or not a number: no route cycle shown"
                : $"[Homestead] routes: {node}: «{key}» missing or not a number: every route keeps its launch windows");
            return false;
        }
    }
}
