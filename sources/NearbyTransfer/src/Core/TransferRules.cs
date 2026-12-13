using System;
using System.Collections.Generic;
using System.Linq;

// The rules of the transfer without KSP or Unity types: compiled into the tests too.
namespace NearbyTransfer.Core
{
    /// <summary>A free docking port as the rule sees it: its node types (sizes) and gender.</summary>
    public sealed class PortSpec
    {
        public readonly HashSet<string> Types;
        public readonly bool Gendered, Female;

        public PortSpec(string nodeType, bool gendered, bool female)
        {
            Types = ParseTypes(nodeType);
            Gendered = gendered;
            Female = female;
        }

        /// <summary>nodeType split the way ModuleDockingNode splits it on start: by commas and spaces.</summary>
        public static HashSet<string> ParseTypes(string nodeType) =>
            new HashSet<string>((nodeType ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries));

        /// <summary>«size1/size2» and the gender, for the line that says why two vessels may not transfer.</summary>
        public string Describe(string male, string female)
        {
            string types = string.Join("/", Types.OrderBy(t => t, StringComparer.Ordinal));
            return Gendered ? types + " " + (Female ? female : male) : types;
        }
    }

    public static class TransferRules
    {
        /// <summary>Could the two ports dock — the rule ModuleDockingNode uses when it looks for a port to acquire: a shared
        /// node type; gendered on both or on neither; if gendered, opposite genders.</summary>
        public static bool CanDock(PortSpec a, PortSpec b)
        {
            if (a == null || b == null || !a.Types.Overlaps(b.Types))
                return false;
            if (a.Gendered != b.Gendered)
                return false;
            return !a.Gendered || a.Female != b.Female;
        }

        /// <summary>Some pair of the two vessels' free ports could dock.</summary>
        public static bool AnyPairDocks(IList<PortSpec> a, IList<PortSpec> b) =>
            a != null && b != null && a.Any(p => b.Any(q => CanDock(p, q)));

        /// <summary>A transfer moves this share of the receiving vessel's capacity of the resource a second (Konstruction's
        /// fast transfer): an empty tank fills in ten seconds whatever its size.</summary>
        public const double SharePerSecond = 0.1;

        /// <summary>Below this a resource counts as gone (Konstruction's float tolerance).</summary>
        public const double Tolerance = 1e-6;

        /// <summary>
        /// How much to move in one physics step of <paramref name="dt"/> seconds: the rate (<see cref="SharePerSecond"/> of the
        /// receiver's capacity), not more than the giver has, the receiver can take, and — when the player asked for an amount —
        /// what is left of it (<paramref name="remaining"/>; below zero: no amount, as much as goes). 0: the transfer is over. A
        /// receiver too small for a step's share to count gets everything that may go in one step.
        /// </summary>
        public static double Step(double dt, double receiverCapacity, double giverAmount, double receiverRoom, double remaining)
        {
            if (dt <= 0 || double.IsNaN(dt))
                return 0;
            double amount = Math.Max(0, receiverCapacity) * SharePerSecond * dt;
            // A tank so small that a step's share is below the tolerance would never fill: then all that may go, at once.
            if (amount <= Tolerance) amount = double.MaxValue;
            amount = Math.Min(amount, Math.Max(0, giverAmount));
            amount = Math.Min(amount, Math.Max(0, receiverRoom));
            if (remaining >= 0)
                amount = Math.Min(amount, remaining);
            return amount > Tolerance ? amount : 0;
        }
    }
}
