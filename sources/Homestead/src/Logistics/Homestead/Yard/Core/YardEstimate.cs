using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Ships.Core;

namespace Homestead.Yard.Core
{
    /// <summary>One copy of a ship's craft as the yard prices it (a part of its PART nodes or an item stored in one, nested).</summary>
    public sealed class YardCopy
    {
        public string Name;
        /// <summary>The experience counter of the copy (ФН34: the part's name, a colony module's recipe too).</summary>
        public string Key;
        /// <summary>A stack of items counts its quantity; a part — 1.</summary>
        public int Quantity = 1;
        /// <summary>0 — a part of the craft; 1 and more — an item stored in a container, nested.</summary>
        public int Depth;
        /// <summary>Its own dry mass, t — its items left out (they are copies of their own).</summary>
        public double OwnMassT;
        /// <summary>D-7: a module of a colony's RecipeKey (its chosen recipe, or its converter's own); null — not such a module.</summary>
        public string RecipeKey;
        /// <summary>Its own dry price, funds (Ф-16 «база работы»: the part's cost and its modules', without its tanks and its
        /// items and without the markup of experience; may be below zero — a tank variant whose resources cost more).</summary>
        public double OwnDry;
        /// <summary>ФН40: its work share (LaborShare.cfg; a part outside the tables — default_labor_share, 0,99).</summary>
        public double LaborShare;
        /// <summary>ФН32: the multiplier of work at its counter now (1 while the finance module is off).</summary>
        public double Mult = 1;
        /// <summary>РС22 б: Shielding and Ablator of the copy, its amount in the file × unitCost, funds (paid with the ship).</summary>
        public double ShieldAblatorFunds;
    }

    /// <summary>What the yard refuses a craft for, before any number (РС4, РС3, РС36).</summary>
    public enum YardRefusal
    {
        None,
        /// <summary>No table of materials or no finance model (Model.cfg): the yard takes no orders (Y-13).</summary>
        NoTables,
        /// <summary>A part of the file the game has not (AllPartsFound).</summary>
        MissingParts,
        /// <summary>РС4: a part hidden in the game (TechHidden) — a removed part, a stub, an old version.</summary>
        HiddenParts,
        /// <summary>РС4: a part not open in the tech tree of the career.</summary>
        LockedParts,
        /// <summary>РС4: launch clamps — no use in orbit.</summary>
        LaunchClamps,
        /// <summary>The craft file is not a craft (no PART node, not read).</summary>
        LoadFailed,
        /// <summary>The parts of the file are not one tree (CraftTree: no root, pieces not attached, a ring) — such a ship could
        /// never appear (РС28).</summary>
        BrokenTree,
        /// <summary>A part's price in the file holds the markup of experience of the VAB, and the file does not say how much (saved
        /// before Homestead 0.8.102): open it in the VAB and save it again.</summary>
        OldCraft,
        /// <summary>No yard's module at the node (its limit 0, РС37).</summary>
        NoModule,
        /// <summary>РС36: the dry mass above the node's limit.</summary>
        OverLimit,
    }

    /// <summary>The numbers of a ship placed on the yard, before the money is taken (Y-5; РС5, РС12, РС36, РС51; ФН36, ФН40).</summary>
    public sealed class YardEstimate
    {
        public YardRefusal Refusal;
        /// <summary>The copies counted (set by the game's side, YardCraft.Estimate; empty with a refusal before the numbers): D-7
        /// reads their departments.</summary>
        public List<YardCopy> CopyList = new List<YardCopy>();
        /// <summary>The parts behind a refusal by parts (missing, hidden, locked, clamps), by name.</summary>
        public readonly List<string> Names = new List<string>();
        /// <summary>The dry mass with the items in its containers, t (as the VAB counts it: the prefab's mass + the file's «modMass»;
        /// РС36, ФН16).</summary>
        public double DryMassT;
        /// <summary>The craft's PART nodes (items in containers are not parts: КЛ13).</summary>
        public int Parts;
        /// <summary>The build work, t (КЛВ2: ShipRules.BuildWork — the dry mass + work a part, the VAB's function).</summary>
        public double WorkT;
        /// <summary>The materials: the table's shares of each copy's own dry mass (РС5, РС12, РС51).</summary>
        public ShipMaterials Materials;
        /// <summary>The work in funds, at multiplier 1: Σ work share × own dry price (ФН40) — the dry price without the materials.</summary>
        public double WorkFunds;
        /// <summary>What the order costs: Σ work × multiplier of experience (ФН33: each part at its counter now) + Shielding and
        /// Ablator (РС22 б). The materials are not paid in money (ФН36): they come from the node's streams.</summary>
        public double Price;
        public double ShieldAblatorFunds;
        /// <summary>The node's limit, t (РС36), and, over it, what is missing and how many more modules make it fit.</summary>
        public double LimitT, ShortT;
        public int ModulesMore;
        public int Copies;
    }

    /// <summary>
    /// The yard's numbers of a craft (Y-5, portion 7-6в-2а): its copies priced as the VAB prices them (Ф-16) without the materials,
    /// the materials by the table, the build work, the node's limit. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class YardOrderRules
    {
        /// <summary>
        /// The numbers of the ship whose copies are <paramref name="copies"/>, dry mass <paramref name="dryMassT"/> (with its
        /// items) and <paramref name="parts"/> PART nodes, at a node of limit <paramref name="limitT"/> (modules × <paramref
        /// name="perModuleT"/>). Refusal OverLimit or NoModule when it does not fit; the numbers are filled anyway (the window
        /// shows what the ship would take).
        /// </summary>
        public static YardEstimate Estimate(YardPartTable table, ShipRules rules, IEnumerable<YardCopy> copies, double dryMassT, int parts,
                                            double limitT, double perModuleT)
        {
            if (table == null) throw new ArgumentNullException(nameof(table));
            if (rules == null) throw new ArgumentNullException(nameof(rules));
            var list = (copies ?? Enumerable.Empty<YardCopy>()).Where(c => c != null).ToList();
            var e = new YardEstimate
            {
                DryMassT = Math.Max(0, dryMassT), Parts = Math.Max(0, parts), LimitT = Math.Max(0, limitT),
                Copies = list.Sum(c => Math.Max(1, c.Quantity)),
            };
            e.WorkT = rules.BuildWork(e.DryMassT, e.Parts);
            e.Materials = YardMaterials.Sum(table, list.SelectMany(c =>
                Enumerable.Repeat(new YardPiece(c.Name, c.OwnMassT), Math.Max(1, c.Quantity))));
            foreach (var c in list)
            {
                int q = Math.Max(1, c.Quantity);
                double work = Finance.Core.Experience.Work(c.LaborShare, c.OwnDry);
                e.WorkFunds += q * work;
                e.Price += q * work * Math.Max(0, c.Mult);
                e.ShieldAblatorFunds += q * Math.Max(0, c.ShieldAblatorFunds);
            }
            e.Price += e.ShieldAblatorFunds;
            if (!(e.LimitT > 0))
                e.Refusal = YardRefusal.NoModule;
            else if (!YardRules.Fits(e.DryMassT, e.LimitT, perModuleT, out e.ShortT, out e.ModulesMore))
                e.Refusal = YardRefusal.OverLimit;
            return e;
        }
    }
}
