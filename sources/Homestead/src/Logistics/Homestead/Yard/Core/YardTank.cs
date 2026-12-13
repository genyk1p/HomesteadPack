using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Yard.Core
{
    /// <summary>
    /// A resource of a ship in the roster that the node refuels (rules_roster.txt РС22 а, д; РС23; todo/shipyard-roster-tz.md, Y-8):
    /// all the ship's tanks of it together, its items' too. <see cref="Stock"/> counts in units of the tank's resource — Need is what
    /// the refuelling fills up to, Got what is in the tanks now, Flow the reserve of the node's stream <see cref="Stream"/> (steps a
    /// day), PerStep the units one step of that stream gives (Nitrogen from LqdNitrogen by mass: a kg of liquid is a kg of gas).
    /// Nothing filled leaves the tanks: the roster is a record (РС13). Pure: compiled into Homestead.Tests too.
    /// </summary>
    public sealed class YardTank
    {
        /// <summary>The resource in the tanks.</summary>
        public string Resource;
        /// <summary>The node's stream it is filled from (ResourceClass.RefuelStream).</summary>
        public string Stream;
        /// <summary>The units all its tanks hold (the craft's maxAmount, its items' by their stacks).</summary>
        public double Capacity;
        /// <summary>T a unit of the tank's resource (the game's definition); 0 — unknown.</summary>
        public double DensityT;

        /// <summary>Need — filled up to, Got — filled now (units); Flow — steps a day of <see cref="Stream"/>; PerStep — units a step.</summary>
        public readonly YardStock Stock = new YardStock();

        public double Filled => Stock.Got;

        /// <summary>A refuelling goes on: a reserve held and the target not reached.</summary>
        public bool Refuelling => Stock.Flow > 0 && !Stock.In;

        /// <summary>What is still empty, units.</summary>
        public double Room => Math.Max(0, Capacity - Stock.Got);
    }

    /// <summary>Why a ship in the roster may not be what the player wants (РС14): the window's warnings.</summary>
    public enum RosterWarning
    {
        /// <summary>Tanks of the refuelled classes with nothing in them (РС22 а, д: «без заправки корабль появляется с пустыми баками»).</summary>
        EmptyTanks,
        /// <summary>Seats aboard, and no food, water or oxygen filled.</summary>
        NoLifeSupport,
        /// <summary>Kerbals listed, and a tank of food, water or oxygen of the ship is empty: launched from the yard they get no
        /// rescue supplies of Kerbalism — without oxygen they die in minutes (seen in the game, 7-6д), without water or food in days.</summary>
        CrewShort,
        /// <summary>Nuclear fuel tanks: they stay empty, uranium is not refuelled (РС22 г).</summary>
        ReactorEmpty,
        /// <summary>No kerbal listed and no probe core: the ship cannot be controlled.</summary>
        Uncontrolled,
    }

    /// <summary>
    /// The roster's rules without the game (РС14, РС22, РС23, РС30): the refuelling's target and step, the window's warnings, what a
    /// container is. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class RosterRules
    {
        /// <summary>Units below this count as nothing (sums of many small steps).</summary>
        public const double Eps = 1e-9;

        /// <summary>
        /// РС23: the level the tanks are filled up to when the player asks <paramref name="pour"/> units more — never above
        /// <paramref name="capacity"/>, never below what is in them (a pour of 0 or less — as they are).
        /// </summary>
        public static double Target(double filled, double capacity, double pour)
        {
            filled = Math.Max(0, filled);
            if (!(pour > 0) || double.IsNaN(pour)) return filled;
            return Math.Max(filled, Math.Min(Math.Max(0, capacity), filled + pour));
        }

        /// <summary>
        /// Units of the tank's resource one step of the stream gives: the stream's own units a step when the tank holds the stream's
        /// resource (<paramref name="sameResource"/>), else by mass — the step's kg over the tank's resource's t a unit (Nitrogen
        /// from LqdNitrogen, РС22 д: 1 kg of liquid = 1 kg of gas). 0 — unknown (no step or no density).
        /// </summary>
        public static double UnitsPerStep(bool sameResource, double stepOfUnit, double stepKg, double tankDensityT)
        {
            if (sameResource && stepOfUnit > 0 && !double.IsInfinity(stepOfUnit)) return stepOfUnit;
            if (!(stepKg > 0) || !(tankDensityT > 0) || double.IsInfinity(stepKg)) return 0;
            return stepKg / 1000 / tankDensityT;
        }

        /// <summary>
        /// РС30: a container — a ship of exactly one part that has inventory slots, is cargo itself, has no seats and no control.
        /// Two parts, or a part with a command module (a rover's base) — an ordinary ship.
        /// </summary>
        public static bool IsContainer(int parts, int inventorySlots, bool cargo, int seats, bool command) =>
            parts == 1 && inventorySlots > 0 && cargo && seats <= 0 && !command;

        /// <summary>The refuelled resources with nothing in their tanks, in the order given. Waste (a name starting «Waste»: a hopper
        /// carries WasteWater too) is no warning — its tanks are meant to be empty.</summary>
        public static List<string> EmptyTanks(IEnumerable<YardTank> tanks) =>
            (tanks ?? Enumerable.Empty<YardTank>())
            .Where(t => t != null && t.Capacity > Eps && t.Filled <= Eps && !(t.Resource ?? "").StartsWith("Waste", System.StringComparison.Ordinal))
            .Select(t => t.Resource).ToList();

        /// <summary>The ship's tanks of life support (<paramref name="lifeSupport"/>) with nothing in them, by name.</summary>
        public static List<string> EmptyLifeSupport(IEnumerable<YardTank> tanks, ICollection<string> lifeSupport) =>
            (tanks ?? Enumerable.Empty<YardTank>()).Where(t => t != null && lifeSupport != null && lifeSupport.Contains(t.Resource)
                                                             && t.Capacity > Eps && !(t.Filled > Eps))
            .Select(t => t.Resource).ToList();

        /// <summary>
        /// The window's warnings of a ship in the roster: <paramref name="seats"/> — its seats, <paramref name="listed"/> — kerbals in
        /// its crew list, <paramref name="probe"/> — it has a probe core, <paramref name="nuclearCapacity"/> — units of nuclear fuel
        /// its tanks hold, <paramref name="lifeSupport"/> — the resources of life support (food, water, oxygen).
        /// </summary>
        public static List<RosterWarning> Warnings(IEnumerable<YardTank> tanks, int seats, int listed, bool probe, double nuclearCapacity,
                                                    ICollection<string> lifeSupport)
        {
            var list = (tanks ?? Enumerable.Empty<YardTank>()).Where(t => t != null).ToList();
            var w = new List<RosterWarning>();
            if (EmptyTanks(list).Count > 0) w.Add(RosterWarning.EmptyTanks);
            if (seats > 0 && !list.Any(t => lifeSupport != null && lifeSupport.Contains(t.Resource) && t.Filled > Eps))
                w.Add(RosterWarning.NoLifeSupport);
            if (listed > 0 && EmptyLifeSupport(list, lifeSupport).Count > 0) w.Add(RosterWarning.CrewShort);
            if (nuclearCapacity > Eps) w.Add(RosterWarning.ReactorEmpty);
            if (listed <= 0 && !probe) w.Add(RosterWarning.Uncontrolled);
            return w;
        }
    }
}
