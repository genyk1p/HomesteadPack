using System.Collections.Generic;

namespace Homestead
{
    public interface IDepotRegistry : IPersistenceAware
    {
        IDepot CreateDepot(string body, string biome);
        IDepot GetDepot(string body, string biome);
        bool TryGetDepot(string body, string biome, out IDepot depot);
        List<IDepot> GetDepots();
        bool HasEstablishedDepot(string body, string biome);
        /// <summary>
        /// А3: the depot shares the vein pool of <paramref name="veinKey"/> («body|real biome»): its veins become the pool's
        /// (a new pool takes the depot's own). Called by a survey; the registry re-links its pools when it loads.
        /// </summary>
        void ShareVeins(IDepot depot, string veinKey);
    }
}
