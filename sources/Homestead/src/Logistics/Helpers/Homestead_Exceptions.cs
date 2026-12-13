using System;

namespace Homestead
{
    public class DepotDoesNotExistException : Exception
    {
        private static readonly string EXCEPTION_MESSAGE = "A depot has not yet been established for {0} in {1}.";

        public DepotDoesNotExistException(string body, string biome)
            : base(string.Format(EXCEPTION_MESSAGE, body, biome))
        {
        }
    }

    public class RouteInsufficientPayloadException : Exception
    {
        private static readonly string EXCEPTION_MESSAGE = "Routes require a payload of at least 1.";

        public RouteInsufficientPayloadException(): base(EXCEPTION_MESSAGE)
        {
        }
    }
}
