using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction;
using Homestead.UI;
using Homestead.Yard.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// The table of a ship's tanks a node fills (РС23): a row a resource — in the tanks, they hold, how much to pour (empty — full), the flow in kg a day, the
    /// term — and what «Авто», «Заправить» and «Остановить» do with it. A part of the window of the yard's roster (YardWindow) and of the fuel port's
    /// (Ports/PortWindow); until 0.9.40 in the first alone.
    /// </summary>
    internal sealed class FuelTable
    {
        const float NameWidth = 130, NumberWidth = 80, FieldWidth = 74, UnitWidth = 24, TermWidth = 84;

        /// <summary>The order now, or null: it is gone.</summary>
        readonly Func<ITankOrder> find;
        readonly Func<string, double, int, string> refuel;
        readonly Func<string, string> stop;
        /// <summary>The flows of «Авто» for so much of each resource; null and why not.</summary>
        internal delegate AutoResult AutoFlows(IDictionary<string, double> pour, out string why);
        readonly AutoFlows auto;
        /// <summary>What the window last wrote into each flow field (the reserve it shows).</summary>
        readonly Dictionary<HsField, string> shown;

        public readonly Dictionary<string, HsField> Pour = new Dictionary<string, HsField>(StringComparer.Ordinal), Flows = new Dictionary<string, HsField>(StringComparer.Ordinal);
        /// <summary>The pour fields built in grams (else kg): a ship's tanks grow when it docks, and the window builds the table anew.</summary>
        public readonly Dictionary<string, bool> Grams = new Dictionary<string, bool>(StringComparer.Ordinal);
        public readonly Dictionary<string, TextMeshProUGUI> Terms = new Dictionary<string, TextMeshProUGUI>(StringComparer.Ordinal);

        public FuelTable(Func<ITankOrder> find, Func<string, double, int, string> refuel, Func<string, string> stop, AutoFlows auto, Dictionary<HsField, string> shown)
        {
            this.find = find;
            this.refuel = refuel;
            this.stop = stop;
            this.auto = auto;
            this.shown = shown;
        }

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_YardW_" + key, args);

        static void Say(string s)
        {
            if (!string.IsNullOrEmpty(s)) ScreenMessages.PostScreenMessage(s, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>The player typed into the field since the window last wrote it: a field he did not touch is never applied.</summary>
        bool Typed(HsField f) => !shown.TryGetValue(f, out string s) || f.Text != s;

        public void Build(Transform box, IEnumerable<YardTank> tanks, List<Action> refreshers)
        {
            var head = new HsRow(box, false).FlushRight();
            head.Label(L("ColTank"), NameWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColNow");
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColCap");
            HsHint.On(head.Label(L("ColPour"), FieldWidth + HsStyle.ColGap + UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen), "Yard_Pour");
            head.Label(L("ColFlow"), FieldWidth + HsStyle.ColGap + UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(TermWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColTerm");
            int row = 0;
            foreach (var t in tanks.ToList())
                Row(box, t, row++ % 2 == 1, refreshers);
        }

        /// <summary>The pour field of a tank counts grams when all its tanks hold under 10 kg (the cabin's nitrogen: 1,243 kg), else kg.</summary>
        internal static bool PourGrams(ITankOrder o, YardTank t) => o.TanksHold(t) * t.DensityT < 0.01;

        /// <summary>The number typed in a tank's pour field → units of its resource (its density).</summary>
        double Units(long typed, YardTank t) => t.DensityT > 0 ? typed / YardWindow.PerKg(Grams[t.Resource]) / 1000d / t.DensityT : 0;

        /// <summary>The days a tank takes at what its row says now: the amount typed in «долить» (empty: a refuelling going on keeps its target, else up to
        /// full), at the flow typed (untouched: the reserve). +∞ — no flow.</summary>
        double Days(YardTank t)
        {
            var f = Flows[t.Resource];
            long typedPour = YardWindow.Kg(Pour[t.Resource]);
            double left = typedPour > 0 ? Math.Min(Units(typedPour, t), t.Room) : t.Refuelling ? t.Stock.Left : t.Room;
            int steps = !Typed(f) ? t.Stock.Flow : YardWindow.Steps(YardWindow.Kg(f), YardWindow.StepKg(t.Stream));
            return steps > 0 && t.Stock.PerStep > 0 ? left / (steps * t.Stock.PerStep) : double.PositiveInfinity;
        }

        /// <summary>The longest term of the rows that have one, days; 0 — none.</summary>
        public double LongestDays()
        {
            var o = find();
            if (o == null) return 0;
            double longest = 0;
            foreach (var t in o.Tanks.Values.Where(t => Flows.ContainsKey(t.Resource)))
            {
                double d = Days(t);
                if (!double.IsInfinity(d)) longest = Math.Max(longest, d);
            }
            return longest;
        }

        void Row(Transform box, YardTank tank, bool stripe, List<Action> refreshers)
        {
            string resource = tank.Resource;
            double stepKg = YardWindow.StepKg(tank.Stream);
            var r = new HsRow(box, stripe, HsStyle.FieldHeight + HsStyle.Step / 2).FlushRight();
            r.Label(YardOrders.ResTitle(resource), NameWidth);
            var now = r.Number(NumberWidth);
            var cap = r.Number(NumberWidth);
            var q = HsField.Create(r.T, FieldWidth);
            var built = find();
            Grams[resource] = built != null && PourGrams(built, tank);
            r.Label(YardWindow.Unit(Grams[resource]), UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            var f = HsField.Create(r.T, FieldWidth);
            r.Label(YardWindow.Unit(YardWindow.Grams(stepKg)), UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            var term = r.Number(TermWidth);
            Pour[resource] = q;
            Flows[resource] = f;
            Terms[resource] = term;
            // the field shows the reserve from the start: a number the player typed and the rebuild put back stays
            int writtenFlow = tank.Stock.Flow;
            f.Text = tank.Stock.Flow > 0 ? YardWindow.KgText(tank.Stock.Flow, stepKg) : "";
            shown[f] = f.Text;
            refreshers.Add(() =>
            {
                var o = find();
                if (o == null || !o.Tanks.TryGetValue(resource, out var t)) return;
                HsUi.Set(now, TankOrders.Amount(t, o.InTanks(t)));
                HsUi.Set(cap, TankOrders.Amount(t, o.TanksHold(t)));
                if (!f.Focused && (!Typed(f) || t.Stock.Flow != writtenFlow))
                {
                    f.Text = t.Stock.Flow > 0 ? YardWindow.KgText(t.Stock.Flow, stepKg) : "";
                    shown[f] = f.Text;
                    writtenFlow = t.Stock.Flow;
                }
                if (t.Room <= RosterRules.Eps && !t.Refuelling)
                {
                    HsUi.Set(term, L("Full"), HsStyle.Lichen);
                    return;
                }
                // the term of what «Заправить» would do
                double days = Days(t);
                if (double.IsInfinity(days))
                    HsUi.Set(term, t.Refuelling ? L("NoFlow") : "", t.Refuelling ? HsStyle.Ember : HsStyle.Lichen);
                else
                    HsUi.Set(term, Jobs.Days(days), t.Refuelling ? HsStyle.Birch : HsStyle.Lichen);
            });
        }

        ITankOrder Order()
        {
            var o = find();
            if (o == null) Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
            return o;
        }

        /// <summary>«Авто»: fills the flow fields only.</summary>
        public void Auto()
        {
            var o = Order();
            if (o == null) return;
            var asked = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var kv in Pour)
                if (o.Tanks.TryGetValue(kv.Key, out var t))
                {
                    long kg = YardWindow.Kg(kv.Value);
                    asked[kv.Key] = kg > 0 ? Units(kg, t) : t.Refuelling ? t.Stock.Left : t.Room;
                }
            var a = auto(asked, out string why);
            if (a == null)
            {
                Say(why);
                return;
            }
            foreach (var kv in a.FlowSteps)
                if (Flows.TryGetValue(kv.Key, out var f) && o.Tanks.TryGetValue(kv.Key, out var t) && kv.Value > 0)
                    f.Text = YardWindow.KgText(kv.Value, YardWindow.StepKg(t.Stream));
            // a tank with no stream at the node does not set the term (TankOrders.Auto): it is only named
            var said = new List<string>();
            if (a.Bottleneck != null) said.Add(L("AutoDoneRefuel", YardOrders.ResTitle(a.Bottleneck), Jobs.Days(a.Days)));
            if (a.NoFlow != null) said.Add(L("AutoNoStream", YardOrders.ResTitle(a.NoFlow)));
            Say(said.Count > 0 ? string.Join("\n", said.ToArray()) : L("AutoNothing"));
        }

        /// <summary>
        /// «Заправить»: each tank whose fields the player changed — the flow typed (untouched: its reserve; 0: the refuelling of that
        /// tank stops), what its pour field asks (empty: a refuelling going on keeps its target, else up to full). A tank he did not
        /// touch is left as it is; one skipped is named with why; a flow cut to what is free is said, and its field shows it.
        /// </summary>
        public void Refuel()
        {
            var o = Order();
            if (o == null) return;
            var said = new List<string>();
            int started = 0;
            foreach (var kv in Flows)
            {
                if (!o.Tanks.TryGetValue(kv.Key, out var t)) continue;
                var f = kv.Value;
                string title = YardOrders.ResTitle(kv.Key);
                double stepKg = YardWindow.StepKg(t.Stream);
                Pour.TryGetValue(kv.Key, out var q);
                long kgPour = q != null ? YardWindow.Kg(q) : -1;
                bool flowTyped = Typed(f);
                if (!flowTyped && kgPour <= 0) continue;
                long typedFlow = flowTyped ? YardWindow.Kg(f) : -1;
                if (flowTyped && typedFlow == 0 && t.Refuelling)
                {
                    // a flow of 0: this tank's refuelling stops, what was filled stays
                    string stopped = stop(kv.Key);
                    said.Add(stopped ?? L("RefuelStoppedOne", title));
                    continue;
                }
                int steps = flowTyped ? YardWindow.Steps(typedFlow, stepKg) : t.Stock.Flow;
                if (steps <= 0)
                {
                    said.Add(L("RefuelNeedFlow", title));
                    continue;
                }
                // a refuelling going on keeps its target when nothing is poured more (NaN: TankOrders.Refuel keeps it)
                double units = kgPour > 0 ? Units(kgPour, t) : t.Refuelling ? double.NaN : t.Room;
                if (!double.IsNaN(units) && !(units > RosterRules.Eps))
                {
                    said.Add(Localizer.Format("#LOC_Homestead_Yard_TankFull", title));
                    continue;
                }
                string why = refuel(kv.Key, units, steps);
                if (why != null)
                {
                    said.Add(why);
                    continue;
                }
                started++;
                if (q != null) q.Text = "";
                if (t.Stock.Flow < steps)
                    said.Add(L("FlowCut", title, YardWindow.KgText(t.Stock.Flow, stepKg) + " " + YardWindow.Unit(YardWindow.Grams(stepKg))));
                // the field shows what stood
                f.Text = YardWindow.KgText(t.Stock.Flow, stepKg);
                shown[f] = f.Text;
            }
            if (started > 0) said.Insert(0, L("RefuelStarted", o.Title));
            Say(said.Count > 0 ? string.Join("\n", said.ToArray()) : L("RefuelNothing"));
        }

        /// <summary>«Остановить»: every tank being filled; what was filled stays.</summary>
        public void StopAll()
        {
            var o = Order();
            if (o == null) return;
            var refused = new List<string>();
            foreach (var t in o.Tanks.Values.Where(t => t.Refuelling).ToList())
            {
                string why = stop(t.Resource);
                if (why != null) refused.Add(why);
            }
            Say(refused.Count > 0 ? string.Join("\n", refused.ToArray()) : L("Stopped", o.Title));
        }
    }
}
