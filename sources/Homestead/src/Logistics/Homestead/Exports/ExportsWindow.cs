using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Exports.Core;
using Homestead.Finance;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Exports
{
    /// <summary>
    /// The window «Контракты Кербина» (КТР-5, todo/contracts-tz.md; ЗК22): what all contracts pay a month, then a row a good — its name, what it pays, what one more module would
    /// bring. One good is open: what is signed (or what it is for), the next modules, how much may be signed here with a field in grams and the forecast, what lies elsewhere or is on
    /// its way, what to keep for one's own stations, the route that cannot be taken off afterwards. Empty lines are not written, and the shelf of a good is never said. Opened from the
    /// colonies window's routes tab in the Space Center, the tracking station and flight. Every signature goes through <see cref="KerbinContracts.Sign"/>, as the MCP bridge's.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class ExportsWindow : MonoBehaviour
    {
        const float Width = 660, SignWidth = 24, NameWidth = 165, PayWidth = 80, FieldWidth = 90, UnitWidth = 14, ButtonWidth = 120, Indent = 36, QuestionWidth = 420;
        const string DialogName = "HomesteadContracts";
        static ExportsWindow instance;

        HsWindow window;
        RectTransform list, baseRow;
        TextMeshProUGUI main, mainNote, trouble, noBase;
        HsButton baseButton;
        PopupDialog dialog;
        string signature, shown, openGood, pickedBase;
        bool chosen;
        float refreshedAt;
        Dictionary<string, GoodFacts> facts = new Dictionary<string, GoodFacts>(StringComparer.Ordinal);
        readonly List<Action> refreshers = new List<Action>();
        readonly List<string> state = new List<string>();
        /// <summary>The amount typed for a good, grams, as the player left it (kept over the rebuilding).</summary>
        readonly Dictionary<string, string> typed = new Dictionary<string, string>(StringComparer.Ordinal);

        static bool SceneHasWindow => HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.TRACKSTATION || HighLogic.LoadedScene == GameScenes.FLIGHT;
        static string L(string key, params object[] args) => KerbinContracts.L(key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string Money(double v) => FinanceScenario.Money(v);
        static string Plus(double v) => NumberFormat.Signed(v, 0, Ru);

        /// <summary>The contracts are of a career with the finances (ЗК20: no money — no window).</summary>
        public static bool Offered => Finances.Enabled && !HighLogic.LoadedSceneIsEditor;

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
            CloseDialog();
            window?.Destroy();
            window = null;
        }

        /// <summary>Open the window (from the colonies window).</summary>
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
                chosen = false;
                Refresh();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] contracts window failed to open: {e}");
                Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                window?.Destroy();
                window = null;
            }
        }

        static void Say(string s)
        {
            if (!string.IsNullOrEmpty(s)) ScreenMessages.PostScreenMessage(s, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        void CloseDialog()
        {
            if (dialog != null) dialog.Dismiss();
            dialog = null;
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("contracts", L("Title"), icon, Width, false);
            window.Closed += HsDropdown.Close;
            window.Closed += CloseDialog;
            var body = HsUi.Vertical(window.Body, "contracts", 0);
            HsUi.Layout(body, -1, -1, 1);
            main = HsUi.Text(body.transform, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            mainNote = Wrapped(body.transform, HsStyle.SizeLabel, HsStyle.Lichen);
            trouble = Wrapped(body.transform, HsStyle.SizeTable, HsStyle.Ember);
            HsUi.Gap(body.transform, HsStyle.GroupGap);
            noBase = Wrapped(body.transform, HsStyle.SizeTable, HsStyle.Birch);
            var row = new HsRow(body.transform, false, HsStyle.ButtonHeight);
            baseRow = (RectTransform)row.T;
            row.Label(L("Base"), 60, HsStyle.SizeLabel, HsStyle.Lichen);
            baseButton = HsButton.Create(row.T, "", PickBase, false, NameWidth + PayWidth);
            HsUi.Gap(body.transform, HsStyle.Step * 2);
            var head = new HsRow(body.transform, false).FlushRight();
            head.Label("", SignWidth);
            head.Label(L("ColGood"), NameWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(PayWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColPay");
            head.Label(L("ColNext"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            list = (RectTransform)HsUi.Vertical(body.transform, "goods", 0).transform;
        }

        static TextMeshProUGUI Wrapped(Transform parent, float size, Color color)
        {
            var t = HsUi.Text(parent, "", size, color);
            t.enableWordWrapping = true;
            return t;
        }

        void Update()
        {
            if (window == null || !window.Visible || Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            // the scene is going away: the scenarios are gone a frame before the window
            if (Routes.Fleets.Registry == null) return;
            Refresh();
        }

        // ------------------------------------------------------------------ the base

        static List<IDepot> Homes(ScenarioPersister reg) =>
            reg.GetDepots().Where(d => d.IsEstablished && Colonies.Places.IsHomeSurfaceDepot(d.Body, d.Biome)).OrderBy(d => d.Biome, StringComparer.Ordinal).ToList();

        static string Key(IDepot d) => d.Body + ":" + d.Biome;

        /// <summary>The base the window signs for: the player's pick, else the one that has a good to sign, else one with contracts, else one a route brings a good to, else the first.</summary>
        IDepot Base(ScenarioPersister reg, List<IDepot> homes)
        {
            var at = homes.FirstOrDefault(d => Key(d) == pickedBase);
            if (at != null) return at;
            var lines = reg.ContractLines;
            return homes.OrderByDescending(d => KerbinContracts.Goods.Count(g => KerbinContracts.Free(d, g.Resource) > 0)).ThenByDescending(d => lines.Count(l => l.DepotKey == Key(d)))
                .ThenByDescending(d => reg.ContractRoutes(d.Body, d.Biome).Count).FirstOrDefault();
        }

        void PickBase()
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null) return;
            var homes = Homes(reg);
            string now = baseButton.Label.text;
            HsDropdown.Open((RectTransform)baseButton.transform, homes.Select(d => new HsDropdown.Item
            {
                Text = Key(d),
                Note = string.Join(", ", KerbinContracts.Goods.Where(g => KerbinContracts.Free(d, g.Resource) > 0).Select(g => KerbinContracts.Title(g.Resource)).ToArray()),
                Current = Key(d) == now,
            }).ToList(), i =>
            {
                pickedBase = Key(homes[i]);
                Refresh();
            });
        }

        // ------------------------------------------------------------------ refresh

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                state.Clear();
                var reg = Routes.Fleets.Registry;
                if (reg == null) throw new InvalidOperationException("the colonies' registry is not loaded");
                var homes = Homes(reg);
                var at = Base(reg, homes);
                facts = KerbinContracts.Goods.ToDictionary(g => g.Resource, g => ExportFacts.Of(reg, g, at), StringComparer.Ordinal);
                if (!chosen)
                {
                    // the good with something to sign is open first; then the player's own choice stands
                    openGood = facts.Values.Where(f => f.Limit > 0).OrderByDescending(f => ExportMath.Gain(f.Good, f.Signed, f.Limit, KerbinContracts.MonthDays)).FirstOrDefault()?.Good.Resource
                               ?? openGood ?? facts.Values.FirstOrDefault(f => f.Signed > 0)?.Good.Resource ?? facts.Keys.FirstOrDefault();
                    chosen = true;
                }
                double pay = FinanceScenario.ContractsOn ? facts.Values.Sum(f => f.Pay) : 0;
                Write("main", main, L("Main", Money(pay)), HsStyle.Wheat);
                Write("note", mainNote, FinanceScenario.ContractsOn ? (RepWorth() is string worth ? L("MainNote", worth) + "\n" : "") + L("MainNote2") : L("Off"), FinanceScenario.ContractsOn ? HsStyle.Lichen : HsStyle.Ember);
                Write("trouble", trouble, reg.ContractsTrouble ? L("Trouble") : "", HsStyle.Ember);
                Write("nobase", noBase, at == null ? L("NoBase") : "", HsStyle.Birch);
                HsUi.Show(baseRow, homes.Count > 1);
                if (at != null) baseButton.SetText(Key(at));
                state.Add("base: " + (at == null ? "-" : Key(at)) + " of " + homes.Count);
                string sig = openGood + "|" + (at == null ? "" : Key(at)) + "|" + string.Join(",", facts.Keys.ToArray());
                if (sig != signature)
                {
                    signature = sig;
                    Rebuild(reg, at);
                }
                foreach (var r in refreshers) r();
                string now = string.Join("\n", state.ToArray()) + homes.Count;
                if (now == shown) return;
                shown = now;
                window.FitHeight();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] contracts window: refresh failed: {e}");
                window.Visible = false;
                Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        /// <summary>Points of reputation the first module of helium-3 is worth for ever: its pay ÷ the income of a point; null — no such good or module in this game.</summary>
        static string RepWorth()
        {
            var g = KerbinContracts.GoodOf("LqdHe3");
            double point = Finances.Model?.RepIncomePerPoint ?? 0;
            var v = g == null ? null : ExportFacts.Givers(g.Resource).FirstOrDefault();
            double pay = v == null ? 0 : ExportMath.PaySteps(g, v.Module.Recipe.OutputIngredients[g.Resource], KerbinContracts.MonthDays);
            return point > 0 && pay > 0 ? NumberFormat.Whole(pay / point, Ru) : null;
        }

        /// <summary>Text into a line of the window; an empty one is hidden. All of them go to <see cref="state"/> for the MCP bridge and the height.</summary>
        void Write(string id, TextMeshProUGUI t, string text, Color color)
        {
            HsUi.Show(t, text.Length > 0);
            if (text.Length == 0) return;
            HsUi.Set(t, text, color);
            state.Add(id + ": " + text);
        }

        void Rebuild(ScenarioPersister reg, IDepot at)
        {
            refreshers.Clear();
            HsDropdown.Close();
            for (int i = list.childCount - 1; i >= 0; i--)
            {
                var child = list.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
            int n = 0;
            foreach (string resource in facts.Keys.ToList()) GoodRow(reg, at, resource, n++ % 2 == 1);
        }

        void GoodRow(ScenarioPersister reg, IDepot at, string resource, bool stripe)
        {
            bool open = resource == openGood;
            var row = new HsRow(list, stripe, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            HsButton.Create(row.T, open ? "-" : "+", () => Toggle(resource), false, SignWidth);
            row.Label(KerbinContracts.Title(resource), NameWidth, HsStyle.SizeTable, HsStyle.Birch, open);
            var pay = row.Number(PayWidth);
            var next = row.Label("", -1);
            refreshers.Add(() =>
            {
                var f = facts[resource];
                HsUi.Set(pay, f.Signed > 0 ? Money(FinanceScenario.ContractsOn ? f.Pay : 0) : "");
                // a module not open yet: the way to it instead of a number (unless the good is mined already)
                bool closed = f.Science > 0 && f.Mined == 0;
                HsUi.Set(next, closed ? L("Closed", f.Node, NumberFormat.Whole(f.Science, Ru)) : f.Gains.Count > 0 ? GainText(f.Gains[0]) : "", closed ? HsStyle.Lichen : HsStyle.Birch);
                state.Add($"{(open ? "-" : "+")} {resource}: {pay.text} | {next.text}");
            });
            if (open) Opened(reg, at, resource);
        }

        /// <summary>«добытчик (Муна) +46 998».</summary>
        static string GainText(ModuleGain g)
        {
            string name = Localizer.TryGetStringByTag("#LOC_Homestead_Contracts_Mod_" + g.Key, out string own) ? own
                : Localizer.TryGetStringByTag("#LOC_Homestead_RECIPE_" + g.Key, out string recipe) ? recipe : g.Key;
            var body = FlightGlobals.GetBodyByName(g.Body);
            string where = body == null || Discovery.Discoveries.Hidden(body) ? g.Body : body.displayName.LocalizeRemoveGender();
            return L("Gain", name, g.Orbit ? L("AtOrbit", where) : where, Plus(g.PerMonth));
        }

        void Opened(ScenarioPersister reg, IDepot at, string resource)
        {
            var box = HsUi.Vertical(list, "open", HsStyle.Step, new RectOffset((int)Indent, 0, HsStyle.Step, HsStyle.GroupGap));
            HsUi.Layout(box, -1, -1, 1);
            TextMeshProUGUI Line() => Wrapped(box.transform, HsStyle.SizeTable, HsStyle.Birch);
            var about = Line();
            var gains = Line();
            var can = new HsRow(box.transform, false, HsStyle.FieldHeight + HsStyle.Step / 2).FlushRight();
            var canText = can.Label("", -1);
            var field = HsField.Create(can.T, FieldWidth).AsDecimal();
            field.Text = typed.TryGetValue(resource, out string had) ? had : "";
            can.Label(L("Unit"), UnitWidth, HsStyle.SizeTable, HsStyle.Lichen);
            HsButton.Create(can.T, L("All"), () => TypeAll(resource, field), false, ButtonWidth);
            var sign = HsButton.Create(can.T, L("Sign"), () => AskSign(at, resource, Steps(resource, field.Text)), true, ButtonWidth);
            var forecast = Line();
            var lies = Line();
            var keep = Line();
            var route = Line();
            refreshers.Add(() =>
            {
                var f = facts[resource];
                var g = f.Good;
                double days = KerbinContracts.MonthDays;
                typed[resource] = field.Text;
                // 1: what is signed, or what the good is for; the metal of the crater's drill first (ЗК22: it is the main use of it)
                string text = f.Signed > 0 ? L("Signed", KerbinContracts.Grams(g, f.Signed), Money(FinanceScenario.ContractsOn ? f.Pay : 0), NumberFormat.Whole(100 * ExportMath.PriceShare(g, f.Signed, days), Ru))
                    : Localizer.TryGetStringByTag("#LOC_Homestead_Contracts_About_" + resource, out _) ? L("About_" + resource, ExportFacts.BodiesOf(resource)) : "";
                if (Localizer.TryGetStringByTag("#LOC_Homestead_Contracts_Extra_" + resource, out _)) text = L("Extra_" + resource, ExportFacts.MetalOf(resource)) + "\n" + text;
                Write("about", about, text, HsStyle.Birch);
                // 2: the main number — one more module, on top of everything mined already
                Write("gains", gains, f.Gains.Count == 0 ? "" : L(f.Gains[0].First ? "GainsFirst" : "Gains", string.Join("; ", f.Gains.Select(GainText).ToArray())), HsStyle.Birch);
                // 3: signing
                bool may = at != null && f.Limit > 0;
                HsUi.Show(can.Group, may);
                int steps = Steps(resource, field.Text);
                if (may)
                {
                    HsUi.Set(canText, L("CanSign", KerbinContracts.Amount(g, f.Limit)));
                    state.Add("can: " + canText.text);
                    bool good = steps > 0 && steps <= f.Limit;
                    field.SetInvalid(field.Text.Length > 0 && !good);
                    sign.SetEnabled(good && FinanceScenario.ContractsOn, FinanceScenario.ContractsOn ? L(steps > f.Limit ? "TooMuch" : "BadAmount", KerbinContracts.Amount(g, f.Limit)) : L("Off"));
                }
                string say = at == null ? "" : f.Free == 0 ? (f.Science > 0 && f.Mined == 0 ? "" : L("NothingFree"))
                    : steps > 0 && steps <= f.Limit ? f.Free == steps ? L("ForecastAll", Plus(ExportMath.Gain(g, f.Signed, steps, days))) : L("Forecast", Plus(ExportMath.Gain(g, f.Signed, steps, days)), KerbinContracts.Amount(g, f.Free - steps)) : "";
                bool loss = f.Free > 0 && f.Limit < f.Free;
                if (loss) say = (say.Length > 0 ? say + "\n" : "") + KerbinContracts.LossText(g, f.Signed, f.Limit, f.Free, f.WayPerKg, false);
                Write("forecast", forecast, say, loss ? HsStyle.Ember : HsStyle.Birch);
                // 4: what lies elsewhere and is on its way
                string more = f.Elsewhere.Count == 0 ? "" : L("Lies", string.Join("; ", f.Elsewhere.Take(3).Select(e => Key(e.Key) + " " + KerbinContracts.Amount(g, e.Value)).ToArray()));
                if (f.OnWay > f.Coming) more += (more.Length > 0 ? "\n" : "") + L("OnWayElse", KerbinContracts.Amount(g, f.OnWay - f.Coming));
                if (f.Coming > 0) more += (more.Length > 0 ? "\n" : "") + L("OnWay", KerbinContracts.Amount(g, f.Coming),
                    NumberFormat.Number(Math.Max(0, (f.ArrivesUT - Planetarium.GetUniversalTime()) / Routes.Fleets.DaySeconds), 1, Ru));
                Write("lies", lies, more, HsStyle.Lichen);
                // 5: what one's own station would want of it
                Write("keep", keep, f.Mined > 0 ? KeepText(g) : "", HsStyle.Lichen);
                // 6: the route
                bool dear = false;
                string way = at == null ? "" : RouteText(reg, at, resource, may ? f.Limit : 0, out dear);
                Write("route", route, way, dear ? HsStyle.Ember : HsStyle.Lichen);
            });
        }

        /// <summary>ЗК13: «Оставьте себе 2,5 г в сутки…» — only of a good a power station burns.</summary>
        static string KeepText(Good g)
        {
            var station = ExportFacts.StationOf(g.Resource);
            if (station == null) return "";
            double mw = station.Module.Recipe.OutputIngredients[Solar.SolarSites.PowerResource] / 1000d;
            return L("Keep", station.Module.Option?.DisplayName ?? station.Module.Title, NumberFormat.Number(mw, mw == Math.Floor(mw) ? 0 : 1, Ru),
                KerbinContracts.Grams(g, station.Module.Recipe.InputIngredients[g.Resource]));
        }

        /// <summary>ЗК22: the routes that bring the good here. Those that carry nothing but goods of the contracts are said with their money; <paramref name="dear"/> — they cost more than
        /// all contracts of this base bring, with <paramref name="more"/> steps of this good, all that may be signed of the others, and what is on its way here.</summary>
        string RouteText(ScenarioPersister reg, IDepot at, string resource, int more, out bool dear)
        {
            var all = reg.ContractRoutes(at.Body, at.Biome);
            var routes = all.Where(r => r.Route.GetResources().TryGetValue(resource, out int n) && n > 0).ToList();
            double cost = all.Where(r => r.Alone && !double.IsNaN(r.PerMonth)).Sum(r => r.PerMonth);
            double left = reg.ContractPayAt(at.Body, at.Biome) - cost
                          + facts.Values.Sum(x => ExportMath.Gain(x.Good, x.Signed, (x.Good.Resource == resource ? more : x.Limit) + x.Coming, KerbinContracts.MonthDays));
            dear = cost > 0 && left < 0;
            if (routes.Count == 0)
            {
                dear = false;
                return "";
            }
            string From(IEnumerable<ScenarioPersister.ContractRoute> rs) => string.Join(", ", rs.Select(r => r.Route.OriginBody + ":" + r.Route.OriginBiome).ToArray());
            var lines = new List<string>();
            var alone = routes.Where(r => r.Alone).ToList();
            if (alone.Count > 0) lines.Add(L("RouteAlone", From(alone), Money(alone.Where(r => !double.IsNaN(r.PerMonth)).Sum(r => r.PerMonth))));
            if (alone.Count < routes.Count) lines.Add(L("RouteShared", From(routes.Where(r => !r.Alone))));
            if (dear) lines.Add(L("RouteDear", Plus(left)));
            return string.Join("\n", lines.ToArray());
        }

        // ------------------------------------------------------------------ the amount

        /// <summary>Steps a day of the grams typed; −1 — not a number. What the player read as «45 г» and typed so is all of it, though it is 44.958.</summary>
        int Steps(string resource, string text)
        {
            var f = facts[resource];
            text = (text ?? "").Replace(" ", "").Replace(NumberFormat.Nbsp.ToString(), "").Replace(',', '.');
            if (!double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double grams)) return -1;
            double steps = Math.Round(grams / (f.Good.StepKg * 1000), MidpointRounding.AwayFromZero);
            if (!(steps >= 0) || steps > int.MaxValue) return -1;
            return steps > f.Limit && f.Limit > 0 && KerbinContracts.Grams(f.Good, steps) == KerbinContracts.Grams(f.Good, f.Limit) ? f.Limit : (int)steps;
        }

        void TypeAll(string resource, HsField field)
        {
            var f = facts[resource];
            string text = (f.Limit * f.Good.StepKg * 1000).ToString("0.###", CultureInfo.InvariantCulture);
            field.Text = Ru ? text.Replace('.', ',') : text;
            Refresh();
        }

        void Toggle(string resource)
        {
            openGood = openGood == resource ? null : resource;
            Refresh();
        }

        // ------------------------------------------------------------------ the signature

        /// <summary>ЗК10: the question before the signature — for ever; what it brings, and the route that stays.</summary>
        void AskSign(IDepot at, string resource, int steps)
        {
            if (at == null || steps <= 0) return;
            var reg = Routes.Fleets.Registry;
            var f = facts[resource];
            string body = at.Body, biome = at.Biome, title = KerbinContracts.Title(resource);
            string text = L("Ask", KerbinContracts.Grams(f.Good, steps), title, Plus(ExportMath.Gain(f.Good, f.Signed, steps, KerbinContracts.MonthDays)), Key(at));
            string way = RouteText(reg, at, resource, steps, out _);
            if (way.Length > 0) text += "\n\n" + way;
            CloseDialog();
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog(DialogName, TextLayout.Indented(text), L("AskTitle"), HighLogic.UISkin, QuestionWidth,
                    new DialogGUIButton(L("AskYes"), () =>
                    {
                        dialog = null;
                        string said = KerbinContracts.Sign(body, biome, resource, steps, out bool changed);
                        Say(said);
                        if (changed)
                        {
                            typed.Remove(resource);
                            signature = null;   // the field is built anew, empty
                        }
                        Refresh();
                    }),
                    new DialogGUIButton(L("AskNo"), () => dialog = null)),
                false, HighLogic.UISkin);
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Exports.ExportsWindow)

        /// <summary>Test (MCP): the window opened, and what it shows.</summary>
        public static string McpShow()
        {
            Show();
            return McpState();
        }

        public static string McpState() => instance?.window == null || !instance.window.Visible ? "closed" : string.Join("\n", instance.state.ToArray());

        /// <summary>Test (MCP): «open» resource — its sign; «base» body:biome; «type» grams — into the open good's field; «all» — «Всё свободное»; «sign» — the question (answer it by
        /// dialog_choose «HomesteadContracts»); «close».</summary>
        public static string McpPress(string what, string arg)
        {
            var w = instance;
            if (w?.window == null || !w.window.Visible) return "closed";
            var field = w.list.GetComponentInChildren<HsField>();
            var at = w.Base(Routes.Fleets.Registry, Homes(Routes.Fleets.Registry));
            switch (what)
            {
                case "open": w.Toggle(arg); break;
                case "base": w.pickedBase = arg; w.Refresh(); break;
                case "type": if (field == null) return "no field"; field.Text = arg; w.Refresh(); break;
                case "all": if (field == null) return "no field"; w.TypeAll(w.openGood, field); break;
                case "sign": if (field == null) return "no field"; w.AskSign(at, w.openGood, w.Steps(w.openGood, field.Text)); break;
                case "close": w.window.Close(); return "closed";
                default: return "no such word «" + what + "» (open, base, type, all, sign, close)";
            }
            return McpState();
        }
    }
}
