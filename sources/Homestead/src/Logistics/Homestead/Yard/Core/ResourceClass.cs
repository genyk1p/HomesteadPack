namespace Homestead.Yard.Core
{
    /// <summary>The classes of РС22: what a tank of a ship the yard built holds.</summary>
    public enum TankClass
    {
        /// <summary>а: what a hopper carries (resources_out.csv hopper = да) — empty, filled by refuelling (РС23).</summary>
        Hopper,
        /// <summary>б: Shielding, Ablator — the craft file's amount at once, paid at the resource's price (100 % back on scrap).</summary>
        ShieldAblator,
        /// <summary>в: ElectricCharge — always full, free.</summary>
        Electric,
        /// <summary>в: service — density 0 (Megajoules, WasteHeat), the cabin air of Kerbalism, Kerbalism's process pseudo-resources
        /// (a name with «_») — as in the craft file, no mass, no price.</summary>
        Service,
        /// <summary>г: uranium and other nuclear fuel — empty (no hopper, no pouring by hand).</summary>
        Nuclear,
        /// <summary>д: SolidFuel (the stream SolidFuel) and Nitrogen (the stream LqdNitrogen, by mass) — empty, filled by refuelling.</summary>
        Refuel,
        /// <summary>Anything else with mass a hopper does not carry — empty.</summary>
        Other,
    }

    /// <summary>What the yard does with a tank of the class (РС22).</summary>
    public enum TankFill { Empty, Full, AsFile }

    /// <summary>
    /// РС22 (todo/shipyard-roster-tz.md, Y-1, Y-8, Y-9 step 5): the class of a resource in a ship the yard built, what its tanks
    /// hold when it appears, and which stream of the node refuels it. Items in containers go by the same rules. Pure: compiled into
    /// Homestead.Tests too.
    /// </summary>
    public static class ResourceClass
    {
        public const string Shielding = "Shielding", Ablator = "Ablator", ElectricCharge = "ElectricCharge";
        public const string SolidFuel = "SolidFuel", Nitrogen = "Nitrogen", LqdNitrogen = "LqdNitrogen";

        /// <summary>The class of <paramref name="resource"/> of density <paramref name="densityT"/> t a unit; <paramref name="hopper"/> —
        /// a hopper carries it (Hoppers.cfg); <paramref name="nuclear"/> — nuclear fuel (KerbinNuclearBan's list).</summary>
        public static TankClass Of(string resource, double densityT, bool hopper, bool nuclear)
        {
            if (resource == ElectricCharge) return TankClass.Electric;
            if (resource == Shielding || resource == Ablator) return TankClass.ShieldAblator;
            if (string.IsNullOrEmpty(resource) || resource.Contains("_") || !(densityT > 0)
                || resource == "Atmosphere" || resource == "WasteAtmosphere" || resource == "MoistAtmosphere")
                return TankClass.Service;
            if (nuclear) return TankClass.Nuclear;
            if (resource == SolidFuel || resource == Nitrogen) return TankClass.Refuel;
            return hopper ? TankClass.Hopper : TankClass.Other;
        }

        /// <summary>How a tank of the class is filled when the ship appears, before any refuelling.</summary>
        public static TankFill Fill(TankClass c) =>
            c == TankClass.Electric ? TankFill.Full
            : c == TankClass.ShieldAblator || c == TankClass.Service ? TankFill.AsFile
            : TankFill.Empty;

        /// <summary>The node's stream that refuels the resource (a hopper's own, SolidFuel's own, Nitrogen — LqdNitrogen by mass);
        /// null — the class is not refuelled.</summary>
        public static string RefuelStream(string resource, TankClass c) =>
            c == TankClass.Hopper ? resource
            : c == TankClass.Refuel ? (resource == Nitrogen ? LqdNitrogen : resource)
            : null;
    }
}
