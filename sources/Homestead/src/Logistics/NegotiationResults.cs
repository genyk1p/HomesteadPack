using System.Collections.Generic;

namespace Homestead
{
    public abstract class NegotiationResult { }

    public class BrokenNegotiationResult : NegotiationResult
    {
        public List<string> BrokenDependencies { get; private set; }

        public BrokenNegotiationResult(List<string> brokenDependencies)
        {
            BrokenDependencies = brokenDependencies;
        }
    }

    public class FailedNegotiationResult : NegotiationResult
    {
        public Dictionary<string, int> MissingResources { get; private set; }

        public FailedNegotiationResult(Dictionary<string, int> missingResources)
        {
            MissingResources = missingResources;
        }
    }

    public class InsufficientPayloadNegotiationResult : NegotiationResult
    {
        public int MissingPayload { get; private set; }

        public InsufficientPayloadNegotiationResult(int missingPayload)
        {
            MissingPayload = missingPayload;
        }
    }

    /// <summary>ТК15: the route's cargo would take the capacity the parcels on their way hold (Parcels.CargoRefusal); the text for
    /// the player.</summary>
    public class ParcelsHoldNegotiationResult : NegotiationResult
    {
        public string Message { get; private set; }

        public ParcelsHoldNegotiationResult(string message)
        {
            Message = message;
        }
    }

    public class OkNegotiationResult : NegotiationResult
    {
    }
}
