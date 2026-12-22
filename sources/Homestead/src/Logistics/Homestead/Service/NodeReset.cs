using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Homestead.Ships;
using UnityEngine;

namespace Homestead.Service
{
    /// <summary>
    /// The end of a ship's maintenance at a node (todo/eng-tz.md Э9а): its nodes as new — on the live modules of a loaded ship, in the
    /// snapshot of one that is not (ShipCopies.ResetPart: a mended node asks its part's record to apply the mod's own state at the
    /// next load; Kerbalism's lists of the ship are dropped, or its background would not see what is switched on again).
    /// </summary>
    internal static class NodeReset
    {
        /// <summary>How many nodes were renewed; <paramref name="gone"/> — the parts no longer on the ship.</summary>
        public static int Do(Vessel v, IEnumerable<ServiceOrder.Node> nodes, double now, List<string> failed, out int gone)
        {
            int done = 0;
            gone = 0;
            foreach (var part in nodes.GroupBy(n => n.Part))
            {
                var types = new HashSet<string>(part.Select(n => n.Type), StringComparer.Ordinal);
                bool whole = types.Contains(ServiceOrder.Whole);
                if (v.loaded)
                {
                    var p = v.parts.FirstOrDefault(x => x != null && x.flightID == part.Key);
                    if (p == null) gone++;
                    else if (whole) done += LiveNode.Renew(p, ServiceOrder.Whole, now, failed);
                    else
                        foreach (string t in types) done += LiveNode.Renew(p, t, now, failed);
                    continue;
                }
                var s = v.protoVessel?.protoPartSnapshots?.FirstOrDefault(x => x != null && x.flightID == part.Key);
                if (s == null)
                {
                    gone++;
                    continue;
                }
                try
                {
                    var pn = new ConfigNode("PART");
                    pn.AddValue("name", s.partName);
                    // the snapshot's own nodes, not copies: what is set here is what the ship loads
                    foreach (var m in s.modules)
                        if (m?.moduleValues != null)
                        {
                            m.moduleValues.name = "MODULE";
                            pn.AddNode(m.moduleValues);
                        }
                    done += ShipCopies.ResetPart(pn, now, false, t => whole || types.Contains(t));
                }
                catch (Exception e)
                {
                    failed.Add(s.partInfo?.title ?? s.partName);
                    Debug.LogError($"[Homestead] service: {v.vesselName}: {s.partName} not renewed in the ship's record: {e}");
                }
            }
            try
            {
                if (v.loaded) FlightRepair.Kerbalism.ResetReliabilityStatus(v);
                else Purge(v);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] service: {v.vesselName}: Kerbalism's lists of the ship not refreshed: {e}");
            }
            return done;
        }

        static void Purge(Vessel v)
        {
            var cache = AccessTools.TypeByName("KERBALISM.Cache");
            var purge = cache == null ? null : AccessTools.Method(cache, "PurgeVesselCaches", new[] { typeof(Vessel) });
            if (purge != null) purge.Invoke(null, new object[] { v });
            else Debug.LogWarning("[Homestead] service: no KERBALISM.Cache.PurgeVesselCaches — a mended part works in the background only after the ship is loaded");
        }
    }
}
