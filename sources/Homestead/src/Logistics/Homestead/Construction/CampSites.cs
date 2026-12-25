using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// «Стройка базы» in the difficulty settings (stage 7; todo/wolf-economy-implementation.md, «Этап 7»): the switch of the
    /// camp's ceiling, the warehouse as the only way of other modules, the concrete and the crane. Off — every module deploys at
    /// once, as before (Н3: on by default and in the player's save only after 7.3, the crane). Its own page: «Homestead» and
    /// «Homestead: колонии» have three groups each already.
    /// </summary>
    public class ConstructionParameters : GameParameters.CustomParameterNode
    {
        /// <summary>
        /// Н3 (after 7.3 — the crane and the distributor; Homestead 0.8.96): on in a new game — <see cref="SetDifficultyPreset"/>,
        /// which KSP calls only for the settings of a new game (every preset of its window; the player may untick it there). The
        /// field's own default stays off: a save from before the switch (no node of it in PARAMETERS) reads it off, as it played —
        /// a default «on» would turn the construction on by itself there (KSP writes the default into persistent as it loads, before
        /// any mod could tell the save had none). A save that has the switch keeps its value.
        /// </summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Build_On", toolTip = "#LOC_Homestead_Build_On_Tip", autoPersistance = true)]
        public bool BaseConstruction = false;

        public override string Section => "HomesteadBuild";
        public override string DisplaySection => "#LOC_Homestead_Build_Section";
        public override string Title => Localizer.Format("#LOC_Homestead_Build_Title");
        public override int SectionOrder => 1;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        /// <summary>True: KSP calls <see cref="SetDifficultyPreset"/> for a new game's settings.</summary>
        public override bool HasPresets => true;

        /// <summary>A new game (its window's preset, any of them): the construction on (Н3).</summary>
        public override void SetDifficultyPreset(GameParameters.Preset preset)
        {
            BaseConstruction = true;
        }

        /// <summary>The switch of the game loaded now; false without a game.</summary>
        public static bool On => HighLogic.CurrentGame?.Parameters?.CustomParams<ConstructionParameters>()?.BaseConstruction == true;
    }

    /// <summary>
    /// The camp at «Подключить» (Р3, Р5, Р6 а, Р6 в; З1): the rules of Economy/Construction.cfg, the batch of a vessel, the parts
    /// of the construction a vessel must not take into a depot.
    /// </summary>
    public static class CampSites
    {
        /// <summary>The construction's own parts: «Подключить» would destroy them with the vessel (Р6 в, Р97; И22: the drones'
        /// module — a brigade module too — and the crane operator's cab), the switch on or off (Н3).</summary>
        public static readonly string[] EquipmentModules =
            { nameof(Homestead_ModuleBrigade), nameof(Homestead_ModuleCrane), nameof(Homestead_ModuleDistributor), nameof(Homestead_ModuleCraneCab) };

        static bool _read;
        static CampRules _rules;

        /// <summary>The rules of Economy/Construction.cfg; null — not read (KSP.log says why, once).</summary>
        public static CampRules Rules
        {
            get
            {
                if (_read) return _rules;
                _read = true;
                try
                {
                    var nodes = GameDatabase.Instance?.GetConfigNodes("HOMESTEAD_CONSTRUCTION");
                    if (nodes == null || nodes.Length != 1)
                        throw new Exception($"{nodes?.Length ?? 0} HOMESTEAD_CONSTRUCTION nodes (one expected)");
                    var n = nodes[0];
                    if (!double.TryParse(n.GetValue("campCapT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cap) || !(cap > 0))
                        throw new Exception($"campCapT «{n.GetValue("campCapT")}» is not a number above 0");
                    var r = new CampRules { CapT = cap };
                    foreach (var k in n.GetValues("campRecipe"))
                        if (!string.IsNullOrEmpty(k)) r.Keys.Add(k.Trim());
                    if (r.Keys.Count == 0) throw new Exception("no campRecipe");
                    // 7.2: the slab — its recipes and numbers
                    foreach (var k in n.GetValues("slabRecipe"))
                        if (!string.IsNullOrEmpty(k)) r.SlabKeys.Add(k.Trim());
                    if (r.SlabKeys.Count == 0) throw new Exception("no slabRecipe");
                    r.Slab = new SlabNumbers
                    {
                        FootM2 = Number(n, "slabFootM2"), FootLongM = Number(n, "slabFootLongM"), MinM = Number(n, "slabMinM"),
                        TPerM3 = Number(n, "concreteTPerM3"), CpDayPerT = Number(n, "slabCpDayPerT"), CureDays = Number(n, "slabCureDays"),
                    };
                    string bad = r.Slab.Invalid();
                    if (bad != null) throw new Exception("the slab's numbers: " + bad);
                    // 8.5: the berms' work and the reactors' zones — «recipe, metres, cells of the radiators' field»
                    r.BermCpPerT = Number(n, "bermCpDayPerT");
                    if (!(r.BermCpPerT > 0)) throw new Exception($"bermCpDayPerT «{n.GetValue("bermCpDayPerT")}» is not above 0");
                    foreach (var line in n.GetValues("reactorZone"))
                    {
                        var f = line.Split(',');
                        if (f.Length != 3 || string.IsNullOrEmpty(f[0].Trim())
                            || !double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double m) || !(m > 0)
                            || !int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int cells) || cells < 1
                            || r.Zones.ContainsKey(f[0].Trim()))
                            throw new Exception($"reactorZone «{line}»");
                        r.Zones[f[0].Trim()] = new ReactorZone { RadiusM = m, FieldCells = cells };
                    }
                    // 7.5: the ground of a solar station — «body, fixed, tracking», cells; the first line is every other body's
                    foreach (var line in n.GetValues("stationCells"))
                    {
                        var f = line.Split(',');
                        if (f.Length != 3 || string.IsNullOrEmpty(f[0].Trim())
                            || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int still) || still < 1
                            || !int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int tracking) || tracking < 1
                            || r.Stations.ContainsKey(f[0].Trim()))
                            throw new Exception($"stationCells «{line}»");
                        var cells = new StationCells { Fixed = still, Tracking = tracking };
                        if (r.Stations.Count == 0) r.OtherStation = cells;
                        r.Stations[f[0].Trim()] = cells;
                    }
                    if (r.Stations.Count == 0) throw new Exception("no stationCells");
                    _rules = r;
                }
                catch (Exception e)
                {
                    _rules = null;
                    Debug.LogError("[Homestead] construction: Economy/Construction.cfg not read — with «Стройка базы» on no module joins a " +
                                   $"depot, the camp's counter does not grow: {e.Message}");
                }
                return _rules;
            }
        }

        static bool _padsRead;
        static PadNumbers _pads;

        /// <summary>The numbers of the landing pads (todo/pad-tz.md); null — not read (KSP.log says why, once): no place is looked for and no concrete
        /// pad is offered, a kit still lies where it stands. Apart from <see cref="Rules"/>: a bad number of a pad must not stop the construction.</summary>
        public static PadNumbers Pads
        {
            get
            {
                if (_padsRead) return _pads;
                _padsRead = true;
                try
                {
                    var nodes = GameDatabase.Instance?.GetConfigNodes("HOMESTEAD_CONSTRUCTION");
                    if (nodes == null || nodes.Length != 1) throw new Exception($"{nodes?.Length ?? 0} HOMESTEAD_CONSTRUCTION nodes (one expected)");
                    var n = nodes[0];
                    var p = new PadNumbers
                    {
                        ThickM = Number(n, "padThickM"), SoilTPerM3 = Number(n, "padSoilTPerM3"), RampRun = Number(n, "padRampRun"),
                        KitDropM = Number(n, "padKitDropM"), ConcreteDropM = Number(n, "padConcreteDropM"), KitOverM = Number(n, "padKitOverM"),
                        AdviceM = Number(n, "padAdviceM"), GapM = Number(n, "padGapM"), ConcreteTPerM3 = Number(n, "concreteTPerM3"),
                        ConcreteCpDayPerT = Number(n, "slabCpDayPerT"), CureDays = Number(n, "slabCureDays"), SoilCpDayPerT = Number(n, "bermCpDayPerT"),
                    };
                    string bad = p.Invalid();
                    if (bad != null) throw new Exception(bad);
                    _pads = p;
                }
                catch (Exception e)
                {
                    Debug.LogError("[Homestead] pads: the numbers of the landing pads (Economy/Construction.cfg, pad*) not read — no level place is looked for, " +
                                   $"no concrete pad is offered: {e.Message}");
                }
                return _pads;
            }
        }

        static double Number(ConfigNode n, string key)
        {
            if (!double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || double.IsNaN(v) || double.IsInfinity(v))
                throw new Exception($"{key} «{n.GetValue(key)}» is not a number");
            return v;
        }

        /// <summary>Why the vessel may not vanish into a depot (Poof: «Подключить», the founding of a depot, the pad kit), or null:
        /// a part of the construction aboard (Р6 в) — always, the switch on or off (Н3). The items of its inventories go to the
        /// warehouse first, or refuse there (Р6 г, Н6: <see cref="Unloading"/>). A failure to look lets the vessel go (logged).</summary>
        public static string WouldVanish(Vessel vessel)
        {
            if (vessel == null) return null;
            try
            {
                string title = EquipmentPart(vessel.parts);
                if (title != null) return Localizer.Format("#LOC_Homestead_Build_EquipmentAboard", title);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] construction: the parts of «{vessel.vesselName}» could not be looked at — it may join: {e}");
            }
            return null;
        }

        /// <summary>The title of the first part of the construction among <paramref name="parts"/>, or null.</summary>
        static string EquipmentPart(IEnumerable<Part> parts)
        {
            foreach (var p in parts)
                foreach (PartModule m in p.Modules)
                    if (m != null && Array.IndexOf(EquipmentModules, m.ClassName) >= 0)
                        return p.partInfo?.title ?? p.name;
            return null;
        }

        /// <summary>The batch «Подключить» brings: every module of a colony of the vessel — its recipe's key (the chosen option's
        /// or the part's own), the name the player sees and its mass (the recipe's, А2).</summary>
        public static List<CampModule> Batch(IEnumerable<Homestead_AbstractPartModule> modules) =>
            BatchOf((modules ?? Enumerable.Empty<Homestead_AbstractPartModule>()).Where(p => p != null).Select(p => JoiningModule.Of(p)));

        /// <summary>The batch of modules told by their parts (a live vessel's, or stored parts «развернуть как лагерь» brings, Р7).
        /// A module with no recipe key (the route connector and transporter: only the crew joins through them) is no module of a
        /// colony — not in the batch.</summary>
        internal static List<CampModule> BatchOf(IEnumerable<JoiningModule> modules)
        {
            var batch = new List<CampModule>();
            foreach (var m in modules ?? Enumerable.Empty<JoiningModule>())
                if (m != null && m.IsColonyModule)
                    batch.Add(new CampModule { Key = m.Key, Title = m.LongTitle, MassT = m.MassT });
            return batch;
        }

        /// <summary>Whether the camp binds at this depot: the switch on, not on Kerbin's surface (Р9: the space center's staff,
        /// no ceiling). An orbital node has the same ceiling (Р3).</summary>
        public static bool Binds(string body, string biome) => ConstructionParameters.On && !Colonies.Places.IsHomeSurfaceDepot(body, biome);

        /// <summary>Why the batch may not deploy at once (Р6 а; Р7 — <paramref name="stored"/>: «развернуть как лагерь», the modules
        /// already packed, the advice is another), or null. Only where the camp binds.</summary>
        public static string Refusal(Depot depot, List<CampModule> batch, bool stored = false)
        {
            var rules = Rules;
            if (rules == null) return Localizer.Format("#LOC_Homestead_Build_RulesUnread");
            var c = rules.Check(batch, depot?.CampT ?? 0);
            switch (c.Verdict)
            {
                case CampVerdict.NotCamp:
                    return Localizer.Format(stored ? "#LOC_Homestead_Build_DeployNotCamp" : "#LOC_Homestead_Build_NotCamp",
                        string.Join(", ", c.NotCamp.Select(m => m.Title).Distinct()));
                case CampVerdict.OverCap:
                    return Localizer.Format(stored ? "#LOC_Homestead_Build_DeployOverCap" : "#LOC_Homestead_Build_OverCap",
                        Tonnes(c.CapT), Tonnes(c.UsedT), Tonnes(c.LeftT), Tonnes(c.BatchT));
                default:
                    return null;
            }
        }

        /// <summary>After the batch joined: the camp's counter grows by its camp modules (Р5) — the switch on or off.</summary>
        public static void Count(Depot depot, List<CampModule> batch)
        {
            var rules = Rules;
            if (depot == null) return;
            if (rules == null)
            {
                // the counter cannot grow: said per joining (depot, modules), and the node marked as counted short
                Debug.LogError($"[Homestead] construction: {depot.Body}:{depot.Biome}: the camp rules are not read — the joining batch " +
                               $"({string.Join(", ", batch.Select(m => $"{m.Key} {m.MassT:0.###} t"))}) is not counted; the node is marked");
                depot.MarkCampOld();
                return;
            }
            double t = rules.CampMass(batch);
            if (t > 0)
            {
                depot.CampT += t;
                Debug.Log($"[Homestead] construction: {depot.Body}:{depot.Biome}: the camp +{t:0.###} t = {depot.CampT:0.###} t of {rules.CapT:0.###} t");
            }
        }

        /// <summary>The VAB planner's lines for the ship at a depot (Р10): a part of the construction aboard (always); with the camp
        /// binding there — what of the ship is no camp, or the ceiling: used, left and the batch. True — a red line: «Подключить»
        /// would refuse.</summary>
        public static List<(string Line, bool Red)> PlannerLines(IEnumerable<Part> parts, Depot depot)
        {
            var lines = new List<(string, bool)>();
            if (parts == null || depot == null) return lines;
            string equipment = EquipmentPart(parts);
            if (equipment != null)
                lines.Add((Localizer.Format("#LOC_Homestead_Build_PlannerEquipment", equipment), true));
            if (!Binds(depot.Body, depot.Biome)) return lines;
            var rules = Rules;
            if (rules == null)
            {
                lines.Add((Localizer.Format("#LOC_Homestead_Build_RulesUnread"), true));
                return lines;
            }
            string berm = Radiation.BermSites.PlannerLine(parts.SelectMany(p => p.FindModulesImplementing<Homestead_AbstractPartModule>())
                .Where(m => !(m is Homestead_SurveyModule)).Select(m => JoiningModule.Of(m)), depot.Body, depot.Biome);
            if (berm != null) lines.Add((berm, false));
            var batch = Batch(parts.SelectMany(p => p.FindModulesImplementing<Homestead_AbstractPartModule>())
                .Where(m => !(m is Homestead_SurveyModule)));
            if (batch.Count == 0) return lines;
            var c = rules.Check(batch, depot.CampT);
            string old = depot.CampOld ? " " + Localizer.Format("#LOC_Homestead_Build_PlannerOld") : "";
            if (c.Verdict == CampVerdict.NotCamp)
                lines.Add((Localizer.Format("#LOC_Homestead_Build_PlannerNotCamp", string.Join(", ", c.NotCamp.Select(x => x.Title).Distinct())), true));
            else
                lines.Add((Localizer.Format(c.Verdict == CampVerdict.OverCap ? "#LOC_Homestead_Build_PlannerOver" : "#LOC_Homestead_Build_PlannerCamp",
                    Tonnes(c.UsedT), Tonnes(c.CapT), Tonnes(c.LeftT), Tonnes(c.BatchT)) + old, c.Verdict == CampVerdict.OverCap));
            return lines;
        }

        internal static string Tonnes(double t) => Colonies.Units.Tonnes(Math.Round(t * 1000));

        /// <summary>Test (MCP, god mode, mcp_* saves): the switch «Стройка базы» on or off; returns it as it is then.</summary>
        public static string McpSwitch(bool on)
        {
            var p = HighLogic.CurrentGame?.Parameters?.CustomParams<ConstructionParameters>();
            if (p == null) return "no game";
            p.BaseConstruction = on;
            return "BaseConstruction=" + ConstructionParameters.On;
        }

        /// <summary>Test (MCP): a depot's camp counter, set to <paramref name="setT"/> when it is not negative.</summary>
        public static string McpCamp(string body, string biome, double setT)
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.HasEstablishedDepot(body, biome)) return $"no depot {body}:{biome}";
            var depot = reg.GetDepot(body, biome) as Depot;
            if (depot == null) return $"no depot {body}:{biome}";
            if (setT >= 0) depot.CampT = setT;
            return $"CampT={depot.CampT.ToString("R", CultureInfo.InvariantCulture)} CampOld={depot.CampOld} binds={Binds(body, biome)}";
        }
    }
}
