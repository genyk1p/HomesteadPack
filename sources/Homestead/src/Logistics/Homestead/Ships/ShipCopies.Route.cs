using System.Collections.Generic;
using System.Linq;
using Homestead.Routes.Core;
using Homestead.Ships.Core;

namespace Homestead.Ships
{
    internal static partial class ShipCopies
    {
        /// <summary>The copies of a route's ship with their prices as its maintenance on Kerbin counts them (<see cref="ServiceCopies"/>; ГМ14): its parts by
        /// their persistent ids, the things in containers as part 0. No kerbals in seats and no launch clamps: they are not the ship.
        /// <paramref name="names"/> — filled with the parts' names.</summary>
        internal static List<RouteCopy> RouteCopies(ProtoVessel pv, IDictionary<uint, string> names = null)
        {
            var list = new List<RouteCopy>();
            var own = new List<ServiceCopy>();
            foreach (var p in pv.protoPartSnapshots)
            {
                if (p.modules.Any(m => m.moduleName == "KerbalEVA" || m.moduleName == "LaunchClamp"))
                    continue;
                own.Clear();
                AddService(own, FromSnapshot(p), 1, 0);
                // the part itself first, then what is in it
                for (int i = 0; i < own.Count; i++)
                    list.Add(new RouteCopy { Part = i == 0 ? p.persistentId : 0, Cost = own[i].Cost });
                if (names != null)
                    names[p.persistentId] = p.partInfo?.name ?? p.partName;
            }
            return list;
        }
    }
}
