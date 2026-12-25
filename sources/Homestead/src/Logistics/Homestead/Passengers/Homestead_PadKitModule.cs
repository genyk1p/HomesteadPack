using System.Collections.Generic;
using System.Linq;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Passengers.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// Б15 (П10): the kit of prefabricated plates of one landing pad, 20 × 20 m. «Разложить площадку» at a ground node offers where — under the kit,
    /// on a mark of the base or at a level place near (todo/pad-tz.md З4; rules_pad.txt ПЛ5–ПЛ8) — lays the pad there, and the kit's vessel goes into the node, as a WOLF module does (no streams, no crew). A
    /// ground terminal is deployed only at a node with a pad (Terminals.Refusal). A node may have any number of them (ПЛ2).
    /// </summary>
    public class Homestead_PadKitModule : PartModule
    {
        const string PAW_GROUP = "homestead-padkit";

        [KSPEvent(guiActive = true, guiActiveEditor = false, guiName = "#LOC_Homestead_PAX_PAD_DEPLOY",
            groupName = PAW_GROUP, groupDisplayName = "#LOC_Homestead_PAX_PAD_GROUP")]
        public void DeployPadEvent()
        {
            try
            {
                Ask();
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[Homestead] pads: «{vessel?.vesselName}»: the place for the kit was not looked for: {e}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        /// <summary>A place the kit may be laid at: where it stands (<see cref="Here"/>), the base's own mark, or one the mod found.</summary>
        sealed class Option
        {
            public PadSpot Spot;
            public bool Here;
        }

        /// <summary>
        /// ПЛ7: the places first, nothing is laid by the press — here (the drop of the ground to 0,70 m, nothing in the way) and another one, when here
        /// is not allowed or nearer to people than the advice, or the base has a mark a kit fits. No plan (bases with coordinates off) — here only.
        /// </summary>
        void Ask()
        {
            var why = Refusal(out var body, out var biome) ?? Unloading.Plan(vessel, biome, layingPad: true).Refusal;
            if (why != null)
            {
                Messenger.DisplayMessage(why);
                return;
            }
            var options = Options(body, biome, out string hereWhy, out string noOther);
            if (options.Count == 0)
            {
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Pad_KitNowhere", hereWhy ?? "") + (noOther == null ? "" : " " + noOther));
                return;
            }
            Show(body, biome, options, hereWhy);
        }

        /// <summary>The places offered; none — <paramref name="hereWhy"/> why not here, <paramref name="noOther"/> — why no other in the circle.</summary>
        List<Option> Options(string body, string biome, out string hereWhy, out string noOther)
        {
            noOther = null;
            var list = new List<Option>();
            var n = CampSites.Pads;
            var finder = PadFinder.Of(body, biome, vessel.id);
            var here = LookHere(finder, n, out hereWhy);
            if (hereWhy == null) list.Add(new Option { Spot = here, Here = true });
            if (finder == null) return list;
            var from = finder.Local(vessel.latitude, vessel.longitude);
            var mark = finder.Marks(PadKind.Kit, n.KitDropM).OrderBy(m => Sq(m.At, from)).FirstOrDefault();
            // the mark under the ship is «here»
            if (mark != null && !(hereWhy == null && Sq(mark.At, from) < 1)) list.Add(new Option { Spot = mark });
            if (hereWhy == null && here.PeopleM >= n.AdviceM) return list;
            var found = finder.Find(from, finder.Places(), PadKind.Kit, n.ConcreteDropM);
            // beside a mark — only when it is nearer to the people or farther from them
            if (found != null && (mark == null || System.Math.Abs(found.PeopleM - mark.PeopleM) >= AroundRules.PadHalfM)) list.Add(new Option { Spot = found });
            if (found == null && mark == null) noOther = PadTexts.NoPlace(finder, n);
            return list;
        }

        static double Sq((double E, double N) a, (double E, double N) b) => (a.E - b.E) * (a.E - b.E) + (a.N - b.N) * (a.N - b.N);

        /// <summary>The pad under the kit as it stands; <paramref name="why"/> — why it may not lie there.</summary>
        PadSpot LookHere(PadFinder finder, PadNumbers n, out string why)
        {
            double lat = vessel.latitude, lon = vessel.longitude;
            if (n == null)
            {
                // the numbers did not read (said in KSP.log): the pad lies where it stands, a cloth on the ground, as before 0.9.48
                why = null;
                return new PadSpot { Lat = lat, Lon = lon };
            }
            if (finder != null) return finder.Look(lat, lon, PadKind.Kit, n.KitDropM, true, out why);
            var spot = new PadSpot { Lat = lat, Lon = lon, Shape = PadGround.Shape(vessel.mainBody, lat, lon, PadKind.Kit, n) };
            why = PadTexts.Fault(spot.Shape.FaultOf(n.KitDropM), spot.Shape, n.KitDropM);
            if (why == null && SitePads.Somebody(vessel.mainBody, lat, lon, spot.Shape.ReachM, vessel.id) is string who)
                why = Localizer.Format("#LOC_Homestead_Pad_WhyVessel", who);
            if (why == null && SitePads.PadThere(vessel.mainBody, lat, lon, spot.Shape.ReachM) != null) why = Localizer.Format("#LOC_Homestead_Pad_WhyHeld");
            return spot;
        }

        /// <summary>«Здесь» / «В 120 м к северо-востоку» and its lines.</summary>
        string Told(Option o, string body, string biome)
        {
            var s = o.Spot;
            string text = "<b>" + Head(o, body, biome) + "</b>";
            if (s.Shape != null) text += "\n  " + Localizer.Format("#LOC_Homestead_Pad_Drop", PadTexts.Num(s.DropM), PadTexts.Num(o.Here || s.Mark != null ? CampSites.Pads.KitDropM : CampSites.Pads.ConcreteDropM));
            if (!double.IsNaN(s.PeopleM)) text += "\n  " + PadTexts.People(s);
            return text;
        }

        string Head(Option o, string body, string biome)
        {
            if (o.Here) return Localizer.Format("#LOC_Homestead_Pad_Here");
            var site = BasePlan.SiteOf(body, biome);
            var from = PlanGrid.Local(site.Latitude, site.Longitude, vessel.latitude, vessel.longitude, vessel.mainBody.Radius);
            string way = PadTexts.Way(from, o.Spot.At);
            return o.Spot.Mark == null ? way : PassengersScenario.NameOf(o.Spot.Mark) + ", " + way;
        }

        const string DialogName = "HomesteadPadKit";

        void Show(string body, string biome, List<Option> options, string hereWhy)
        {
            var text = new List<string>();
            if (hereWhy != null) text.Add(Localizer.Format("#LOC_Homestead_Pad_NotHere", hereWhy));
            text.AddRange(options.Select(o => Told(o, body, biome)));
            text.Add(Localizer.Format("#LOC_Homestead_Pad_KitForGood", vessel.vesselName));
            var buttons = options.Select(o => (DialogGUIBase)new DialogGUIButton(Localizer.Format("#LOC_Homestead_Pad_KitLay", Head(o, body, biome)), () => Lay(body, biome, o))).ToList();
            if (BasePlan.SiteOf(body, biome) != null)
                buttons.Add(new DialogGUIButton(Localizer.Format("#LOC_Homestead_Pad_ShowOnPlan"), () =>
                {
                    string no = BasePlanWindow.ShowPlaces(body, biome, options.Select(o => o.Spot).ToList());
                    if (no != null) Messenger.DisplayMessage(no);
                }, false));
            buttons.Add(new DialogGUIButton(Localizer.Format("#LOC_Homestead_Plan_Cancel"), () => { }));
            PopupDialog.DismissPopup(DialogName);
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog(DialogName, string.Join("\n\n", text.ToArray()), Localizer.Format("#LOC_Homestead_PAX_PAD_DEPLOY"), HighLogic.UISkin, 420f, buttons.ToArray()),
                false, HighLogic.UISkin);
        }

        /// <summary>The chosen place, everything looked at again: the pad is recorded with its height, the ship goes into the node.</summary>
        void Lay(string body, string biome, Option o)
        {
            Pad laid = null;
            // called by the dialog's button: nothing above it would catch or say a failure
            try
            {
                if (this == null || part == null || vessel == null || !vessel.loaded)
                {
                    Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Pad_WhyGone"));
                    return;
                }
                var why = Refusal(out var bodyNow, out var biomeNow);
                if (why == null && (bodyNow != body || biomeNow != biome)) why = Localizer.Format("#LOC_Homestead_Pad_WhyGone");
                // Р6 г, Н6 (stage 7): the inventories aboard go to the node's warehouse — a place it would not take refuses
                var unload = why != null ? null : Unloading.Plan(vessel, biome, layingPad: true);
                why = why ?? unload.Refusal;
                var n = CampSites.Pads;
                PadSpot spot = null;
                if (why == null)
                {
                    var finder = PadFinder.Of(body, biome, vessel.id);
                    if (o.Here) spot = LookHere(finder, n, out why);
                    else if (finder == null) why = Localizer.Format("#LOC_Homestead_Pad_WhyGone");
                    else spot = finder.Look(o.Spot.Lat, o.Spot.Lon, PadKind.Kit, o.Spot.Mark != null ? n.KitDropM : n.ConcreteDropM, true, out why);
                }
                if (why != null)
                {
                    Messenger.DisplayMessage(why);
                    return;
                }
                var pad = new Pad { Body = body, Biome = biome, Latitude = spot.Lat, Longitude = spot.Lon, DeployedUT = Planetarium.GetUniversalTime() };
                if (spot.Shape != null) PadGround.Write(pad, spot.Shape, vessel.mainBody);
                if (!PassengersScenario.AddPad(pad))
                {
                    Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED"));
                    return;
                }
                laid = pad;
                Debug.Log($"[Homestead] pads: pad {pad.Id} laid at {body}:{biome} ({pad.Latitude:F6}, {pad.Longitude:F6}; {(o.Here ? "here" : "aside")}) by {vessel.vesselName}: " +
                          $"drop {spot.Shape?.DropM:0.00} m, top {pad.Top:0.000}, ramps to {pad.ReachM:0.0} m, cells {pad.Cells.Count}");
                var name = vessel.vesselName;
                var stored = Unloading.Commit(unload);
                // the hard surface comes after the ship is gone: it would come out inside it (SitePads, the next step of the physics)
                laid = null;
                Poof.GoPoof(vessel);
                SitePads.LookSoon();
                BasePlan.DropMarks(body, biome, pad.Cells);
                BasePlanWindow.ForgetPlaces();
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_PAD_LAID", $"{body}:{biome}", name, PassengersScenario.NameOf(pad)));
                if (stored != null)
                    Messenger.DisplayMessage(stored);
            }
            catch (System.Exception e)
            {
                // the ship is still there with its kit: no pad for nothing
                if (laid != null) PassengersScenario.Instance?.PadList.Remove(laid);
                Debug.LogError($"[Homestead] pads: the kit of «{vessel?.vesselName}» was not laid{(laid != null ? $", pad {laid.Id} taken back" : "")}: {e}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        /// <summary>Test (MCP): what «Разложить площадку» offers now — the places, one a line; <paramref name="lay"/> — the number of the one laid (from
        /// 0; less than 0 — none).</summary>
        public string McpKit(int lay)
        {
            var why = Refusal(out var body, out var biome);
            if (why != null) return "refused: " + why;
            var options = Options(body, biome, out string hereWhy, out string noOther);
            var text = $"here: {hereWhy ?? "allowed"}; {noOther}\n" + string.Join("\n", options.Select((o, i) => $"{i}: {Told(o, body, biome).Replace("\n", " |")} at {o.Spot.Lat:0.000000},{o.Spot.Lon:0.000000}").ToArray());
            if (lay >= 0 && lay < options.Count) Lay(body, biome, options[lay]);
            return text;
        }

        /// <summary>Why the pad cannot be laid here, or null; <paramref name="body"/>:<paramref name="biome"/> — the node.</summary>
        string Refusal(out string body, out string biome)
        {
            body = vessel.mainBody.name;
            biome = null;
            if (!PassengersScenario.IsLoaded)
                return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            // Р6 в, Н3 (stage 7): the kit's vessel vanishes when the pad is laid — not with a part of the construction aboard (the
            // inventories go through the warehouse in DeployPadEvent, Р6 г)
            var vanish = Construction.CampSites.WouldVanish(vessel);
            if (vanish != null)
                return vanish;
            if (vessel.situation != Vessel.Situations.LANDED && vessel.situation != Vessel.Situations.PRELAUNCH)
                return Localizer.Format("#LOC_Homestead_PAX_PAD_NOT_LANDED");
            if (vessel.mainBody.isHomeWorld && !string.IsNullOrEmpty(vessel.landedAt))
                return Localizer.Format("#LOC_Homestead_PAX_PAD_STOCK_SITE");
            biome = Homestead_AbstractPartModule.GetVesselBiome(vessel);
            var registry = FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
            if (registry == null || string.IsNullOrEmpty(biome) || !registry.HasEstablishedDepot(body, biome))
                return Messenger.MISSING_DEPOT_MESSAGE;
            // the whole vessel goes into the node: not with crew (they would be erased) or other WOLF modules and hoppers (they
            // would vanish without joining)
            if (vessel.GetCrewCount() > 0)
                return Localizer.Format("#LOC_Homestead_PAX_PAD_CREW");
            if (vessel.FindPartModulesImplementing<Homestead_AbstractPartModule>().Any()
                || vessel.FindPartModulesImplementing<Homestead_HopperModule>().Any()
                || vessel.FindPartModulesImplementing<Homestead_PadKitModule>().Count > 1)
                return Localizer.Format("#LOC_Homestead_PAX_PAD_OTHER_PARTS");
            return null;
        }

        /// <summary>A pad kit on <paramref name="vessel"/>: the refusal of the other ways a vessel goes into a node (a module joining
        /// a depot, a depot founded, the old terminal deployed at the space center) — the kit would vanish with it; null — none.</summary>
        public static string Aboard(Vessel vessel) =>
            vessel != null && vessel.FindPartModulesImplementing<Homestead_PadKitModule>().Count > 0
                ? Localizer.Format("#LOC_Homestead_PAX_PAD_ABOARD")
                : null;

        public override string GetInfo() => UI.HsText.Format("#LOC_Homestead_PAX_PAD_INFO");
    }
}
