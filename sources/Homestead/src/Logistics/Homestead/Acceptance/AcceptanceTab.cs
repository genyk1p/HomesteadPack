using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Acceptance.Core;
using Homestead.ColonyUI;
using Homestead.UI;
using TMPro;
using UnityEngine;

namespace Homestead.Acceptance
{
    /// <summary>
    /// The tab «Приёмка» of the colonies window in flight (todo/accept-tz.md, ПМ17): the node and what it would take the active ship
    /// for, what is in the way, «Начать замер» (or only a trial one); the measurement going; its result with «Принять». The house
    /// rule (homestead-ui): the state in words, numbers right, Ember — only what must be put right.
    /// </summary>
    public class AcceptanceTab : ColonyTab
    {
        const float ValueWidth = 130, StepWidth = 110, ButtonWidth = 170, FieldWidth = 110;
        /// <summary>The ship and its node are looked at again this often, real seconds: the checks of the joining go over the node's
        /// streams and routes.</summary>
        const float LookEvery = 2;

        static string L(string key, params object[] args) => AcceptanceRun.L(key, args);
        static bool Ru => ColonyWindow.Ru;

        public override string Id => "accept";
        public override string Name => L("Tab");

        enum Kind { Header, Text, Warning, Row, Note, Gap }

        struct Line
        {
            public Kind Kind;
            public string Label, Value, Steps;
        }

        sealed class Shown
        {
            public TextMeshProUGUI Label, Value, Steps;
        }

        /// <summary>The ship before a measurement, as last looked at.</summary>
        sealed class Look
        {
            public float At;
            public Guid Ship;
            public int KW;
            public ShipFacts Facts;
            public JoinPlan Plan;
            /// <summary>In the way of any measurement, and of the joining.</summary>
            public List<string> Why, JoinWhy;
            public float Rate;
            public List<string> Processes;
            /// <summary>The measure for its gas scoop; null — no scoop is on. The node's power, kW, it could have.</summary>
            public AnalogRecipe Scoop;
            public int FreeKW;
        }

        TextMeshProUGUI title, powerMax;
        RectTransform rows;
        HsRow powerRow;
        HsField power;
        HsButton main, second, third;
        readonly List<Line> lines = new List<Line>();
        readonly List<Shown> shown = new List<Shown>();
        string signature;
        Look look;
        /// <summary>The ship the power field was filled for (its most power at first).</summary>
        Guid powerOf;
        bool powerAtZero;
        /// <summary>The player wrote the power himself: a scoop's own number does not go over it.</summary>
        bool powerTyped, declaring;
        ShipJoining.Verdict verdict;
        JoinPlan resultPlan;
        float verdictAt = -100;

        public override void Build(Transform body)
        {
            var t = Section(body);
            title = HsUi.Text(t, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Gap(t, HsStyle.Step);
            powerRow = new HsRow(t, false, HsStyle.FieldHeight + HsStyle.Step);
            powerRow.Label(L("Declare"), 190);
            power = HsField.Create(powerRow.T, FieldWidth);
            power.Changed += () =>
            {
                look = null;
                if (!declaring) powerTyped = true;
            };
            powerMax = powerRow.Label("", -1, HsStyle.SizeLabel, HsStyle.Lichen);
            rows = (RectTransform)HsUi.Vertical(t, "lines", 0).transform;
            HsUi.Layout(rows, -1, -1, 1);
            HsUi.Gap(t, HsStyle.Pad);
            var buttons = new HsRow(t, false, HsStyle.ButtonHeight);
            main = HsButton.Create(buttons.T, "", () => Say(PressMain()), true, ButtonWidth);
            second = HsButton.Create(buttons.T, "", () => Say(PressSecond()), false, ButtonWidth);
            third = HsButton.Create(buttons.T, L("Drop"), () => AcceptanceRun.End(MeasureFail.Cancelled), false, ButtonWidth);
            buttons.Label("", -1);
        }

        static void Say(string why)
        {
            if (!string.IsNullOrEmpty(why)) Messenger.DisplayMessage(why);
        }

        static bool Going => AcceptanceRun.Measuring;
        static bool Result => AcceptanceRun.Current != null && !AcceptanceRun.Measuring;

        // ------------------------------------------------------------------ looking

        int DeclaredKW() => int.TryParse(UI.Core.GroupedInput.Digits(power.Text), out int kW) ? kW : 0;

        void Declare(int kW)
        {
            declaring = true;
            power.Text = kW.ToString(System.Globalization.CultureInfo.InvariantCulture);
            declaring = false;
        }

        /// <summary>СГ12: the power a node has free for the scoop; no node here — as if it had enough.</summary>
        static int FreePower(ShipFacts f) => f.Depot == null ? int.MaxValue
            : Waste.WasteSites.Available(f.Depot, AnalogRecipe.Power) + Roads.RoadPosts.SpareFor(f.Depot, AnalogRecipe.Power, new string[0]);

        Look LookAt(Vessel v)
        {
            if (v == null) return null;
            if (look != null && look.Ship == v.id && Time.realtimeSinceStartup - look.At < LookEvery) return look;
            var l = new Look { At = Time.realtimeSinceStartup, Ship = v.id, Why = AcceptanceRun.Refusals(v), JoinWhy = new List<string>(), Processes = new List<string>() };
            if (AcceptanceRun.Unavailable() == null && v.loaded && !v.isEVA && v.state != Vessel.State.DEAD)   // joined: it is the colony's now
            {
                l.Facts = ShipFacts.Of(v);
                var running = AcceptanceRun.RunningNow(v);
                l.Scoop = AcceptanceRun.ScoopOf(l.Facts);
                if (powerOf != v.id) powerTyped = false;
                if (l.Scoop != null)
                {
                    // СГ12: as little as the node leaves the ship to give; anew when the node's free power changes
                    l.FreeKW = FreePower(l.Facts);
                    int own = JoinRules.ScoopPower(l.Facts.DryT, l.Facts.Power?.Recipe, l.Scoop, l.Facts.Scoop.GasT, l.FreeKW);
                    if (!powerTyped && DeclaredKW() != own) Declare(own);
                    powerOf = v.id;
                    powerAtZero = false;
                }
                // the most the ship's mass holds — but a plant aboard needs that mass itself: nothing until the player says
                else if ((powerOf != v.id || powerAtZero) && l.Facts.MaxKW > 0)
                {
                    powerOf = v.id;
                    powerAtZero = false;
                    Declare(running.Count > 0 ? 0 : l.Facts.MaxKW);
                }
                else if (powerOf != v.id)
                {
                    powerOf = v.id;
                    powerAtZero = true;   // no reactor runs yet
                }
                l.KW = Math.Min(DeclaredKW(), l.Facts.MaxKW);
                l.Plan = AcceptanceRun.PlanBefore(l.Facts, l.KW);
                l.Why.AddRange(AcceptanceRun.FuelRefusals(l.Facts, l.KW));
                l.JoinWhy = AcceptanceRun.JoinRefusals(l.Facts, l.KW);
                l.Rate = TimeWarp.fetch.warpRates[AcceptanceRun.RateFor(v)];
                l.Processes = running.Select(AcceptanceRun.ProcessTitle).Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList();
            }
            return look = l;
        }

        void Add(Kind kind, string label, string value = null, string steps = null) =>
            lines.Add(new Line { Kind = kind, Label = label, Value = value, Steps = steps });

        static string Whole(double v) => UI.Core.NumberFormat.Number(v, 0, Ru);
        static string Money(double v) => L("Funds", Whole(v));
        static string KW(double v) => L("KW", Whole(v));

        /// <summary>Game seconds as «13,2 ч» (hours — the model's measure of a trial).</summary>
        static string Hours(double s) => L("Hours", UI.Core.NumberFormat.Number(s / 3600, 1, Ru));

        /// <summary>Real seconds: «47 с», «8 мин».</summary>
        static string Real(double s) => s < 90 ? L("Seconds", Whole(Math.Ceiling(s))) : L("Minutes", Whole(Math.Ceiling(s / 60)));

        // ------------------------------------------------------------------ before

        void FillBefore(Vessel v)
        {
            var l = LookAt(v);
            string ended = AcceptanceRun.LastEnd(v);
            if (ended != null)
            {
                Add(Kind.Warning, L("Ended", ended));
                Add(Kind.Gap, "");
            }
            if (l == null || l.Facts == null)
            {
                foreach (var w in l?.Why ?? new List<string>()) Add(Kind.Warning, w);
                return;
            }
            var f = l.Facts;
            Add(Kind.Row, L("Node"), f.Depot != null ? f.Node : L("NoNodeHere"));
            Add(Kind.Row, L("DryMass"), L("Tonnes", UI.Core.NumberFormat.Number(f.DryT, 1, Ru)));
            if (f.Power != null)
            {
                Add(Kind.Row, L("Reactor"), Trials.FieldTrials.RecipeTitle(f.Power.Recipe.Key));
                double share = f.Running.Select(r => KspieSide.PowerShare(r)).DefaultIfEmpty(1).Min();
                if (share < 0.995) Add(Kind.Row, L("PowerShare"), Whole(100 * share) + " %");
            }
            foreach (var p in l.Processes) Add(Kind.Row, L("Process"), p);
            if (l.Scoop != null) FillScoop(l);
            if (l.KW > 0 || l.Scoop != null)
            {
                FillPlan(l.Plan, "WillTake", "WillGive");
                FillCrew(v);
                Add(Kind.Row, L("Pay"), Money(l.Plan.Pay), L("OfPrice", Whole(l.Plan.ModulesPrice)));
            }
            if (l.Processes.Count > 0 && l.Scoop == null) Add(Kind.Note, L("ProcessNote"));
            if (l.Processes.Count > 0 && l.Scoop == null && l.KW > 0) Add(Kind.Note, L("ProcessShare", Whole(100 * Math.Max(0, 1 - l.Plan.MassT / Math.Max(1e-9, f.DryT)))));

            if (l.Why.Count > 0 || l.JoinWhy.Count > 0)
            {
                Add(Kind.Gap, "");
                Add(Kind.Header, L("Before"));
                foreach (var w in l.Why.Concat(l.JoinWhy).Distinct()) Add(Kind.Warning, w);
            }
            Add(Kind.Gap, "");
            Add(Kind.Header, L("How"));
            Add(Kind.Row, L("Takes"), Hours(AcceptanceRun.Length));
            Add(Kind.Row, L("Real"), Real(AcceptanceRun.Length / l.Rate), "×" + Whole(l.Rate));
            if (v.GetCrewCount() > 0)
                foreach (var s in AcceptanceRun.CrewSupplies(v, AcceptanceRun.Length))
                    if (s.Have >= s.Need) Add(Kind.Row, L("CrewNeeds", AcceptanceRun.Title(s.Resource)), AcceptanceRun.Amount(s.Need), L("Of", AcceptanceRun.Amount(s.Have)));
            string alarm = AcceptanceRun.AlarmAhead(out double inSeconds);
            if (alarm != null) Add(Kind.Warning, L("Alarm", alarm, Hours(inSeconds)));
            if (AcceptanceConfig.ProfileGone != null) Add(Kind.Warning, L("ProfileGone", AcceptanceConfig.ProfileGone));
            Add(Kind.Note, L("HowNote"));
        }

        static string Tonnes(double t) => L("Tonnes", UI.Core.NumberFormat.Number(t, t < 10 ? 1 : 0, Ru));
        static string MW(double kW) => UI.Core.NumberFormat.Number(kW / 1000, kW < 10000 ? 1 : 0, Ru);
        /// <summary>Funds to three figures: «1 100 000 Кр.».</summary>
        static string About(double v) => Money(v < 1000 ? v : Math.Round(v / Math.Pow(10, Math.Floor(Math.Log10(v)) - 2)) * Math.Pow(10, Math.Floor(Math.Log10(v)) - 2));

        /// <summary>A point of a list, «• …»: its next lines go under its text.</summary>
        static string Point(string key, params object[] args) => "•<indent=1em>" + L(key, args).Substring(2) + "</indent>";

        /// <summary>СГ12, СГ21: what the node would take the scoop for, by where its energy comes from — before the time is spent on a measurement.</summary>
        void FillScoop(Look l)
        {
            var f = l.Facts;
            JoinPlan By(int kW) => AcceptanceRun.PlanBefore(f, kW);
            double Gas(JoinPlan p) => p.Out.Sum(o => o.Value * AcceptanceRun.StepKg(o.Key)) / 1000;
            double OfNode(JoinPlan p) => p.In.TryGetValue(AnalogRecipe.Power, out int kW) ? kW : 0;
            Add(Kind.Gap, "");
            Add(Kind.Text, L("ScoopCollects", Tonnes(f.Scoop.GasT)));
            Add(Kind.Text, L("ScoopLess"));
            Add(Kind.Gap, "");
            Add(Kind.Text, L("ScoopReal", Tonnes(f.DryT)));
            var node = By(0);
            Add(Kind.Text, Point("ScoopFromNode", Tonnes(Gas(node)), MW(OfNode(node)), About(node.Pay)));
            if (f.Power != null)
            {
                int kW = JoinRules.ScoopPower(f.DryT, f.Power.Recipe, l.Scoop, f.Scoop.GasT, 0);
                double reactor = kW * f.Power.Recipe.KgPerKW / 1000;
                var own = By(kW);
                Add(Kind.Text, Point("ScoopOwn", Tonnes(Gas(own)), MW(kW), Tonnes(reactor), Tonnes(Math.Max(0, f.DryT - reactor)), About(own.Pay)));
                if (l.FreeKW >= 50 && l.FreeKW < OfNode(node))   // less is «0.0 MW»
                {
                    var both = By(JoinRules.ScoopPower(f.DryT, f.Power.Recipe, l.Scoop, f.Scoop.GasT, l.FreeKW));
                    Add(Kind.Text, Point("ScoopBoth", Tonnes(Gas(both)), MW(l.FreeKW), About(both.Pay)));
                }
            }
            Add(Kind.Text, L("ScoopMore"));
            if (KSP.Localization.Localizer.TryGetStringByTag("#LOC_Homestead_Accept_ScoopFor_" + f.Body, out string words)) Add(Kind.Note, words);
        }

        static int Crew(Vessel v) => v != null ? v.GetCrewCount() : 0;

        /// <summary>The kerbals go to live in the node: it needs room and supplies for them over the plan's (Homestead_CrewModule).</summary>
        void FillCrew(Vessel v)
        {
            if (Crew(v) > 0) Add(Kind.Row, L("CrewJoins"), Whole(Crew(v)));
        }

        /// <summary>What the node gives and gets by a plan, steps a day (Power in kW).</summary>
        void FillPlan(JoinPlan p, string takes, string gives)
        {
            foreach (bool input in new[] { true, false })
            {
                var side = input ? p.In : p.Out;
                if (side.Count == 0) continue;
                Add(Kind.Gap, "");
                Add(Kind.Header, L(input ? takes : gives), L("NodeSteps"));
                foreach (var x in side.OrderBy(x => x.Key == AnalogRecipe.Power ? 0 : 1).ThenBy(x => ShipJoining.StreamTitle(x.Key), StringComparer.CurrentCulture))
                    Add(Kind.Row, x.Key == AnalogRecipe.Power ? L("PowerStream") : ShipJoining.StreamTitle(x.Key), x.Key == AnalogRecipe.Power ? KW(x.Value) : HomesteadUnits.Format(x.Value));
            }
        }

        // ------------------------------------------------------------------ going

        void FillGoing()
        {
            var m = AcceptanceRun.Current;
            Add(Kind.Text, L("Phase_" + m.Phase, Whole(m.PhaseLength > 0 ? 100 * m.PhaseSeconds / m.PhaseLength : 0)));
            Add(Kind.Row, L("Progress"), Whole(100 * m.Progress) + " %", "×" + Whole(TimeWarp.CurrentRate));
            var e = m.Energy;
            if (e != null && e.Room > 0) Add(Kind.Row, AcceptanceRun.Title(e.Name), Whole(100 * e.Last / e.Room) + " %");
            if (AcceptanceRun.Load != null) Add(Kind.Row, L("LoadNow"), KW(AcceptanceRun.DeclaredKW * AcceptanceRun.Load.LastShare), L("Of", Whole(AcceptanceRun.DeclaredKW)));
            FillFlows(m);
            Add(Kind.Note, L("GoingNote"));
        }

        /// <summary>The station's inputs and outputs as measured: units of the game a day.</summary>
        void FillFlows(Measurement m)
        {
            var flows = m.Ledgers.Values.Where(l => !l.Energy).Select(l => new { l, day = m.PerDay(l) })
                .Where(x => Math.Abs(x.day) > 1e-6 * Math.Max(1, x.l.Room) || Math.Abs(x.day) > 1e-9 && x.l.Swapped).ToList();
            foreach (bool input in new[] { true, false })
            {
                var part = flows.Where(x => x.l.Swapped || x.l.Fuel && x.day > 0).Where(x => x.day < 0 == input)
                    .OrderBy(x => AcceptanceRun.Title(x.l.Name), StringComparer.CurrentCulture).ToList();
                if (part.Count == 0) continue;
                Add(Kind.Gap, "");
                Add(Kind.Header, L(input ? "Inputs" : "Outputs"), L("PerDay"));
                foreach (var x in part) Add(Kind.Row, AcceptanceRun.Title(x.l.Name), AcceptanceRun.Amount(Math.Abs(x.day)));
            }
            var other = flows.Where(x => !x.l.Swapped && !x.l.Fuel && x.day > 0 && !AcceptanceConfig.IsCrewOnly(x.l.Name)).Select(x => AcceptanceRun.Title(x.l.Name)).ToArray();
            if (other.Length > 0) Add(Kind.Note, L("NotOfModel", string.Join(", ", other)));
            // a gas of the scoop held by the ship's mass and not by its tank: a bigger tank would give nothing
            bool ByTank(ResourceLedger l)
            {
                if (!AcceptanceRun.IsScoopGas(l.Name)) return true;
                if (!Result || resultPlan == null || !AcceptanceRun.InSteps(l.Name, m.PerDay(l), out string name, out double steps)) return false;
                resultPlan.Out.TryGetValue(name, out int counted);
                return counted >= Math.Floor(steps) - 1;
            }
            var topped = m.Ledgers.Values.Where(l => l.Topped && ByTank(l)).Select(l => AcceptanceRun.Title(l.Name)).OrderBy(x => x, StringComparer.CurrentCulture).ToArray();
            if (topped.Length > 0) Add(Kind.Warning, L("Topped", string.Join(", ", topped)));
        }

        // ------------------------------------------------------------------ the result

        void FillResult()
        {
            var m = AcceptanceRun.Current;
            Add(Kind.Text, L("ResultDone"));
            if (AcceptanceRun.DeclaredKW > 0) Add(Kind.Row, L("Holds"), KW(AcceptanceRun.DeclaredKW));
            var e = m.Energy;
            if (e != null && e.Room > 0) Add(Kind.Row, L("EnergyLow"), Whole(100 * m.EnergyLow) + " %");
            // the flows ask what of them counts; a trial measurement counts nothing
            if (AcceptanceRun.Trial) resultPlan = null;
            else Judge();
            FillFlows(m);
            if (AcceptanceRun.DeclaredKW <= 0 && m.Ledgers.Values.All(l => l.Energy || Math.Abs(m.PerDay(l)) < 1e-9)) Add(Kind.Note, L("NoFlows"));
            if (AcceptanceRun.Trial)
            {
                Add(Kind.Gap, "");
                Add(Kind.Note, L("TrialNote"));
                return;
            }
            var p = resultPlan;
            if (AcceptanceRun.ScoopOf(AcceptanceRun.Facts) != null)
            {
                Add(Kind.Gap, "");
                Add(Kind.Text, L("ScoopCounted", Tonnes(AcceptanceRun.Facts.Scoop.GasT), Tonnes(p.Out.Sum(o => o.Value * AcceptanceRun.StepKg(o.Key)) / 1000)));
            }
            else if (p.Share < 1 - 1e-6)
            {
                Add(Kind.Gap, "");
                Add(Kind.Note, L("MassHolds", Whole(100 * p.Share)));
            }
            FillPlan(p, "WillTake", "WillGive");
            FillCrew(AcceptanceRun.Ship);
            if (p.ProcessKW > p.RecipeKW * 1.01 + 1) Add(Kind.Note, L("EnergyMeasured", Whole(p.ProcessKW), Whole(p.RecipeKW)));
            if (p.NotCounted.Count > 0) Add(Kind.Note, L("NotCounted", string.Join(", ", p.NotCounted.Select(AcceptanceRun.Title).ToArray())));
            Add(Kind.Gap, "");
            Add(Kind.Row, L("Pay"), Money(p.Pay), L("OfPrice", Whole(p.ModulesPrice)));
            Add(Kind.Note, L("ForGood"));
            if (verdict.Ok) return;
            Add(Kind.Gap, "");
            Add(Kind.Header, L("InTheWay"));
            foreach (var w in verdict.Why) Add(Kind.Warning, w);
        }

        void Judge()
        {
            if (verdict != null && Time.realtimeSinceStartup - verdictAt < LookEvery) return;
            verdictAt = Time.realtimeSinceStartup;
            verdict = AcceptanceRun.ResultVerdict(out resultPlan);
        }

        // ------------------------------------------------------------------ the rows

        public override bool Refresh()
        {
            var v = FlightGlobals.ActiveVessel;
            lines.Clear();
            if (!Result) verdict = null;
            if (Going) FillGoing();
            else if (Result) FillResult();
            else FillBefore(v);
            HsUi.Set(title, v == null ? L("NoShip") : v.vesselName);

            bool before = !Going && !Result && look?.Facts?.Power != null;
            bool changed = powerRow.Group.gameObject.activeSelf != before;
            HsUi.Show(powerRow.Group, before);
            if (before)
            {
                HsUi.Set(powerMax, L(look.Scoop != null ? "ScoopDeclareMax" : "DeclareMax", Whole(look.Facts.MaxKW)));
                power.SetInvalid(DeclaredKW() > look.Facts.MaxKW);
            }
            string sig = string.Join("|", lines.Select(l => l.Kind + (l.Value != null ? "v" : "") + (l.Steps != null ? "s" : "")).ToArray());
            if (sig != signature)
            {
                Rebuild();
                changed = true;
            }
            signature = sig;
            for (int i = 0; i < lines.Count; i++)
            {
                HsUi.Set(shown[i].Label, lines[i].Label);
                HsUi.Set(shown[i].Value, lines[i].Value);
                HsUi.Set(shown[i].Steps, lines[i].Steps);
            }
            Buttons();
            return changed;
        }

        void Buttons()
        {
            if (Going)
            {
                main.SetText(L("Cancel"));
                main.SetEnabled(true);
            }
            else if (Result)
            {
                main.SetText(L(AcceptanceRun.Trial ? "Repeat" : "Accept"));
                bool ok = AcceptanceRun.Trial || verdict != null && verdict.Ok;
                main.SetEnabled(ok, ok ? null : string.Join("\n", verdict?.Why.ToArray() ?? new string[0]));
                second.SetText(L("Repeat"));
                second.SetEnabled(true);
            }
            else
            {
                var why = look == null ? new List<string> { L("NoShip") } : look.Why.Concat(look.JoinWhy).Distinct().ToList();
                main.SetText(L("Start"));
                main.SetEnabled(why.Count == 0, string.Join("\n", why.ToArray()));
                second.SetText(L("StartTrial"));
                bool can = look != null && look.Why.Count == 0;
                second.SetEnabled(can, can ? null : string.Join("\n", look?.Why.ToArray() ?? new[] { L("NoShip") }));
                if (can) second.SetTip(L("StartTrialTip"));
            }
            HsUi.Show(second, !Going && !(Result && AcceptanceRun.Trial));
            HsUi.Show(third, Result);
        }

        void Rebuild()
        {
            for (int i = rows.childCount - 1; i >= 0; i--)
            {
                var child = rows.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
            shown.Clear();
            int stripe = 0;
            foreach (var l in lines)
            {
                var s = new Shown();
                shown.Add(s);
                switch (l.Kind)
                {
                    case Kind.Gap:
                        HsUi.Gap(rows, HsStyle.Pad);
                        stripe = 0;
                        break;
                    case Kind.Header:
                    case Kind.Row:
                        bool head = l.Kind == Kind.Header;
                        if (head) stripe = 0;
                        var row = new HsRow(rows, !head && stripe++ % 2 == 1);
                        float size = head ? HsStyle.SizeLabel : HsStyle.SizeTable;
                        var color = head ? HsStyle.Lichen : HsStyle.Birch;
                        s.Label = row.Label("", -1, size, color);
                        // a value with nothing after it may be words (a recipe's name): it takes both columns
                        s.Value = row.Number(l.Steps == null ? ValueWidth + StepWidth + HsStyle.ColGap + 60 : ValueWidth, size, color);
                        if (l.Steps != null) s.Steps = row.Number(StepWidth, size, color);
                        break;
                    default:
                        s.Label = HsUi.Text(rows, "", l.Kind == Kind.Note ? HsStyle.SizeNote : HsStyle.SizeTable,
                            l.Kind == Kind.Warning ? HsStyle.Ember : l.Kind == Kind.Note ? HsStyle.Lichen : HsStyle.Birch);
                        break;
                }
            }
        }

        // ------------------------------------------------------------------ the buttons

        string Begin(bool trial)
        {
            if (AcceptanceRun.Current != null) AcceptanceRun.End(MeasureFail.Cancelled);   // the result goes, its measurement is repeated
            string no = AcceptanceRun.Begin(FlightGlobals.ActiveVessel, trial, DeclaredKW());
            look = null;
            return no;
        }

        string PressMain()
        {
            if (Going)
            {
                AcceptanceRun.End(MeasureFail.Cancelled);
                return null;
            }
            if (!Result) return Begin(false);
            if (AcceptanceRun.Trial) return Begin(true);
            AskAccept();
            return null;
        }

        string PressSecond() => Begin(!Result);

        public override void Closed()
        {
            if (asked != null) asked.Dismiss();
            asked = null;
        }

        PopupDialog asked;

        /// <summary>The last question: the ship goes for good. Several ways of the waste — which (Е4).</summary>
        void AskAccept()
        {
            verdictAt = -100;
            Judge();
            if (!verdict.Ok)
            {
                Say(string.Join("\n", verdict.Why.ToArray()));
                return;
            }
            var ways = verdict.Wastes;
            if (ways.Count > 1 || ways[0].UsesRoutes)
            {
                Waste.WasteSites.AskRoute(ways, sig =>
                {
                    var way = ways.FirstOrDefault(w => Waste.WasteSites.Signature(w) == sig);
                    if (way != null) Sure(way);
                });
                return;
            }
            Sure(ways[0]);
        }

        void Sure(Waste.Core.WastePlan way)
        {
            var v = AcceptanceRun.Ship;
            if (v == null) return;
            asked = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadAccept", L("SureText", v.vesselName, AcceptanceRun.Facts.Node, v.parts.Count, v.GetCrewCount(), Whole(resultPlan.Pay)),
                    L("SureTitle"), HighLogic.UISkin,
                    new DialogGUIButton(L("Accept"), () => Say(AcceptanceRun.Accept(way)), true),
                    new DialogGUIButton(L("SureNo"), () => { }, true)), false, HighLogic.UISkin);
        }

        // ------------------------------------------------------------------ MCP

        public override string McpState()
        {
            var text = lines.Where(l => l.Kind != Kind.Gap).Select(l => l.Kind + ": " + l.Label + (l.Value != null ? " | " + l.Value : "") + (l.Steps != null ? " | " + l.Steps : "")).ToList();
            text.Insert(0, title.text + " [" + main.Label.text + "]" + (second.gameObject.activeSelf ? " [" + second.Label.text + "]" : "")
                           + (powerRow.Group.gameObject.activeSelf ? " power " + DeclaredKW() + " " + powerMax.text : ""));
            if (AcceptanceRun.Current != null) text.Add("raw: " + AcceptanceRun.Current.Phase + "; " + AcceptanceRun.Summary());
            if (AcceptanceRun.Booked.Count > 0) text.Add("held: " + Construction.Brigades.BookedText(AcceptanceRun.Booked));
            return string.Join("\n", text.ToArray());
        }

        /// <summary>«power» kW; «start», «trial», «repeat», «cancel», «drop»; «accept» — the question «Принять», «yes» — without it.</summary>
        public override string McpPress(string what, string arg)
        {
            switch (what)
            {
                case "power":
                    Declare(int.Parse(arg));
                    powerTyped = true;
                    look = null;
                    return null;
                case "start": return Going ? "already measuring" : Begin(false);
                case "trial": return Going ? "already measuring" : Begin(true);
                case "repeat": return Going ? "already measuring" : Begin(Result && AcceptanceRun.Trial);
                case "cancel":
                case "drop":
                    if (AcceptanceRun.Current == null) return "nothing to " + what;
                    AcceptanceRun.End(MeasureFail.Cancelled);
                    return null;
                case "accept":
                    if (!Result) return "no result";
                    AskAccept();
                    return null;
                case "yes":
                    if (!Result || AcceptanceRun.Trial) return "no result";
                    verdictAt = -100;
                    Judge();
                    return verdict.Ok ? AcceptanceRun.Accept(verdict.Wastes[0]) : string.Join("\n", verdict.Why.ToArray());
                default:
                    return "no such word «" + what + "» (power, start, trial, repeat, cancel, drop, accept, yes)";
            }
        }
    }
}
