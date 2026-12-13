using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Homestead.Construction;
using Homestead.Departments.Core;
using Homestead.Finance;
using Homestead.Ships;
using Homestead.UI.Core;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// The placing of a ship on a node's yard and its cancel (todo/shipyard-roster-tz.md, Y-3, Y-5; portion 7-6в-2б; РС4, РС5, РС8,
    /// РС13, РС36): the thin public methods the window (7-6г) and MCP call. Placing — the node's yard and its limit, the craft's
    /// numbers (<see cref="YardCraft.Estimate"/>), the money (ФН16, <see cref="FinanceScenario.YardPay"/>); the order keeps the craft's
    /// snapshot with what each copy paid; the reserves of the node's streams for its materials (РС9, YardStocks.cs) and its work
    /// at the end of the node's queue (JobRecord «yard», РС7; portion 7-6в-3). Cancel — 100 % of what the order paid, the reserves
    /// back, its work gone (РС8).
    /// </summary>
    public static partial class YardOrders
    {
        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Yard_" + key, args);

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static string T(double v) => NumberFormat.Number(v, v < 10 ? 2 : 1, Ru) ?? "0";

        /// <summary>
        /// Places the craft <paramref name="craft"/> on the yard of the node <paramref name="body"/>:<paramref name="biome"/>, each
        /// material reserving <paramref name="flows"/> steps a day of the node's stream (РС9: at least 1, at most what is free; null —
        /// «Авто», РС38). Null and the order when placed (the money is taken, the streams reserved, its work queued), else why not
        /// (nothing changed).
        /// </summary>
        public static string Place(string body, string biome, ConfigNode craft, IDictionary<string, int> flows, out YardOrder order)
        {
            order = null;
            var sc = YardScenario.Instance;
            var fin = FinanceScenario.Instance;
            if (sc == null) return L("NotHere");
            var reg = Routes.Fleets.Registry;
            if (fin == null || reg == null || !ConstructionScenario.IsLoaded) return L("NotReady");
            if (!YardParameters.On) return L("Off");
            if (!reg.TryGetDepot(body, biome, out var depot) || depot == null) return Messenger.MISSING_DEPOT_MESSAGE;
            bool home = Homestead.Departments.DepartmentPresence.IsHome(body);
            // ОТ37: the departments switched off — the stub of before them, Kerbin's low orbit only
            if (!DeployRules.DepartmentsAllow(home, Homestead.Departments.DepartmentParameters.On))
                return L("DeployDepartments", body);
            var e = YardCraft.Estimate(craft, Shipyard.LimitT(depot));
            string why = Refusal(e) ?? FrameRefusal(craft);
            if (why != null) return why;
            if (!Finite(e.Price) || !Finite(e.DryMassT) || !Finite(e.WorkT))
            {
                Debug.LogError($"[Homestead] yard: «{craft.GetValue("ship")}» counted to price {e.Price}, dry {e.DryMassT} t, work {e.WorkT} t — not placed");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            string name = Localizer.Format(craft.GetValue("ship") ?? "");   // a stock craft is named by a tag (#autoLOC_…)
            if (string.IsNullOrEmpty(name)) name = L("NoName");
            why = DepartmentRefusal(body, home, e, name, reg, out var needed);
            if (why != null) return why;
            // РС9, РС12: the materials' stocks and the reserves — every material needs some free stream at the node
            var o = new YardOrder
            {
                Id = Guid.NewGuid().ToString("N"), Body = body, Biome = biome, Name = name, DryT = e.DryMassT, Parts = e.Parts,
                WorkT = e.WorkT, Price = e.Price, ShieldAblator = e.ShieldAblatorFunds, Uranium = e.Materials.UraniumUnits,
                UraniumName = e.Materials.Uranium ?? YardOrder.DefaultUranium,
                // РС30: built, a container falls on the warehouse (РС31) — the window warned before the placing (РС32)
                Container = YardTanks.Of(craft).IsContainer,
                Needed = needed,
            };
            foreach (var kv in e.Materials.Tonnes)
                if (kv.Value > 0) o.Materials[kv.Key] = kv.Value;
            o.MakeStocks();
            var reserve = Reserve(o, depot, flows, o.WorkT, out why);
            if (reserve == null)
            {
                return why;
            }
            ConfigNode snapshot;
            try
            {
                // the order's own copy, with what each copy pays in its record (РС13); priced again from it — the same numbers
                snapshot = craft.CreateCopy();
                var stamped = ShipCopies.YardCopies(snapshot, Finances.Model, fin, true);
                var again = YardOrderRules.Estimate(YardParts.Table, Ships.Core.ShipRules.From(Finances.Model), stamped.Copies,
                    stamped.DryMassT, stamped.Parts, e.LimitT, YardCraft.PerModuleT);
                if (!(Math.Abs(again.Price - e.Price) <= Math.Max(0.01, 1e-9 * e.Price)))
                {
                    // the copies' «paid» would not add up to what the order takes (РС13, РС25): nothing is taken yet
                    Debug.LogError($"[Homestead] yard: «{name}» priced {e.Price:F2}, its stamped snapshot {again.Price:F2} — not placed");
                    return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
                }
                if (stamped.NoRecord > 0)
                    Debug.LogWarning($"[Homestead] yard: «{name}»: {stamped.NoRecord} copies without the record module (not patched) — " +
                                     "their «paid» is not kept");
                // РЕД21: a ship placed new has new nodes — a craft saved from an edit of a flown ship carries their wear
                ShipCopies.ResetNew(snapshot);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] yard: the snapshot of «{name}» not made — not placed: {ex}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            // the streams first: a reserve the depot refuses now costs nothing; the money after — refused, the reserves go back
            if (depot.NegotiateConsumer(new Dictionary<string, int>(reserve, StringComparer.Ordinal)) is FailedNegotiationResult failed)
            {
                Debug.LogError($"[Homestead] yard: «{name}»: the depot refused the reserves [{Brigades.BookedText(reserve)}] it had free a " +
                               $"moment ago (missing [{Brigades.BookedText(failed.MissingResources)}]) — not placed");
                return L("ReserveFailed");
            }
            why = fin.YardPay(e.Price, name);
            if (why != null)
            {
                Brigades.Release(reserve, body + ":" + biome, "yard «" + name + "» (not paid)", depot);
                return why;
            }
            JobRecord job = null;
            try
            {
                double now = Planetarium.GetUniversalTime();
                o.Placed = now;
                o.Craft = snapshot;
                foreach (var kv in reserve)
                {
                    o.Stocks[kv.Key].Flow = kv.Value;
                    o.Stocks[kv.Key].FlowUT = now;
                }
                // РС7: the ship — a work at the end of the node's queue, begun at once (it holds nothing of the depot)
                job = new JobRecord
                {
                    Kind = JobRecord.Yard, Body = body, Biome = biome, Work = e.WorkT, Started = true, QueuedUT = now, StartedUT = now,
                    OrderId = o.Id,
                };
                if (!ConstructionScenario.AddJob(job)) throw new InvalidOperationException("the queue's scenario is not loaded");
                sc.Add(o);
            }
            catch (Exception ex)
            {
                // the money first: nothing after may keep it
                bool back = fin.YardRefund(e.Price, name);
                Debug.LogError($"[Homestead] yard: «{name}» paid {e.Price:F0} but not placed — " + (back ? "given back" : "NOT given back") + $": {ex}");
                try
                {
                    sc.Remove(o);
                    if (job != null) ConstructionScenario.RemoveJob(job);
                    Brigades.Release(reserve, body + ":" + biome, "yard «" + name + "» (not placed)", depot);
                }
                catch (Exception ex2)
                {
                    Debug.LogError($"[Homestead] yard: «{name}»: its reserves [{Brigades.BookedText(reserve)}] or work not taken back: {ex2}");
                }
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            Debug.Log($"[Homestead] yard: «{name}» placed at {body}:{biome} — paid {e.Price:F0} (Shielding and Ablator " +
                      $"{e.ShieldAblatorFunds:F0}), dry {e.DryMassT:F3} t, {e.Parts} parts, work {e.WorkT:F3} t (work {job.Id} of the queue), " +
                      "materials " + string.Join(", ", o.Materials.Select(kv => $"{kv.Key} {kv.Value:F3} t")) +
                      (o.Uranium > 0 ? $", {o.UraniumName} {o.Uranium:F3} units" : "") +
                      $"; reserves [{Brigades.BookedText(reserve)}] steps a day");
            order = o;
            return null;
        }

        /// <summary>
        /// РС9, РС38: the steps a day each material of <paramref name="o"/> reserves at the placing — <paramref name="flows"/> (at
        /// least 1, at most what is free), or «Авто»; null with <paramref name="why"/> — a material with no free stream at all (what is
        /// missing and where it comes from), a step unknown, the table's margin not read.
        /// </summary>
        internal static Dictionary<string, int> Reserve(IMaterialOrder o, IDepot depot, IDictionary<string, int> flows, double workT, out string why)
        {
            why = null;
            string noStep = SetSteps(o);
            if (noStep != null)
            {
                why = o.Text("NoStep", noStep);
                return null;
            }
            var free = Free(depot, o.Stocks.Keys);
            why = NoFlowText(o, free);
            if (why != null) return null;
            Dictionary<string, int> wanted;
            if (flows == null)
            {
                var auto = Auto(o, depot, workT, out why);
                if (auto == null) return null;
                wanted = auto.FlowSteps;
            }
            else
            {
                wanted = new Dictionary<string, int>(flows, StringComparer.Ordinal);
                string unknown = wanted.Keys.FirstOrDefault(k => !o.Stocks.ContainsKey(k));
                if (unknown != null)
                {
                    why = o.Text("NoMaterial", ResTitle(unknown), o.Title);
                    return null;
                }
            }
            var reserve = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var s in o.Stocks.Values.Where(s => !s.In))
            {
                wanted.TryGetValue(s.Name, out int w);
                reserve[s.Name] = Math.Max(1, Math.Min(w, free[s.Name]));
            }
            return reserve;
        }

        static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>
        /// D-7 (Y-5; ОТ15, ОТ16, ОТ19, ОТ35, ОТ36): the departments the ship needs — every copy of the craft, the items in its
        /// containers too, each its own record (Departments.cfg) — and whether its body has them; null with
        /// <paramref name="needed"/> when it may be placed, else the refusal: away from the home body a part the list has not
        /// (by name, ОТ19, ОВ8), a department the body lacks; the list not read — refused away from home, nothing needed at it.
        /// </summary>
        static string DepartmentRefusal(string body, bool home, YardEstimate e, string ship, IDepotRegistry reg, out DeptSet needed)
        {
            needed = DeptSet.None;
            var table = Homestead.Departments.DepartmentList.Table;
            if (table == null) return home ? null : L("RefuseNoList");
            var noRecord = new List<string>();
            needed = table.Needed(e.CopyList.Select(c => new DeptCopy { Part = c.Name, RecipeKey = c.RecipeKey, OwnMassT = c.OwnMassT }), noRecord);
            if (DepartmentRules.NoRecordRefuses(home, noRecord.Count))
                return L("RefuseNoRecord", string.Join(", ", noRecord.Select(PartTitle).ToArray()));
            var missing = Homestead.Departments.DepartmentPresence.Missing(body, needed, reg);
            return missing == DeptSet.None ? null
                : L("RefuseDepartments", Homestead.Departments.ModuleBuilds.BodyTitle(body), Homestead.Departments.ModuleBuilds.Names(missing), ship);
        }

        /// <summary>
        /// ОТ36 (D-8): the yard window's question — what the ship needs by department at <paramref name="body"/>: a line per
        /// department it needs (whether the body has it, its copies, the three parts with most copies), the copies needing none.
        /// An empty list on the home body (nothing is needed there) or with the list not read; with the departments switched off —
        /// empty, and the refusal Place gives then (the yard works at Kerbin's low orbit only). <paramref name="refusal"/> — the placing's
        /// own refusal by the departments (<see cref="DepartmentRefusal"/>, the same <see cref="Place"/> makes), null — none.
        /// </summary>
        internal static List<string> DepartmentLines(string body, YardEstimate e, string ship, out string refusal)
        {
            refusal = null;
            var lines = new List<string>();
            var reg = Routes.Fleets.Registry;
            bool home = Homestead.Departments.DepartmentPresence.IsHome(body);
            if (home || e == null || reg == null) return lines;
            // ОТ37: switched off — the yard works at Kerbin's low orbit only (Place refuses so)
            if (!Homestead.Departments.DepartmentParameters.On)
            {
                refusal = L("DeployDepartments", body);
                return lines;
            }
            refusal = DepartmentRefusal(body, home, e, ship, reg, out _);
            var table = Homestead.Departments.DepartmentList.Table;
            if (table == null) return lines;
            var s = table.Summary(e.CopyList.Select(c => new DeptCopy { Part = c.Name, RecipeKey = c.RecipeKey, OwnMassT = c.OwnMassT, Quantity = c.Quantity }));
            var present = Homestead.Departments.DepartmentPresence.On(body, reg);
            foreach (var one in new[] { DeptSet.H, DeptSet.N, DeptSet.P })
            {
                if (!s.Copies.TryGetValue(one, out int n)) continue;
                var parts = s.Parts[one];
                string top = string.Join(", ", parts.Take(3).Select(p => PartTitle(p.Key) + " ×" + p.Value).ToArray()) + (parts.Count > 3 ? "…" : "");
                lines.Add("  " + L((present & one) != 0 ? "DeptHave" : "DeptLack", Homestead.Departments.ModuleBuilds.Names(one), n, top));
            }
            if (s.None > 0) lines.Add("  " + L("DeptNone", s.None));
            if (lines.Count > 0) lines.Insert(0, L("DeptHead", Homestead.Departments.ModuleBuilds.BodyTitle(body)));
            if (refusal != null && s.NoRecord.Count == 0) refusal += "\n" + L("DeptHint");
            return lines;
        }

        /// <summary>Test (MCP): the departments of a craft file — each copy's part, recipe, own dry mass, letters (or «no record»), the
        /// whole, and what <paramref name="body"/> lacks of it now.</summary>
        public static string McpDepartments(string path, string body)
        {
            string full = Path.IsPathRooted(path) ? path : Path.Combine(KSPUtil.ApplicationRootPath, path);
            if (!File.Exists(full)) return $"no file {full}";
            var table = Homestead.Departments.DepartmentList.Table;
            if (table == null) return "no list";
            var e = YardCraft.Estimate(ConfigNode.Load(full), 1e9);
            if (e.CopyList.Count == 0) return $"no copies: refusal {e.Refusal} {string.Join(", ", e.Names.ToArray())}";
            var sb = new StringBuilder();
            foreach (var c in e.CopyList)
            {
                var r = table.Required(c.Name, c.RecipeKey, c.OwnMassT, out bool none);
                sb.Append($"{new string(' ', 2 * c.Depth)}{c.Name}{(c.RecipeKey != null ? " " + c.RecipeKey : "")} ×{c.Quantity} " +
                          $"own {c.OwnMassT:0.###} t: {(none ? "no record" : "«" + DepartmentRules.Letters(r) + "»")}\n");
            }
            var noRecord = new List<string>();
            var needed = table.Needed(e.CopyList.Select(c => new DeptCopy { Part = c.Name, RecipeKey = c.RecipeKey, OwnMassT = c.OwnMassT }), noRecord);
            sb.Append($"needs «{DepartmentRules.Letters(needed)}»; no record [{string.Join(", ", noRecord.ToArray())}]; {body} lacks " +
                      $"«{DepartmentRules.Letters(Homestead.Departments.DepartmentPresence.Missing(body, needed))}»");
            return sb.ToString();
        }

        /// <summary>
        /// D-9 (FrameRules.Fits on every door a frame with things goes into a ship): an overloaded frame of the craft — its items
        /// above the limit of its step — is not placed on the yard, as it does not roll out (the launch's doors, Ф-11). Null — none;
        /// a craft whose frames could not be read goes unchecked (FrameCargo says why in KSP.log), as at the launch.
        /// </summary>
        public static string FrameRefusal(ConfigNode craft)
        {
            string over = Construction.FrameCargo.OfCraft(craft);
            return over == null ? null
                : Localizer.Format("#LOC_Homestead_Frame_OverTitle") + ".\n" + Localizer.Format("#LOC_Homestead_Frame_OverText", over);
        }

        /// <summary>The refusal of an estimate as the player reads it; null — none.</summary>
        public static string Refusal(YardEstimate e)
        {
            string names = string.Join(", ", e.Names.Select(PartTitle));
            switch (e.Refusal)
            {
                case YardRefusal.None: return null;
                case YardRefusal.NoTables: return L("RefuseNoTables");
                case YardRefusal.MissingParts: return L("RefuseMissing", names);
                case YardRefusal.HiddenParts: return L("RefuseHidden", names);
                case YardRefusal.LockedParts: return L("RefuseLocked", names);
                case YardRefusal.LaunchClamps: return L("RefuseClamps", names);
                case YardRefusal.OldCraft: return L("RefuseOldCraft", names);
                case YardRefusal.BrokenTree: return L("RefuseBrokenTree");
                case YardRefusal.NoModule: return L("RefuseNoModule", T(YardCraft.PerModuleT));
                case YardRefusal.OverLimit: return L("RefuseOverLimit", T(e.ShortT), e.ModulesMore, T(e.DryMassT), T(e.LimitT));
                default: return L("RefuseLoad");
            }
        }

        /// <summary>A part's title for a message, its name when the game has not the part.</summary>
        static string PartTitle(string name)
        {
            var ap = string.IsNullOrEmpty(name) ? null : PartLoader.getPartInfoByName(name);
            return ap != null && !string.IsNullOrEmpty(ap.title) ? ap.title : name;
        }

        /// <summary>
        /// Cancels an order still in the queue (РС8): 100 % of what it paid back, its reserves back at once, its work gone (the
        /// materials gathered and the CP are lost). Works with the yard switched off too (no dead end, РС11). Null when done, else
        /// why not (nothing changed).
        /// </summary>
        public static string Cancel(string id)
        {
            var sc = YardScenario.Instance;
            var fin = FinanceScenario.Instance;
            if (sc == null) return L("NotHere");
            if (fin == null || !ConstructionScenario.IsLoaded) return L("NotReady");
            var o = sc.Find(id);
            if (o == null) return L("NoOrder");
            if (o.Built) return L("AlreadyBuilt", o.Name);
            if (!fin.YardRefund(o.Price, o.Name)) return L("NoFunds");
            // the money is back: whatever fails after must not leave the order to be refunded again
            sc.Remove(o);
            try
            {
                EndReserves(o);
            }
            finally
            {
                var job = JobOf(o);
                if (job != null) ConstructionScenario.RemoveJob(job);
            }
            Debug.Log($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome} cancelled — {o.Price:F0} given back; gathered lost: " +
                      string.Join(", ", o.Stocks.Values.Select(s => $"{s.Name} {s.Got:0.###}/{s.Need:0.###}").ToArray()));
            return null;
        }

        /// <summary>A work «yard» of the queue cancelled from the queue's tab (Jobs.Cancel): its order cancelled — the message.</summary>
        internal static string CancelJob(JobRecord j)
        {
            var o = YardScenario.Instance?.Find(j.OrderId);
            if (o == null || o.Built)
            {
                // no order to give anything back of (a save's record that did not read): the work alone goes
                ConstructionScenario.RemoveJob(j);
                Debug.LogError($"[Homestead] yard: work {j.Id} at {j.Node} cancelled — its order {j.OrderId} is {(o == null ? "not there" : "built")}");
                return L("JobAlone", j.Node);
            }
            string why = Cancel(o.Id);
            return why ?? L("Cancelled", o.Name, j.Node, NumberFormat.Number(o.Price, 0, Ru));
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Yard.YardOrders)

        /// <summary>Places a craft file (absolute or relative to the game's folder) at body:biome; the result as text.</summary>
        public static string McpPlace(string path, string body, string biome)
        {
            string full = Path.IsPathRooted(path) ? path : Path.Combine(KSPUtil.ApplicationRootPath, path);
            if (!File.Exists(full)) return $"no file {full}";
            double before = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            string why = Place(body, biome, ConfigNode.Load(full), null, out var o);
            double after = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            return why != null ? "refused: " + why : $"placed {o.Id} «{o.Name}»: price {o.Price:F2}, funds {before:F2} -> {after:F2}; " +
                                                     $"reserves [{Brigades.BookedText(o.Reserved())}]; container {o.Container}";
        }

        /// <summary>Test (MCP): <see cref="McpPlace"/> with the reserves «Alloys=3,MaterialKits=40» (steps a day) instead of «Авто».</summary>
        public static string McpPlaceWith(string path, string body, string biome, string flows)
        {
            string full = Path.IsPathRooted(path) ? path : Path.Combine(KSPUtil.ApplicationRootPath, path);
            if (!File.Exists(full)) return $"no file {full}";
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var item in (flows ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var bits = item.Split('=');
                if (bits.Length != 2 || !int.TryParse(bits[1].Trim(), out int n)) return $"«{item}»: resource=steps";
                d[bits[0].Trim()] = n;
            }
            string why = Place(body, biome, ConfigNode.Load(full), d, out var o);
            return why != null ? "refused: " + why : $"placed {o.Id} «{o.Name}»: reserves [{Brigades.BookedText(o.Reserved())}]";
        }

        /// <summary>Test (MCP): a material's reserve of an order set (<see cref="SetFlow"/>), then the orders.</summary>
        public static string McpFlow(string id, string resource, int steps) => (SetFlow(id, resource, steps) ?? "ok") + "\n" + McpList();

        /// <summary>Test (MCP): what «Авто» would put into the fields of an order now (nothing is set).</summary>
        public static string McpAuto(string id)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null) return "no order " + id;
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(o.Body, o.Biome, out var depot) || depot == null) return "no depot";
            var job = JobOf(o);
            var a = Auto(o, depot, job != null ? job.Left : o.WorkT, out string why);
            return a == null ? "none: " + why : $"bottleneck {a.Bottleneck ?? "brigades"} {a.Days:0.###} days (brigades {a.BrigadeDays:0.###}); " +
                                                $"noFlow {a.NoFlow ?? "-"}; flows [{string.Join(", ", a.FlowSteps.Select(kv => $"{kv.Key} {kv.Value}").ToArray())}]";
        }

        /// <summary>Test (MCP): «Авто» set for an order (<see cref="SetAuto"/>), then the orders.</summary>
        public static string McpSetAuto(string id) => (SetAuto(id) ?? "ok") + "\n" + McpList();

        /// <summary>Test (MCP): the orders gathered now (as once a second), then listed.</summary>
        public static string McpTick()
        {
            if (YardScenario.Instance != null) Tick(YardScenario.Instance);
            return McpList();
        }

        public static string McpCancel(string id)
        {
            double before = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            string why = Cancel(id);
            double after = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            return why != null ? "refused: " + why : $"cancelled, funds {before:F2} -> {after:F2}";
        }

        /// <summary>The orders: id, node, name, numbers, the paid of the copies in the snapshot.</summary>
        public static string McpList()
        {
            var sc = YardScenario.Instance;
            if (sc == null) return "no yard scenario in this scene";
            var sb = new StringBuilder();
            sb.Append($"{sc.Orders.Count} orders");
            foreach (var o in sc.Orders)
            {
                double paid = 0, paidRes = 0;
                int records = 0;
                foreach (var pn in o.Craft.GetNodes("PART"))
                    SumPaid(pn, 1, ref paid, ref paidRes, ref records);
                var job = JobOf(o);
                sb.Append($"\n{o.Id} «{o.Name}» at {o.Body}:{o.Biome}: price {o.Price:F2} (Shielding and Ablator {o.ShieldAblator:F2}), " +
                          $"dry {o.DryT:F3} t, {o.Parts} parts, work {o.WorkT:F3} t; materials " +
                          string.Join(", ", o.Materials.Select(kv => $"{kv.Key} {kv.Value:F3}")) +
                          $"; uranium {o.Uranium:F3}; records {records} (with the items, by quantity), their paid {paid:F2} + {paidRes:F2}" +
                          $"; built {(o.Built ? o.BuiltUT.ToString("F0") : "no")}; container {o.Container}; crew [{string.Join(", ", o.Crew.ToArray())}]" +
                          $"; tanks [{string.Join(", ", o.Tanks.Values.Select(t => $"{t.Resource} {t.Stock.Got:0.###}/{t.Stock.Need:0.###} flow {t.Stock.Flow}").ToArray())}]; job " +
                          (job == null ? "none" : $"{job.Id} done {job.Done:0.######}/{job.Work:0.###} cap {job.YardCap:0.######} goes {job.Goes} «{job.State}»") +
                          "; stocks " + string.Join(", ", o.Stocks.Values.Select(st =>
                              $"{st.Name} {st.Got:0.######}/{st.Need:0.######} flow {st.Flow}@{st.FlowUT:0} step {st.PerStep:0.#######}").ToArray()));
            }
            if (sc.BrokenCount > 0) sb.Append($"\n{sc.BrokenCount} orders of the save not read (kept as they are)");
            return sb.ToString();
        }

        /// <summary>Σ «paid» and «paidRes» of a PART node's record and its stored items' (nested, a stack by its quantity).</summary>
        static void SumPaid(ConfigNode pn, int quantity, ref double paid, ref double paidRes, ref int records)
        {
            foreach (var mn in pn.GetNodes("MODULE"))
            {
                string name = mn.GetValue("name");
                if (name == ShipCopies.ModuleName)
                {
                    records += quantity;
                    paid += quantity * (double.TryParse(mn.GetValue("paid"), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double p) ? p : 0);
                    paidRes += quantity * (double.TryParse(mn.GetValue("paidRes"), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double r) ? r : 0);
                }
                else if (name == "ModuleInventoryPart")
                    foreach (var item in mn.GetNode("STOREDPARTS")?.GetNodes("STOREDPART") ?? new ConfigNode[0])
                    {
                        int q = 1;
                        item.TryGetValue("quantity", ref q);
                        var ipn = item.GetNode("PART");
                        if (ipn != null) SumPaid(ipn, quantity * Math.Max(1, q), ref paid, ref paidRes, ref records);
                    }
            }
        }
    }
}
