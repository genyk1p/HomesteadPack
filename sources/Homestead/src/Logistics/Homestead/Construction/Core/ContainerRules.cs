using System;
using System.Collections.Generic;

// The items of a container on a warehouse (ECONOMY_draft.txt 24.4, Р29 б, Р34; 24.10 Н10; stage 7, portion 7-1б-3): no KSP or
// Unity types, compiled into Homestead.Tests too. The game's side — Construction/ContainerPlaces.cs (the container's snapshot:
// its slots, limits and items).
namespace Homestead.Construction.Core
{
    public enum RoomVerdict
    {
        Ok,
        /// <summary>Every slot of the container is taken.</summary>
        NoSlot,
        /// <summary>The item's packed volume is over what is left of the container's.</summary>
        Volume,
        /// <summary>The item's mass is over what is left of the container's mass limit.</summary>
        Mass,
    }

    /// <summary>
    /// Whether a container takes one more item (Н10 «вложить вещь»), counted the stock inventory's way: a free slot of its
    /// InventorySlots, the packed volume of its items (by their prefabs) within packedVolumeLimit, their mass (prefab with full
    /// resources) within massLimit. A frame's own limit (FrameRules.Takes, D-9) is asked besides.
    /// </summary>
    public static class ContainerRules
    {
        /// <summary>Litres and tonnes the sums may exceed a limit by: the game's sums are floats.</summary>
        public const double ToleranceL = 1e-3, ToleranceT = 1e-4;

        /// <summary>The first slot index of 0…<paramref name="slots"/>-1 that no item takes; -1 — none.</summary>
        public static int FreeSlot(int slots, IEnumerable<int> taken)
        {
            var used = new HashSet<int>(taken ?? new int[0]);
            for (int i = 0; i < slots; i++)
                if (!used.Contains(i)) return i;
            return -1;
        }

        /// <summary>
        /// Whether an item of <paramref name="itemL"/> litres and <paramref name="itemT"/> tonnes (its whole stack) fits a container
        /// with a free slot <paramref name="freeSlot"/> (-1 — none) holding <paramref name="usedL"/> and <paramref name="usedT"/>
        /// already. A limit not above 0 — the container has none.
        /// </summary>
        public static RoomVerdict Room(int freeSlot, double limitL, double usedL, double itemL, double limitT, double usedT, double itemT)
        {
            if (freeSlot < 0) return RoomVerdict.NoSlot;
            if (limitL > 0 && usedL + Math.Max(0, itemL) > limitL + ToleranceL) return RoomVerdict.Volume;
            if (limitT > 0 && usedT + Math.Max(0, itemT) > limitT + ToleranceT) return RoomVerdict.Mass;
            return RoomVerdict.Ok;
        }
    }
}
