using System;

namespace Homestead.Cargo.Core
{
    /// <summary>
    /// Lengths of the round cargo containers (todo/containers-tz.md, ТК14): a length variant is a share of the full length,
    /// and the container's payload, mass and cost follow the share. Mass and cost are the B9PartSwitch variant's own numbers
    /// (tools/gen_containers.py); the payload is the full-length Payload of Economy/Containers.cfg times the share — this
    /// file. Pure: tested without the game.
    /// </summary>
    public static class CargoLength
    {
        /// <summary>A share a container can have: above 0, at most the full length.</summary>
        public static bool IsValidFraction(double lengthFraction)
        {
            return lengthFraction > 0d && lengthFraction <= 1d;
        }

        /// <summary>
        /// Kg a container carries at <paramref name="lengthFraction"/> of its full length: <paramref name="fullPayloadKg"/>
        /// times the share, to whole kg (the ТЗ's numbers are whole at 66 % and 33 % of every round container; with the double
        /// share of the module and the save every product is already whole — the rounding only guards a share that lost
        /// precision, e.g. through float: 29 000 × 0.66f = 19 140.0008). A full payload of 0 or less gives 0. Throws on a
        /// share outside (0, 1], checked first: the caller decides what an invalid share means.
        /// </summary>
        public static int Payload(int fullPayloadKg, double lengthFraction)
        {
            if (!IsValidFraction(lengthFraction))
                throw new ArgumentOutOfRangeException(nameof(lengthFraction), lengthFraction, "a share of the length is above 0 and at most 1");
            if (fullPayloadKg <= 0) return 0;
            return (int)Math.Round(fullPayloadKg * lengthFraction, MidpointRounding.AwayFromZero);
        }
    }
}
