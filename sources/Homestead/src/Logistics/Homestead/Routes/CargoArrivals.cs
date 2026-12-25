using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Finance;
using Homestead.Routes.Core;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// The cargo of the routes and of the roads that has come (ГМ1, ГМ9; todo/freight-tz.md Ф2-5): its flow into depot B and one message a route. Called every frame by
    /// ConstructionScenario.Update before anything that looks at the depots' streams — the queues, the brigades, the parcels. The scene without it (the editor)
    /// keeps the orders as they are; they come in the next one.
    /// </summary>
    internal static class CargoArrivals
    {
        internal static void Tick()
        {
            var reg = Fleets.Registry;
            if (reg == null || !reg.IsLoaded || HighLogic.CurrentGame?.Parameters?.CustomParams<BasesOptions>() == null)
                return;
            // switched off — what is on the way comes at once; not while the settings' window is open: it writes a toggle at once and may take it back
            double by = BasesOptions.CargoOnWayOn || Radiation.BermSites.SettingsOpen ? FinanceScenario.Now() : double.PositiveInfinity;
            if (!reg.CargoDue(by) && !Homestead.Roads.RoadHauls.Due(by))
                return;
            foreach (var r in reg.GetRoutes().OfType<Route>().Where(r => r.OnWay.Count > 0 && r.OnWay.NextUT <= by).ToList())
                Arrive(r, by);
            foreach (var h in Homestead.Roads.RoadsScenario.Hauls.Where(h => h.OnWay.Count > 0 && h.OnWay.NextUT <= by).ToList())
                Arrive(h, by);
        }

        static readonly HashSet<string> _noDepot = new HashSet<string>();

        static void Arrive(ICargoWay r, double by)
        {
            // a haul over the roads whose base is not in the game now: its orders wait for the depot
            if (r.DestinationDepot == null)
            {
                if (_noDepot.Add(r.Key))
                    Debug.LogWarning($"[Homestead] routes: cargo {r.Title} has come, but the depot {r.DestinationBody}:{r.DestinationBiome} is not in the game — it waits for it (said once)");
                return;
            }
            var lines = new List<string>();
            foreach (var o in r.OnWay.Due(by))
            {
                string what = $"{o.Resource} {o.Steps} {(r is Route ? "by the route" : "over the roads")} from {r.OriginBody}:{r.OriginBiome} to {r.DestinationBody}:{r.DestinationBiome}";
                try
                {
                    var result = r.DestinationDepot.NegotiateProvider(new Dictionary<string, int> { { o.Resource, o.Steps } });
                    if (!(result is OkNegotiationResult))
                        throw new InvalidOperationException("the depot answered " + (result?.GetType().Name ?? "nothing"));
                }
                catch (Exception e)
                {
                    // out of the orders already, or it would come again every frame
                    Debug.LogError($"[Homestead] routes: {what} came, but the depot did not take it: the route carries it, the depot does not have it: {e}");
                    continue;
                }
                lines.Add("  " + Fleets.Title(o.Resource) + " " + Fleets.Amount(o.Resource, o.Steps));
                Debug.Log($"[Homestead] routes: {what} came (ordered at UT {o.PlacedUT:F0}, due at {o.ArrivesUT:F0})");
            }
            if (lines.Count == 0)
                return;
            string text = UI.HsText.Format("#LOC_Homestead_Cargo_Arrived", $"{r.OriginBody}:{r.OriginBiome}", $"{r.DestinationBody}:{r.DestinationBiome}",
                string.Join("\n", lines.ToArray()));
            ScreenMessages.PostScreenMessage(text, 10f, ScreenMessageStyle.UPPER_CENTER);
            MessageSystem.Instance?.AddMessage(new MessageSystem.Message(Localizer.Format(r is Route ? "#LOC_Homestead_Cargo_ArrivedTitle" : "#LOC_Homestead_Road_ArrivedTitle"), text,
                MessageSystemButton.MessageButtonColor.GREEN, MessageSystemButton.ButtonIcons.MESSAGE));
        }

        // ------------------------------------------------------------ texts for the windows

        /// <summary>«в пути N — date» of one order.</summary>
        internal static string Text(CargoOrder o) =>
            Localizer.Format("#LOC_Homestead_ColW_OnWay", HomesteadUnits.Format(o.Steps), KSPUtil.PrintDate(o.ArrivesUT, false));

        /// <summary>When the order comes, for the player, before it is given: the way and the date, with a window — when it opens.</summary>
        internal static string PlanText(CargoCarrier c, double now)
        {
            if (c == null)
                return "";
            double day = Fleets.DaySeconds;
            string way = Passengers.Trips.Days(c.LegDays), date = KSPUtil.PrintDate(c.ArrivesUT, false);
            if (double.IsNaN(c.OpensUT))
                return Localizer.Format("#LOC_Homestead_ColW_CargoWay", way, date);
            return double.IsNaN(c.ClosesUT) || double.IsInfinity(c.ClosesUT)
                ? Localizer.Format("#LOC_Homestead_ColW_CargoWindowLost", Passengers.Trips.Days((c.OpensUT - now) / day), way, date)
                : Localizer.Format("#LOC_Homestead_ColW_CargoWindow", Passengers.Trips.Days((c.OpensUT - now) / day), Passengers.Trips.Days((c.ClosesUT - c.OpensUT) / day),
                    way, date);
        }
    }
}
