using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Departments.Core;
using Homestead.Finance;
using Homestead.UI.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Departments
{
    /// <summary>
    /// A module of a colony built on the spot (todo/departments-tz.md, D-4, D-5; rules_departments.txt ОТ21–ОТ30): the thin public
    /// methods the window (D-8) and MCP call — place a build, set its reserves or «Авто», cancel it — and its end, the module fallen
    /// on the node's warehouse. Placing: the pair part + recipe open in the tree, its record in the list (ОТ19), the body's
    /// departments (ОТ23, ОТ35), a free stream of every material (ОТ25, the yard's function), the money (ОТ24: the work × the
    /// experience multiplier, ФН16) — refused before anything is taken, with the reason; then a work «module» at the end of the
    /// node's queue (ОТ28). Its course in the queue — Construction/JobsModule.cs.
    /// </summary>
    public static class ModuleBuilds
    {
        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Dept_" + key, args);

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static string Money(double v) => NumberFormat.Number(v, 0, Ru) ?? "0";

        static string T(double v) => NumberFormat.Number(v, v < 10 ? 2 : 1, Ru) ?? "0";

        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        static void SayOnce(string key, string text)
        {
            if (_said.Add(key)) Debug.LogError(text);
        }

        /// <summary>A save is (re)loaded (Jobs.Loaded): its works' ids are its own — their failures are said again.</summary>
        internal static void Loaded() => _said.Clear();

        // ------------------------------------------------------------------ the pair part + recipe in the game

        /// <summary>A module of a colony with one recipe, as the game has it: the part, the recipe's index among its options (0 and
        /// no option for a part without a recipe changer — its converter's own recipe), the option, its title for the player.</summary>
        internal sealed class Pair
        {
            public AvailablePart Info;
            public int Index;
            public Homestead_RecipeOption Option;
            public string Title;
            /// <summary>Why it may not be built in this game (not researched, a closed recipe); null — open.</summary>
            public string Closed;
        }

        /// <summary>The pair <paramref name="part"/> (the game's dotted name) + <paramref name="recipeKey"/>; null with
        /// <paramref name="why"/> — no such part, or no such recipe on it.</summary>
        internal static Pair Resolve(string part, string recipeKey, out string why)
        {
            why = null;
            var info = string.IsNullOrEmpty(part) ? null : PartLoader.getPartInfoByName(part);
            var prefab = info?.partPrefab;
            if (prefab == null)
            {
                why = L("NoPart", part ?? "");
                return null;
            }
            var p = new Pair { Info = info, Title = info.title };
            var options = prefab.FindModulesImplementing<Homestead_RecipeOption>();
            if (prefab.Modules.GetModule<Homestead_RecipeOptionController>() != null && options.Count > 0)
            {
                p.Index = options.FindIndex(o => o.RecipeKey == recipeKey);
                if (p.Index < 0)
                {
                    why = L("NoRecipe", info.title, recipeKey ?? "");
                    return null;
                }
                p.Option = options[p.Index];
                if (!string.IsNullOrEmpty(p.Option.DisplayName)) p.Title = $"{info.title} ({p.Option.DisplayName})";
            }
            else
            {
                // the six modules without a changer (the life support, the waste processor…): their converter's own recipe
                var converter = prefab.FindModuleImplementing<Homestead_AbstractPartModule>();
                if (converter == null || string.IsNullOrEmpty(converter.RecipeKey) || converter.RecipeKey != recipeKey)
                {
                    why = L("NoRecipe", info.title, recipeKey ?? "");
                    return null;
                }
            }
            bool career = HighLogic.CurrentGame != null && HighLogic.CurrentGame.Mode != Game.Modes.SANDBOX && ResearchAndDevelopment.Instance != null;
            if (info.TechHidden || career && !ResearchAndDevelopment.PartModelPurchased(info) && !ResearchAndDevelopment.IsExperimentalPart(info))
                p.Closed = L("Locked", info.title);
            else if (p.Option != null)
                p.Closed = p.Option.ClosedMessage;
            else if (!Trials.FieldTrials.IsRecipeOpen(recipeKey))
                p.Closed = Trials.FieldTrials.ClosedMessage(recipeKey, info.title);
            return p;
        }

        /// <summary>The departments' letters as the player reads them: «тяжёлая промышленность, точные приборы».</summary>
        public static string Names(DeptSet set)
        {
            var names = new List<string>();
            foreach (char c in DepartmentRules.Letters(set))
                names.Add(L("Name" + c));
            return string.Join(", ", names.ToArray());
        }

        // ------------------------------------------------------------------ placing (ОТ23–ОТ25)

        /// <summary>
        /// A pair at a node as its placing would go (D-8, ОТ23 — what the window shows before the press): the record, the order with
        /// its stocks (their steps once the streams were read), the departments the body lacks, the node's free stream of each
        /// material, the reserve each would take («Авто» or the flows given), the work, the experience and the price, and the first
        /// refusal in <see cref="Place"/>'s order — null when it may be placed now. Filled as far as the checks went.
        /// </summary>
        internal sealed class Plan
        {
            public Pair Pair;
            public ModuleBuild Build;
            public ModuleOrder Order;
            public IDepot Depot;
            public DeptSet Missing;
            /// <summary>Steps a day of the node's stream free now, by material (read before the reserve).</summary>
            public Dictionary<string, int> Free;
            /// <summary>Steps a day each material would reserve; null — refused before (or at) the streams.</summary>
            public Dictionary<string, int> Reserve;
            public double Work, Pieces, Multiplier = double.NaN, Price = double.NaN;
            public string Refusal;
            /// <summary>Refused for the money only (ФН16): every other check passed.</summary>
            public bool MoneyOnly;
        }

        /// <summary>The checks of <see cref="Place"/> in its order with nothing taken or reserved: see <see cref="Plan"/>.</summary>
        internal static Plan Check(string body, string biome, string part, string recipeKey, IDictionary<string, int> flows)
        {
            var plan = new Plan();
            var fin = FinanceScenario.Instance;
            var reg = Routes.Fleets.Registry;
            // the finance model too: the experience multiplier of the price is its (a broken install — refused, not thrown)
            if (fin == null || reg == null || !ConstructionScenario.IsLoaded || Finances.Model == null)
            {
                if (_said.Add("notready"))
                    Debug.LogWarning($"[Homestead] departments: a build refused, not ready — finance {fin != null}, routes {reg != null}, " +
                                     $"queue {ConstructionScenario.IsLoaded}, finance model {Finances.Model != null}");
                return Refused(plan, L("NotReady"));
            }
            if (!DepartmentParameters.On) return Refused(plan, L("Off"));
            // ОТ22: on Kerbin's surface the construction department puts modules up (ФН42–ФН47)
            if (Colonies.Places.IsHomeSurfaceDepot(body, biome)) return Refused(plan, L("HomeSurface"));
            if (!reg.TryGetDepot(body, biome, out var depot) || depot == null) return Refused(plan, Messenger.MISSING_DEPOT_MESSAGE);
            plan.Depot = depot;
            var pair = Resolve(part, recipeKey, out string why);
            if (pair == null) return Refused(plan, why);
            plan.Pair = pair;
            if (pair.Closed != null) return Refused(plan, pair.Closed);
            // a yard, a freight yard, an academy that would not join this depot: said before it is paid for
            var recipe = JoiningModule.VariantsOf(pair.Info.partPrefab).ElementAtOrDefault(pair.Index)?.Recipe;
            // ...and any module whose recipe never works at this place: He-3 of the regolith on Duna, a repository in orbit, crystals on the ground (КТР-2)
            string barred = pair.Option?.SpotRefusal(body, biome) ?? Yard.Shipyard.DeployRefusal(recipe, body, biome, reg) ?? Roads.RoadSites.YardRefusal(recipe, body, biome) ?? Training.AcademyRules.DeployRefusal(recipe, body);
            if (barred != null) return Refused(plan, barred);
            var table = DepartmentList.Table;
            if (table == null) return Refused(plan, L("NoList"));
            var b = table.Build(pair.Info.name, recipeKey);
            if (b == null) return Refused(plan, L("NoRecord", pair.Title));
            plan.Build = b;
            var o = new ModuleOrder
            {
                Body = body, Biome = biome, Part = pair.Info.name, RecipeKey = recipeKey, Name = pair.Title, Needed = b.Needed,
                MassT = b.MassT,
            };
            foreach (var kv in b.Materials) o.Materials[kv.Key] = kv.Value;
            if (b.Uranium != null)
            {
                o.Uranium = b.Uranium;
                o.Materials[b.Uranium] = b.UraniumUnits;
            }
            o.MakeStocks();
            plan.Order = o;
            plan.Work = JobRules.WorkOf(b.MassT);
            // ОТ24: the work × the multiplier of the pair's counter now, the materials not in money (shown whatever is refused)
            plan.Pieces = fin.Pieces(Ships.ShipCopies.ModuleKey(pair.Info, pair.Index));
            plan.Multiplier = Finance.Core.Experience.Multiplier(Finances.Model, plan.Pieces);
            plan.Price = ModuleBuildRules.Price(b.WorkF, plan.Multiplier);
            plan.Free = YardOrders.Free(depot, o.Stocks.Keys);
            // ОТ23, ОТ35: the departments first — before the streams and the money
            plan.Missing = DepartmentPresence.Missing(body, b.Needed, reg);
            if (plan.Missing != DeptSet.None) return Refused(plan, L("Missing", BodyTitle(body), Names(plan.Missing), pair.Title));
            plan.Reserve = YardOrders.Reserve(o, depot, flows, plan.Work, out why);
            if (plan.Reserve == null) return Refused(plan, why);
            if (double.IsNaN(plan.Price) || !(plan.Work > 0))
            {
                // the window asks it twice a second: said once
                SayOnce("price|" + pair.Info.name + "|" + recipeKey, $"[Homestead] departments: the build of «{pair.Title}» priced {plan.Price} " +
                        $"(work_f {b.WorkF}, {plan.Pieces} pieces), work {plan.Work} — refused");
                return Refused(plan, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            why = fin.YardRefusal(plan.Price);
            if (why != null)
            {
                plan.MoneyOnly = true;
                return Refused(plan, why);
            }
            return plan;
        }

        static Plan Refused(Plan plan, string why)
        {
            plan.Refusal = why;
            return plan;
        }

        /// <summary>
        /// Places the build of the module <paramref name="part"/> (the game's name) with the recipe <paramref name="recipeKey"/> at
        /// the node body:biome, each material reserving <paramref name="flows"/> steps a day of the node's stream (at least 1, at
        /// most what is free; null — «Авто», ОТ25). Null and the work when placed (the money taken, the streams reserved, the work at
        /// the end of the node's queue), else why not (nothing changed).
        /// </summary>
        public static string Place(string body, string biome, string part, string recipeKey, IDictionary<string, int> flows, out JobRecord job)
        {
            job = null;
            var plan = Check(body, biome, part, recipeKey, flows);
            if (plan.Refusal != null) return plan.Refusal;
            var fin = FinanceScenario.Instance;
            var depot = plan.Depot;
            var pair = plan.Pair;
            var b = plan.Build;
            var o = plan.Order;
            var reserve = plan.Reserve;
            double work = plan.Work, pieces = plan.Pieces, price = plan.Price;
            string why;
            // the streams first: a reserve the depot refuses now costs nothing; the money after — refused, the reserves go back
            if (reserve.Count > 0 && depot.NegotiateConsumer(new Dictionary<string, int>(reserve, StringComparer.Ordinal)) is FailedNegotiationResult failed)
            {
                Debug.LogError($"[Homestead] departments: «{pair.Title}» at {body}:{biome}: the depot refused the reserves " +
                               $"[{Brigades.BookedText(reserve)}] it had free a moment ago (missing [{Brigades.BookedText(failed.MissingResources)}]) — not placed");
                return Localizer.Format("#LOC_Homestead_Yard_ReserveFailed");
            }
            why = fin.YardPay(price, pair.Title, FinanceScenario.ModuleArticle);
            if (why != null)
            {
                Brigades.Release(reserve, body + ":" + biome, $"module build «{pair.Title}» (not paid)", depot);
                return why;
            }
            try
            {
                double now = Planetarium.GetUniversalTime();
                o.Paid = price;
                foreach (var kv in reserve)
                {
                    o.Stocks[kv.Key].Flow = kv.Value;
                    o.Stocks[kv.Key].FlowUT = now;
                }
                // ОТ28: a work at the end of the node's queue, begun at once (it holds nothing of the depot)
                job = new JobRecord
                {
                    Kind = JobRecord.Module, Body = body, Biome = biome, Work = work, Started = true, QueuedUT = now, StartedUT = now,
                    Build = o,
                };
                if (!ConstructionScenario.AddJob(job)) throw new InvalidOperationException("the queue's scenario is not loaded");
                o.JobId = job.Id;
            }
            catch (Exception ex)
            {
                // the money first: nothing after may keep it
                bool back = fin.YardRefund(price, pair.Title, FinanceScenario.ModuleArticle);
                Debug.LogError($"[Homestead] departments: «{pair.Title}» paid {price:F0} but not placed — " + (back ? "given back" : "NOT given back") + $": {ex}");
                try
                {
                    if (job != null) ConstructionScenario.RemoveJob(job);
                    Brigades.Release(reserve, body + ":" + biome, $"module build «{pair.Title}» (not placed)", depot);
                }
                catch (Exception ex2)
                {
                    Debug.LogError($"[Homestead] departments: «{pair.Title}»: its reserves [{Brigades.BookedText(reserve)}] or work not taken back: {ex2}");
                }
                job = null;
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            Debug.Log($"[Homestead] departments: «{pair.Title}» ({pair.Info.name} {recipeKey}, needs «{DepartmentRules.Letters(b.Needed)}») placed at " +
                      $"{body}:{biome} as work {job.Id} — paid {price:F2} (work_f {b.WorkF:F2} × {price / b.WorkF:0.####} at {pieces:0.###} pieces), " +
                      $"{work:0.###} CP·days; materials " + string.Join(", ", o.Materials.Select(kv => $"{kv.Key} {kv.Value:0.####}").ToArray()) +
                      $"; reserves [{Brigades.BookedText(reserve)}] steps a day");
            Jobs.Poke();
            return null;
        }

        /// <summary>A body's name as the player reads it; its internal name when the game has not the body.</summary>
        internal static string BodyTitle(string body)
        {
            var b = FlightGlobals.GetBodyByName(body ?? "");
            return b != null ? b.displayName.LocalizeRemoveGender() : body;
        }

        /// <summary>The build of a queue's work <paramref name="jobId"/>; null with <paramref name="why"/> — no such work, or not a build.</summary>
        static JobRecord Of(int jobId, out string why)
        {
            why = null;
            var j = ConstructionScenario.Job(jobId);
            if (j == null) why = Localizer.Format("#LOC_Homestead_Job_Gone");
            else if (!j.IsModule || j.Build == null) why = L("NotBuild", jobId);
            return why == null ? j : null;
        }

        /// <summary>ОТ25: a material's reserve of the build <paramref name="jobId"/> set to <paramref name="steps"/> steps a day (more
        /// only of what is free, less freed at once). Null — done; else why not (nothing changed).</summary>
        public static string SetFlow(int jobId, string resource, int steps)
        {
            var j = Of(jobId, out string why);
            return j == null ? why : YardOrders.SetFlowOf(j.Build, resource, steps);
        }

        /// <summary>ОТ25 «Авто» for the build <paramref name="jobId"/>, set at once. Null — done; else why not.</summary>
        public static string SetAuto(int jobId)
        {
            var j = Of(jobId, out string why);
            return j == null ? why : YardOrders.SetAutoOf(j.Build, j.Left);
        }

        // ------------------------------------------------------------------ cancel (ОТ30)

        /// <summary>ОТ30: cancels the build <paramref name="jobId"/> — the message (the queue's tab calls Jobs.Cancel, which comes here).</summary>
        public static string Cancel(int jobId) => Jobs.Cancel(jobId);

        /// <summary>
        /// ОТ30: a build cancelled before it is ready (Jobs.Cancel) — 100 % of what it paid back, its reserves back at once, its work
        /// gone (the materials gathered and the CP are lost, no experience). Works with the departments switched off too (no dead end).
        /// Refused only when there is no money in this game to give it to (nothing changed). The message.
        /// </summary>
        internal static string CancelJob(JobRecord j)
        {
            var o = j.Build;
            if (o == null)
            {
                ConstructionScenario.RemoveJob(j);
                Debug.LogError($"[Homestead] departments: work {j.Id} at {j.Node} cancelled — it had no build record");
                return L("JobAlone", j.Node);
            }
            var fin = FinanceScenario.Instance;
            if (fin == null || !fin.YardRefund(o.Paid, o.Name, FinanceScenario.ModuleArticle)) return Localizer.Format("#LOC_Homestead_Yard_NoFunds");
            // the money is back: whatever fails after must not leave the work to be refunded again
            ConstructionScenario.RemoveJob(j);
            YardOrders.EndReserves(o);
            Debug.Log($"[Homestead] departments: «{o.Name}» at {j.Node} (work {j.Id}) cancelled after {j.Done:0.###} of {j.Work:0.###} CP·days — " +
                      $"{o.Paid:F2} given back; gathered lost: " +
                      string.Join(", ", o.Stocks.Values.Select(s => $"{s.Name} {s.Got:0.###}/{s.Need:0.###}").ToArray()));
            return L("Cancelled", o.Name, j.Node, Money(o.Paid));
        }

        /// <summary>The question of the queue's tab before a cancel of a build (ОТ30): what comes back, what is lost.</summary>
        internal static string CancelText(JobRecord j) =>
            j.Build == null ? L("CancelTextAlone", j.Node) : L("CancelText", j.Build.Name, j.Node, Money(j.Build.Paid), Jobs.Tonnes(j.Done));

        // ------------------------------------------------------------------ the end (ОТ29, D-5)

        /// <summary>
        /// D-5, ОТ29: the build done with all its materials in — the module falls packed on the node's warehouse: the prefab's
        /// snapshot with the recipe chosen (the changer's saved index and key, its sealed fuel), the recipe's mass and price (А2:
        /// snapshot.mass, which the place's weight and a frame's mass read), what was paid in its record (Ф-12), marked «flown» —
        /// that is «counted» too — and its piece counted for experience now (ФН33). The work and its reserves go. False — not
        /// dropped (KSP.log says why once, the queue's line says so): the work stays and is tried again every second.
        /// </summary>
        internal static bool Built(JobRecord j)
        {
            var o = j.Build;
            if (o == null || FinanceScenario.Instance == null || !ConstructionScenario.IsLoaded) return false;
            ConfigNode node;
            var tally = new Ships.ShipCopies.PieceTally();
            try
            {
                node = PlaceNode(o);
                Ships.ShipCopies.MarkFlown(node, tally);
            }
            catch (Exception e)
            {
                SayOnce("drop " + j.Id, $"[Homestead] departments: «{o.Name}» at {j.Node} (work {j.Id}) is built but does not fall on the " +
                                        $"warehouse (tried again every second, logged once; a cancel gives back {o.Paid:F2}): {e}");
                return false;
            }
            var place = ConstructionScenario.Add(j.Body, j.Biome, node, 1, true, L("FromBuild"));
            if (place == null) return false;
            if (!ConstructionScenario.RemoveJob(j))
            {
                // the work would stay and drop a module every second: the place goes back off the warehouse
                ConstructionScenario.Remove(place.Id);
                SayOnce("remove " + j.Id, $"[Homestead] departments: «{o.Name}» at {j.Node} (work {j.Id}) built, but its work would not leave the " +
                                          "queue — the module taken back off the warehouse, tried again every second (logged once)");
                return false;
            }
            // the place is there and the work gone: what fails now is only said
            try
            {
                YardOrders.EndReserves(o);
                if (tally.Pieces.Count > 0)
                {
                    FinanceScenario.Instance.AddPieces(tally.Pieces);
                    FinanceLog.Info($"experience: «{o.Name}» built at {j.Node}: +{tally.Total:0.###} pieces of " +
                                    string.Join(", ", tally.Pieces.Keys.ToArray()));
                }
                Debug.Log($"[Homestead] departments: «{o.Name}» built at {j.Node} after {j.Work:0.###} CP·days (work {j.Id}) — place {place.Id} " +
                          $"({place.PartName}, {node.GetValue("mass")} t), flown; paid {o.Paid:F2}");
                Messenger.DisplayMessage(L("Dropped", j.Node, o.Name));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] departments: «{o.Name}» is on the warehouse of {j.Node} (place {place.Id}), but its reserves, " +
                               $"experience ({tally.Total:0.###} pieces) or message failed: {e}");
            }
            return true;
        }

        /// <summary>The packed module of a build as a snapshot of the game (D-5): see <see cref="Built"/>. Throws when the part or
        /// its recipe is gone from the game, or the snapshot has no changer to hold the recipe.</summary>
        internal static ConfigNode PlaceNode(ModuleOrder o) => PlaceNode(o.Part, o.RecipeKey, o.Paid);

        /// <summary>The same by the part (the game's name), its recipe and what was paid for it — also a module the construction
        /// department puts up on Kerbin (HomeSites.Sites).</summary>
        internal static ConfigNode PlaceNode(string part, string recipeKey, double paid)
        {
            var pair = Resolve(part, recipeKey, out string why);
            if (pair == null) throw new InvalidOperationException(why);
            var info = pair.Info;
            var prefab = info.partPrefab;
            var node = new ConfigNode("PART");
            new ProtoPartSnapshot(prefab, null).Save(node);
            var modules = node.GetNodes("MODULE");
            if (pair.Option != null)
            {
                var rc = modules.FirstOrDefault(m => m.GetValue("name") == nameof(Homestead_RecipeOptionController));
                if (rc == null) throw new InvalidOperationException($"{info.name}: no recipe changer in its snapshot");
                rc.SetValue(Homestead_RecipeOptionController.SelectedRecipeField, pair.Index.ToString(CultureInfo.InvariantCulture), true);
                rc.SetValue(Homestead_RecipeOptionController.SelectedRecipeKeyField, recipeKey, true);
                rc.SetValue(nameof(Homestead_RecipeOptionController.sealedFuel), pair.Option.SealedFuel ?? "", true);
            }
            // А2: the recipe's mass and price, as the changer gives them a live part
            double mass = pair.Option != null && pair.Option.ModuleMass > 0 ? pair.Option.ModuleMass : prefab.mass;
            double cost = pair.Option != null && pair.Option.ModuleCost > 0 ? pair.Option.ModuleCost : info.cost;
            node.SetValue("mass", mass.ToString("R", CultureInfo.InvariantCulture), true);
            node.SetValue("modMass", (mass - prefab.mass).ToString("R", CultureInfo.InvariantCulture), true);
            node.SetValue("modCost", (cost - info.cost).ToString("R", CultureInfo.InvariantCulture), true);
            // Ф-12: what was paid lives with the copy (a recovery or a scrapping gives back at most that)
            var rec = modules.FirstOrDefault(m => m.GetValue("name") == Ships.ShipCopies.ModuleName);
            if (rec == null && prefab.Modules.GetModule<Ships.Homestead_PartRecord>() != null)
            {
                rec = node.AddNode("MODULE");
                rec.AddValue("name", Ships.ShipCopies.ModuleName);
            }
            if (rec != null)
            {
                rec.SetValue("paid", paid.ToString("R", CultureInfo.InvariantCulture), true);
                rec.SetValue("paidRes", "0", true);
                rec.SetValue("flown", false, true);
            }
            return node;
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Departments.ModuleBuilds)

        /// <summary>Test (MCP, god mode, mcp_* saves): places the build of <paramref name="part"/> + <paramref name="recipeKey"/> at
        /// body:biome with «Авто»; the result as text.</summary>
        public static string McpPlace(string body, string biome, string part, string recipeKey) => McpPlaceWith(body, biome, part, recipeKey, null);

        /// <summary>Test (MCP): <see cref="McpPlace"/> with the reserves «Alloys=3,MaterialKits=40» (steps a day) instead of «Авто».</summary>
        public static string McpPlaceWith(string body, string biome, string part, string recipeKey, string flows)
        {
            Dictionary<string, int> d = null;
            if (!string.IsNullOrEmpty(flows))
            {
                d = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var item in flows.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var bits = item.Split('=');
                    if (bits.Length != 2 || !int.TryParse(bits[1].Trim(), out int n)) return $"«{item}»: resource=steps";
                    d[bits[0].Trim()] = n;
                }
            }
            double before = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            string why = Place(body, biome, part, recipeKey, d, out var j);
            double after = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            return why != null ? "refused: " + why : $"placed: work {j.Id}, funds {before:F2} -> {after:F2}\n" + McpList();
        }

        /// <summary>Test (MCP): the builds of every queue — node, pair, paid, CP·days, cap, state, each stock.</summary>
        public static string McpList()
        {
            var sb = new StringBuilder();
            var all = ConstructionScenario.AllJobs.Where(j => j.IsModule).ToList();
            sb.Append($"{all.Count} builds");
            foreach (var j in all)
            {
                var o = j.Build;
                sb.Append($"\nwork {j.Id} at {j.Node}: «{o?.Name}» {o?.Part} {o?.RecipeKey} needs «{(o == null ? "" : DepartmentRules.Letters(o.Needed))}» " +
                          $"paid {o?.Paid:F2} mass {o?.MassT:0.###} t; done {j.Done:0.######}/{j.Work:0.###} cap {j.YardCap:0.######} goes {j.Goes} " +
                          $"failed {o?.Failed} «{j.State}»; stocks " + (o == null ? "-" : string.Join(", ", o.Stocks.Values.Select(st =>
                              $"{st.Name} {st.Got:0.######}/{st.Need:0.######} flow {st.Flow}@{st.FlowUT:0} step {st.PerStep:0.#######}").ToArray())));
            }
            return sb.ToString();
        }

        /// <summary>Test (MCP): a material's reserve of a build set (<see cref="SetFlow"/>), then the builds.</summary>
        public static string McpFlow(int jobId, string resource, int steps) => (SetFlow(jobId, resource, steps) ?? "ok") + "\n" + McpList();

        /// <summary>Test (MCP): «Авто» of a build (<see cref="SetAuto"/>), then the builds.</summary>
        public static string McpAuto(int jobId) => (SetAuto(jobId) ?? "ok") + "\n" + McpList();

        /// <summary>Test (MCP): cancels a build; the funds before and after.</summary>
        public static string McpCancel(int jobId)
        {
            double before = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            string said = Cancel(jobId);
            double after = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            return $"{said}\nfunds {before:F2} -> {after:F2}";
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): a build's materials all gathered now (its reserves end as gathered ones do),
        /// its work left as it is — the queue then takes it to its end through its own path.</summary>
        public static string McpGathered(int jobId)
        {
            var j = Of(jobId, out string why);
            if (j == null) return why;
            foreach (var s in j.Build.Stocks.Values) s.Got = s.Need;
            var reg = Routes.Fleets.Registry;
            if (reg != null && reg.TryGetDepot(j.Body, j.Biome, out var depot) && depot != null)
                YardOrders.Gather(j.Build, depot);
            return McpList();
        }

        /// <summary>
        /// Test (MCP): every build of the list against the game — the part and recipe there, the recipe's mass (А2) the list's mass,
        /// the sealed uranium's mass the module's mass less its materials. The lines that differ; «all N agree» when none.
        /// </summary>
        public static string McpCheckList()
        {
            var table = DepartmentList.Table;
            if (table == null) return "no list";
            var bad = new List<string>();
            int n = 0;
            foreach (var b in table.Builds)
            {
                n++;
                var p = Resolve(b.Part, b.RecipeKey, out string why);
                if (p == null)
                {
                    bad.Add($"{b.Part} {b.RecipeKey}: {why}");
                    continue;
                }
                double mass = p.Option != null && p.Option.ModuleMass > 0 ? p.Option.ModuleMass : p.Info.partPrefab.mass;
                if (Math.Abs(mass - b.MassT) > 1e-6) bad.Add($"{b.Part} {b.RecipeKey}: the game's mass {mass} t, the list's {b.MassT} t");
                double materials = b.Materials.Values.Sum(), uranium = 0;
                if (b.Uranium != null)
                {
                    var def = PartResourceLibrary.Instance?.GetDefinition(b.Uranium);
                    uranium = def != null ? b.UraniumUnits * def.density : double.NaN;
                    string sealedFuel = p.Option?.SealedFuel ?? "";
                    if (sealedFuel.Replace(" ", "") != $"{b.Uranium},{b.UraniumUnits.ToString(CultureInfo.InvariantCulture)}")
                        bad.Add($"{b.Part} {b.RecipeKey}: the list's uranium {b.Uranium},{b.UraniumUnits}, the recipe's sealed fuel «{sealedFuel}»");
                }
                if (!(Math.Abs(materials + uranium - b.MassT) <= 2e-3))
                    bad.Add($"{b.Part} {b.RecipeKey}: materials {materials:0.####} t + uranium {uranium:0.####} t, mass {b.MassT} t");
            }
            return bad.Count == 0 ? $"all {n} agree" : $"{bad.Count} of {n} differ:\n" + string.Join("\n", bad.ToArray());
        }
    }
}
