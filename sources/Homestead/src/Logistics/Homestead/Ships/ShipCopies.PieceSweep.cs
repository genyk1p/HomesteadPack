using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Homestead.Finance;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// MCP (Д-fin-11, todo/finance-module-tz.md): is a copy of a part as the editor places it from its list one piece of
    /// experience (ФН34, Ф7)? In the editor, a copy of every visible part is made the editor's way (EditorLogic.SpawnPart: the
    /// prefab instantiated, its variant, InitializeModules; Start runs the modules' OnStart), a batch at a time, not attached to
    /// the ship and far below it; each copy's dry price (DryBase) is set against one piece (SourceDry) and the copy is destroyed.
    /// Every part is a line of GameData/Homestead/PluginData/piece_sweep.csv (the share with one piece by the prefab with all its
    /// modules and by the config's cost without tanks for comparison, the price modules of the copy and of the prefab); the parts
    /// whose copy differs from ConfigDry go to PluginData/PieceDry.cfg as «piece», the others as «same» (adapters too: their
    /// piece is ref_cost), the parts that could not be made or measured as a comment — the table <see cref="PieceTable"/> reads,
    /// copied by hand into the mod (GameData/Homestead/Finance/PieceDry.cfg).
    /// Called by reflection (reflect_invoke static:Homestead.Ships.ShipCopies McpPieceSweep), read with PieceSweepStatus.
    /// </summary>
    internal static partial class ShipCopies
    {
        public static string PieceSweepStatus = "not run";
        static MonoBehaviour sweepHost;

        static string SweepFile => Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "Homestead", "PluginData", "piece_sweep.csv");
        static string TableFile => Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "Homestead", "PluginData", "PieceDry.cfg");

        public static string McpPieceSweep(int batch)
        {
            if (sweepHost != null) return "running: " + PieceSweepStatus;
            if (!HighLogic.LoadedSceneIsEditor || EditorLogic.fetch == null) return "only in the editor";
            if (Finances.Model == null) return "no finance model";
            sweepHost = EditorLogic.fetch;
            PieceSweepStatus = "started";
            sweepHost.StartCoroutine(Sweep(Math.Max(1, batch)));
            return "started, file " + SweepFile;
        }

        static bool Visible(AvailablePart a) =>
            a?.partPrefab != null && a.category != PartCategories.none && !a.TechHidden
            && !a.name.StartsWith("kerbalEVA") && a.name != "flag"
            && a.partPrefab.FindModuleImplementing<ModuleAsteroid>() == null && a.partPrefab.FindModuleImplementing<ModuleComet>() == null;

        static IEnumerator Sweep(int batch)
        {
            var parts = PartLoader.LoadedPartsList.Where(Visible).ToList();
            var csv = new StringBuilder("name,cost,config_dry,prefab_all_dry,source_dry,copy_dry,share,share_config,share_prefab_all,copy_modules,prefab_modules\n");
            var pieces = new StringBuilder();
            var lost = new List<string>();
            int done = 0, notOne = 0, measured = 0, same = 0, at = 0;
            bool finished = false;
            var m = Finances.Model;
            var under = new Vector3(0, -2000, 0);
            // A coroutine stopped by an exception outside the per-part tries would leave «running» and a frozen status: the
            // finally says it was cut short and lets a new sweep start. (Leaving the editor stops it without the finally — Unity
            // drops the coroutine; sweepHost is then a destroyed object, which counts as null, and a new sweep may start.)
            try
            {
                for (int i = 0; i < parts.Count; i += batch)
                {
                    at = i;
                    var made = new List<(AvailablePart info, Part copy)>();
                    foreach (var info in parts.Skip(i).Take(batch))
                    {
                        Part p = null;
                        try
                        {
                            p = UnityEngine.Object.Instantiate(info.partPrefab);
                            p.gameObject.SetActive(true);
                            p.name = info.name;
                            p.partInfo = info;
                            p.persistentId = FlightGlobals.CheckPartpersistentId(p.persistentId, p, false, true);
                            if (p.variants != null && info.variant?.Name != null) p.variants.SetVariant(info.variant.Name);
                            p.InitializeModules();
                            p.FindModuleImplementing<ModuleInventoryPart>()?.SetInventoryDefaults();
                            p.transform.position = under;
                            made.Add((info, p));
                        }
                        catch (Exception e)
                        {
                            lost.Add(info.name);
                            Debug.LogWarning($"[Homestead] piece sweep: {info.name} not made: {e.Message}");
                            if (p != null) UnityEngine.Object.Destroy(p.gameObject);   // not left in the editor
                        }
                    }
                    // Part.Start (the modules' OnStart in the editor) runs on the next frame
                    yield return null;
                    yield return null;
                    yield return null;
                    foreach (var (info, p) in made)
                    {
                        try
                        {
                            if (p == null)
                            {
                                lost.Add(info.name);
                                continue;
                            }
                            // The table line first: only the copy, the config and the hash are needed for it.
                            double copy = DryBase(p, info);
                            double config = ConfigDry(info);
                            string hash = PieceTable.Hash(info);
                            if (double.IsNaN(RefCost(info)) && Math.Abs(copy - config) > Math.Max(0.01, 1e-6 * Math.Abs(config)))
                            {
                                pieces.Append("\tpiece = ").Append(info.name).Append(',').Append(N(copy)).Append(',').Append(hash).Append('\n');
                                measured++;
                            }
                            else
                            {
                                pieces.Append("\tsame = ").Append(info.name).Append(',').Append(hash).Append('\n');
                                same++;
                            }
                            done++;
                            try
                            {
                                double source = SourceDry(info);
                                double all = DryBase(info.partPrefab, info);
                                double share = PieceShare(m, info, copy);
                                if (Math.Abs(share - 1) > 1e-3) notOne++;
                                csv.Append(Csv(info.name)).Append(',').Append(N(info.cost)).Append(',').Append(N(config)).Append(',')
                                   .Append(N(all)).Append(',').Append(N(source)).Append(',').Append(N(copy)).Append(',').Append(N(share)).Append(',')
                                   .Append(N(Finance.Core.Experience.PieceShare(m, copy, config))).Append(',')
                                   .Append(N(Finance.Core.Experience.PieceShare(m, copy, all))).Append(',')
                                   .Append(Csv(Costs(p, info))).Append(',').Append(Csv(Costs(info.partPrefab, info))).Append('\n');
                            }
                            catch (Exception e)
                            {
                                Debug.LogWarning($"[Homestead] piece sweep: {info.name} measured, its comparison columns not counted: {e.Message}");
                            }
                        }
                        catch (Exception e)
                        {
                            lost.Add(info.name);
                            Debug.LogWarning($"[Homestead] piece sweep: {info.name} not measured: {e.Message}");
                        }
                        finally
                        {
                            if (p != null) UnityEngine.Object.Destroy(p.gameObject);
                        }
                    }
                    PieceSweepStatus = $"{Math.Min(i + batch, parts.Count)} of {parts.Count}: measured {done}, share not 1: {notOne}, lost {lost.Count}";
                    yield return null;
                }
                at = parts.Count;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SweepFile));
                    File.WriteAllText(SweepFile, csv.ToString(), new UTF8Encoding(false));
                    var table = new StringBuilder();
                    table.Append("// Homestead: one piece of experience (ФН34, Ф7, Д-fin-11). «piece = part,dry,hash» — the dry price of a copy as\n")
                         .Append("// the VAB places it from its list, where it differs from the config's (cost without the tanks of the prefab);\n")
                         .Append("// «same = part,hash» — measured equal to the config's. Written by the measurement in the game (MCP:\n")
                         .Append("// ShipCopies.McpPieceSweep in the editor, all tech open); a part not here, or whose config changed since (hash),\n")
                         .Append("// counts by its config with a warning until it is run again. Do not edit by hand.\n");
                    if (lost.Count > 0)
                        table.Append("// NOT MEASURED (").Append(lost.Count).Append("): ").Append(string.Join(", ", lost)).Append('\n');
                    table.Append(PieceTable.NodeName).Append("\n{\n").Append(pieces).Append("}\n");
                    File.WriteAllText(TableFile, table.ToString(), new UTF8Encoding(false));
                    PieceSweepStatus = $"done: {parts.Count} parts, measured {done}, share not 1: {notOne}, lost {lost.Count}; " +
                                       $"{measured} pieces other than the config's, {same} as the config's in {TableFile}; {SweepFile}";
                }
                catch (Exception e)
                {
                    PieceSweepStatus = $"done, the files not written: {e.Message}";
                }
                finished = true;
                Debug.Log("[Homestead] piece sweep: " + PieceSweepStatus);
            }
            finally
            {
                if (!finished)
                {
                    PieceSweepStatus = $"aborted at {at} of {parts.Count} (an error, see KSP.log), nothing written";
                    Debug.LogWarning("[Homestead] piece sweep: " + PieceSweepStatus);
                }
                sweepHost = null;
            }
        }

        /// <summary>The price modules with a cost on this part: «Type=cost;…».</summary>
        static string Costs(Part p, AvailablePart info)
        {
            var list = new List<string>();
            foreach (PartModule pm in p.Modules)
                if (pm is IPartCostModifier c && !(pm is Homestead_PartRecord))
                {
                    double v;
                    try { v = c.GetModuleCost(info.cost, ModifierStagingSituation.CURRENT); }
                    catch (Exception e) { list.Add(pm.GetType().FullName + "=" + e.GetType().Name); continue; }
                    if (Math.Abs(v) > 1e-6) list.Add(pm.GetType().FullName + "=" + N(v));
                }
            return string.Join(";", list);
        }

        static string N(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        static string Csv(string s) => s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
