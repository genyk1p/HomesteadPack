using System.Collections.Generic;
using System.Linq;
using KSP.Localization;

namespace KerbinNuclearBan
{
    /// <summary>Forbidden resources found on a craft.</summary>
    public class Cargo
    {
        public struct Entry
        {
            public string Part;
            public string Resource;
            public double Amount;
            public CargoKind Kind;
            /// <summary>Sealed fuel of a part (Settings.SealedField), not a resource: blocks a launch only with sealedBlocksLaunch.</summary>
            public bool Sealed;
        }

        public readonly List<Entry> Entries = new List<Entry>();

        public CargoKind Worst { get; private set; }

        public bool Any => Worst != CargoKind.None;

        /// <summary>The cargo keeps the vessel from launching (an entry of a kind forbidden at launch, sealed fuel only with
        /// sealedBlocksLaunch).</summary>
        public bool BlocksLaunch => Entries.Exists(Blocks);

        static bool Blocks(Entry e) => Settings.BlocksLaunch(e.Kind) && (!e.Sealed || Settings.SealedBlocksLaunch);

        /// <summary>Only the entries a landing on the home body is punished for (a landing penalty above 0 in Settings.cfg; sealed
        /// fuel too — it counts as its resource for the penalties).</summary>
        public Cargo Landing()
        {
            var c = new Cargo();
            foreach (Entry e in Entries)
                if (Settings.LandingPenalty(e.Kind) > 0)
                    c.Add(e);
            return c;
        }

        /// <summary>Only the entries that block a launch.</summary>
        public Cargo Blocking()
        {
            var c = new Cargo();
            foreach (Entry e in Entries)
                if (Blocks(e))
                    c.Add(e);
            return c;
        }

        private void Add(Entry e)
        {
            Entries.Add(e);
            if (e.Kind > Worst)
                Worst = e.Kind;
        }

        private void Add(string partTitle, string resource, double amount, bool sealedFuel = false)
        {
            if (resource == null || amount < Settings.MinAmount || !Settings.Resources.TryGetValue(resource, out CargoKind kind))
                return;
            Entries.Add(new Entry { Part = partTitle, Resource = resource, Amount = amount, Kind = kind, Sealed = sealedFuel });
            if (kind > Worst)
                Worst = kind;
        }

        /// <summary>Sealed fuel «Resource,amount» (Settings.SealedField of a module; empty — none). A value that does not read is
        /// logged once and counted as nothing — the same as a mod without the field.</summary>
        private void AddSealed(string partTitle, string value, double times)
        {
            if (string.IsNullOrEmpty(value))
                return;
            string[] p = value.Split(',');
            if (p.Length != 2 || !double.TryParse(p[1].Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double amount))
            {
                if (BadSealed.Add(value))
                    Log.Warning($"{partTitle}: {Settings.SealedField} = «{value}» is not «Resource,amount» — not counted");
                return;
            }
            Add(partTitle, p[0].Trim(), amount * times, true);
        }

        private static readonly HashSet<string> BadSealed = new HashSet<string>();

        /// <summary>Module types that have the sealed fuel field (KSPFields are per class): the name lookup walks every field of a
        /// module, and KSPIE modules have hundreds — a scan runs every half second on every loaded vessel.</summary>
        private static readonly Dictionary<System.Type, bool> SealedTypes = new Dictionary<System.Type, bool>();

        private static bool HasSealedField(PartModule m)
        {
            System.Type t = m.GetType();
            if (!SealedTypes.TryGetValue(t, out bool has))
            {
                has = m.Fields?[Settings.SealedField] != null;
                SealedTypes[t] = has;
            }
            return has;
        }

        // What is aboard = the parts' own resources + every item in an inventory, at any depth + the crew's personal
        // inventories. Items (KSP 1.12 ModuleInventoryPart) are part snapshots: a uranium tank or an antimatter trap
        // stowed in a cargo container is not a part of the vessel and has no PartResource, so reading only part.Resources
        // let it leave Kerbin. An item can itself be a container with items (its snapshot keeps the STOREDPARTS node).
        // A stack of N identical items holds N times the resources of the one snapshot it keeps (as GetModuleMass counts).
        // Entry.Part of an item is its place: "Container / Item", "Jebediah Kerman / Item".

        private const string InventoryModule = "ModuleInventoryPart";
        private const string Inside = " / ";

        /// <summary>Nested inventories deeper than this are not read (a guard against a broken save, not a game limit).</summary>
        private const int MaxDepth = 16;

        /// <summary>Parts as they are now, loaded in flight or in the editor.</summary>
        public static Cargo Of(IEnumerable<Part> parts)
        {
            var cargo = new Cargo();
            foreach (Part part in parts)
                cargo.AddPart(part);
            return cargo;
        }

        public static Cargo Of(Part part) => Of(new[] { part });

        /// <summary>
        /// Editor: the craft plus the personal inventories of the crew assigned to it (the parts of a craft in the editor
        /// carry no crew; the crew tab keeps them).
        /// </summary>
        public static Cargo Of(IEnumerable<Part> parts, IEnumerable<ProtoCrewMember> crew)
        {
            Cargo cargo = Of(parts);
            if (crew != null)
                foreach (ProtoCrewMember c in crew)
                    cargo.AddCrew(c);
            return cargo;
        }

        /// <summary>A saved vessel (unloaded): its part snapshots, their items and crew.</summary>
        public static Cargo Of(ProtoVessel pv)
        {
            var cargo = new Cargo();
            if (pv?.protoPartSnapshots == null)
                return cargo;
            foreach (ProtoPartSnapshot p in pv.protoPartSnapshots)
            {
                if (p == null)
                    continue;
                cargo.AddSnapshot(p, p.partInfo?.title ?? p.partName, 1.0, 0);
                if (p.protoModuleCrew != null && !HasModule(p, "KerbalEVA"))
                    foreach (ProtoCrewMember c in p.protoModuleCrew)
                        cargo.AddCrew(c);
            }
            return cargo;
        }

        /// <summary>A part's snapshot alone — a PART node as an inventory slot keeps it («name = …»; a place of Homestead's
        /// warehouse): its resources, sealed fuel and items at any depth, as an item of an unloaded vessel; a stack of
        /// <paramref name="quantity"/> copies the snapshot keeps holds that many times as much.</summary>
        public static Cargo Of(ConfigNode part, int quantity = 1)
        {
            var cargo = new Cargo();
            if (part != null)
                cargo.AddPartNode(part, TitleOf(part.GetValue("name")), System.Math.Max(1, quantity), 0);
            return cargo;
        }

        /// <summary>
        /// A saved craft (the root node of a .craft file, or a list's copy of one) and the personal inventories of a crew going
        /// with it (may be null): every PART node's resources, sealed fuel and items, as for an unloaded vessel. A craft's PART
        /// node names its part in «part = name_id» (ShipConstruct.SaveShip); an item's PART node in «name».
        /// </summary>
        public static Cargo OfCraft(ConfigNode craft, IEnumerable<ProtoCrewMember> crew)
        {
            var cargo = new Cargo();
            if (craft != null)
                foreach (ConfigNode part in craft.GetNodes("PART"))
                {
                    string name = part.GetValue("part");
                    int cut = name?.IndexOf('_') ?? -1;
                    cargo.AddPartNode(part, TitleOf(cut > 0 ? name.Substring(0, cut) : name ?? part.GetValue("name")), 1.0, 0);
                }
            if (crew != null)
                foreach (ProtoCrewMember c in crew)
                    cargo.AddCrew(c);
            return cargo;
        }

        private void AddPart(Part part)
        {
            if (part == null)
                return;
            string title = part.partInfo?.title ?? part.name;
            for (int i = 0; i < part.Resources.Count; i++)
            {
                PartResource r = part.Resources[i];
                Add(title, r.resourceName, r.amount);
            }
            for (int i = 0; i < part.Modules.Count; i++)
            {
                PartModule m = part.Modules[i];
                if (m is ModuleInventoryPart inventory)
                    AddStored(inventory, title, 1.0, 0);
                if (m != null && HasSealedField(m))
                    AddSealed(title, m.Fields[Settings.SealedField]?.GetValue(m) as string, 1.0);
            }
            // A kerbal on EVA is a part whose own ModuleInventoryPart (read above) is the inventory; the copy in the
            // roster is written only at some moments (boarding, KerbalEVA.OnSave, OnInactive), so it is stale between
            // them, and reading both would count the same items twice.
            if (part.protoModuleCrew != null && !part.isKerbalEVA())
                foreach (ProtoCrewMember c in part.protoModuleCrew)
                    AddCrew(c);
        }

        /// <summary>Items of a live inventory module (a part in flight or in the editor).</summary>
        private void AddStored(ModuleInventoryPart inventory, string where, double times, int depth)
        {
            if (inventory.storedParts == null || depth > MaxDepth)
                return;
            foreach (StoredPart item in inventory.storedParts.Values)
            {
                if (item?.snapshot == null)
                    continue;
                ProtoPartSnapshot s = item.snapshot;
                AddSnapshot(s, where + Inside + (s.partInfo?.title ?? TitleOf(s.partName ?? item.partName)), times * System.Math.Max(1, item.quantity), depth + 1);
            }
        }

        /// <summary>A part snapshot (a part of a saved vessel, or an item): its resources and the items stowed in it.</summary>
        private void AddSnapshot(ProtoPartSnapshot s, string title, double times, int depth)
        {
            if (s.resources != null)
                foreach (ProtoPartResourceSnapshot r in s.resources)
                    if (r != null)
                        Add(title, r.resourceName, r.amount * times);
            if (s.modules != null)
                foreach (ProtoPartModuleSnapshot m in s.modules)
                {
                    if (m == null)
                        continue;
                    if (m.moduleName == InventoryModule)
                        AddInventoryNode(m.moduleValues, title, times, depth);
                    AddSealed(title, m.moduleValues?.GetValue(Settings.SealedField), times);
                }
        }

        /// <summary>
        /// A saved inventory: the ModuleInventoryPart node of a part snapshot, or a kerbal's INVENTORY node.
        /// KSP 1.12 layout STOREDPARTS { STOREDPART { quantity, PART { RESOURCE, MODULE } } } (StoredPart.Save). The older
        /// layouts (bare PART nodes in STOREDPARTS with quantities in STACKAMOUNTS, 1.11.x, the exact version of the switch
        /// is not documented; the comma-separated "inventory" string before 1.11) are not read: ModuleInventoryPart.OnLoad
        /// converts them and the next save writes the new layout, and every craft and save of this build was written by 1.12.
        /// </summary>
        private void AddInventoryNode(ConfigNode inventory, string where, double times, int depth)
        {
            if (inventory == null || depth > MaxDepth)
                return;
            ConfigNode stored = inventory.GetNode("STOREDPARTS");
            if (stored == null)
                return;
            foreach (ConfigNode item in stored.GetNodes("STOREDPART"))
            {
                ConfigNode part = item.GetNode("PART");
                if (part == null)
                    continue;
                int quantity = 1;
                item.TryGetValue("quantity", ref quantity);
                AddPartNode(part, where + Inside + TitleOf(part.GetValue("name")), times * System.Math.Max(1, quantity), depth + 1);
            }
        }

        /// <summary>A saved part (an item, or a part of a craft): its resources, sealed fuel and the items stowed in it.</summary>
        private void AddPartNode(ConfigNode part, string title, double times, int depth)
        {
            foreach (ConfigNode r in part.GetNodes("RESOURCE"))
            {
                double amount = 0;
                if (r.TryGetValue("amount", ref amount))
                    Add(title, r.GetValue("name"), amount * times);
            }
            foreach (ConfigNode m in part.GetNodes("MODULE"))
            {
                if (m.GetValue("name") == InventoryModule)
                    AddInventoryNode(m, title, times, depth);
                AddSealed(title, m.GetValue(Settings.SealedField), times);
            }
        }

        /// <summary>
        /// A kerbal's personal inventory, kept in the roster while the kerbal sits in a part. InventoryNode is current:
        /// a change in the inventory window writes it (ModuleInventoryPart.OnModuleInventoryChanged ->
        /// ProtoCrewMember.SaveInventory), and so does boarding from EVA.
        /// </summary>
        private void AddCrew(ProtoCrewMember crew)
        {
            if (crew == null)
                return;
            AddInventoryNode(crew.InventoryNode, string.IsNullOrEmpty(crew.displayName) ? crew.name : crew.displayName, 1.0, 0);
        }

        /// <summary>Part titles by part name. PartLoader.getPartInfoByName walks every loaded part; this runs every scan.</summary>
        private static readonly Dictionary<string, string> Titles = new Dictionary<string, string>();

        private static string TitleOf(string partName)
        {
            if (partName == null)
                return "?";
            if (!Titles.TryGetValue(partName, out string title))
            {
                title = PartLoader.getPartInfoByName(partName)?.title ?? partName;
                Titles[partName] = title;
            }
            return title;
        }

        private static bool HasModule(ProtoPartSnapshot p, string moduleName)
        {
            if (p.modules != null)
                foreach (ProtoPartModuleSnapshot m in p.modules)
                    if (m != null && m.moduleName == moduleName)
                        return true;
            return false;
        }

        /// <summary>Mass of the antimatter entries in grams (resource density is in tonnes per unit).</summary>
        public double AntimatterGrams()
        {
            double grams = 0;
            foreach (Entry e in Entries)
            {
                if (e.Kind != CargoKind.Antimatter)
                    continue;
                PartResourceDefinition def = PartResourceLibrary.Instance?.GetDefinition(e.Resource);
                if (def != null)
                    grams += e.Amount * def.density * 1e6;
            }
            return grams;
        }

        public static string ResourceTitle(string resource)
        {
            PartResourceDefinition def = PartResourceLibrary.Instance?.GetDefinition(resource);
            string title = def?.displayName;
            return string.IsNullOrEmpty(title) ? resource : Localizer.Format(title);
        }

        /// <summary>"Resource 12.5 (Part)" lines, totals per resource first, at most maxLines.</summary>
        public string Describe(int maxLines)
        {
            var lines = Entries
                .GroupBy(e => e.Resource)
                .OrderByDescending(g => g.Max(e => e.Kind))
                .ThenBy(g => g.Key)
                .Select(g =>
                {
                    string parts = string.Join(", ", g.Select(e => e.Part).Distinct().Take(3));
                    if (g.Select(e => e.Part).Distinct().Count() > 3)
                        parts += ", …";
                    return $"{ResourceTitle(g.Key)} {g.Sum(e => e.Amount):0.###} ({parts})";
                })
                .ToList();
            if (lines.Count > maxLines)
            {
                int more = lines.Count - (maxLines - 1);
                lines = lines.Take(maxLines - 1).ToList();
                lines.Add(Localizer.Format("#KerbinNuclearBan_More", more));
            }
            return string.Join("\n", lines);
        }
    }
}
