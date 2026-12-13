using System;
using Homestead.Departments.Core;
using Homestead.Trials;
using UnityEngine;

namespace Homestead.Departments
{
    /// <summary>
    /// The list of industrial departments in the game (todo/departments-tz.md, D-2): node HOMESTEAD_DEPARTMENTS of
    /// GameData/Homestead/Economy/Departments.cfg (tools/gen_economy.py), read from GameDatabase once. Read by the placing of a
    /// module's build on the spot (ModuleBuilds.Check / Place, D-4: a list not read refuses every build; its window lists the
    /// pairs, D-8), by the yard's lock (YardOrders.Place, D-7: not read — no ship away from Kerbin) and the yard's question
    /// (YardOrders.DepartmentLines, D-8), by a module's tooltip (InfoLine, D-8, while parts load) and by MCP.
    /// </summary>
    public static class DepartmentList
    {
        static DepartmentTable table;
        static bool tried;

        /// <summary>The list; null — and one error in KSP.log — when the file is missing or bad: then every part is «no record»,
        /// built on Kerbin and its low orbit only (ОТ19), rather than taken as needing nothing.</summary>
        public static DepartmentTable Table
        {
            get
            {
                if (tried) return table;
                tried = true;
                try
                {
                    var nodes = GameDatabase.Instance.GetConfigNodes(DepartmentTable.NodeName);
                    if (nodes == null || nodes.Length != 1)
                    {
                        Debug.LogError($"[Homestead] departments: {nodes?.Length ?? 0} {DepartmentTable.NodeName} nodes in GameData " +
                                       "(need one, GameData/Homestead/Economy/Departments.cfg) — every part counts as without a record");
                        return null;
                    }
                    table = DepartmentTable.Parse(TrialsScenario.ToRaw(nodes[0]));
                    Debug.Log($"[Homestead] departments: {table.PartCount} parts and {table.RecipeCount} recipes of modules read, " +
                              $"a part above {table.BigPartT} t needs H too");
                }
                catch (FormatException e)
                {
                    Debug.LogError($"[Homestead] departments: {e.Message} — every part counts as without a record " +
                                   "(run KSPMods/Homestead/tools/gen_economy.py)");
                    table = null;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] departments: reading the list failed (a bug) — every part counts as without a record: {e}");
                    table = null;
                }
                return table;
            }
        }

        /// <summary>
        /// D-8 (ОТ23: «отметки отделов на подсказке модуля — из той же записи»): the line of a module's tooltip — the departments
        /// its recipe <paramref name="recipeKey"/> needs to be built away from Kerbin, or that it needs none; null when the list
        /// has not the pair (or is not read). Written while parts load (GetInfo): the prefab's partInfo may not be set yet — its
        /// config name then, in the game's form.
        /// </summary>
        internal static string InfoLine(Part part, string recipeKey)
        {
            string name = part == null ? null : part.partInfo != null ? part.partInfo.name : part.name?.Replace('_', '.');
            var b = string.IsNullOrEmpty(recipeKey) ? null : Table?.Build(name, recipeKey);
            if (b == null) return null;
            return b.Needed == DeptSet.None ? KSP.Localization.Localizer.Format("#LOC_Homestead_Dept_InfoNone")
                : KSP.Localization.Localizer.Format("#LOC_Homestead_Dept_Info", ModuleBuilds.Names(b.Needed));
        }
    }
}
