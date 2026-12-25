using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Homestead.Routes.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// The fleets of cargo routes on the game's side (ТЗ этап 4, порция 4-2б; ECONOMY.md 8.1, 8.9, Б1, Б7): the snapshot of a
    /// ship (without resources and science), its leaving for the route — the vessel goes out of the game the way the stock
    /// «Recover» from flight does it (the game is saved, the Space Center loads, the vessel is removed there,
    /// <see cref="FleetVesselsRemoval"/>) — the texts of the refusals and the calls the MCP tests use.
    /// </summary>
    public static class Fleets
    {
        /// <summary>The model's step of a resource, kg (Economy/Units.cfg); null — a depot cannot pay it.</summary>
        public static double? StepKg(string resource) =>
            Colonies.Units.Table.TryGet(resource, out var info) ? info.StepKg : (double?)null;

        /// <summary>The registry of the loaded game, or null (no Homestead scenario in this scene).</summary>
        public static ScenarioPersister Registry => Module?.Registry as ScenarioPersister;

        static Homestead_ScenarioModule module;

        /// <summary>The Homestead scenario of this scene, found once a scene: the windows ask for it many times a second (a search
        /// of the scene each time showed as a hitch). A scenario destroyed with its scene compares equal to null (Unity), and the
        /// next scene's is found again.</summary>
        internal static Homestead_ScenarioModule Module
        {
            get
            {
                if (module == null)
                    module = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>();
                return module;
            }
        }

        /// <summary>A day of the home world, s: the days of a ship's cycle (the transporter's DaySeconds) and of the finance month.</summary>
        public static double DaySeconds
        {
            get
            {
                double d = FlightGlobals.GetHomeBody()?.solarDayLength ?? 0;
                return d > 0 ? d : 21600;
            }
        }

        // ------------------------------------------------------------ money (В1, В3, В4, Б9; ТЗ этап 4, порция 4-3)

        /// <summary>The colony line of the month report the fleets' virtual launch fees go to (FinanceScenario.AccrueWolf).</summary>
        public const string FeesLine = "route_fees";
        /// <summary>The line of their maintenance on Kerbin (ГМ14).</summary>
        public const string ServiceLine = "route_service";

        /// <summary>
        /// Null — the colonies may take <paramref name="addPerDay"/> funds a day more of launch fees, which the obligations the
        /// finance module counts already have in them (the change is made, not yet kept); else why not (В3: the account below
        /// zero; В4: above the threshold; or the obligations cannot be counted). Not more — nothing to ask; no finance module or
        /// it is off — no threshold.
        /// </summary>
        public static string ObligationRefusal(double addPerDay)
        {
            if (!(addPerDay > 1e-6) || double.IsInfinity(addPerDay))
                return null;
            var fin = Finance.FinanceScenario.Instance;
            if (fin == null)
                return null;
            double addPerMonth = addPerDay * Finance.FinanceScenario.MonthSeconds / DaySeconds;
            switch (fin.CanTakeObligation(0, out double allowed, out double taken))
            {
                case Finance.Core.Obligations.Refusal.Minus:
                    return UI.HsText.Format("#LOC_Homestead_ROUTE_FLEET_FEE_MINUS", Funds(addPerMonth));
                case Finance.Core.Obligations.Refusal.AboveThreshold:
                    return UI.HsText.Format("#LOC_Homestead_ROUTE_FLEET_FEE_THRESHOLD", Funds(addPerMonth), Funds(taken), Funds(allowed))
                        + Finance.FinanceScenario.FirstContractHint(allowed, taken) + Training.TrainingScenario.PromisedText();
                case Finance.Core.Obligations.Refusal.Unknown:
                    return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_FEE_UNKNOWN");
                default:
                    return null;
            }
        }

        /// <summary>Whole funds for the player («36 490 ф»).</summary>
        public static string Funds(double v) =>
            Localizer.Format("#LOC_Homestead_ROUTE_FLEET_FUNDS", UI.Core.NumberFormat.Whole(v, Ru) ?? "?");

        // ------------------------------------------------------------ texts

        private static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        /// <summary>So many steps a day of a resource for the player: tonnes a day, points of a profession.</summary>
        public static string Amount(string resource, int steps)
        {
            if (resource != null && resource.EndsWith("CrewPoint", StringComparison.Ordinal))
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_POINTS", UI.Core.NumberFormat.Whole(steps, Ru));
            if (resource == FleetMath.LifeSupport)   // one a kerbal of the fleets' crews (4-3б)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_KERBALS", UI.Core.NumberFormat.Whole(steps, Ru));
            double? step = StepKg(resource);
            return step == null
                ? Localizer.Format("#LOC_Homestead_ROUTE_FLEET_STEPS", UI.Core.NumberFormat.Whole(steps, Ru))
                : Localizer.Format("#LOC_Homestead_ROUTE_FLEET_PER_DAY", Colonies.Units.Tonnes(steps * step.Value));
        }

        /// <summary>The resource's name for the player. Its display name carries a grammar mark («Жидкое топливо^N»): taken off
        /// here (Localizer.Format «&lt;&lt;1&gt;&gt;»), because the name goes into a longer list that is one argument of a
        /// template — left on, the grammar engine ate the rest of the list (the MCP test of 4-2б).</summary>
        public static string Title(string resource)
        {
            if (resource == FleetMath.Quartermaster)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_QUARTERMASTER");
            string name = PartResourceLibrary.Instance?.GetDefinition(resource)?.displayName;
            return string.IsNullOrEmpty(name) ? resource : Localizer.Format("<<1>>", name);
        }

        public static string Missing(IDepot depot, Dictionary<string, int> missing) =>
            Localizer.Format("#LOC_Homestead_ROUTE_FLEET_MISSING", $"{depot.Body}:{depot.Biome}",
                string.Join(", ", missing.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => Title(m.Key) + " " + Amount(m.Key, m.Value) + OnWay(depot, m.Key))));

        /// <summary>« (в пути ещё N — date)»: what of the resource comes to the depot, by the nearest arrival; "" — nothing.</summary>
        static string OnWay(IDepot depot, string resource)
        {
            var orders = Registry?.CargoOnWayTo(depot.Body, depot.Biome).Where(p => p.Value.Resource == resource).Select(p => p.Value).ToList();
            return orders == null || orders.Count == 0 ? ""
                : " " + Localizer.Format("#LOC_Homestead_ROUTE_FLEET_ONWAY", Amount(resource, orders.Sum(o => o.Steps)), KSPUtil.PrintDate(orders[0].ArrivesUT, false));
        }

        public static string NoDepot(string key) => Localizer.Format("#LOC_Homestead_ROUTE_FLEET_NO_DEPOT", key);

        public static string CargoDoesNotFit(Route r) =>
            Localizer.Format("#LOC_Homestead_ROUTE_FLEET_CARGO", $"{r.OriginBody}:{r.OriginBiome}", $"{r.DestinationBody}:{r.DestinationBiome}",
                Colonies.Units.Tonnes(r.CargoKg), Colonies.Units.Tonnes(r.Payload));

        // ------------------------------------------------------------ the snapshot

        /// <summary>
        /// The vessel as a VESSEL node for the fleet (Б7): every resource with mass emptied (the ship comes back with empty
        /// tanks; electric charge and other massless ones stay — the model does not pay them), the science data of the parts
        /// taken out. The «flown» mark of its parts stays (Е1): it is their own module's. Kerbalism's radiation shielding stays
        /// too: it is part of the ship, not fuel or cargo, and cannot be filled in flight. With <paramref name="crew"/> the crew's
        /// life support (Samples.LifeSupport: food, water, oxygen …) and the cabin's air stay as they were: the crew comes back
        /// with the ship (Б7), and on the route the depot fed it (Б6) — empty, it would come back to no air (решено
        /// разработчиком, 4-3б).
        /// </summary>
        public static ConfigNode Snapshot(Vessel v, bool crew = false)
        {
            var pv = v.BackupVessel();
            var node = new ConfigNode("VESSEL");
            pv.Save(node);
            int emptied = 0, science = 0;
            var keep = new HashSet<string>(KeptAlways);
            if (crew)
            {
                keep.UnionWith(Samples.LifeSupport);
                keep.Add("Atmosphere");   // Kerbalism's cabin air (the habitat's pressure)
            }
            foreach (var part in node.GetNodes("PART"))
            {
                emptied += EmptyResources(part, keep);
                science += RemoveScience(part);
            }
            Debug.Log($"[Homestead] routes: snapshot of {v.vesselName}: {node.GetNodes("PART").Length} parts, {emptied} resources emptied, " +
                      $"{science} science data removed");
            SurfaceReturn.KeepCraft(v, node);   // ВЭ5: a ship of a depot on the home world's ground comes back into the list
            return node;
        }

        /// <summary>The tanks of a craft emptied as the snapshot's (<see cref="Snapshot"/> of a ship without a crew). Returns how many.</summary>
        internal static int EmptyTanks(ConfigNode craft) => craft.GetNodes("PART").Sum(p => EmptyResources(p, new HashSet<string>(KeptAlways)));

        /// <summary>Every RESOURCE with an amount under <paramref name="n"/> — the part's own and those of the parts in its inventory
        /// (STOREDPARTS/STOREDPART/PART: any tank can be cargo, zzz_EVACargoParts) — emptied if the resource has mass (or is
        /// unknown).</summary>
        /// <summary>Never emptied: Kerbalism's radiation shielding (a part's own protection, not a tank's).</summary>
        static readonly string[] KeptAlways = { "Shielding" };

        private static int EmptyResources(ConfigNode n, HashSet<string> keep)
        {
            int emptied = 0;
            var lib = PartResourceLibrary.Instance;
            foreach (var child in n.GetNodes())
            {
                if (child.name == "RESOURCE" && child.HasValue("amount"))
                {
                    var def = lib?.GetDefinition(child.GetValue("name"));
                    if ((def == null || def.density > 0) && keep?.Contains(child.GetValue("name")) != true)
                    {
                        child.SetValue("amount", "0", true);
                        emptied++;
                    }
                }
                else
                    emptied += EmptyResources(child, keep);
            }
            return emptied;
        }

        private static int RemoveScience(ConfigNode n)
        {
            int removed = 0;
            foreach (var child in n.GetNodes())
            {
                if (child.name == "ScienceData")
                {
                    n.RemoveNode(child);
                    removed++;
                }
                else
                    removed += RemoveScience(child);
            }
            return removed;
        }

        // ------------------------------------------------------------ leaving for the route

        /// <summary>The summary of the last scored sample, shown in the Space Center once the vessel is gone.</summary>
        private static string _summary, _summaryTitle;

        /// <summary>
        /// The ship is in the fleet: the vessel leaves the game. In flight, as the stock «Recover»: the game is saved and the Space
        /// Center loads, where <see cref="FleetVesselsRemoval"/> removes the vessel (its ship is not <see cref="FleetShip.Removed"/>
        /// yet) and shows <paramref name="summary"/>.
        /// </summary>
        public static void Leave(Vessel v, string summary, string title)
        {
            _summary = summary;
            _summaryTitle = title;
            try
            {
                Ports.PortFills.End(v);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: the refuelling of {v.vesselName} by its fuel port not ended — it ends when the ship is not found: {e}");
            }
            Debug.Log($"[Homestead] routes: {v.vesselName} ({v.id:N}) leaves for its route: saving and going to the Space Center");
            // Not from inside the button's call: it may come in a physics frame (a part's action from an action group, kRPC),
            // and a scene change asked there leaves FlightGlobals «ready» with the old active vessel — the Space Center then
            // throws NullReferenceExceptions every frame (Vessel.Update, FloatingOrigin) once the vessel is removed. The stock
            // «Space Center» button does the same two calls from a frame's Update.
            HighLogic.fetch.StartCoroutine(LeaveAfterThisFrame());
        }

        private static IEnumerator LeaveAfterThisFrame()
        {
            yield return null;
            try
            {
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                HighLogic.LoadScene(GameScenes.SPACECENTER);
            }
            catch (Exception e)
            {
                // The ship is in the fleet already: its vessel goes at the next Space Center or tracking station (RemoveVessels).
                Debug.LogError($"[Homestead] routes: leaving for the Space Center failed, the vessel goes when the player gets there: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_GO_TO_KSC"), 10f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        /// <summary>The vessels of the ships not yet <see cref="FleetShip.Removed"/>: out of the game (as the tracking station's
        /// «Terminate»: onVesselTerminated, not onVesselWillDestroy — not a crash). A loaded vessel in flight waits for the
        /// next scene. Returns how many went.</summary>
        public static int RemoveVessels(ScenarioPersister registry)
        {
            int removed = 0;
            foreach (var ship in registry.FleetShips().Where(s => !s.Removed).ToList())
            {
                try
                {
                    Guid id;
                    try
                    {
                        id = new Guid(ship.VesselId);
                    }
                    catch (FormatException)
                    {
                        Debug.LogError($"[Homestead] routes: ship «{ship.Name}»: vessel id «{ship.VesselId}» not read — nothing removed");
                        ship.Removed = true;
                        continue;
                    }
                    var v = FlightGlobals.FindVessel(id);
                    var pv = v?.protoVessel ?? HighLogic.CurrentGame?.flightState?.protoVessels?.FirstOrDefault(p => p.vesselID == id);
                    if (v == null && pv == null)
                    {
                        Debug.Log($"[Homestead] routes: ship «{ship.Name}»: its vessel {id:N} is not in the game (gone already)");
                        ship.Removed = true;
                        continue;
                    }
                    if (v != null && v.loaded)
                    {
                        Debug.Log($"[Homestead] routes: ship «{ship.Name}»: its vessel {id:N} is loaded — removed in the next scene");
                        continue;
                    }
                    // The ship's crew off the vessel first, on assignment (4-3б, RouteCrew): Kerbalism erases the crew of a
                    // terminated vessel. A kerbal aboard who is not of its crew (boarded after scoring): not lost with the vessel.
                    var proto = v?.protoVessel ?? pv;
                    if (proto != null && (proto.GetVesselCrew().Count > 0 || ship.CrewNames.Count > 0))
                    {
                        ConfigNode snap = null;
                        registry.LeadOf(ship)?.Snapshots.TryGetValue(ship.Id, out snap);
                        var strangers = RouteCrew.TakeOff(proto, ship, snap);
                        if (strangers.Count > 0)
                        {
                            ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_CREW_LEFT", ship.Name,
                                string.Join(", ", strangers)), 10f, ScreenMessageStyle.UPPER_CENTER);
                            continue;
                        }
                    }
                    if (pv != null)
                    {
                        GameEvents.onVesselTerminated.Fire(pv);
                        HighLogic.CurrentGame?.flightState?.protoVessels?.Remove(pv);
                    }
                    if (v != null)
                        UnityEngine.Object.DestroyImmediate(v.gameObject);
                    ship.Removed = true;
                    removed++;
                    Debug.Log($"[Homestead] routes: ship «{ship.Name}»: vessel {id:N} removed from the game, it flies the route");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] routes: ship «{ship.Name}»: removing its vessel {ship.VesselId} failed, tried again in the next scene: {e}");
                }
            }
            return removed;
        }

        /// <summary>Shows the summary of the sample that sent a ship to its route (once).</summary>
        public static void ShowSummary()
        {
            if (string.IsNullOrEmpty(_summary))
                return;
            string text = _summary, title = _summaryTitle;
            _summary = _summaryTitle = null;
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadSampleScored", text, title, HighLogic.UISkin,
                    new DialogGUIButton(Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_OK"), () => { })),
                false, HighLogic.UISkin);
        }

        // ------------------------------------------------------------ back from the route (порция 4-2в)

        /// <summary>The ship's vessel was in orbit when it was scored (depot A is an orbit): it comes back there. A ship of a surface
        /// depot — <see cref="SurfaceReturn"/> (ВЭ5, Д-route-2).</summary>
        public static bool BackInOrbit(ConfigNode snapshot) =>
            string.Equals(snapshot?.GetValue("sit"), Vessel.Situations.ORBITING.ToString(), StringComparison.OrdinalIgnoreCase);

        /// <summary>Where the ship comes back to, the end of the window's text keys: «» — its orbit, «List» — the list of ships, «Ground».</summary>
        public static string BackTo(ScenarioPersister reg, FleetShip ship)
        {
            var snaps = ship == null ? null : reg?.LeadOf(ship)?.Snapshots;
            if (snaps == null || !snaps.TryGetValue(ship.Id, out var snap)) return "";
            return SurfaceReturn.ToList(snap) ? "List" : SurfaceReturn.OnGround(snap) ? "Ground" : "";
        }

        /// <summary>
        /// Takes a ship out of its fleet and brings its vessel back (8.9, Б7): with empty tanks, on the orbit it had when its sample
        /// was scored at depot A (the orbit goes on from then: it is where the vessel would be); a ship of a surface depot — into
        /// the list on the home world, on the ground elsewhere (<see cref="SurfaceReturn"/>). Only if the rest of the fleet
        /// carries the cargo (the registry checks). Null — back, else why not. The ship is out of the fleet only once its vessel
        /// is back; a vessel that cannot be made puts the ship back.
        /// </summary>
        public static string Withdraw(ScenarioPersister reg, FleetShip ship)
        {
            if (reg == null || ship == null)
            {
                Debug.LogError($"[Homestead] routes: take out {(ship == null ? "no ship" : $"«{ship.Name}»")}: no registry or no ship (taken out already?)");
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_BACK_FAILED");
            }
            string why = WithdrawRefusal(reg, ship);
            if (why != null)
                return why;
            // a one-way ship (СЕР24): no vessel to bring back — it only leaves the fleet
            if (ship.Disposable)
            {
                if (!reg.RemoveOneWayShip(ship, false, out string gone))
                    return gone;
                AfterChange();
                return null;
            }
            var snap = reg.LeadOf(ship).Snapshots[ship.Id];
            if (!reg.RemoveShip(ship, true, out _, out string failure))
                return failure;
            var copy = AfterRoute(ship, snap);
            if (SurfaceReturn.ToList(copy))
                return IntoList(reg, ship, copy);
            Vessel back;
            // the crew in their seats of the copy (RouteCrew.Prepare: off assignment, a seat of a kerbal gone — empty)
            copy.RemoveNodes(SurfaceReturn.CraftNode);
            double movedM = 0, reachM = 0;
            if (SurfaceReturn.OnGround(copy))
            {
                string taken = SurfaceReturn.Place(copy, ship.Name, out movedM, out reachM);
                if (taken != null)
                    return taken;
            }
            var going = RouteCrew.Prepare(ship, copy, out var crewData);
            try
            {
                back = Spawn(copy, ship.Name);
            }
            catch (Exception e)
            {
                RouteCrew.Undo(going);
                Debug.LogError($"[Homestead] routes: ship «{ship.Name}» ({ship.Id}): its vessel could not be made, the ship stays in the fleet: {e}");
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_BACK_FAILED");
            }
            if (!reg.RemoveShip(ship, false, out _, out failure))
            {
                // the check passed a moment ago: should not happen — the vessel just made goes again, the ship stays
                Debug.LogError($"[Homestead] routes: ship «{ship.Name}» ({ship.Id}): leaving the fleet failed after its check ({failure}) — " +
                               "the vessel just made is removed, the ship stays in the fleet");
                RemoveMade(back);
                RouteCrew.Undo(going);
                return failure;
            }
            // its size for the base's plan and for the next ship back (Р89): the vessel is not loaded, nobody has measured it
            if (reachM > 0)
                Construction.ConstructionScenario.SetSize(back.id, new Construction.Core.Footprint(-reachM, reachM, -reachM, reachM));
            RouteCrew.Aboard(ship, going, back, crewData);
            Debug.Log($"[Homestead] routes: ship «{ship.Name}» ({ship.Id}) is back as vessel {back.id:N} {(BackInOrbit(copy) ? "on its orbit" : "on the ground")} at {ship.Home}");
            if (movedM > 0)
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_ROUTE_FLEET_GROUND_ASIDE", ship.Name, ((int)movedM).ToString()), 10f,
                    ScreenMessageStyle.UPPER_CENTER);
            AfterChange();
            return null;
        }

        /// <summary>ВЭ5: a ship of a depot on the home world's ground into the VAB's or the SPH's list; its crew — at the Space Center.
        /// Null — there, else why not (the ship stays in the fleet).</summary>
        static string IntoList(ScenarioPersister reg, FleetShip ship, ConfigNode snap)
        {
            string why = SurfaceReturn.Store(snap, ship.Name, out string id);
            if (why != null)
                return why;
            if (!reg.RemoveShip(ship, false, out _, out string failure))
            {
                // the check passed a moment ago: should not happen — out of the list again, the ship stays
                Debug.LogError($"[Homestead] routes: ship «{ship.Name}» ({ship.Id}): leaving the fleet failed after its check ({failure}) — " +
                               "taken out of the list again, the ship stays in the fleet");
                Finance.FinanceScenario.Instance?.TakeBackStored(id);
                return failure;
            }
            RouteCrew.Home(ship);
            Debug.Log($"[Homestead] routes: ship «{ship.Name}» ({ship.Id}) is back from {ship.Home} in the list of ships");
            AfterChange();
            return null;
        }

        /// <summary>
        /// Cancels the routes A -> B and B -> A (8.9, Б7): only with no cargo either way; every ship of their fleet comes back
        /// (<see cref="Withdraw"/>), then the routes go with their old capacity. Null — cancelled, else why not.
        /// </summary>
        public static string Cancel(ScenarioPersister reg, string aBody, string aBiome, string bBody, string bBiome, bool seats = false)
        {
            string refusal = CancelRefusal(reg, aBody, aBiome, bBody, bBiome, seats);
            if (refusal != null)
                return refusal;
            var lead = reg.FleetRoute(aBody, aBiome, bBody, bBiome, seats);
            // ПК13: while the ships come back the pair's parcels are not checked (the last ship could not leave with them on the
            // way, ScenarioPersister.ParcelsWorse); once the ships are out, the parcels go back to the warehouses they left — a
            // cancel refused at its first ship changes nothing for them
            var pair = seats ? new Route[0]
                : new[] { reg.GetRoute(aBody, aBiome, bBody, bBiome) as Route, reg.GetRoute(bBody, bBiome, aBody, aBiome) as Route }
                    .Where(r => r != null).ToArray();
            foreach (var r in pair)
                reg.Cancelling.Add(r);
            int shipsBefore = lead?.Fleet?.Ships.Count ?? 0;
            try
            {
                if (lead != null)
                {
                    var ships = lead.Fleet.Ships.ToList();
                    for (int i = 0; i < ships.Count; i++)
                    {
                        string why = Withdraw(reg, ships[i]);
                        if (why != null)
                        {
                            // checked before the first but for the room on the ground of a surface depot: the ships back so far
                            // stay back, the routes stay; the fleet got smaller unchecked, so its parcels go back home as at a cancel
                            Debug.LogError($"[Homestead] routes: cancelling {aBody}:{aBiome} <-> {bBody}:{bBiome} stopped after {i} of {ships.Count} " +
                                           $"ships ({why}); back: {string.Join(", ", ships.Take(i).Select(s => s.Name))}");
                            if (i > 0)
                                SendParcelsBack(pair);
                            return why;
                        }
                    }
                }
                SendParcelsBack(pair);
            }
            catch
            {
                // a ship's coming back threw: if the fleet got smaller unchecked, its parcels go back home as at a cancel
                if ((reg.FleetRoute(aBody, aBiome, bBody, bBiome, seats)?.Fleet?.Ships.Count ?? 0) < shipsBefore)
                    SendParcelsBack(pair);
                throw;
            }
            finally
            {
                foreach (var r in pair)
                    reg.Cancelling.Remove(r);
            }
            // a passenger route went with its last ship (ScenarioPersister.DropEmptyRoutes)
            string failure = seats ? null : reg.CancelCargo(aBody, aBiome, bBody, bBiome);
            AfterChange();
            return failure;
        }

        /// <summary>ПК13: the parcels on their way along the routes back on the warehouses they left (a failure — KSP.log).</summary>
        static void SendParcelsBack(IEnumerable<Route> routes)
        {
            foreach (var r in routes)
                if (ScenarioPersister.RouteClosed?.Invoke(r) == false)
                    Debug.LogError($"[Homestead] routes: {r.OriginBody}:{r.OriginBiome} -> {r.DestinationBody}:{r.DestinationBiome}: not every parcel " +
                                   "on its way went back — they keep going");
        }

        /// <summary>Why the pair cannot be cancelled now, or null — everything that can refuse, checked before any ship comes back
        /// (a cancel stopped halfway would leave some ships back and the routes on): the scene, cargo either way, ships kept unread,
        /// every ship able to come back.</summary>
        public static string CancelRefusal(ScenarioPersister reg, string aBody, string aBiome, string bBody, string bBiome, bool seats = false)
        {
            if (reg == null)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_BACK_FAILED");
            if (HighLogic.LoadedSceneIsEditor)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_NOT_IN_EDITOR");
            var routes = seats ? new[] { reg.SeatRoute(aBody, aBiome, bBody, bBiome) }
                : new[] { reg.GetRoute(aBody, aBiome, bBody, bBiome) as Route, reg.GetRoute(bBody, bBiome, aBody, aBiome) as Route };
            foreach (var r in routes)
                if (r != null && r.GetResources().Count > 0)
                    return CargoBlocksCancel(r);
            if (routes.Any(r => r?.HasUnreadShips == true))
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_UNREAD");
            // П52: a passenger route is cancelled when no flight of it is on the way
            if (seats && Passengers.Trips.Between(aBody, aBiome, bBody, bBiome).Count > 0)
                return Localizer.Format("#LOC_Homestead_PAX_TRIP_IN_FLIGHT");
            var lead = reg.FleetRoute(aBody, aBiome, bBody, bBiome, seats);
            if (lead != null)
                foreach (var s in lead.Fleet.Ships)
                {
                    string stuck = ComeBackRefusal(lead, s);
                    if (stuck != null)
                        return stuck;
                }
            return null;
        }

        /// <summary>Parts of a ship's snapshot the game does not have, by ship id (see <see cref="ComeBackRefusal"/>).</summary>
        static readonly Dictionary<string, List<string>> MissingParts = new Dictionary<string, List<string>>();

        /// <summary>Why the ship's vessel cannot come back now, or null: its vessel has not left the game yet (crew aboard, loaded
        /// in flight, a failed leave — a copy would stand next to it), no snapshot, the list of ships does not take it. Not whether its
        /// place on the ground is free: looked for only when it comes back (<see cref="SurfaceReturn.Place"/> reads the relief).</summary>
        static string ComeBackRefusal(Route lead, FleetShip ship)
        {
            if (lead == null || !lead.Snapshots.TryGetValue(ship.Id, out var snap) || snap == null)
            {
                Debug.LogError($"[Homestead] routes: ship «{ship?.Name}» ({ship?.Id}): no fleet or no snapshot — cannot come back");
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_BACK_FAILED");
            }
            if (!ship.Removed)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_NOT_GONE", ship.Name);
            if (!BackInOrbit(snap) && !SurfaceReturn.OnGround(snap))
            {
                if (MissingParts.ContainsKey(ship.Id) == false)
                    Debug.LogError($"[Homestead] routes: ship «{ship.Name}» ({ship.Id}): its snapshot is neither in orbit nor on the ground ({snap.GetValue("sit")})");
                MissingParts[ship.Id] = new List<string>();
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_BACK_FAILED");
            }
            if (SurfaceReturn.ToList(snap) && SurfaceReturn.ListRefusal() is string list)
                return list;
            // a part the game no longer has (its mod removed since): the game would make no vessel — the ship stays. Looked up
            // once per ship (the window asks twice a second; the parts do not change while the game runs)
            if (!MissingParts.TryGetValue(ship.Id, out var missing))
                MissingParts[ship.Id] = missing = snap.GetNodes("PART").Select(p => p.GetValue("name"))
                    .Where(n => PartLoader.getPartInfoByName(n ?? "") == null).Distinct().ToList();
            if (missing.Count > 0)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_PARTS_MISSING", ship.Name, string.Join(", ", missing));
            return null;
        }

        /// <summary>Why the ship cannot be taken out now (the window greys «Снять» by it), or null. Not the cargo: the registry
        /// checks it (RemoveShip).</summary>
        public static string WithdrawRefusal(ScenarioPersister reg, FleetShip ship)
        {
            if (HighLogic.LoadedSceneIsEditor)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_NOT_IN_EDITOR");
            if (ship != null && ship.Disposable)
                return null;   // nothing comes back: the registry checks the cargo
            var lead = reg?.LeadOf(ship);
            // П52: the last ship of a passenger route takes the route with it — not while a flight of it is on the way
            if (ship != null && ship.HasSeats && lead?.Fleet?.Ships.Count == 1
                && Passengers.Trips.Between(lead.OriginBody, lead.OriginBiome, lead.DestinationBody, lead.DestinationBiome).Count > 0)
                return Localizer.Format("#LOC_Homestead_PAX_TRIP_IN_FLIGHT");
            return ComeBackRefusal(lead, ship);
        }

        /// <summary>СЕР24: «Отменить» of a one-way route — its fleet goes at once (no vessel comes back). Null — done.</summary>
        public static string CancelOneWay(ScenarioPersister reg, Route lead)
        {
            string why = CancelOneWayRefusal(reg, lead);
            if (why != null)
                return why;
            why = reg.CancelOneWay(lead, false);
            if (why == null)
                AfterChange();
            return why;
        }

        /// <summary>Why the one-way route cannot be cancelled now, or null (the editor; the cargo of A -> B would not fit) — cheap,
        /// for the window; the cancel checks everything.</summary>
        public static string CancelOneWayRefusal(ScenarioPersister reg, Route lead)
        {
            if (reg == null || lead == null)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_BACK_FAILED");
            if (HighLogic.LoadedSceneIsEditor)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_NOT_IN_EDITOR");
            return reg.CancelOneWayQuickRefusal(lead);
        }

        public static string CargoBlocksCancel(IRoute r)
        {
            // Е4 (20.4): the waste of stations stays on the route while they work — said as such, not as cargo to take off
            var waste = r.GetResources().Where(kv => kv.Value > 0 && Waste.WasteSites.IsWaste(kv.Key)).Select(kv => kv.Key).ToList();
            if (waste.Count > 0)
                return Localizer.Format("#LOC_Homestead_WASTE_ROUTE_CANCEL", $"{r.OriginBody}:{r.OriginBiome}",
                    $"{r.DestinationBody}:{r.DestinationBiome}", string.Join(", ", waste.ToArray()));
            return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_CANCEL_CARGO", $"{r.OriginBody}:{r.OriginBiome}", $"{r.DestinationBody}:{r.DestinationBiome}",
                Colonies.Units.Tonnes(Waste.WasteSites.CargoKg(r.GetResources())));
        }

        /// <summary>A copy of the ship's snapshot as it leaves the route now: the time stamps of its modules later by the time in the
        /// route (<see cref="NodeTimes"/>) — of its own parts, of those in its containers and of the craft kept for the list.</summary>
        static ConfigNode AfterRoute(FleetShip ship, ConfigNode snap)
        {
            var copy = snap.CreateCopy();
            double spent = Finance.FinanceScenario.Now() - ship.InRouteSince;
            int moved = MoveTimes(copy, spent);
            Debug.Log($"[Homestead] routes: «{ship.Name}» ({ship.Id}): {Math.Max(0, spent) / DaySeconds:F1} days in the route, the time stamps of {moved} modules " +
                      "moved by them");
            return copy;
        }

        static int MoveTimes(ConfigNode n, double seconds)
        {
            int moved = 0;
            foreach (ConfigNode child in n.nodes)
            {
                if (child.name == "MODULE")
                {
                    bool any = false;
                    foreach (string field in NodeTimes.Stamps(child.GetValue("name")).Concat(NodeTimes.CatchUp))
                        if (NodeTimes.Move(child.GetValue(field), seconds, out string later))
                        {
                            child.SetValue(field, later);
                            any = true;
                        }
                    if (any) moved++;
                }
                moved += MoveTimes(child, seconds);
            }
            return moved;
        }

        /// <summary>
        /// The snapshot back in the game as a vessel (Game.AddVessel). Its ids are its own (its vessel left the game): new ones
        /// only where something now has them — the vessel's Guid and persistent id, a part's flight id (then the vessel's
        /// reference part follows it) or persistent id.
        /// </summary>
        private static Vessel Spawn(ConfigNode snapshot, string name)
        {
            var game = HighLogic.CurrentGame;
            var node = snapshot.CreateCopy();
            Guid id;
            try
            {
                id = new Guid(node.GetValue("pid"));
            }
            catch (Exception)
            {
                id = Guid.Empty;
            }
            if (id == Guid.Empty || FlightGlobals.FindVessel(id) != null || game.flightState.protoVessels.Any(p => p.vesselID == id))
                node.SetValue("pid", Guid.NewGuid().ToString("N"), true);
            if (!uint.TryParse(node.GetValue("persistentId"), out uint vpid) || FlightGlobals.PersistentVesselIds.ContainsKey(vpid))
                node.SetValue("persistentId", FlightGlobals.GetUniquepersistentId().ToString(), true);
            var flightIds = new HashSet<uint>(game.flightState.protoVessels.SelectMany(p => p.protoPartSnapshots).Select(s => s.flightID));
            foreach (var v in FlightGlobals.Vessels)
                if (v != null && v.loaded)
                    foreach (var p in v.parts)
                        flightIds.Add(p.flightID);
            var renamed = new Dictionary<string, string>();
            foreach (var part in node.GetNodes("PART"))
            {
                if (!uint.TryParse(part.GetValue("uid"), out uint uid) || flightIds.Contains(uid))
                {
                    uint fresh = ShipConstruction.GetUniqueFlightID(game.flightState);
                    renamed[part.GetValue("uid") ?? ""] = fresh.ToString();
                    part.SetValue("uid", fresh.ToString(), true);
                    uid = fresh;
                }
                flightIds.Add(uid);
                if (!uint.TryParse(part.GetValue("persistentId"), out uint ppid) || FlightGlobals.PersistentLoadedPartIds.ContainsKey(ppid)
                    || FlightGlobals.PersistentUnloadedPartIds.ContainsKey(ppid))
                    part.SetValue("persistentId", FlightGlobals.GetUniquepersistentId().ToString(), true);
            }
            if (renamed.TryGetValue(node.GetValue("ref") ?? "", out string newRef))
                node.SetValue("ref", newRef, true);
            ProtoVessel pv;
            Guid made = new Guid(node.GetValue("pid"));
            try
            {
                pv = game.AddVessel(node);
            }
            catch (Exception)
            {
                // ProtoVessel.Load puts the vessel into FlightGlobals before the modules of other mods load: one throwing would
                // leave a half-made vessel that the next save writes — taken out again, then the caller keeps the ship
                var half = FlightGlobals.FindVessel(made);
                if (half != null)
                    RemoveMade(half);
                game.flightState.protoVessels.RemoveAll(p => p.vesselID == made);
                throw;
            }
            if (pv?.vesselRef == null)
            {
                // a part of the snapshot is gone from the game (its mod removed): ProtoVessel.Load shows the stock loading error
                // and makes no vessel — the ship stays in the fleet (the caller's catch)
                if (pv != null)
                    game.flightState.protoVessels.Remove(pv);
                throw new InvalidOperationException($"«{name}»: the game made no vessel from the snapshot (a part missing?)");
            }
            if (!game.flightState.protoVessels.Contains(pv))
                game.flightState.protoVessels.Add(pv);
            Debug.Log($"[Homestead] routes: «{name}» made from its snapshot as {pv.vesselID:N}" +
                      (renamed.Count > 0 ? $", {renamed.Count} parts with new flight ids" : ""));
            return pv.vesselRef;
        }

        /// <summary>A vessel just made (<see cref="Spawn"/>) out of the game again.</summary>
        private static void RemoveMade(Vessel v)
        {
            try
            {
                if (v == null)
                    return;
                HighLogic.CurrentGame?.flightState?.protoVessels?.Remove(v.protoVessel);
                UnityEngine.Object.DestroyImmediate(v.gameObject);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: removing the vessel just made failed — it stays in the game twice with its ship: {e}");
            }
        }

        /// <summary>After vessels came or went outside flight: the scene's lists and the save.</summary>
        private static void AfterChange()
        {
            FleetVesselsRemoval.RefreshScene();
            if (!HighLogic.LoadedSceneIsFlight)
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
        }

        // ------------------------------------------------------------ for the MCP tests (todo/ksp-mcp.md)

        /// <summary>Test: <see cref="Withdraw"/> of the ship by its id; "ok" or why not.</summary>
        public static string McpWithdraw(string shipId)
        {
            var reg = Registry;
            return Withdraw(reg, reg?.ShipById(shipId)) ?? "ok";
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): the ship's snapshot taken anew from a vessel as it stands now — as if its sample had
        /// been scored there (a surface depot's ship without flying a sample); the vessel stays. Says what the snapshot is.</summary>
        public static string McpSnapshotFrom(string shipId, Vessel v)
        {
            var ship = Registry?.ShipById(shipId);
            var lead = Registry?.LeadOf(ship);
            if (lead == null || v == null || !v.loaded)
                return "no such ship, or the vessel is not loaded";
            var snap = Snapshot(v, ship.Crew > 0);
            lead.Snapshots[shipId] = snap;
            ship.ScoredUT = Finance.FinanceScenario.Now();   // its stamps are of now (AfterRoute)
            MissingParts.Remove(shipId);
            return $"«{ship.Name}»: {snap.GetValue("sit")} at {snap.GetValue("lat")}, {snap.GetValue("lon")}, alt {snap.GetValue("alt")}; " +
                   $"craft for the list: {(SurfaceReturn.ToList(snap) ? "kept" : "none")}";
        }

        /// <summary>Test: <see cref="Cancel"/> of the pair; "ok" or why not.</summary>
        public static string McpCancel(string aBody, string aBiome, string bBody, string bBiome) =>
            Cancel(Registry, aBody, aBiome, bBody, bBiome) ?? "ok";

        /// <summary>Test: <see cref="Cancel"/> of the pair's passenger route; "ok" or why not.</summary>
        public static string McpCancelSeats(string aBody, string aBiome, string bBody, string bBiome) =>
            Cancel(Registry, aBody, aBiome, bBody, bBiome, true) ?? "ok";

        /// <summary>Test: the passenger routes, «A <-> B: share, ships (seats, crew)».</summary>
        public static string McpSeatRoutes()
        {
            var reg = Registry;
            if (reg == null)
                return "no registry";
            var routes = reg.SeatRoutes;
            if (routes.Count == 0)
                return "no passenger routes";
            return string.Join("; ", routes.Select(r => $"{r.OriginBody}:{r.OriginBiome} <-> {r.DestinationBody}:{r.DestinationBiome}: " +
                $"share {r.Fleet?.Share ?? 0:P0}, " + string.Join(", ", (r.Fleet?.Ships ?? new List<FleetShip>()).Select(s =>
                    $"«{s.Name}» {s.Id} seats {s.Seats}, crew [{string.Join("|", s.CrewNames)}], removed {s.Removed}"))).ToArray());
        }

        /// <summary>Test (MCP, god mode — a network without flying every sample): a passenger route between two other depots with a
        /// copy of the pair's fleet; "ok" or why not (ScenarioPersister.McpCloneSeatRoute).</summary>
        public static string McpCloneSeatRoute(string aBody, string aBiome, string bBody, string bBiome,
                                               string toABody, string toABiome, string toBBody, string toBBiome) =>
            Registry?.McpCloneSeatRoute(aBody, aBiome, bBody, bBiome, toABody, toABiome, toBBody, toBBiome) ?? "no registry";

        /// <summary>Test: the intensity of the pair's passenger fleet; "ok" or why not.</summary>
        public static string McpSetSeatShare(string aBody, string aBiome, string bBody, string bBiome, double share)
        {
            var reg = Registry;
            var lead = reg?.SeatRoute(aBody, aBiome, bBody, bBiome);
            if (lead == null)
                return "no passenger fleet";
            return reg.SetShare(lead, share, out string failure) ? "ok" : failure;
        }

        /// <summary>Test: a depot gets <paramref name="steps"/> a day of a resource from nowhere (NegotiateProvider). Returns the
        /// answer of the depot.</summary>
        public static string McpProvide(string body, string biome, string resource, int steps)
        {
            var reg = Registry;
            if (reg == null)
                return "no registry";
            var depot = reg.GetDepot(body, biome);
            var r = depot.NegotiateProvider(new Dictionary<string, int> { { resource, steps } });
            Debug.Log($"[Homestead] routes: MCP test: {body}:{biome} gets {resource} {steps} a day: {r?.GetType().Name}");
            return r?.GetType().Name ?? "null";
        }

        /// <summary>Test: the intensity of the fleet of a pair of depots; "ok" or why not.</summary>
        public static string McpSetShare(string aBody, string aBiome, string bBody, string bBiome, double share)
        {
            var reg = Registry;
            var lead = reg?.FleetRoute(aBody, aBiome, bBody, bBiome);
            if (lead == null)
                return "no fleet";
            return reg.SetShare(lead, share, out string failure) ? "ok" : failure;
        }

        /// <summary>Test: the cargo of a route (Route.AddResource / RemoveResource, as the transfers window does).</summary>
        public static string McpCargo(string aBody, string aBiome, string bBody, string bBiome, string resource, int steps)
        {
            var route = Registry?.GetRoute(aBody, aBiome, bBody, bBiome);
            if (route == null)
                return "no route";
            var r = steps >= 0 ? route.AddResource(resource, steps) : route.RemoveResource(resource, -steps);
            return r is ParcelsHoldNegotiationResult held ? r.GetType().Name + ": " + held.Message : r?.GetType().Name ?? "null";
        }

        /// <summary>Test: the cargo of every route on its way and when more of it would come, days from now.</summary>
        public static string McpOrders()
        {
            var reg = Registry;
            if (reg == null)
                return "no registry";
            double now = Finance.FinanceScenario.Now();
            string D(double ut) => ((ut - now) / DaySeconds).ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            return string.Join("\n", reg.GetRoutes().OfType<Route>().Select(r =>
                $"{r.OriginBody}:{r.OriginBiome} -> {r.DestinationBody}:{r.DestinationBiome}: {r.CargoKg:F0} of {r.Payload} kg; all [" +
                string.Join(", ", r.GetResources().Select(p => p.Key + " " + p.Value).ToArray()) + "]; on the way [" +
                string.Join(", ", r.OnWay.All.Select(o => $"{o.Resource} {o.Steps} in {D(o.ArrivesUT)} d").ToArray()) + "]; carriers [" +
                string.Join(", ", CargoCarriers.Of(r, now).OrderBy(c => c.ArrivesUT).Select(c => $"{c.KgPerDay:F1} kg/d in {D(c.ArrivesUT)} d (way {c.LegDays:F3}" +
                    $"{(double.IsNaN(c.OpensUT) ? "" : ", window in " + D(c.OpensUT))})").ToArray()) + "]").ToArray());
        }
    }

    /// <summary>Removes the vessels that left for their routes (<see cref="Fleets.RemoveVessels"/>) when a scene starts, saves,
    /// and in the Space Center shows the summary of the sample. Waits a few frames, as the stock recovery does (KSCFrameDelay).</summary>
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    public class FleetVesselsRemoval : MonoBehaviour
    {
        private IEnumerator Start()
        {
            var scene = HighLogic.LoadedScene;
            if (scene != GameScenes.SPACECENTER && scene != GameScenes.TRACKSTATION && scene != GameScenes.FLIGHT)
                yield break;
            for (int i = 0; i < 5; i++)
                yield return null;
            Remove();
        }

        private static void Remove()
        {
            try
            {
                var reg = Fleets.Registry;
                if (reg == null || !reg.IsLoaded)
                {
                    Debug.LogWarning($"[Homestead] routes: {HighLogic.LoadedScene}: no registry of routes loaded — the vessels of the " +
                                     "fleets are not looked for in this scene");
                    return;
                }
                int removed = Fleets.RemoveVessels(reg);
                if (removed > 0)
                {
                    RefreshScene();
                    if (!HighLogic.LoadedSceneIsFlight)
                        GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                }
                if (HighLogic.LoadedScene == GameScenes.SPACECENTER)
                    Fleets.ShowSummary();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: removing the vessels of the fleets failed: {e}");
            }
        }

        /// <summary>The tracking station's list and the Space Center's markers are rebuilt (as MonitorFilterSave's delete does).</summary>
        internal static void RefreshScene()
        {
            try
            {
                if (HighLogic.LoadedScene == GameScenes.TRACKSTATION)
                {
                    var ts = FindObjectOfType<KSP.UI.Screens.SpaceTracking>();
                    var build = typeof(KSP.UI.Screens.SpaceTracking).GetMethod("buildVesselsList",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    if (ts != null && build != null)
                        build.Invoke(ts, null);
                }
                else if (HighLogic.LoadedScene == GameScenes.SPACECENTER && KSP.UI.Screens.KSCVesselMarkers.fetch != null)
                    KSP.UI.Screens.KSCVesselMarkers.fetch.RefreshMarkers();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] routes: the scene's list of vessels not rebuilt after the removal: {e.Message}");
            }
        }
    }
}
