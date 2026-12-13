using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The cranes deployed at the nodes (ECONOMY_draft.txt 24.6, Р49–Р56; stage 7, portion 7.3): once a second each record is looked at —
    /// its part is still there (gone: the crane is gone with it, Р49, Р56), its vessel at the node (Р49: away — it stands, no effect), a
    /// crane operator aboard (Р50, Core/CraneRules.Operator). The deployment and the folding are works of the node's queue (JobsCrane).
    /// What a crane with its effect does (the warehouse's weight, Р52 а; a heavy work fixing it, Р52 б) — its readers ask
    /// <see cref="CraneRecord.Effect"/>.
    /// </summary>
    internal static class Cranes
    {
        const float Every = 1f;
        static float _next;
        static bool _now;
        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Look at the cranes at once (a crew move, a vessel recovered or changed).</summary>
        public static void Poke() => _now = true;

        static void SayOnce(string key, string text)
        {
            if (_said.Count < 200 && _said.Add(key)) Debug.LogError(text);
        }

        static string Num(double v) => v.ToString("0.##");

        // ------------------------------------------------------------------ the part's numbers

        static readonly Dictionary<string, Homestead_ModuleCrane> _prefabs = new Dictionary<string, Homestead_ModuleCrane>(StringComparer.Ordinal);

        /// <summary>The crane module of part <paramref name="partName"/>'s prefab; null — the part has none (or is not in the game).</summary>
        internal static Homestead_ModuleCrane Prefab(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            // a kept module destroyed since (the game's database reloaded, prefabs made anew) is looked up again: Unity's null
            if (_prefabs.TryGetValue(partName, out var m) && m != null) return m;
            m = PartLoader.getPartInfoByName(partName)?.partPrefab?.FindModuleImplementing<Homestead_ModuleCrane>();
            // only a module found is kept: a name the game has no part of (yet) is asked again
            if (m != null) _prefabs[partName] = m;
            return m;
        }

        /// <summary>A profession as the player reads it («механик»).</summary>
        internal static string TraitWord(string trait)
        {
            var title = GameDatabase.Instance?.ExperienceConfigs?.GetExperienceTraitConfig(trait)?.Title;
            return string.IsNullOrEmpty(title) ? trait : Localizer.Format(title).ToLower();
        }

        // ------------------------------------------------------------------ the check

        /// <summary>Once a second (at once after a crew move): every crane's part, vessel and operator.</summary>
        public static void Tick()
        {
            if (!_now && Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            var list = ConstructionScenario.AllCranes;
            if (list.Count == 0)
            {
                _now = false;
                return;
            }
            if (!Brigades.Ready()) return;
            _now = false;
            var found = Brigades.Locate(list.Select(r => r.PartId));
            foreach (var r in list.ToList())
            {
                try
                {
                    Check(r, found);
                }
                catch (Exception e)
                {
                    r.Checked = false;
                    r.Failed = true;
                    SayOnce("check " + r.PartId, $"[Homestead] cranes: «{r.Vessel}» (part {r.PartId}) at {r.Node} not checked — it lifts nothing " +
                                                 $"till it is (logged once a crane): {e}");
                }
            }
        }

        static void Check(CraneRecord r, Dictionary<uint, (Part Part, ProtoPartSnapshot Snap)> found)
        {
            if (!found.TryGetValue(r.PartId, out var at))
            {
                // not seen for a moment (its vessel loading, Brigades.Gone): it stays as it was
                if (!Brigades.Gone(r.PartId)) return;
                Remove(r, "the part is gone (the vessel recovered, destroyed or terminated, or the part taken off)");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Crane_Gone", r.Vessel, r.Node));
                return;
            }
            string partName = at.Part != null ? at.Part.partInfo?.name : at.Snap.partName;
            var module = at.Part != null ? at.Part.FindModuleImplementing<Homestead_ModuleCrane>() : Prefab(partName);
            if (module == null)
            {
                Remove(r, $"part {partName} has no crane module any more");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Crane_Gone", r.Vessel, r.Node));
                return;
            }
            if (!string.IsNullOrEmpty(partName) && r.PartName != partName) r.PartName = partName;
            // Р52 б: fixed to a work the queue no longer has (its JOB did not read from the save): free again
            if (r.Job > 0 && ConstructionScenario.Job(r.Job) == null)
            {
                Debug.LogError($"[Homestead] cranes: «{r.Vessel}» (part {r.PartId}) at {r.Node} was fixed to work {r.Job}, which is not in the queue — free again");
                r.Job = 0;
            }
            var vessel = at.Part != null ? at.Part.vessel : at.Snap.pVesselRef?.vesselRef;
            bool was = r.Effect;
            bool? here = Brigades.AtNode(vessel, r.Body, r.Biome, out string nowAt);
            r.Operator = OperatorOf(vessel, string.IsNullOrEmpty(module.operatorTrait) ? "Mechanic" : module.operatorTrait);
            // not known now (the node's depot or its band unreadable): it stays as it was — unchecked, if never known since the load
            r.Failed = false;
            if (here != null)
            {
                // Р49: at the base on the ground — a vessel taking off or flying over it lifts nothing
                r.Here = here.Value && vessel != null && (vessel.Landed || vessel.situation == Vessel.Situations.LANDED);
                r.Checked = true;
            }
            if (r.Effect != was)
                Debug.Log($"[Homestead] cranes: «{r.Vessel}» (part {r.PartId}, {r.KN:0.#} kN) at {r.Node}: " +
                          (r.Effect ? $"lifts (operator {r.Operator})" : $"lifts nothing — vessel {(r.Here ? "here" : "away, now at " + nowAt)}, operator {r.Operator ?? "none"}"));
        }

        /// <summary>Р50: the name of the crane operator aboard <paramref name="vessel"/> — a kerbal of <paramref name="trait"/> on any
        /// seat, a seat of a connected brigade too if the brigade keeps its points without him; null — none (or no vessel).</summary>
        internal static string OperatorOf(Vessel vessel, string trait)
        {
            if (vessel == null) return null;
            var crew = new List<CrewSeat>();
            var names = new List<string>();
            var brigades = new List<SeatedBrigade>();
            void Seat(uint part, string partName, IEnumerable<ProtoCrewMember> kerbals)
            {
                foreach (var k in kerbals ?? Enumerable.Empty<ProtoCrewMember>())
                {
                    if (k == null) continue;
                    crew.Add(new CrewSeat(k.trait, k.experienceLevel, part));
                    names.Add(k.name);
                }
                if (ConstructionScenario.BrigadeOf(part) != null)
                {
                    // a brigade whose needs do not read is not checked for crew (Brigades.Check says it): its seats count as taken
                    var needs = Brigades.NeedsOf(partName);
                    brigades.Add(new SeatedBrigade(part, needs ?? new List<CrewNeed> { new CrewNeed { Trait = trait, Points = int.MaxValue } }));
                }
            }
            if (vessel.loaded)
                foreach (var p in vessel.parts)
                {
                    if (p != null) Seat(p.persistentId, p.partInfo?.name, p.protoModuleCrew);
                }
            else if (vessel.protoVessel?.protoPartSnapshots != null)
                foreach (var s in vessel.protoVessel.protoPartSnapshots)
                {
                    if (s != null) Seat(s.persistentId, s.partName, s.protoModuleCrew);
                }
            int i = CraneRules.Operator(crew, trait, brigades);
            return i >= 0 ? names[i] : null;
        }

        static void Remove(CraneRecord r, string why)
        {
            ConstructionScenario.RemoveCrane(r);
            Debug.Log($"[Homestead] cranes: «{r.Vessel}» (part {r.PartId}, {r.KN:0.#} kN) at {r.Node} is no more: {why}" +
                      (r.Job > 0 ? $"; work {r.Job} it was fixed to has no crane now" : ""));
        }

        /// <summary>The game gave a part a new persistentId (its id met another part's — Brigades.StillThere): its crane record follows
        /// it, unless the part keeping the old id is the crane's own.</summary>
        internal static void PartIdChanged(uint oldId, uint newId)
        {
            var r = ConstructionScenario.CraneOf(oldId);
            if (r == null || oldId == newId) return;
            if (Brigades.StillThere(oldId, r.PartName))
            {
                Debug.Log($"[Homestead] cranes: a part arriving with id {oldId} got {newId}; «{r.Vessel}»'s crane keeps {oldId}");
                return;
            }
            if (ConstructionScenario.CraneOf(newId) != null)
            {
                Debug.LogError($"[Homestead] cranes: part {oldId} became {newId}, which has a crane of its own — the record stays");
                return;
            }
            r.PartId = newId;
            Debug.Log($"[Homestead] cranes: «{r.Vessel}»: its part {oldId} is now {newId}");
        }

        /// <summary>Р52 а: what the cranes of node body:biome lift now, kN — the strongest with its effect (cranes do not add up, Р52), a
        /// crane fixed to a work too (a place is lifted at once); 0 — none (or no scenario: the editor). <paramref name="vessel"/> —
        /// its vessel's name.</summary>
        internal static double LiftAt(string body, string biome, out string vessel)
        {
            vessel = null;
            double best = 0;
            foreach (var r in ConstructionScenario.AllCranes)
            {
                if (r.Body != body || r.Biome != biome || !r.Effect || !(r.KN > best)) continue;
                best = r.KN;
                vessel = r.Vessel;
            }
            return best;
        }

        /// <summary>A crane of the node a heavy work may take: not fixed to another work, its folding not queued.</summary>
        static bool Free(CraneRecord c, int forJob) =>
            (c.Job == 0 || c.Job == forJob) && Jobs.CraneJobOf(c.PartId)?.Kind != JobRecord.CraneDown;

        /// <summary>Р52 б: why no crane of node body:biome takes a heavy work of <paramref name="weightKN"/> kN now — none there, all
        /// weaker, the ones strong enough busy with other works (not <paramref name="forJob"/>) or being folded, or lifting nothing now
        /// (its vessel away, no operator). A clause after «ждёт кран: …;».</summary>
        internal static string HeavyHint(string body, string biome, double weightKN, int forJob)
        {
            var here = ConstructionScenario.AllCranes.Where(c => c.Body == body && c.Biome == biome).ToList();
            string w = Unloading.Kn(weightKN);
            if (here.Count == 0) return Localizer.Format("#LOC_Homestead_Crane_HintNone", w);
            var strong = here.Where(c => c.KN >= weightKN).OrderBy(c => c.KN).ToList();
            if (strong.Count == 0) return Localizer.Format("#LOC_Homestead_Crane_HintWeak", w, Unloading.Kn(here.Max(c => c.KN)));
            var free = strong.FirstOrDefault(c => Free(c, forJob));
            if (free != null) return Localizer.Format("#LOC_Homestead_Crane_HintOff", free.Vessel, Lifting(free));
            var busy = strong.FirstOrDefault(c => c.Job > 0 && c.Job != forJob);
            return busy != null
                ? Localizer.Format("#LOC_Homestead_Crane_HintBusy", busy.Vessel, Jobs.TitleOf(busy.Job))
                : Localizer.Format("#LOC_Homestead_Crane_HintFolding", strong[0].Vessel);
        }

        /// <summary>The queueing's word on a heavy load (Р52 б): a free crane with its effect lifts it — which; else
        /// <see cref="HeavyHint"/>.</summary>
        internal static string QueueHint(string body, string biome, double weightKN)
        {
            var ready = ConstructionScenario.AllCranes
                .Where(c => c.Body == body && c.Biome == biome && c.Effect && c.KN >= weightKN && Free(c, 0))
                .OrderBy(c => c.KN).FirstOrDefault();
            return ready != null
                ? Localizer.Format("#LOC_Homestead_Crane_HintReady", ready.Vessel, Unloading.Kn(ready.KN))
                : HeavyHint(body, biome, weightKN, 0);
        }

        // ------------------------------------------------------------------ the part's window

        /// <summary>Which buttons the part shows: «Развернуть» — not deployed and nothing queued for it; «Свернуть» — deployed and its
        /// folding not queued.</summary>
        internal static (bool deploy, bool fold) Buttons(uint partId)
        {
            if (!ConstructionScenario.IsLoaded || partId == 0) return (false, false);
            var r = ConstructionScenario.CraneOf(partId);
            var job = Jobs.CraneJobOf(partId);
            return (r == null && job == null, r != null && job == null);
        }

        public static string Deploy(Homestead_ModuleCrane m) => Jobs.CraneUp(m);

        public static string Fold(Homestead_ModuleCrane m) => Jobs.CraneDown(m);

        /// <summary>The part's status line: folded; being deployed or folded (the work's state); deployed — lifts, or why not.</summary>
        public static string Status(Homestead_ModuleCrane m)
        {
            string kn = Num(m.KN);
            if (!ConstructionScenario.IsLoaded || m.part == null) return Localizer.Format("#LOC_Homestead_Crane_StatusFolded", kn);
            uint id = m.part.persistentId;
            var r = ConstructionScenario.CraneOf(id);
            var job = Jobs.CraneJobOf(id);
            if (r == null)
                return job == null
                    ? Localizer.Format("#LOC_Homestead_Crane_StatusFolded", kn)
                    : Localizer.Format("#LOC_Homestead_Crane_StatusGoingUp", kn, job.Node, job.State ?? Localizer.Format("#LOC_Homestead_Job_StateQueued"));
            if (job != null)
                return Localizer.Format("#LOC_Homestead_Crane_StatusGoingDown", Num(r.KN), r.Node, job.State ?? Localizer.Format("#LOC_Homestead_Job_StateQueued"));
            return Localizer.Format("#LOC_Homestead_Crane_StatusDeployed", Num(r.KN), r.Node, StateText(r, m.operatorTrait));
        }

        /// <summary>What a deployed crane does now, as the window says it (its part's operator profession).</summary>
        internal static string StateText(CraneRecord r) => StateText(r, Prefab(r.PartName)?.operatorTrait);

        /// <summary>Whether a crane lifts now and why not — the work it is fixed to left out (a heavy work's own state says it).</summary>
        internal static string Lifting(CraneRecord r) => StateText(r, Prefab(r.PartName)?.operatorTrait, false);

        /// <summary>What a deployed crane does now, as the window says it: the work it is fixed to (if <paramref name="withJob"/>),
        /// and whether it lifts — or why not.</summary>
        static string StateText(CraneRecord r, string trait, bool withJob = true)
        {
            string why = r.Failed ? Localizer.Format("#LOC_Homestead_Crane_StateFailed")
                : !r.Checked ? Localizer.Format("#LOC_Homestead_Crane_StateUnchecked")
                : !r.Here ? Localizer.Format("#LOC_Homestead_Crane_StateAway")
                : r.Operator == null ? Localizer.Format("#LOC_Homestead_Crane_StateNoOperator", TraitWord(string.IsNullOrEmpty(trait) ? "Mechanic" : trait))
                : null;
            if (withJob && r.Job > 0)
                return Localizer.Format("#LOC_Homestead_Crane_StateFixed", Jobs.TitleOf(r.Job)) + (why != null ? "; " + why : "");
            return why ?? Localizer.Format("#LOC_Homestead_Crane_StateLifts", r.Operator);
        }

        /// <summary>
        /// The cranes of node body:biome in the «Депо» tab of the Homestead window, under its brigades, with the level of each line's
        /// indent: a heading (0) — how many, what the cranes with their effect lift now (the most of one: cranes do not add up, Р52);
        /// then each crane (1) — its vessel, what it lifts and its state. Empty — none there (or no scenario: the editor).
        /// </summary>
        internal static List<KeyValuePair<int, string>> DepotLines(string body, string biome)
        {
            var lines = new List<KeyValuePair<int, string>>();
            if (!ConstructionScenario.IsLoaded) return lines;
            var here = ConstructionScenario.AllCranes.Where(r => r.Body == body && r.Biome == biome).OrderBy(r => r.Since).ToList();
            if (here.Count == 0) return lines;
            var lifting = here.Where(r => r.Effect).ToList();
            lines.Add(new KeyValuePair<int, string>(0, lifting.Count > 0
                ? Localizer.Format("#LOC_Homestead_Crane_Depot", here.Count, Unloading.Kn(lifting.Max(r => r.KN)))
                : Localizer.Format("#LOC_Homestead_Crane_DepotIdle", here.Count)));
            foreach (var r in here)
            {
                string trait = Prefab(r.PartName)?.operatorTrait;
                lines.Add(new KeyValuePair<int, string>(1, Localizer.Format("#LOC_Homestead_Crane_DepotLine", r.Vessel, Num(r.KN), StateText(r, trait))));
            }
            return lines;
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>
        /// Test (MCP; the bridge's «wolf_cranes», ТЗ З9): the cranes, a line each — the record (part, vessel, node, kN, mass, since, the
        /// work it is fixed to), the check's (checked, vessel here, operator, effect); then the works «развернуть» and «свернуть» of the
        /// queues; then each node's lines of the «Депо» tab. <paramref name="node"/> — a part of «body:biome» (case ignored); "" — all.
        /// </summary>
        public static string McpCranes(string node)
        {
            if (!ConstructionScenario.IsLoaded) return "ConstructionScenario not loaded";
            string want = node ?? "";
            var list = ConstructionScenario.AllCranes.Where(r => r.Node.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var lines = new List<string> { $"{list.Count} of {ConstructionScenario.AllCranes.Count} cranes" };
            foreach (var r in list)
                lines.Add($"part {r.PartId} {r.PartName} «{r.Vessel}» {r.Node} kn={r.KN:0.##} mass={r.MassT:0.###} t since={r.Since:0} job={r.Job} " +
                          $"checked={r.Checked} here={r.Here} operator={r.Operator ?? "-"} effect={r.Effect} | {StateText(r, Prefab(r.PartName)?.operatorTrait)}");
            foreach (var j in ConstructionScenario.AllJobs.Where(j => j.IsCrane && j.Node.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0))
                lines.Add($"work {j.Id} {j.Kind} {j.Node} part {j.PartId} «{j.Vessel}» kn={j.CraneKN:0.##} mass={j.CraneT:0.###} t " +
                          $"done={j.Done:0.######}/{j.Work:0.######} started={j.Started} goes={j.Goes} | {j.State ?? "-"}");
            foreach (var g in list.GroupBy(r => (r.Body, r.Biome)).OrderBy(g => g.Key.Body + ":" + g.Key.Biome, StringComparer.Ordinal))
            {
                lines.Add($"node {g.Key.Body}:{g.Key.Biome}:");
                lines.AddRange(DepotLines(g.Key.Body, g.Key.Biome).Select(l => new string(' ', 2 + 2 * l.Key) + l.Value));
            }
            return string.Join("\n", lines);
        }

        /// <summary>Test (MCP): the crane operator aboard the vessel named <paramref name="vessel"/> (Р50) — his name, or why none.</summary>
        public static string McpOperator(string vessel)
        {
            var v = FlightGlobals.Vessels.FirstOrDefault(x => x != null && x.vesselName == vessel);
            if (v == null) return $"no vessel «{vessel}»";
            return $"«{vessel}» loaded={v.loaded}: operator {OperatorOf(v, "Mechanic") ?? "none"}";
        }
    }
}
