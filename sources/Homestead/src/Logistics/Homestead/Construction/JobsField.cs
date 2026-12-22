using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using Homestead.Solar;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// A solar station put up in a field of the node (7.5; С33, Р96; Solar/SolarFields): the work «field» of the node's queue — the station's
    /// place is off the warehouse while the work waits and runs and goes back there when it is cancelled, its tonnes in CP·days, as an
    /// unpacking. What the station takes a day (its Maintenance) is held of the node from the step's start. Done — the station joins the node
    /// as its module with the power of the field's light; no more than the lines between the field and the node carry. The pieces of a station
    /// are light (a tonne at most): nothing to ask a crane for.
    /// </summary>
    internal static partial class Jobs
    {
        static string Fl(string key, params object[] args) => SolarFields.L(key, args);

        /// <summary>The whole solar stations on the node's warehouse, for the window: their places.</summary>
        internal static List<Place> FieldStations(string body, string biome) => ConstructionScenario.PlacesOf(body, biome)
            .Where(p => !Halves.IsHalf(p.Part) && SolarSites.IsStation(JoiningModule.FromSnapshot(p.Part)?.Option?.RecipeKey, out _)).ToList();

        /// <summary>The recipe of the station at the field's light; null — <paramref name="why"/>.</summary>
        static IRecipe FieldRecipe(BaseSite f, Place p, out JoiningModule m, out int kw, out string why)
        {
            kw = 0;
            m = JoiningModule.FromSnapshot(p.Part);
            if (m?.Option == null)
            {
                why = Fl("NotStation");
                return null;
            }
            if (f.Solar == null && SolarSites.Pending(f.Body, f.Name) == null)
                SolarSites.OnFounded(f, null);   // its counting failed or was cut off: again
            var recipe = Homestead_ConverterModule.RecipeOnBody(m, f.Body, out why, out _, Colonies.Places.IsHome(FlightGlobals.GetBodyByName(f.Body)), f.Name, Routes.Fleets.Registry);
            if (recipe == null) return null;
            if (SolarSites.StationPower(m.Option.RecipeKey, recipe, out kw)) return recipe;
            why = Fl("NotStation");
            return null;
        }

        static int FieldKw(BaseSite f, Place p) => FieldRecipe(f, p, out _, out int kw, out _) == null ? 0 : kw * Math.Max(1, p.Quantity);

        /// <summary>What the stations the queue holds for the field will give, kW. Asked for the work <paramref name="its"/> — only those that
        /// come before it (begun, or ahead in the queue): two that wait must not keep each other out of the room there is for one.</summary>
        internal static int QueuedKw(BaseSite f, JobRecord its = null)
        {
            var all = ConstructionScenario.AllJobs;
            return (its == null ? all : all.TakeWhile(j => j != its).Concat(all.SkipWhile(j => j != its).Skip(1).Where(j => j.Started)))
                .Where(j => j.IsField && j.Body == f.Body && j.FieldName == f.Name).Sum(j => j.Places.Sum(x => FieldKw(f, x)));
        }

        /// <summary>С33: why the station cannot be put up in the field now — its light, its room, the lines; null — it can. The stations the
        /// queue holds for the field count (<see cref="QueuedKw"/>); <paramref name="its"/> — the work that puts it up, null — a new one.</summary>
        internal static string FieldRefusal(BaseSite f, Place p, JobRecord its = null)
        {
            if (f == null || p == null) return Fl("Gone");
            if (Halves.IsHalf(p.Part)) return Localizer.Format("#LOC_Homestead_Half_NotWhole", JoiningModule.FromSnapshot(p.Part)?.Title ?? p.PartName);
            if (FieldRecipe(f, p, out var m, out int kw, out string why) == null) return why;
            int many = Math.Max(1, p.Quantity);
            var line = PowerLines.Between(f.Body, f.Owner, f.Name);
            if (line == null) return Fl("NoLine");
            int has = SolarFields.PowerOf(f) + QueuedKw(f, its), capacity = PowerLines.Capacity(line);
            if (has + kw * many > capacity) return Fl("LineFull", HomesteadUnits.Format(capacity), HomesteadUnits.Format(has), HomesteadUnits.Format(kw * many));
            int cells = SolarFields.Taken(f) + (its == null ? SolarFields.CellsOf(f, m.Key) * many : 0);
            return cells > SolarFields.Cells(f) ? Fl("NoRoom") : null;
        }

        /// <summary>The player's «Поставить»: the work at the end of the node's queue. The message.</summary>
        internal static string QueueField(string body, string biome, string field, int placeId)
        {
            var f = SolarFields.Get(body, field);
            if (f == null || f.Owner != biome) return Fl("Gone");
            var p = ConstructionScenario.Find(placeId);
            if (p == null || p.Body != body || p.Biome != biome) return Fl("NoPlace");
            string why = FieldRefusal(f, p);
            if (why != null) return why;
            var m = JoiningModule.FromSnapshot(p.Part);
            double tonnes = m.MassT * Math.Max(1, p.Quantity), work = JobRules.WorkOf(tonnes);
            if (!(work > 0))
            {
                Debug.LogError($"[Homestead] fields: the station of place {p.Id} at {body}:{biome} has no mass ({m.MassT}) — not put up");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            var j = new JobRecord
            {
                Kind = JobRecord.Field, Body = body, Biome = biome, QueuedUT = Now, Work = work, FieldName = field, Title = m.LongTitle ?? m.Title, RecipeKey = m.Key, PackT = tonnes,
            };
            j.Places.Add(p);
            if (!ConstructionScenario.AddJob(j)) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            ConstructionScenario.Remove(p.Id);
            Debug.Log($"[Homestead] fields: work {j.Id}: place {p.Id} {m.Key} for {f.Name} off the warehouse");
            return Queued(j);
        }

        static void DescribeField(JobRecord j)
        {
            j.Titles = Fl("JobTitle", j.Title, SolarFields.TitleOf(j.Body, j.FieldName));
            j.MassT = j.PackT;
            j.HeaviestT = 0;
            j.HeaviestTitle = j.Titles;
        }

        /// <summary>One «field» of the queue in its order (LookAt).</summary>
        static bool LookAtField(JobRecord j, IDepot depot, bool brigade, double cp, bool going)
        {
            var f = SolarFields.Get(j.Body, j.FieldName);
            if (f == null)
            {
                j.State = Fl("Gone");   // cancelled by the player: the station goes back to the warehouse
                return going;
            }
            if (!brigade)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateNoBrigade");
                return going;
            }
            if (!j.Started)
            {
                if (going)
                {
                    j.State = Localizer.Format("#LOC_Homestead_Job_StateQueued");
                    return going;
                }
                string why = FieldRefusal(f, j.Places[0], j);
                if (why != null)
                {
                    j.State = why;
                    return going;
                }
                var recipe = FieldRecipe(f, j.Places[0], out _, out _, out _);
                int many = Math.Max(1, j.Places[0].Quantity);
                var need = recipe.InputIngredients.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value * many, StringComparer.Ordinal);
                if (need.Count > 0 && depot.NegotiateConsumer(new Dictionary<string, int>(need)) is FailedNegotiationResult failed)
                {
                    j.State = CampDeploy.MissingText(failed.MissingResources);
                    return going;
                }
                j.Started = true;
                j.StartedUT = Now;
                j.Booked.Clear();
                foreach (var kv in need) j.Booked[kv.Key] = kv.Value;
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} began: «{j.Title}» in {f.Name}, held [{string.Join(", ", need.Select(kv => kv.Key + " " + kv.Value).ToArray())}]");
                Messenger.DisplayMessage(Fl("Started", j.Node, j.Titles));
            }
            j.Goes = true;
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(JobRules.DaysLeft(j.Left, cp)))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>The station stands: it joins the node as its module (the records CampDeploy.Join writes for one of a base).</summary>
        static void FinishField(JobRecord j, Depot depot)
        {
            j.Goes = false;
            var f = SolarFields.Get(j.Body, j.FieldName);
            var p = j.Places[0];
            string why = f == null ? Fl("Gone") : FieldRefusal(f, p, j);
            JoiningModule m = null;
            int kw = 0;
            var recipe = why == null ? FieldRecipe(f, p, out m, out kw, out why) : null;
            if (why == null && depot == null) why = Fl("NoNode");
            if (why != null)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateEnd", why);
                return;
            }
            int many = Math.Max(1, p.Quantity);
            // what the step held is what the station takes from now on
            Brigades.Release(j.Booked, j.Node, "work " + j.Id, depot);
            var all = Enumerable.Repeat(recipe, many).ToList();
            if (depot.Negotiate(all) is FailedNegotiationResult failed)
            {
                // somebody took it between (it cannot be within one step): held again next second, with the step
                j.Booked.Clear();
                j.Started = false;
                j.State = Localizer.Format("#LOC_Homestead_Job_StateEnd", CampDeploy.MissingText(failed.MissingResources));
                return;
            }
            // in the depot from here: the work goes first, else the next second would join the station twice
            j.Booked.Clear();
            ConstructionScenario.RemoveJob(j);
            var records = new List<Valve.Core.ModuleRecord>();
            for (int i = 0; i < many; i++)
            {
                var r = Valve.DebtValve.Of(m, recipe, "");
                if (r == null) continue;
                r.Field = f.Name;
                r.SolarPower = -1;   // not a station of the node's own light (Depot.SolarStations)
                records.Add(r);
            }
            Valve.DebtValve.Record(depot, records, null, null, true);
            try
            {
                Trials.FieldTrials.RecordDeployed(Enumerable.Repeat(m.Key, many).ToList());
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] fields: the journal of the field trials not written for {m.Key} at {f.Name}: {e}");
            }
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: «{j.Title}» ×{many} stands in {f.Name}, {kw} kW each");
            Messenger.DisplayMessage(Fl("Done", j.Title, SolarFields.Title(f), HomesteadUnits.Format(kw * many), f.Owner));
        }

        static string CancelField(JobRecord j)
        {
            Describe(j);
            if (j.Booked.Count > 0)
            {
                var depot = Valve.DebtValve.DepotOf(j.Body, j.Biome);
                if (depot != null) Brigades.Release(j.Booked, j.Node, "work " + j.Id, depot);
                else ConstructionScenario.AddPendingRelease(j.Body, j.Biome, j.Booked);
                j.Booked.Clear();
            }
            foreach (var p in j.Places) ConstructionScenario.Restore(p);
            ConstructionScenario.RemoveJob(j);
            _next = 0;
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} cancelled after {j.Done:0.###} of {j.Work:0.###} CP·days: «{j.Title}» for {j.FieldName}");
            return Fl("Cancelled", j.Title, j.Node);
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP, god mode, mcp_* saves): «Поставить» of a warehouse's place in a field.</summary>
        public static string McpField(string body, string biome, string field, int placeId) => QueueField(body, biome, field, placeId);
    }
}
