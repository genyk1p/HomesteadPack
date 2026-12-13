using System;
using System.Collections.Generic;

// The module cargo frame's limit (todo/departments-tz.md, D-9; ECONOMY_draft.txt 24, Р36 в): no KSP or Unity types, compiled into
// Homestead.Tests too. The game's side — Construction/FrameCargo.cs reads a craft, a vessel's parts or a stored item into this.
namespace Homestead.Construction.Core
{
    /// <summary>
    /// One thing a vessel carries or an inventory holds, as the frames count it (D-9): its own mass and, for a container, what
    /// it holds. <see cref="OwnT"/>: a module of a colony — the mass of its recipe (А2); a frame — its tare; any other item —
    /// the mass of its snapshot with its resources (the stock snapshot's mass already holds what a container of the game
    /// stores, as ModuleInventoryPart.GetModuleMass). Only a frame adds its items to its weight; the items of another container
    /// are walked only to find the frames among them.
    /// </summary>
    public sealed class FrameItem
    {
        /// <summary>What the player sees (the part's title), for the refusal.</summary>
        public string Name;
        /// <summary>Tonnes, see the class.</summary>
        public double OwnT;
        /// <summary>A stack of the same item in one slot (StoredPart.quantity).</summary>
        public int Quantity = 1;
        public bool IsFrame;
        /// <summary>A frame's limit, t: the step chosen in the VAB (Homestead_ModuleFrame.limitT).</summary>
        public double LimitT;
        public readonly List<FrameItem> Items = new List<FrameItem>();
    }

    /// <summary>A frame that holds more than its limit.</summary>
    public sealed class FrameOverload
    {
        public string Name;
        public double LoadT;
        public double LimitT;
        /// <summary>0 — a part of the vessel; 1 — an item in a part's inventory; and so on.</summary>
        public int Depth;
    }

    public static class FrameRules
    {
        /// <summary>Tonnes the sums may exceed a limit by: the masses come as floats from the game (16 t of four 4 t modules is
        /// 16.0000004).</summary>
        public const double Tolerance = 1e-4;

        /// <summary>What a frame holds, t: the weights of its items, each times its stack.</summary>
        public static double LoadT(FrameItem frame)
        {
            double t = 0;
            if (frame == null) return 0;
            foreach (var i in frame.Items)
                if (i != null) t += WeightT(i) * Math.Max(1, i.Quantity);
            return t;
        }

        /// <summary>One item's weight in the frame that holds it: a frame — its tare and its load; anything else — its own mass.</summary>
        public static double WeightT(FrameItem item) =>
            item == null ? 0 : item.IsFrame ? item.OwnT + LoadT(item) : item.OwnT;

        public static bool Fits(FrameItem frame) => frame == null || !frame.IsFrame || LoadT(frame) <= frame.LimitT + Tolerance;

        /// <summary>Every overloaded frame among <paramref name="roots"/> and inside them at any depth (D-9: each frame of the
        /// composition, recursively). Empty — the cargo may go.</summary>
        public static List<FrameOverload> Overloads(IEnumerable<FrameItem> roots)
        {
            var out_ = new List<FrameOverload>();
            if (roots == null) return out_;
            foreach (var r in roots) Walk(r, 0, out_);
            return out_;
        }

        static void Walk(FrameItem item, int depth, List<FrameOverload> out_)
        {
            if (item == null) return;
            if (item.IsFrame && !Fits(item))
                out_.Add(new FrameOverload { Name = item.Name, LoadT = LoadT(item), LimitT = item.LimitT, Depth = depth });
            foreach (var i in item.Items) Walk(i, depth + 1, out_);
        }

        /// <summary>Would <paramref name="item"/> fit into <paramref name="frame"/> as it is now: the door of a thing going into
        /// a frame (the warehouse's loading, «Упаковать», «вложить вещь» — 7.1) asks this before the thing moves.</summary>
        public static bool Takes(FrameItem frame, FrameItem item) =>
            frame == null || !frame.IsFrame || LoadT(frame) + WeightT(item) * Math.Max(1, item?.Quantity ?? 1) <= frame.LimitT + Tolerance;
    }
}
