using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.UI
{
    /// <summary>
    /// A «?» hint (todo/ui-hints-tz.md): a quiet mark after a label — a column header, a line's caption — and its text shown
    /// while the mouse is over the label. The text is the key <c>#LOC_Homestead_Hint_&lt;Id&gt;</c> in both languages (the build
    /// checks the pair, KSPMods/tools/check_loc.py). <see cref="Id"/> is also the name of the hint's future wiki page (roadmap
    /// item 28): a click will open it from here, without going through every window.
    /// </summary>
    public class HsHint : MonoBehaviour
    {
        /// <summary>The hint's name: the end of its key and the future wiki page, «Fin_Dept_Sum».</summary>
        public string Id;

        public static string Key(string id) => "#LOC_Homestead_Hint_" + id;

        /// <summary>The hint's text in the game's language; a missing key gives the key itself (the build check says so).
        /// A number of the model in a text is not written into it but put in as <c>&lt;&lt;1&gt;&gt;</c> (<see cref="Args"/>):
        /// a new model then changes the hint too. As written: a line of an item starts with two spaces (the markup of
        /// multiline texts, Core.TextLayout); the windows (TextMeshPro) take <see cref="TmpText"/>.</summary>
        public static string Text(string id) => Localizer.Format(Key(id), Args(id));

        /// <summary>The hint's text for TextMeshPro: the items' leading spaces made into indents, so a wrapped line stays under
        /// the start of its text (HsText: made in the template, before the numbers go in).</summary>
        public static string TmpText(string id) => HsText.Format(Key(id), Args(id));

        /// <summary>The model numbers of the hints that name one (answer of the economy to П-1…П-3, 2026-11-14): the months
        /// of the averages (FeeAvgMonths, ФН67 — the launch fee, the other lines), the colonies' share of
        /// what is left (PayoutShare, ФН20) and the reputation's decay on payday (RepDecay, ФН22) in percent. «?» when the finance module is off (no model).</summary>
        static object[] Args(string id)
        {
            switch (id)
            {
                case "Fin_Sum_LaunchFee":
                case "Fin_Sum_Other":
                    return new object[] { Number(m => m.FeeAvgMonths.ToString("0")) };
                case "Fin_Col_Allowed":
                    return new object[] { Number(m => (m.PayoutShare * 100).ToString("0.##")) };
                case "Fin_Sum_Contracts":   // ЗК22: the contracts against the colonies' lines, as they are now
                {
                    var fin = Homestead.Finance.FinanceScenario.Instance;
                    double contracts = fin?.ContractRate() ?? 0, lines = fin?.WolfRate() ?? 0;
                    return new object[] { Homestead.Finance.FinanceScenario.Money(contracts), Homestead.Finance.FinanceScenario.Money(lines), Homestead.Finance.FinanceScenario.Money(contracts - lines) };
                }
                case "Fin_Rep_Decay":   // Ф37: the share of the reputation a payday takes (ФН22)
                    return new object[] { Number(m => (m.RepDecay * 100).ToString("0.##")) };
                case "Fin_Sum_Income":   // ДН-К2: the base and the grace of the start (ДН14)
                case "Fin_Sum_IncomeNoGrace":
                    return new object[] { Number(m => Homestead.Finance.FinanceScenario.Money(m.BaseIncome)), Number(m => m.BaseIncomeStartPaydays.ToString()),
                                          Number(m => Homestead.Finance.FinanceScenario.Money(m.BaseIncomeStart)) };
                case "Ships_Queue":   // КЛВ1: t of work a part
                    return new object[] { Number(m => m.ShipWorkPerPart.ToString("0.##")) };
                case "Milestones":   // СВ-5: the coverage a survey milestone needs, % (the colonies window's «Вехи»)
                    return new object[] { Number(m => UI.Core.NumberFormat.Number(m.ScanMilestoneCoverage,
                        System.Math.Abs(m.ScanMilestoneCoverage - System.Math.Round(m.ScanMilestoneCoverage)) < 1e-9 ? 0 : 1,
                        KSP.Localization.Localizer.CurrentLanguage != null && KSP.Localization.Localizer.CurrentLanguage.StartsWith("ru"))) };
                case "Comm":   // СВЗ-7: the least signal of a hop that counts
                    return new object[] { Number(m => UI.Core.NumberFormat.Number(m.Comm.MinSignal, 1, Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru"))) };
                default:
                    return new object[0];
            }
        }

        static string Number(System.Func<Homestead.Finance.Core.FinanceModel, string> of)
        {
            var m = Homestead.Finance.Finances.Model;
            return m == null ? "?" : of(m);
        }

        /// <summary>The mark after a label: a «?» in the colour of captions (HsStyle.Mist), a little smaller than the text.</summary>
        public static string Mark => " <size=85%><color=#" + ColorUtility.ToHtmlStringRGB(HsStyle.Mist) + ">?</color></size>";

        /// <summary>Put the mark after the label's text and show the hint over it. The label's text must be set before
        /// (a header, written once); a label rewritten by refreshes — <see cref="Set"/>.</summary>
        public static HsHint On(TMP_Text label, string id)
        {
            if (label == null) return null;
            if (!label.text.EndsWith(Mark)) label.text += Mark;
            return Attach(label, id);
        }

        /// <summary>A label rewritten by refreshes (table rows are reused for other lines): its text, with the mark and the hint
        /// when <paramref name="id"/> is given, plain and without a hint when it is null.</summary>
        public static void Set(TMP_Text label, string text, string id)
        {
            if (label == null) return;
            HsUi.Set(label, id == null ? text : text + Mark);
            if (id != null)
            {
                Attach(label, id);
                return;
            }
            label.raycastTarget = false;
            var area = label.gameObject.GetComponent<HsTooltipArea>();
            if (area != null) area.Text = null;
            var hint = label.gameObject.GetComponent<HsHint>();
            if (hint != null) hint.Id = null;
        }

        static HsHint Attach(TMP_Text label, string id)
        {
            label.raycastTarget = true;   // texts are made without it (HsUi.Text): the hover needs it
            HsUi.Tooltip(label, TmpText(id));
            var hint = label.gameObject.GetComponent<HsHint>() ?? label.gameObject.AddComponent<HsHint>();
            hint.Id = id;
            return hint;
        }
    }
}
