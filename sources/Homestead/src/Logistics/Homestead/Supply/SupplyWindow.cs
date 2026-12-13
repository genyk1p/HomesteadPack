using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Supply.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Supply
{
    /// <summary>
    /// The window «Поставка с Кербина» (В7; stage 7, portion 7-6а): what all supplies cost a month (the main number), then each
    /// depot on Kerbin's surface — its supplies (resource, tonnes a day, funds a month) with a field in kg a day, «Задать» and
    /// «Снять», and a row to order one more: a resource from the list, kg a day, «Заказать». A depot no longer counted as home
    /// that still has supplies shows them too (they can be lowered or removed only); so does a depot that did not read (said so). Opened from the colonies window's routes
    /// tab; shown in the Space Center, the tracking station and flight. Refreshed twice a second while open, rebuilt when the
    /// set of depots or supplies changes. Every change goes through <see cref="Supplies.Set"/>, as the MCP bridge's.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class SupplyWindow : MonoBehaviour
    {
        // the window is wider than the finance window: a supply row is a name, two numbers, a field and two buttons
        const float Width = 640, NameWidth = 160, NumberWidth = 80, FieldWidth = 70, ButtonWidth = 76;
        static SupplyWindow instance;

        HsWindow window;
        RectTransform list;
        TextMeshProUGUI main, mainNote, empty;
        string signature;
        float refreshedAt;
        readonly List<Action> refreshers = new List<Action>();
        /// <summary>The resource picked for a new supply, by depot key (kept while the window lives).</summary>
        readonly Dictionary<string, string> picked = new Dictionary<string, string>();

        static bool SceneHasWindow => HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.TRACKSTATION
                                      || HighLogic.LoadedScene == GameScenes.FLIGHT;

        static string L(string key, params object[] args) => Supplies.L(key, args);

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        void Start()
        {
            if (!SceneHasWindow)
            {
                Destroy(this);
                return;
            }
            instance = this;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            HsDropdown.Close();
            window?.Destroy();
            window = null;
        }

        /// <summary>Open the window (from the colonies window, which closes then).</summary>
        public static void Show() => instance?.Open();

        void Open()
        {
            try
            {
                if (window == null)
                {
                    if (HsCanvas.Get() == null) return;
                    Build();
                }
                window.Visible = true;
                signature = null;
                Refresh();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] supply window failed to open: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
                window?.Destroy();
                window = null;
            }
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("supply", L("Title"), icon, Width, false);
            window.Closed += HsDropdown.Close;
            var body = HsUi.Vertical(window.Body, "supply", 0);
            HsUi.Layout(body, -1, -1, 1);
            main = HsUi.Text(body.transform, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            mainNote = HsUi.Text(body.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            mainNote.enableWordWrapping = true;
            HsUi.Gap(body.transform, HsStyle.SectionGap);
            list = (RectTransform)HsUi.Vertical(body.transform, "depots", 0).transform;
            empty = HsUi.Text(body.transform, L("NoDepots"), HsStyle.SizeTable, HsStyle.Lichen);
            empty.enableWordWrapping = true;
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        /// <summary>The depots shown: every depot on Kerbin's surface, then any other with a supply (by key).</summary>
        static List<(string body, string biome, bool home)> Depots(ScenarioPersister reg)
        {
            var shown = new List<(string, string, bool)>();
            if (reg == null) return shown;
            foreach (var d in reg.GetDepots().OrderBy(d => d.Biome))
                if (Colonies.Places.IsHomeSurfaceDepot(d.Body, d.Biome))
                    shown.Add((d.Body, d.Biome, true));
            foreach (var l in reg.Supplies)
                if (!shown.Any(s => s.Item1 == l.Body && s.Item2 == l.Biome))
                    shown.Add((l.Body, l.Biome, false));
            return shown;
        }

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                var reg = Routes.Fleets.Registry;
                var depots = Depots(reg);
                var lines = reg?.Supplies ?? new List<SupplyLine>();
                string sig = string.Join("#", depots.Select(d => d.body + ":" + d.biome + ":" + d.home)) + "|"
                             + string.Join("#", lines.Select(l => l.DepotKey + ":" + l.Resource));
                if (sig != signature)
                {
                    signature = sig;
                    Rebuild(reg, depots);
                    window.FitHeight();
                }
                double perDay = reg?.SupplyFeesPerDay() ?? 0;
                HsUi.Set(main, L("Main", Supplies.FundsPerMonth(perDay)));
                HsUi.Set(mainNote, Finance.Finances.Enabled ? L("MainNote") : L("MainNoteOff"));
                foreach (var r in refreshers) r();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] supply window: refresh failed: {e}");
                window.Visible = false;
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
        }

        static void Say(string s)
        {
            if (!string.IsNullOrEmpty(s)) ScreenMessages.PostScreenMessage(s, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        void Rebuild(ScenarioPersister reg, List<(string body, string biome, bool home)> depots)
        {
            refreshers.Clear();
            HsDropdown.Close();
            Clear(list);
            for (int i = 0; i < depots.Count; i++)
            {
                if (i > 0)
                {
                    HsUi.Gap(list, HsStyle.GroupGap);
                    HsUi.Box(list, "divider", HsStyle.Mist, -1, 1);
                    HsUi.Gap(list, HsStyle.GroupGap);
                }
                DepotBlock(reg, depots[i].body, depots[i].biome, depots[i].home);
            }
            HsUi.Show(list, depots.Count > 0);
            HsUi.Show(empty, depots.Count == 0);
        }

        /// <summary>The resource's name with what the field counts it in, when that is not kilograms («Эвумин, доз»).</summary>
        static string RowTitle(string resource) =>
            Supplies.InDoses(resource) ? L("InDoses", Supplies.Title(resource)) : Supplies.Title(resource);

        /// <summary>The whole number typed in a field (kg, or doses), -1 — nothing or not a number.</summary>
        static long Kg(HsField field)
        {
            string digits = UI.Core.GroupedInput.Digits(field.Text);
            return digits.Length > 0 && long.TryParse(digits, out long kg) ? kg : -1;
        }

        /// <summary>The amount as the field takes it (Supplies.TypedTonnes): whole kilograms, or doses.</summary>
        static string KgText(string resource, int steps)
        {
            if (Supplies.InDoses(resource)) return UI.Core.NumberFormat.Whole(steps, Ru);
            double? step = Supplies.StepKg(resource);
            return step == null ? "" : UI.Core.NumberFormat.Whole(SupplyMath.Tonnes(steps, step.Value) * 1000, Ru);
        }

        void DepotBlock(ScenarioPersister reg, string body, string biome, bool home)
        {
            var box = HsUi.Vertical(list, "depot", HsStyle.Step / 2);
            HsUi.Text(box.transform, Supplies.DepotTitle(body, biome), HsStyle.SizeHeader, HsStyle.Birch, true).enableWordWrapping = true;
            if (!home)
                HsUi.Text(box.transform, L(reg.SupplyDepotRead(body, biome) ? "NotHomeNote" : "DepotNotReadNote"), HsStyle.SizeLabel,
                          HsStyle.Ember).enableWordWrapping = true;
            HsUi.Gap(box.transform, HsStyle.Step);

            var mine = reg.Supplies.Where(l => l.Body == body && l.Biome == biome).OrderBy(l => Supplies.Title(l.Resource)).ToList();
            if (mine.Count > 0)
            {
                var head = new HsRow(box.transform, false).FlushRight();
                head.Label(L("ColResource"), NameWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColPerDay");
                head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColPerMonth");
                HsHint.On(head.Label(L("ColKg"), FieldWidth + ButtonWidth * 2 + HsStyle.ColGap * 2, HsStyle.SizeLabel, HsStyle.Lichen),
                          "Supply_Kg");
                for (int i = 0; i < mine.Count; i++)
                    LineRow(box.transform, mine[i], i % 2 == 1);
            }
            else
                HsUi.Text(box.transform, L("None"), HsStyle.SizeTable, HsStyle.Lichen);

            if (home)
                OrderRow(box.transform, body, biome);
        }

        void LineRow(Transform box, SupplyLine line, bool stripe)
        {
            string body = line.Body, biome = line.Biome, resource = line.Resource;
            var row = new HsRow(box, stripe, HsStyle.FieldHeight + HsStyle.Step / 2).FlushRight();
            row.Label(RowTitle(resource), NameWidth);
            var perDay = row.Number(NumberWidth);
            var perMonth = row.Number(NumberWidth);
            var field = HsField.Create(row.T, FieldWidth);
            field.Text = KgText(resource, line.Steps);
            // what the window last wrote into the field and for how many steps: a different text is the player's (the field loses
            // its focus on Enter and on the press of «Задать», before the click — Focused alone would let a refresh wipe it)
            string written = field.Text;
            int writtenSteps = line.Steps;
            HsButton.Create(row.T, L("Set"), () =>
            {
                long kg = Kg(field);
                field.SetInvalid(kg < 0);
                if (kg < 0) return;
                Say(Supplies.Set(body, biome, resource, Supplies.TypedTonnes(resource, kg)));
                Refresh();
            }, false, ButtonWidth);
            HsButton.Create(row.T, L("Remove"), () =>
            {
                Say(Supplies.Set(body, biome, resource, 0));
                Refresh();
            }, false, ButtonWidth);
            refreshers.Add(() =>
            {
                int steps = Routes.Fleets.Registry?.SupplySteps(body, biome, resource) ?? 0;
                HsUi.Set(perDay, Supplies.Tonnes(resource, steps));
                HsUi.Set(perMonth, Supplies.FundsPerMonth(steps * (Supplies.PricePerStep(resource) ?? 0)));
                // the amount may change elsewhere (the MCP bridge, «Задать» itself): the field follows it unless the player is
                // typing or has typed another number for the amount it shows
                if (!field.Focused && (field.Text == written || steps != writtenSteps))
                {
                    field.Text = KgText(resource, steps);
                    written = field.Text;
                    writtenSteps = steps;
                }
            });
        }

        void OrderRow(Transform box, string body, string biome)
        {
            string key = body + ":" + biome;
            HsUi.Gap(box, HsStyle.Step * 2);
            var row = new HsRow(box, false, HsStyle.FieldHeight + HsStyle.Step / 2).FlushRight();
            HsButton pick = null;
            pick = HsButton.Create(row.T, L("Pick"), () =>
            {
                var sold = Supplies.Sold.Where(Supplies.IsSold).ToList();
                picked.TryGetValue(key, out string now);
                var items = sold.Select(r => new HsDropdown.Item
                {
                    Text = RowTitle(r),
                    Note = Supplies.InDoses(r) ? L("PricePerDose", Price(Supplies.PricePerStep(r) ?? 0)) : L("PricePerT", Price(PerTonne(r))),
                    Current = r == now,
                }).ToList();
                HsDropdown.Open((RectTransform)pick.transform, items, i =>
                {
                    picked[key] = sold[i];
                    Refresh();
                });
            }, false, NameWidth + NumberWidth * 2 + HsStyle.ColGap * 2);
            var field = HsField.Create(row.T, FieldWidth);
            var order = HsButton.Create(row.T, L("Order"), () =>
            {
                if (!picked.TryGetValue(key, out string resource) || resource == null) return;
                long kg = Kg(field);
                field.SetInvalid(kg <= 0);
                if (kg <= 0) return;
                int had = Routes.Fleets.Registry?.SupplySteps(body, biome, resource) ?? 0;
                double? step = Supplies.StepKg(resource);
                // «Заказать» adds to what the depot buys already: a second order of the same resource is more of it
                double tonnes = Supplies.TypedTonnes(resource, kg) + (step == null ? 0 : SupplyMath.Tonnes(had, step.Value));
                Say(Supplies.Set(body, biome, resource, tonnes));
                field.Text = "";
                Refresh();
            }, true, ButtonWidth * 2 + HsStyle.ColGap);
            var note = HsUi.Text(box, "", HsStyle.SizeLabel, HsStyle.Lichen);
            note.enableWordWrapping = true;
            refreshers.Add(() =>
            {
                picked.TryGetValue(key, out string resource);
                HsUi.Set(pick.Label, resource == null ? L("Pick") : RowTitle(resource), resource == null ? HsStyle.Lichen : HsStyle.Birch);
                order.SetEnabled(resource != null, L("OrderPickFirst"));
                HsUi.Set(note, resource == null ? L("OrderNote")
                    : Supplies.InDoses(resource) ? L("OrderPriceDoses", Supplies.Title(resource), Price(Supplies.PricePerStep(resource) ?? 0),
                        Supplies.FundsPerMonth(10 * (Supplies.PricePerStep(resource) ?? 0)))
                    : L("OrderPrice", Supplies.Title(resource), Price(PerTonne(resource)),
                        Supplies.FundsPerMonth(PerTonne(resource))));
            });
        }

        /// <summary>A price a tonne for the player: whole from 100, two decimals from 1, four below (Hydrates cost 0,0014).</summary>
        static string Price(double v) => UI.Core.NumberFormat.Number(v, v >= 100 ? 0 : v >= 1 ? 2 : 4, Ru);

        /// <summary>Funds a tonne of the resource at the game's price (a step's price ÷ its tonnes).</summary>
        static double PerTonne(string resource)
        {
            double? p = Supplies.PricePerStep(resource), kg = Supplies.StepKg(resource);
            return p == null || kg == null || !(kg > 0) ? 0 : p.Value / kg.Value * 1000;
        }
    }
}
