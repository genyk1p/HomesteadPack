using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Homestead.Service.Core;
using Homestead.Trials;
using Homestead.Yard;
using UnityEngine;

namespace Homestead.Service
{
    /// <summary>The tables of a ship's maintenance in the game: the wear nodes (GameData/Homestead/Service/Nodes.cfg, read once),
    /// what a part is built of (the yard's table), the densities of the materials.</summary>
    internal static class ServiceData
    {
        static ServiceTable table;
        static bool tried;

        /// <summary>Null — and one error in KSP.log — when the file is missing or a row is bad: no maintenance away from Kerbin
        /// then, rather than one counted wrong.</summary>
        public static ServiceTable Table
        {
            get
            {
                if (tried) return table;
                tried = true;
                try
                {
                    var nodes = GameDatabase.Instance.GetConfigNodes(ServiceTable.NodeName);
                    if (nodes == null || nodes.Length != 1)
                        throw new FormatException($"{nodes?.Length ?? 0} {ServiceTable.NodeName} nodes in GameData (need one, GameData/Homestead/Service/Nodes.cfg)");
                    table = ServiceTable.Parse(TrialsScenario.ToRaw(nodes[0]), BatteryMod);
                    Debug.Log($"[Homestead] service: {table.Nodes} wear nodes of {table.Parts} parts read{(BatteryMod ? ", batteries too" : "")}");
                }
                catch (Exception e)
                {
                    table = null;
                    Debug.LogError($"[Homestead] service: {(e is FormatException ? e.Message : e.ToString())} — no maintenance of ships in flight " +
                                   "(KSPMods/Homestead/tools/gen_service.py)");
                }
                return table;
            }
        }

        static Type battery;
        static bool batteryTried;

        /// <summary>Our mod BatteryAging is there, 0.2.0 or newer (its module tells its wear: «Worn»): batteries are nodes of the maintenance. By
        /// name: the mod may be missing. An older one keeps its own free button, no battery is serviced here.</summary>
        static bool BatteryMod
        {
            get
            {
                if (batteryTried) return battery != null;
                batteryTried = true;
                var t = AccessTools.TypeByName("BatteryAging.ModuleBatteryAging");
                if (t == null) return false;
                if (AccessTools.Property(t, "Worn")?.PropertyType == typeof(double) && AccessTools.Method(t, "ReplaceBattery", Type.EmptyTypes) != null) battery = t;
                else Debug.LogWarning("[Homestead] service: this BatteryAging does not tell a battery's wear (0.2.0 does) — batteries are not in the maintenance of ships");
                return battery != null;
            }
        }

        /// <summary>A battery's wear, 0…1: the share of it a maintenance renews (БТ15 (2)).</summary>
        public static double BatteryWear(PartModule m) => (double)AccessTools.Property(m.GetType(), "Worn").GetValue(m, null);

        /// <summary>The battery as new, of the same cells; its charge stays.</summary>
        public static void RenewBattery(PartModule m) => AccessTools.Method(m.GetType(), "ReplaceBattery", Type.EmptyTypes).Invoke(m, null);

        /// <summary>BatteryAging's own «Replace the battery», free, is hidden on the parts whose battery is a line of the maintenance here — while
        /// it is on (БТ15 (8)); on another mod's part outside the table it stays, or that battery could not be changed at all.</summary>
        public static void LinkBattery()
        {
            if (!BatteryMod) return;
            var f = AccessTools.Field(battery, "ServiceElsewhere");
            if (f != null && f.IsStatic && f.FieldType == typeof(Func<Part, bool>))
                f.SetValue(null, (Func<Part, bool>)(p => On && Table.Find(p?.partInfo?.name, ServiceTable.BatteryType) != null));
            else
                SayOnce("battery hook", "BatteryAging has no static ServiceElsewhere: its free «Replace the battery» stays beside the maintenance");
        }

        /// <summary>Both tables read.</summary>
        public static bool Loaded => Table != null && YardParts.Table != null;

        /// <summary>Both tables read and the switch on.</summary>
        public static bool On => ServiceParameters.On && Loaded;

        static readonly HashSet<string> said = new HashSet<string>();

        /// <summary>A line of KSP.log once a game start: the windows look again twice a second.</summary>
        public static void SayOnce(string key, string text, bool error = false)
        {
            if (!said.Add(key)) return;
            if (error) Debug.LogError("[Homestead] service: " + text);
            else Debug.LogWarning("[Homestead] service: " + text);
        }

        /// <summary>The seven materials, as the yard's table orders them.</summary>
        public static string[] Materials => YardParts.Table?.Materials ?? new string[0];

        public static double Density(string resource) => PartResourceLibrary.Instance?.GetDefinition(resource)?.density ?? 0;

        public static int Id(string resource) => PartResourceLibrary.Instance.GetDefinition(resource).id;

        /// <summary>A resource's name for the player (the game's).</summary>
        public static string Title(string resource)
        {
            string s = PartResourceLibrary.Instance?.GetDefinition(resource)?.displayName;
            return string.IsNullOrEmpty(s) ? resource : KSP.Localization.Localizer.Format("<<1>>", s);
        }

        /// <summary>
        /// The mass a part's nodes are shares of, t: the table's (the part's config mass, as the model counts; решено разработчиком),
        /// as many times heavier as TweakScale made it. Not the mass the game shows now: the game takes the seats' kerbals off a
        /// cabin's dry mass, Kerbalism adds the equipment of its setups and drops it for a while after an undo in the editor, an
        /// inventory adds its things — the same ship would take other materials in the editor and in flight. A part outside the
        /// table — its own dry mass, the things in it left out.
        /// </summary>
        public static double MassT(Part p) =>
            p.partInfo != null && YardParts.Table.TryGet(p.partInfo.name, out var row) ? row.MassT * Scale(p) : OwnMassT(p);

        static float PrefabT(Part p) => p.partInfo?.partPrefab != null ? p.partInfo.partPrefab.mass : p.mass;

        /// <summary>As many times heavier as TweakScale made the part.</summary>
        static double Scale(Part p)
        {
            float prefab = PrefabT(p);
            double scaled = 0;
            foreach (PartModule pm in p.Modules)
                if (pm != null && pm.moduleName == "TweakScale" && pm is IPartMassModifier m)
                    scaled += m.GetModuleMass(prefab, ModifierStagingSituation.CURRENT);
            return prefab > 0 ? Math.Max(0, prefab + scaled) / prefab : 1;
        }

        /// <summary>The part's own dry mass now, the things in it left out.</summary>
        static double OwnMassT(Part p)
        {
            float prefab = PrefabT(p);
            double own = prefab + p.GetModuleMass(prefab, ModifierStagingSituation.CURRENT);
            foreach (var inv in p.Modules.GetModules<ModuleInventoryPart>()) own -= inv.GetModuleMass(prefab, ModifierStagingSituation.CURRENT);
            return Math.Max(0, own);
        }

        /// <summary>The mass of the part's battery now, t: a part that is a battery — its own, its size and the cells chosen in it (a B9PartSwitch
        /// subtype) counted, which <see cref="MassT"/> does not see; a battery inside a part — the table's × the part's size.</summary>
        public static double BatteryT(Part p, ServiceNode node) => double.IsNaN(node.BatteryT) ? OwnMassT(p) : node.BatteryT * Scale(p);

        /// <summary>Where a node of this part is serviced: the table's place, a battery's — by its mass now.</summary>
        public static ServicePlace PlaceOf(Part p, ServiceNode node) => node.Battery ? node.PlaceOf(BatteryT(p, node), Table.CarryT) : node.Place;

        /// <summary>What a node's maintenance takes at the share <paramref name="share"/>.</summary>
        public static ServiceNeed Need(Part p, ServiceNode node, double share) =>
            ServiceCost.Of(Table, YardParts.Table, p.partInfo.name, node.Battery ? BatteryT(p, node) : MassT(p), node, share);

        /// <summary>Who does a step's work, for the player: «Инженер, уровень 1, в выходе; на борту Механик».</summary>
        public static string Who(ServiceStep s)
        {
            string eva = Loc.T("#LOC_Homestead_Service_WhoEva", Crew(s.Eva));
            return s.Board.Length == 0 ? eva : Loc.T("#LOC_Homestead_Service_WhoBoth", eva, string.Join(", ", s.Board.Select(Crew).ToArray()));
        }

        /// <summary>A kerbal by CrewSpecs («Engineer@1») for the player: «Инженер, уровень от 1».</summary>
        public static string Crew(string spec)
        {
            var f = spec.Split('@');
            string title = GameDatabase.Instance?.ExperienceConfigs?.GetExperienceTraitConfig(f[0])?.Title;
            title = string.IsNullOrEmpty(title) ? f[0] : KSP.Localization.Localizer.Format("<<1>>", title);
            return f.Length > 1 && f[1] != "0" ? Loc.T("#LOC_Homestead_Service_Level", title, f[1]) : title;
        }
    }
}
