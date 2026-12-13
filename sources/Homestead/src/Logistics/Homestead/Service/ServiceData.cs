using System;
using System.Collections.Generic;
using System.Linq;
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
                    table = ServiceTable.Parse(TrialsScenario.ToRaw(nodes[0]));
                    Debug.Log($"[Homestead] service: {table.Nodes} wear nodes of {table.Parts} parts read");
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
        public static double MassT(Part p)
        {
            float prefab = p.partInfo?.partPrefab != null ? p.partInfo.partPrefab.mass : p.mass;
            double scaled = 0;
            foreach (PartModule pm in p.Modules)
                if (pm != null && pm.moduleName == "TweakScale" && pm is IPartMassModifier m)
                    scaled += m.GetModuleMass(prefab, ModifierStagingSituation.CURRENT);
            if (p.partInfo != null && YardParts.Table.TryGet(p.partInfo.name, out var row))
                return row.MassT * (prefab > 0 ? Math.Max(0, prefab + scaled) / prefab : 1);
            double own = prefab + p.GetModuleMass(prefab, ModifierStagingSituation.CURRENT);
            foreach (var inv in p.Modules.GetModules<ModuleInventoryPart>()) own -= inv.GetModuleMass(prefab, ModifierStagingSituation.CURRENT);
            return Math.Max(0, own);
        }

        /// <summary>What a node's maintenance takes at the share <paramref name="share"/>.</summary>
        public static ServiceNeed Need(Part p, ServiceNode node, double share) =>
            ServiceCost.Of(Table, YardParts.Table, p.partInfo.name, MassT(p), node, share);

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
