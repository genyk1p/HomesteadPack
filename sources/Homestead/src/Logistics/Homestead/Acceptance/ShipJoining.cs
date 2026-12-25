using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Acceptance.Core;
using Homestead.Finance;
using UnityEngine;

namespace Homestead.Acceptance
{
    /// <summary>What a ship is for the node it stands at (ПМ12, ПМ13): its place, its dry mass and price, its reactors' kind.</summary>
    internal sealed class ShipFacts
    {
        public Vessel Vessel;
        public string Body, Biome;
        /// <summary>The node; null — none here: only a trial measurement.</summary>
        public Depot Depot;
        public double DryT, DryCost;
        public List<ReactorAboard> Running = new List<ReactorAboard>();
        /// <summary>The recipe of its running reactors; null — none runs, or <see cref="PowerWhy"/> says why not.</summary>
        public PowerAnalog Power;
        public string PowerWhy;
        /// <summary>The gas scoop aboard; null — no dish.</summary>
        public ScoopAboard Scoop;

        public string Node => Body + ":" + Biome;
        public int MaxKW => JoinRules.MaxPower(Power?.Recipe, DryT);

        internal static ShipFacts Of(Vessel v)
        {
            var f = new ShipFacts { Vessel = v, Body = v.mainBody.name, Biome = Homestead_AbstractPartModule.GetVesselBiome(v) };
            var reg = Routes.Fleets.Registry;
            if (reg != null && !string.IsNullOrEmpty(f.Biome) && reg.HasEstablishedDepot(f.Body, f.Biome) && reg.TryGetDepot(f.Body, f.Biome, out var d))
                f.Depot = d as Depot;
            foreach (var p in v.parts)
            {
                // ПМ12: nobody built or brought an asteroid; a catalogue part caught by a claw was
                if (p.Modules.Contains("ModuleAsteroid") || p.Modules.Contains("ModuleComet")) continue;
                // what lies in its inventories goes to the node's warehouse, not into the station
                double cargo = p.FindModulesImplementing<ModuleInventoryPart>().Sum(i => (double)i.GetModuleMass(0, ModifierStagingSituation.CURRENT));
                f.DryT += Math.Max(0, p.mass - cargo);
                f.DryCost += DryCostOf(p);
            }
            f.ReadPower();
            f.Scoop = KspieSide.Scoop(v);
            return f;
        }

        /// <summary>The part's price without what its tanks hold, as the game counts a part's dry cost (ShipConstruction.GetPartCosts).</summary>
        static double DryCostOf(Part p)
        {
            if (p.partInfo == null) return 0;
            double cost = p.partInfo.cost + p.GetModuleCosts(p.partInfo.cost);
            foreach (PartResource r in p.Resources) cost -= r.info.unitCost * r.maxAmount;
            // what lies in its inventories goes to the node's warehouse, the player's still: it pays for no module
            foreach (var i in p.FindModulesImplementing<ModuleInventoryPart>()) cost -= i.GetModuleCost(0, ModifierStagingSituation.CURRENT);
            return Math.Max(0, cost);
        }

        void ReadPower()
        {
            string title = null;
            foreach (var r in KspieSide.Reactors(Vessel))
            {
                if (!r.WasOn) continue;
                string name = r.Part.partInfo?.title ?? r.Part.name;
                var kind = JoinRules.KindOf(AcceptanceConfig.Power, (r.Part.partInfo?.name ?? "").Replace('.', '_'), r.Mode ?? "")
                           ?? JoinRules.KindOf(AcceptanceConfig.Power, r.Part.partInfo?.name ?? "", r.Mode ?? "");
                if (kind == null)
                {
                    PowerWhy = PowerWhy ?? AcceptanceRun.L("NoKind", name, r.FuelTitle ?? r.Mode ?? "?");
                    continue;
                }
                if (Power != null && Power != kind) PowerWhy = PowerWhy ?? AcceptanceRun.L("TwoKinds", title, name);
                Power = Power ?? kind;
                title = title ?? name;
                Running.Add(r);
            }
        }
    }

    /// <summary>
    /// A real ship joins the node (todo/accept-tz.md, Д8-2; ПМ6, ПМ15, ПМ17): the checks — the same before the measurement, with the
    /// declared power, and at «Принять» —, the booking for the time of the measurement, and the joining itself. It goes the way of
    /// «Подключить к депо» (Homestead_ConverterModule.ConnectToDepot) without that way's modules: the recipe is the plan's, the crew
    /// become residents of the node, the inventories go to its warehouse, the ship is gone.
    /// </summary>
    internal static class ShipJoining
    {
        static string L(string key, params object[] args) => AcceptanceRun.L(key, args);

        internal static IRecipe RecipeOf(JoinPlan p) => new Recipe(new Dictionary<string, int>(p.In), new Dictionary<string, int>(p.Out));

        internal sealed class Verdict
        {
            public readonly List<string> Why = new List<string>();
            public Construction.UnloadPlan Unload;
            public List<Waste.Core.WastePlan> Wastes = new List<Waste.Core.WastePlan>();
            public bool Ok => Why.Count == 0;
        }

        /// <summary>
        /// Why <paramref name="f"/> may not join its node with <paramref name="plan"/>: everything «Подключить» asks, the money last
        /// (ПМ15: the account with the colonies' debt may not go below zero). Nothing changes. <paramref name="held"/> — what the
        /// measurement holds in the node already (it is the plan's own).
        /// </summary>
        internal static Verdict Check(ShipFacts f, JoinPlan plan, IDictionary<string, int> held = null)
        {
            var v = new Verdict();
            var ship = f.Vessel;
            void No(string why)
            {
                if (!string.IsNullOrEmpty(why)) v.Why.Add(why);
            }
            // the recipes first: they are the same at every node
            bool home = Colonies.Places.IsHomeSurface(ship);
            foreach (var r in plan.Processes.Select(p => p.Key).Concat(plan.Power != null ? new[] { plan.Power } : new AnalogRecipe[0]))
            {
                string name = Trials.FieldTrials.RecipeTitle(r.Key);
                if (!Trials.FieldTrials.IsRecipeOpen(r.Key)) No(Trials.FieldTrials.ClosedMessage(r.Key, name));
                if (r.NotOnHomeSurface && home) No(Loc.T("#LOC_Homestead_RECIPE_NOT_HOME_SURFACE_MESSAGE", name));
                if (!r.WorksOn(f.Body)) No(Loc.T("#LOC_Homestead_RECIPE_WRONG_BODY_MESSAGE", name, string.Join(", ", r.Bodies.ToArray())));
            }
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.IsLoaded)
            {
                No(L("NoColonies"));
                return v;
            }
            string place = Homestead_ConverterModule.PlaceRefusal(ship, reg);
            No(place);
            if (!string.IsNullOrEmpty(place) || f.Depot == null) return v;
            if (ship.FindPartModulesImplementing<Homestead_AbstractPartModule>().Any(m => !(m is Homestead_SurveyModule))) No(L("HasModules"));
            No(Homestead_ConverterModule.SurveyFileRefusal(ship));
            No(Construction.CampSites.WouldVanish(ship));
            No(Construction.BaseZones.ShipRefusal(ship, f.Power?.Recipe.Key));
            No(Passengers.Homestead_PadKitModule.Aboard(ship));
            v.Unload = Construction.Unloading.Plan(ship, f.Biome);
            No(v.Unload.Refusal);
            var crew = Colonies.Residents.Of(ship.GetVesselCrew(), out string captureError, false);
            if (crew == null) No(captureError);
            else
            {
                No(Colonies.Unsettling.TermRefusal(crew));
                No(FinanceScenario.SettleRefusal(crew, true));
            }
            if (!v.Ok) return v;

            var recipes = new List<IRecipe> { RecipeOf(plan), Homestead_CrewModule.GetCrewRecipe(ship.GetVesselCrew()) };
            // the waste of its power station must have somewhere to go (Е4), as any station's
            Waste.WasteSites.Sum(recipes, out var all, out var made);
            v.Wastes = Waste.WasteSites.Plans(reg, f.Depot, all, made, true, out string wasteWhy);
            if (v.Wastes.Count == 0)
            {
                No(wasteWhy);
                return v;
            }
            var lacking = v.Wastes.Select(w => Lacking(f.Depot, recipes.Concat(w.Origin().Select(x => (IRecipe)new Recipe(x.In, x.Out))), held)).ToList();
            if (lacking.All(x => x.Count > 0)) No(L("NodeLacks", Missing(lacking[0])));
            v.Wastes = v.Wastes.Where((w, i) => lacking[i].Count == 0).ToList();
            No(Colonies.Settlements.GrowthRefusal(f.Depot, crew.Count, recipes, new KeyValuePair<string, int>[0]));
            if (plan.Pay > 0) No(FinanceScenario.Instance == null ? L("NoFinance") : FinanceScenario.Instance.YardRefusal(plan.Pay));
            return v;
        }

        static Dictionary<string, int> Lacking(IDepot depot, IEnumerable<IRecipe> recipes, IDictionary<string, int> held)
        {
            var missing = Waste.WasteSites.Missing(depot, recipes);
            if (held == null) return missing;
            foreach (var h in held)
                if (missing.TryGetValue(h.Key, out int n))
                    if (n > h.Value) missing[h.Key] = n - h.Value;
                    else missing.Remove(h.Key);
            return missing;
        }

        internal static string Missing(IEnumerable<KeyValuePair<string, int>> missing) =>
            string.Join(", ", missing.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => StreamTitle(m.Key) + " " + HomesteadUnits.Format(m.Value)).ToArray());

        internal static string StreamTitle(string resource) =>
            Colonies.Units.VeinTitle(resource) ?? PartResourceLibrary.Instance?.GetDefinition(resource)?.displayName?.LocalizeRemoveGender() ?? resource;

        // ------------------------------------------------------------------ the booking (ПМ6)

        /// <summary>What the plan takes of the node over what it gives itself, its crew's work included.</summary>
        internal static Dictionary<string, int> Needs(ShipFacts f, JoinPlan plan)
        {
            var crew = Homestead_CrewModule.GetCrewRecipe(f.Vessel.GetVesselCrew());
            return Construction.Core.JobRules.Held(plan.In.Concat(crew.InputIngredients), plan.Out.Concat(crew.OutputIngredients));
        }

        /// <summary>Holds <paramref name="needs"/> in the node for the measurement, over what <paramref name="booked"/> holds already;
        /// null — held, else what the node lacks (nothing changed).</summary>
        internal static string Book(Depot depot, Dictionary<string, int> needs, Dictionary<string, int> booked)
        {
            var more = new Dictionary<string, int>();
            foreach (var n in needs)
            {
                booked.TryGetValue(n.Key, out int has);
                if (n.Value > has) more[n.Key] = n.Value - has;
            }
            if (more.Count == 0) return null;
            if (depot.NegotiateConsumer(more) is FailedNegotiationResult no) return Missing(no.MissingResources);
            foreach (var n in more)
            {
                booked.TryGetValue(n.Key, out int has);
                booked[n.Key] = has + n.Value;
            }
            return null;
        }

        /// <summary>The booking back to the node (class 1: never a lasting one); the node not read yet — kept until it is.</summary>
        internal static void Release(string body, string biome, Dictionary<string, int> booked)
        {
            if (booked == null || booked.Count == 0) return;
            string text = Construction.Brigades.BookedText(booked);
            if (Routes.Fleets.Registry != null && Routes.Fleets.Registry.TryGetDepot(body, biome, out var depot) && depot != null)
            {
                Construction.Brigades.Release(booked, body + ":" + biome, "a ship's measurement", depot);
                Debug.Log($"[Homestead] acceptance: the booking [{text}] given back to {body}:{biome}");
            }
            else
            {
                Construction.ConstructionScenario.AddPendingRelease(body, biome, booked);
                Debug.LogWarning($"[Homestead] acceptance: no node {body}:{biome} now — the booking [{text}] kept to give back");
            }
            booked.Clear();
        }

        // ------------------------------------------------------------------ the joining

        /// <summary>
        /// «Принять»: everything is checked again, the booking of the measurement goes and the plan joins for good; the money at
        /// once (ПМ15). <paramref name="waste"/> — the way of the waste the player picked. Null — the ship is in the node; else why
        /// not (nothing changed but the booking, held anew).
        /// </summary>
        internal static string Join(ShipFacts f, JoinPlan plan, Waste.Core.WastePlan waste, Dictionary<string, int> booked, Action gone)
        {
            var verdict = Check(f, plan, booked);
            if (!verdict.Ok) return string.Join("\n", verdict.Why.ToArray());
            string signature = Waste.WasteSites.Signature(waste);
            waste = verdict.Wastes.FirstOrDefault(w => Waste.WasteSites.Signature(w) == signature);
            if (waste == null) return L("WasteChanged");
            var ship = f.Vessel;
            string name = ship.vesselName;
            var crew = ship.GetVesselCrew();
            var residents = Colonies.Residents.Capture(ship, out string captureError);
            if (residents == null) return captureError;
            var recipes = new List<IRecipe> { RecipeOf(plan), Homestead_CrewModule.GetCrewRecipe(crew) };
            recipes.AddRange(waste.Origin().Select(x => (IRecipe)new Recipe(x.In, x.Out)));

            var held = new Dictionary<string, int>(booked);
            Release(f.Body, f.Biome, booked);
            if (f.Depot.Negotiate(recipes) is FailedNegotiationResult no)
            {
                string lacks = L("NodeLacks", Missing(no.MissingResources));
                string again = Book(f.Depot, held, booked);
                if (again != null) Debug.LogError($"[Homestead] acceptance: {name}: the booking [{again}] not held again in {f.Node}");
                return lacks;
            }
            // from here the recipe is in the node for good: whatever fails below is logged, the ship must go
            Debug.Log($"[Homestead] acceptance: {name} joins {f.Node}: " + Describe(plan) + $"; {plan.MassT:0.###} t of modules of {f.DryT:0.###} t, " +
                      $"price {plan.ModulesPrice:F0}, the ship's own {f.DryCost:F0}, paid {plan.Pay:F0}");
            Safely(name, "the money", () =>
            {
                string notPaid = plan.Pay > 0 ? FinanceScenario.Instance.YardPay(plan.Pay, name, FinanceScenario.AcceptArticle) : null;
                if (notPaid != null) throw new InvalidOperationException($"{plan.Pay:F0} not taken though it was checked: {notPaid}");
            });
            Safely(name, "the waste's route", () =>
            {
                string failed = Waste.WasteSites.Carry(Routes.Fleets.Registry, waste, new Dictionary<Waste.Core.Way, bool>());
                if (failed != null) Messenger.DisplayMessage(failed);
            });
            Safely(name, "the journal of recipes", () => Trials.FieldTrials.RecordDeployed(
                plan.Processes.Select(p => p.Key.Key).Concat(plan.Power != null ? new[] { plan.Power.Key } : new string[0])));
            string stored = null;
            Safely(name, "the inventories", () => stored = Construction.Unloading.Commit(verdict.Unload));
            bool homeWorld = ship.mainBody.isHomeWorld;
            gone();   // the measurement's record goes before its ship does
            try
            {
                Poof.GoPoof(ship);
            }
            finally
            {
                Colonies.Residents.Settle(f.Depot, residents, homeWorld);
            }
            Homestead_AbstractPartModule.AnchorOnConnect(ship);
            Messenger.DisplayMessage(L("Joined", name, f.Node));
            if (stored != null) Messenger.DisplayMessage(stored);
            foreach (var line in Waste.WasteSites.Describe(waste)) Messenger.DisplayMessage(line);
            return null;
        }

        static void Safely(string ship, string what, Action a)
        {
            try
            {
                a();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] acceptance: {ship} joined, but {what} failed: {e}");
                Messenger.DisplayMessage(Loc.T("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        internal static string Describe(JoinPlan p) =>
            "in " + string.Join(", ", p.In.Select(x => x.Key + " " + x.Value).ToArray()) + "; out " + string.Join(", ", p.Out.Select(x => x.Key + " " + x.Value).ToArray());
    }
}
