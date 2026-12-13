using System.Collections.Generic;

namespace Homestead
{
    public interface IRoute : IPersistenceAware
    {
        string OriginBody { get; }
        string OriginBiome { get; }
        IDepot OriginDepot { get; }
        string DestinationBody { get; }
        string DestinationBiome { get; }
        IDepot DestinationDepot { get; }
        /// <summary>Kg (7д, ВЭ-К2): the sum of the route's containers' Payload.</summary>
        int Payload { get; }

        /// <summary>Kg left: Payload minus the cargo, every resource's steps times its step (Colonies.Units).</summary>
        int GetAvailablePayload();
        Dictionary<string, int> GetResources();
        void IncreasePayload(int amount);
        NegotiationResult AddResource(string resourceName, int quantity);
        NegotiationResult RemoveResource(string resourceName, int quantity);
    }
}
