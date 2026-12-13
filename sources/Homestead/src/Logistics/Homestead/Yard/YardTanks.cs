using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Yard.Core;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>What the roster needs to know of a ship's craft (its snapshot in the order): its tanks, seats, control, whether it is
    /// a container (РС22, РС14, РС30).</summary>
    public sealed class CraftFacts
    {
        /// <summary>PART nodes of the craft.</summary>
        public int Parts;
        /// <summary>Seats of its parts (the prefab's CrewCapacity; items have none).</summary>
        public int Seats;
        /// <summary>A probe core aboard (ModuleCommand with no crew needed) and any command module at all.</summary>
        public bool Probe, Command;
        /// <summary>The first part's inventory slots and whether it is cargo itself (ModuleCargoPart) — for a craft of one part.</summary>
        public int InventorySlots;
        public bool Cargo;
        /// <summary>Units each resource's tanks hold, its items' by their stacks (maxAmount).</summary>
        public readonly Dictionary<string, double> Capacity = new Dictionary<string, double>(StringComparer.Ordinal);

        public bool IsContainer => RosterRules.IsContainer(Parts, InventorySlots, Cargo, Seats, Command);
    }

    /// <summary>
    /// The classes of РС22 in the game (todo/shipyard-roster-tz.md, Y-8): which resources a hopper carries (the outputs of the
    /// hoppers' options, Economy/Hoppers.cfg), which are nuclear fuel (KerbinNuclearBan's RADIOACTIVE list, read from its config by
    /// name: no reference to that mod), the densities; and a craft's facts. The lists are read once.
    /// </summary>
    public static class YardTanks
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const int MaxDepth = 8;

        /// <summary>The resources of life support aboard (Kerbalism's food, water, oxygen): РС14 «нет жизнеобеспечения на борту».</summary>
        public static readonly HashSet<string> LifeSupport = new HashSet<string>(StringComparer.Ordinal) { "Food", "Water", "Oxygen" };

        static HashSet<string> _hopper, _nuclear;

        /// <summary>The resources a hopper carries (the outputs of every Homestead_HopperSwapOption of the game's parts).</summary>
        public static HashSet<string> Hopper
        {
            get
            {
                if (_hopper != null) return _hopper;
                var set = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    foreach (var ap in PartLoader.LoadedPartsList ?? new List<AvailablePart>())
                        foreach (var m in ap?.partConfig?.GetNodes("MODULE") ?? new ConfigNode[0])
                            if (m.GetValue("name") == "Homestead_HopperSwapOption")
                                foreach (var o in m.GetNodes("OUTPUT_RESOURCE"))
                                {
                                    string r = o.GetValue("ResourceName");
                                    if (!string.IsNullOrEmpty(r)) set.Add(r);
                                }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] yard: the hoppers' resources not read — the roster refuels nothing a hopper carries: {e}");
                }
                if (set.Count == 0)
                    Debug.LogError("[Homestead] yard: no hopper option found among the parts (Economy/Hoppers.cfg) — the roster refuels only SolidFuel and Nitrogen");
                else
                    Debug.Log($"[Homestead] yard: a hopper carries {set.Count} resources: {string.Join(", ", set.OrderBy(x => x, StringComparer.Ordinal))}");
                return _hopper = set;
            }
        }

        /// <summary>Nuclear fuel (KERBIN_NUCLEAR_BAN / RADIOACTIVE of KerbinNuclearBan's Settings.cfg); empty without that mod.</summary>
        public static HashSet<string> Nuclear
        {
            get
            {
                if (_nuclear != null) return _nuclear;
                var set = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    foreach (var n in GameDatabase.Instance?.GetConfigNodes("KERBIN_NUCLEAR_BAN") ?? new ConfigNode[0])
                        foreach (var r in n.GetNodes("RADIOACTIVE"))
                            foreach (var v in r.GetValues("resource"))
                                if (!string.IsNullOrEmpty(v)) set.Add(v.Trim());
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] yard: KerbinNuclearBan's list not read — no warning «реактор пуст» in the roster: {e}");
                }
                if (set.Count == 0)
                    Debug.LogWarning("[Homestead] yard: no RADIOACTIVE resources of KERBIN_NUCLEAR_BAN (KerbinNuclearBan not installed or its " +
                                     "Settings.cfg changed) — the roster gives no warning «реактор пуст»");
                return _nuclear = set;
            }
        }

        /// <summary>T a unit of the resource (its definition in the game); 0 — no such resource.</summary>
        public static double Density(string resource)
        {
            var def = string.IsNullOrEmpty(resource) ? null : PartResourceLibrary.Instance?.GetDefinition(resource);
            return def != null ? def.density : 0;
        }

        /// <summary>The class of РС22 of a resource in this game.</summary>
        public static TankClass ClassOf(string resource) =>
            ResourceClass.Of(resource, Density(resource), Hopper.Contains(resource ?? ""), Nuclear.Contains(resource ?? ""));

        /// <summary>The craft's facts: its PART nodes, the prefabs' seats and modules, the tanks of its parts and items.</summary>
        public static CraftFacts Of(ConfigNode craft)
        {
            var f = new CraftFacts();
            foreach (var pn in craft?.GetNodes("PART") ?? new ConfigNode[0])
            {
                f.Parts++;
                var info = Info(pn);
                var prefab = info?.partPrefab;
                if (prefab != null)
                {
                    f.Seats += Math.Max(0, prefab.CrewCapacity);
                    foreach (var c in prefab.Modules.GetModules<ModuleCommand>())
                    {
                        f.Command = true;
                        if (c.minimumCrew <= 0) f.Probe = true;
                    }
                    if (f.Parts == 1)
                    {
                        f.InventorySlots = prefab.Modules.GetModule<ModuleInventoryPart>()?.InventorySlots ?? 0;
                        f.Cargo = prefab.Modules.GetModule<ModuleCargoPart>() != null;
                    }
                }
                AddTanks(f.Capacity, pn, 1, 0);
            }
            return f;
        }

        /// <summary>The refuelled tanks of the craft (classes а and д of РС22): a tank for each such resource with its capacity and
        /// stream.</summary>
        public static Dictionary<string, YardTank> Refuelled(CraftFacts f)
        {
            var d = new Dictionary<string, YardTank>(StringComparer.Ordinal);
            foreach (var kv in f.Capacity.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (!(kv.Value > RosterRules.Eps)) continue;
                var c = ClassOf(kv.Key);
                string stream = ResourceClass.RefuelStream(kv.Key, c);
                if (stream == null) continue;
                d[kv.Key] = new YardTank { Resource = kv.Key, Stream = stream, Capacity = kv.Value, DensityT = Density(kv.Key) };
            }
            return d;
        }

        /// <summary>Units of nuclear fuel the craft's tanks hold (РС22 г: they stay empty).</summary>
        public static double NuclearCapacity(CraftFacts f) => f.Capacity.Where(kv => Nuclear.Contains(kv.Key)).Sum(kv => kv.Value);

        /// <summary>The part of a PART node — a craft's («part = name_id») or a snapshot's («name»); the game's new part for an old
        /// name.</summary>
        internal static AvailablePart Info(ConfigNode pn)
        {
            string name = PartName(pn);
            return string.IsNullOrEmpty(name) ? null : PartLoader.getPartInfoByName(name);
        }

        /// <summary>The part's name of a PART node: a snapshot's «name», or a craft's «part = name_id» without its id.</summary>
        internal static string PartName(ConfigNode pn)
        {
            string name = pn.GetValue("name");
            if (string.IsNullOrEmpty(name))
            {
                name = pn.GetValue("part") ?? "";
                int bar = name.LastIndexOf('_');
                if (bar > 0) name = name.Substring(0, bar);
            }
            return name;
        }

        static void AddTanks(Dictionary<string, double> cap, ConfigNode pn, int quantity, int depth)
        {
            foreach (var rn in pn.GetNodes("RESOURCE"))
            {
                string name = rn.GetValue("name");
                if (string.IsNullOrEmpty(name) || !double.TryParse(rn.GetValue("maxAmount"), NumberStyles.Float, Inv, out double max) ||
                    !(max > 0) || double.IsInfinity(max))
                    continue;
                cap.TryGetValue(name, out double was);
                cap[name] = was + max * quantity;
            }
            if (depth >= MaxDepth) return;
            foreach (var m in pn.GetNodes("MODULE"))
            {
                if (m.GetValue("name") != "ModuleInventoryPart") continue;
                foreach (var sp in m.GetNode("STOREDPARTS")?.GetNodes("STOREDPART") ?? new ConfigNode[0])
                {
                    var ipn = sp.GetNode("PART");
                    if (ipn == null) continue;
                    int q = 1;
                    sp.TryGetValue("quantity", ref q);
                    AddTanks(cap, ipn, (int)Math.Min((long)quantity * Math.Max(1, q), 100000), depth + 1);
                }
            }
        }

        /// <summary>
        /// РС22 on a part's snapshot and its items, nested (a container falling on the warehouse, РС31; the ship appearing, Y-9):
        /// ElectricCharge full, Shielding, Ablator and the service resources as in the file, everything else empty — but a
        /// resource of <paramref name="filled"/> (the ship's refuelling: the share of all its tanks filled, 0…1) fills each tank
        /// to that share of its own capacity, so what was filled spreads over the tanks by their capacity (Y-9 step 5). A holder's
        /// «modCost», «modMass» and «mass» carry its items with their resources (ModuleInventoryPart counts them so): they lose
        /// what its items lost, at every depth. <paramref name="cost"/>, <paramref name="mass"/> — what the part and its items lost
        /// (funds, t; negative — gained: a battery filled).
        /// </summary>
        public static void Empty(ConfigNode pn, out double cost, out double mass, int depth = 0, IDictionary<string, double> filled = null)
        {
            cost = 0;
            mass = 0;
            foreach (var rn in pn.GetNodes("RESOURCE"))
            {
                string name = rn.GetValue("name");
                if (string.IsNullOrEmpty(name)) continue;
                double was = Num(rn, "amount", 0), now;
                switch (ResourceClass.Fill(ClassOf(name)))
                {
                    case TankFill.Full: now = Num(rn, "maxAmount", was); break;
                    case TankFill.Empty:
                        now = filled != null && filled.TryGetValue(name, out double share) && share > 0
                            ? Num(rn, "maxAmount", 0) * Math.Min(1, share)
                            : 0;
                        break;
                    default: continue;
                }
                rn.SetValue("amount", now.ToString("R", Inv), true);
                var def = PartResourceLibrary.Instance?.GetDefinition(name);
                if (def == null) continue;
                cost += (was - now) * def.unitCost;
                mass += (was - now) * def.density;
            }
            if (depth >= MaxDepth) return;
            double itemsCost = 0, itemsMass = 0;
            foreach (var m in pn.GetNodes("MODULE"))
                if (m.GetValue("name") == "ModuleInventoryPart")
                    foreach (var sp in m.GetNode("STOREDPARTS")?.GetNodes("STOREDPART") ?? new ConfigNode[0])
                    {
                        var ipn = sp.GetNode("PART");
                        if (ipn == null) continue;
                        int q = 1;
                        sp.TryGetValue("quantity", ref q);
                        Empty(ipn, out double c, out double t, depth + 1, filled);
                        itemsCost += c * Math.Max(1, q);
                        itemsMass += t * Math.Max(1, q);
                    }
            if (itemsCost != 0 || itemsMass != 0)
            {
                Shift(pn, "modCost", -itemsCost);
                Shift(pn, "modMass", -itemsMass);
                Shift(pn, "mass", -itemsMass);
            }
            cost += itemsCost;
            mass += itemsMass;
        }

        static void Shift(ConfigNode n, string key, double by)
        {
            if (n.HasValue(key)) n.SetValue(key, (Num(n, key, 0) + by).ToString("R", Inv));
        }

        static double Num(ConfigNode n, string key, double fallback) =>
            double.TryParse(n?.GetValue(key), NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : fallback;
    }
}
