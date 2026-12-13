using System.Collections.Generic;
using Homestead.Colonies;

namespace Homestead
{
    public interface IDepot : IPersistenceAware
    {
        string Body { get; }
        string Biome { get; }
        bool IsEstablished { get; }
        bool IsSurveyed { get; }
        /// <summary>А3: «body|real biome» of the vein pool this depot shares; empty — its veins are its own (Depot.VeinKey).</summary>
        string VeinKey { get; }
        /// <summary>Б16: the radius of the orbit an orbital node was founded on (its band is ±2 % of it), m; 0 — none (a surface
        /// depot, or an orbital one of a save before 0.8.60 until its first connection from a suitable orbit —
        /// Homestead_AbstractPartModule.AnchorOnConnect).</summary>
        double AnchorRadius { get; }
        /// <summary>Б16: remember the anchor (once: an anchored node keeps it).</summary>
        void Anchor(double radiusM);

        void Establish();
        List<IResourceStream> GetResources();
        /// <summary>Kerbals settled into this node (Ф-18, ФН50), in the order they came.</summary>
        IReadOnlyList<Resident> Residents { get; }
        void AddResident(Resident resident);
        NegotiationResult Negotiate(IRecipe recipe);
        NegotiationResult Negotiate(List<IRecipe> recipes);
        NegotiationResult NegotiateProvider(Dictionary<string, int> providedResources);
        NegotiationResult NegotiateConsumer(Dictionary<string, int> consumedResources);
        void Survey();
        /// <summary>А3: join a vein pool (Depot.ShareVeins); the registry calls it (ScenarioPersister.ShareVeins).</summary>
        void ShareVeins(string key, Dictionary<string, IResourceStream> pool);
    }
}
