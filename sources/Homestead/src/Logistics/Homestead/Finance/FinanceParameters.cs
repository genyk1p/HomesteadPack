using System;
using System.Collections.Generic;
using Homestead.Finance.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The switch «Финансовый модуль» in the difficulty settings (todo/finance-module-tz.md, part 6): off — no payday, no
    /// departments, no interception of contracts, science and buildings, no windows. The patches stay (building levels,
    /// contract rewards), so off is a diagnostic, not a game without finances. Read once per frame at most: the value is
    /// cached by <see cref="Finances.Enabled"/>.
    /// </summary>
    public class FinanceParameters : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Finance_Enabled",
            toolTip = "#LOC_Homestead_Finance_Enabled_Tip", autoPersistance = true)]
        public bool ModuleEnabled = true;   // not "Enabled": CustomParameterNode has a method of that name, and the stock
                                            // loader (ParameterNode.Load, GetMember) would take the method and throw

        [GameParameters.CustomParameterUI("#LOC_Homestead_Finance_PaydayMessage",
            toolTip = "#LOC_Homestead_Finance_PaydayMessage_Tip", autoPersistance = true)]
        public bool PaydayMessage = true;

        /// <summary>Kerbin's contracts for rare goods (todo/contracts-tz.md): off — none is signed, the signed ones pay nothing and do not count for the threshold, what they
        /// take of the bases' streams stays taken.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Contracts_Setting",
            toolTip = "#LOC_Homestead_Contracts_Setting_Tip", autoPersistance = true)]
        public bool KerbinContracts = true;

        /// <summary>Milestones of relay networks (todo/comm-milestones-tz.md СВЗ-0): off — nothing is counted, no tab «Связь» and no line in «Вехи», those taken stay. Does not
        /// depend on <see cref="ModuleEnabled"/>, as the milestones of the survey do not.</summary>
        [GameParameters.CustomParameterUI("#LOC_Homestead_Set_CommMilestones",
            toolTip = "#LOC_Homestead_Set_CommMilestones_Tip", autoPersistance = true)]
        public bool CommMilestones = true;

        public override string Section => "Homestead";
        public override string DisplaySection => "Homestead";
        public override string Title => KSP.Localization.Localizer.Format("#LOC_Homestead_Finance_Title");
        public override int SectionOrder => 1;   // «Homestead»: finances, hiring, trials (at most three groups a page)
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.CAREER;
        public override bool HasPresets => false;
    }

    /// <summary>The finance module as a whole: the model numbers and the switch.</summary>
    public static class Finances
    {
        static FinanceModel model;
        static bool modelTried;
        static int enabledFrame = -1;
        static bool enabledCache;

        /// <summary>
        /// The model numbers from GameData/Homestead/Finance/Model.cfg (node HOMESTEAD_FINANCE_MODEL) and the work shares of
        /// parts from LaborShare.cfg (HOMESTEAD_LABOR_SHARE), both written by tools/gen_finance.py. Null — and one error in
        /// KSP.log — when a file is missing or a number is bad: the module then stays off rather than run on defaults.
        /// </summary>
        public static FinanceModel Model
        {
            get
            {
                if (modelTried) return model;
                modelTried = true;
                try
                {
                    var nodes = GameDatabase.Instance.GetConfigNodes(FinanceModel.NodeName);
                    if (nodes == null || nodes.Length != 1)
                    {
                        Debug.LogError($"[Homestead] finance: {nodes?.Length ?? 0} {FinanceModel.NodeName} nodes in GameData (need one, " +
                                       "GameData/Homestead/Finance/Model.cfg) — finance module off");
                        return null;
                    }
                    var m = FinanceModel.Parse(ToRaw(nodes[0]));
                    // Step 3: the work shares of parts (the price of experience) come with the numbers — without them the
                    // module would price every part at the default share, so it stays off as for a missing number.
                    var labor = GameDatabase.Instance.GetConfigNodes(FinanceModel.LaborNodeName);
                    if (labor == null || labor.Length != 1)
                    {
                        Debug.LogError($"[Homestead] finance: {labor?.Length ?? 0} {FinanceModel.LaborNodeName} nodes in GameData (need one, " +
                                       "GameData/Homestead/Finance/LaborShare.cfg) — finance module off");
                        return null;
                    }
                    m.ParseLabor(ToRaw(labor[0]));
                    model = m;
                }
                catch (FormatException e)
                {
                    Debug.LogError($"[Homestead] finance: {e.Message} — finance module off (run KSPMods/Homestead/tools/gen_finance.py)");
                    model = null;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] finance: reading the model failed (a bug) — finance module off: {e}");
                    model = null;
                }
                return model;
            }
        }

        /// <summary>Career game, the switch on and the model readable.</summary>
        public static bool Enabled
        {
            get
            {
                if (enabledFrame == Time.frameCount) return enabledCache;
                enabledFrame = Time.frameCount;
                var game = HighLogic.CurrentGame;
                enabledCache = game != null && game.Mode == Game.Modes.CAREER
                               && game.Parameters.CustomParams<FinanceParameters>()?.ModuleEnabled == true && Model != null;
                return enabledCache;
            }
        }

        /// <summary>The switch was just changed in code (the start window's «Fix»): read it again now, not next frame.</summary>
        public static void Invalidate() => enabledFrame = -1;

        static FinanceParameters Params => HighLogic.CurrentGame?.Parameters.CustomParams<FinanceParameters>();

        /// <summary>Stop the time warp on payday: the autopause switch (page «Homestead: автопаузы», the window's settings).</summary>
        public static bool StopWarpOnPayday => Autopause.Autopauses.Stops(Autopause.Core.AutopauseKind.Payday);

        /// <summary>The payday report as a message of the stock message system (the log line is written anyway).</summary>
        public static bool PaydayMessage
        {
            get => Params?.PaydayMessage ?? true;
            set
            {
                if (Params != null) Params.PaydayMessage = value;
            }
        }

        /// <summary>The switch «Контракты Кербина» by itself; with the module — FinanceScenario.ContractsOn.</summary>
        public static bool KerbinContracts => Params?.KerbinContracts ?? true;

        /// <summary>The switch «Вехи связи» by itself; with the career and the model — Milestones.CommWatch.Wanted.</summary>
        public static bool CommMilestones => Params?.CommMilestones ?? true;

        static RawNode ToRaw(ConfigNode node)
        {
            var raw = new RawNode();
            foreach (ConfigNode.Value v in node.values)
                raw.Values.Add(new KeyValuePair<string, string>(v.name, v.value));
            foreach (ConfigNode child in node.nodes)
                raw.Nodes.Add(new KeyValuePair<string, RawNode>(child.name, ToRaw(child)));
            return raw;
        }
    }
}
