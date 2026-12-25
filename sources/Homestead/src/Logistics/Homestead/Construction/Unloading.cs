using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>A slot of an inventory aboard as the warehouse would take it.</summary>
    internal sealed class UnloadSlot
    {
        /// <summary>The part whose inventory holds it, for the player.</summary>
        public string Holder;
        /// <summary>That part and the slot's index in its inventory (the warehouse tab unloads this slot).</summary>
        public Part PartRef;
        public int SlotIndex;
        /// <summary>A copy of the slot's snapshot (a PART node), taken before anything changes.</summary>
        public ConfigNode Snapshot;
        public int Quantity;
        /// <summary>The part's own «flown» mark (its Homestead_PartRecord in the snapshot).</summary>
        public bool OwnFlown;
        public PlaceFacts Facts;
        public PlaceVerdict Verdict;
    }

    /// <summary>What the warehouse of a node would take of a vessel's inventories, and why not.</summary>
    internal sealed class UnloadPlan
    {
        public string Body, Biome, From;
        public CelestialBody BodyRef;
        public WarehouseSite Site;
        public int Kerbals;
        /// <summary>The vessel had flown (a part of it is marked so): its places are marked flown too (Н11).</summary>
        public bool Flown;
        public readonly List<UnloadSlot> Slots = new List<UnloadSlot>();
        /// <summary>Why the vessel may not vanish: a place the warehouse would not take (or the warehouse not there); null —
        /// every slot goes.</summary>
        public string Refusal;
        /// <summary>The inventories did not read to the end (KSP.log says why): <see cref="Slots"/> holds the slots read before
        /// the failure. Not set when the warehouse merely refuses a place.</summary>
        public bool Unread;
    }

    /// <summary>
    /// The inventories of a vessel that vanishes into a node (Poof: «Подключить», the founding of a depot, the pad kit) go to
    /// the node's warehouse first (ECONOMY_draft.txt 24.2, Р6 г; 24.10 Н3, Н6): each slot one place. A place the warehouse would
    /// not take — by weight, science, crew, a decaying resource or the pad's lock — refuses the whole vessel, always (the switch
    /// «Стройка базы» on or off): Poof would destroy it. The vessel's own parts (an empty frame, a bunker) vanish with it.
    /// </summary>
    internal static class Unloading
    {
        const int Names = 6;

        /// <summary>The warehouse of body:biome as the check needs it, for a vessel with <paramref name="kerbals"/> aboard.
        /// <paramref name="layingPad"/> — the vessel lays the base's pad now (the pad is there when its places arrive).</summary>
        public static WarehouseSite Site(CelestialBody body, string biome, int kerbals, bool layingPad)
        {
            bool orbit = IsOrbit(biome);
            bool home = body != null && Colonies.Places.IsHomeSurfaceDepot(body.name, biome);
            // Р26: a brigade connected to the node lifts for its warehouse (weight matters on the ground only)
            double brigadeKN = 0, craneKN = 0;
            string brigade = null, crane = null;
            if (!orbit && !home && body != null)
            {
                brigadeKN = Brigades.LiftAt(body.name, biome, out brigade);
                // Р52 а: a crane with its effect lifts any place within its capacity, at once
                craneKN = Cranes.LiftAt(body.name, biome, out crane);
            }
            var site = new WarehouseSite
            {
                NoWeightLimit = orbit || home,
                G = body != null ? body.GeeASL * PhysicsGlobals.GravitationalAcceleration : 0,
                BrigadeKN = brigadeKN,
                Brigade = brigade,
                CraneKN = craneKN,
                Crane = crane,
                LiftKN = WarehouseRules.LiftKN(kerbals, KerbalLiftKN, brigadeKN, craneKN),
                PadLock = !orbit && !home,
                HasPad = layingPad || body != null && Passengers.PassengersScenario.ReadyPads(body.name, biome).Count > 0,
                NoPad = body == null || orbit || home ? null : Passengers.PassengersScenario.NoPadReason(body.name, biome),
            };
            return site;
        }

        static bool IsOrbit(string biome) => biome != null && biome.StartsWith("Orbit");

        /// <summary>The warehouse of body:biome has no weight limit (Р32: an orbit; Р38: Kerbin's ground) — as <see cref="Site"/>
        /// counts it.</summary>
        public static bool NoWeightLimit(string body, string biome) =>
            IsOrbit(biome) || body != null && Colonies.Places.IsHomeSurfaceDepot(body, biome);

        /// <summary>A kerbal's lift, kN: the stock construction's weight limit (Physics.cfg constructionWeightLimit, 588,399 N).</summary>
        public static double KerbalLiftKN => PhysicsGlobals.ConstructionWeightLimit / 1000.0;

        /// <summary>The plan for a vessel in flight at its node.</summary>
        public static UnloadPlan Plan(Vessel vessel, string biome, bool layingPad = false) =>
            Plan(vessel.parts, vessel.GetCrewCount(), vessel.mainBody, biome, vessel.vesselName, layingPad, true);

        /// <summary>
        /// Every slot of every inventory among <paramref name="parts"/> (the editor's ship too) and whether the warehouse of
        /// body:biome takes it. A failure to read refuses (Poof would destroy what could not be read; KSP.log says why).
        /// <paramref name="vanishing"/> — the vessel is about to vanish: the warehouse must be there to take its places (the
        /// editor's planner has no warehouse loaded and asks only what it would take).
        /// </summary>
        public static UnloadPlan Plan(IEnumerable<Part> parts, int kerbals, CelestialBody body, string biome, string from,
                                      bool layingPad = false, bool vanishing = false)
        {
            var plan = new UnloadPlan { Body = body?.name, BodyRef = body, Biome = biome, From = from ?? "", Kerbals = Math.Max(0, kerbals) };
            try
            {
                plan.Site = Site(body, biome, plan.Kerbals, layingPad);
                var list = (parts ?? Enumerable.Empty<Part>()).Where(p => p != null).ToList();
                plan.Flown = list.Any(p => p.Modules.GetModule<Ships.Homestead_PartRecord>()?.flown == true);
                foreach (var p in list)
                {
                    var inv = p.Modules.GetModule<ModuleInventoryPart>();
                    if (inv?.storedParts == null) continue;
                    foreach (var sp in inv.storedParts.Values)
                    {
                        if (sp == null) continue;
                        // a slot the game holds without a snapshot (a stored part of a removed mod): Poof would destroy what
                        // nobody can put on the warehouse — refused, as an inventory that does not read
                        if (sp.snapshot == null)
                            throw new InvalidOperationException($"slot {sp.slotIndex} of {p.partInfo?.name} ({sp.partName}) has no snapshot");
                        var node = new ConfigNode("PART");
                        sp.snapshot.Save(node);
                        var slot = new UnloadSlot
                        {
                            Holder = p.partInfo?.title ?? p.name, PartRef = p, SlotIndex = sp.slotIndex, Snapshot = node,
                            Quantity = Math.Max(1, sp.quantity), OwnFlown = OwnFlown(node), Facts = PlaceReader.Read(node, sp.quantity),
                        };
                        slot.Verdict = WarehouseRules.Check(slot.Facts, plan.Site);
                        plan.Slots.Add(slot);
                    }
                }
                if (plan.Slots.Count == 0) return plan;
                if (vanishing && !ConstructionScenario.IsLoaded)
                {
                    Debug.LogError($"[Homestead] warehouse: ConstructionScenario not loaded — «{from}» with {plan.Slots.Count} places in its inventories may not vanish into a node");
                    plan.Refusal = Localizer.Format("#LOC_Homestead_Store_NotLoaded");
                    return plan;
                }
                var refused = plan.Slots.Where(s => s.Verdict != PlaceVerdict.Ok).ToList();
                if (refused.Count > 0)
                {
                    plan.Refusal = Localizer.Format("#LOC_Homestead_Store_Refused", refused[0].Facts.Title, Reason(refused[0], plan));
                    if (refused.Count > 1)
                        plan.Refusal += " " + Localizer.Format("#LOC_Homestead_Store_RefusedMore", refused.Count - 1);
                }
            }
            catch (Exception e)
            {
                // the planner asks once a second: its failure is said once a ship and depot
                if (vanishing || PlannerErrors.Add($"{from}|{body?.name}|{biome}|{e.Message}"))
                    Debug.LogError($"[Homestead] warehouse: the inventories of «{from}» could not be read — it may not vanish into a node: {e}");
                plan.Refusal = Localizer.Format("#LOC_Homestead_Store_Unread");
                plan.Unread = true;
            }
            return plan;
        }

        static bool OwnFlown(ConfigNode part)
        {
            var m = part.GetNodes("MODULE").FirstOrDefault(x => x.GetValue("name") == nameof(Ships.Homestead_PartRecord));
            bool flown = false;
            m?.TryGetValue("flown", ref flown);
            return flown;
        }

        /// <summary>Why the warehouse would not take the slot, for the player.</summary>
        public static string Reason(UnloadSlot s, UnloadPlan plan) =>
            Reason(s.Facts, s.Verdict, plan.BodyRef, plan.Body, plan.Kerbals, plan.Site);

        /// <summary>Why the warehouse would not take a place of <paramref name="f"/> (a slot's or a part taken whole), for the
        /// player: the verdict, the body, the kerbals aboard and the warehouse there.</summary>
        public static string Reason(PlaceFacts f, PlaceVerdict verdict, CelestialBody bodyRef, string bodyName, int kerbals, WarehouseSite site)
        {
            switch (verdict)
            {
                case PlaceVerdict.Crew:
                    return Localizer.Format("#LOC_Homestead_Store_WhyCrew");
                case PlaceVerdict.Science:
                    return Localizer.Format("#LOC_Homestead_Store_WhyScience");
                case PlaceVerdict.Decaying:
                    var def = PartResourceLibrary.Instance?.GetDefinition(f.Decaying);
                    return Localizer.Format("#LOC_Homestead_Store_WhyDecaying", def != null ? def.displayName : f.Decaying);
                case PlaceVerdict.PadLock:
                    return Localizer.Format(f.AdvancedIsPlace ? "#LOC_Homestead_Store_WhyPadPlace" : "#LOC_Homestead_Store_WhyPad", f.Advanced,
                        site.NoPad ?? Localizer.Format("#LOC_Homestead_Pad_WhyNone"));
                case PlaceVerdict.Weight:
                    string body = bodyRef != null ? bodyRef.displayName.LocalizeRemoveGender() : bodyName;
                    // П8 (ПК15): unloading lifts the whole place; a module attached to a vessel is packed by its piece — said
                    return Localizer.Format("#LOC_Homestead_Store_WhyWeight", Kn(WarehouseRules.WeightKN(f.PieceT, site.G)), body,
                        Colonies.Units.Tonnes(Math.Round(f.PieceT * 1000)), Kn(site.LiftKN), Lifters(kerbals, site),
                        WeightHelp(site, false)) + (f.HasModule ? " " + Localizer.Format("#LOC_Homestead_Store_WhyWeightPack") : "");
                default:
                    return "";
            }
        }

        /// <summary>What would lift a piece too heavy for <paramref name="site"/> — a brigade or a crane, a crane, a stronger crane
        /// (the largest lift counts, Р32: another brigade or a crane no stronger adds nothing) — the sentence of the unloading
        /// (<paramref name="loading"/> false) or the loading.</summary>
        internal static string WeightHelp(WarehouseSite site, bool loading)
        {
            string key = site.CraneKN > 0 ? (loading ? "#LOC_Homestead_Store_LoadHelpStronger" : "#LOC_Homestead_Store_WeightHelpStronger")
                : site.BrigadeKN > 0 ? (loading ? "#LOC_Homestead_Store_LoadHelpCrane" : "#LOC_Homestead_Store_WeightHelpCrane")
                : loading ? "#LOC_Homestead_Store_LoadHelp" : "#LOC_Homestead_Store_WeightHelp";
            return Localizer.Format(key);
        }

        /// <summary>Who lifts at the warehouse, for the player (Р32): «кербалов на борту: 2, по 0,59 кН» or «на борту нет
        /// кербалов», the brigade connected to the node (Р26) — «; бригада «Б» — 25 кН», and the crane lifting there (Р52 а) —
        /// «; кран «К» — 200 кН».</summary>
        public static string Lifters(int kerbals, WarehouseSite site)
        {
            string who = kerbals > 0
                ? Localizer.Format("#LOC_Homestead_Store_Kerbals", kerbals, Kn(KerbalLiftKN))
                : Localizer.Format("#LOC_Homestead_Store_NoKerbals");
            if (site != null && site.BrigadeKN > 0)
                who += Localizer.Format("#LOC_Homestead_Store_BrigadeLift", site.Brigade ?? "", Kn(site.BrigadeKN));
            if (site != null && site.CraneKN > 0)
                who += Localizer.Format("#LOC_Homestead_Store_CraneLift", site.Crane ?? "", Kn(site.CraneKN));
            return who;
        }

        /// <summary>kN for the player: to 0,01, below 0,1 kN to 0,001 (a small item's weight), no trailing zeros — «0 кН»,
        /// «0,59 кН», «0,007 кН».</summary>
        public static string Kn(double kn)
        {
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            string s = UI.Core.NumberFormat.Number(kn, Math.Abs(kn) < 0.1 ? 3 : 2, ru) ?? "?";
            char mark = ru ? ',' : '.';
            if (s.IndexOf(mark) >= 0) s = s.TrimEnd('0').TrimEnd(mark);
            return Localizer.Format("#LOC_Homestead_Store_KN", s);
        }

        /// <summary>
        /// Puts the plan's slots on the warehouse (right before Poof; the plan had no refusal). Returns the message for the player
        /// (null — nothing to unload). A slot that could not be put is said (KSP.log has its snapshot): Poof goes on — the depot
        /// has the vessel's batch already, stopping would let it join twice.
        /// </summary>
        public static string Commit(UnloadPlan plan)
        {
            if (plan == null || plan.Slots.Count == 0) return null;
            var names = new List<string>();
            int lost = 0;
            foreach (var s in plan.Slots)
            {
                Place p = null;
                try
                {
                    p = ConstructionScenario.Add(plan.Body, plan.Biome, s.Snapshot, s.Quantity, plan.Flown || s.OwnFlown, plan.From);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] warehouse: {s.Facts?.Title} of «{plan.From}» not put on {plan.Body}:{plan.Biome}: {e}");
                }
                if (p == null)
                {
                    lost++;
                    Debug.LogError($"[Homestead] warehouse: a place of «{plan.From}» is lost ({plan.Body}:{plan.Biome}), its snapshot:\n{s.Snapshot}");
                    continue;
                }
                Debug.Log($"[Homestead] warehouse: {plan.Body}:{plan.Biome} +place {p.Id} {p.PartName} ×{p.Quantity} " +
                          $"{s.Facts.TotalT:0.###} t flown={p.Flown} from «{plan.From}»");
                names.Add(s.Quantity > 1 ? $"{s.Facts.Title} ×{s.Quantity}" : s.Facts.Title);
            }
            string text = names.Count == 0 ? null : Localizer.Format("#LOC_Homestead_Store_Unloaded", $"{plan.Body}:{plan.Biome}", List(names));
            if (lost > 0)
                text = (text == null ? "" : text + "\n") + Localizer.Format("#LOC_Homestead_Store_Lost", lost);
            return text;
        }

        static string List(List<string> names)
        {
            var shown = string.Join(", ", names.Take(Names));
            return names.Count > Names ? shown + " " + Localizer.Format("#LOC_Homestead_Store_ListMore", names.Count - Names) : shown;
        }

        /// <summary>The VAB planner's lines for the ship's inventories at a depot (Р10): one red line a place the warehouse would
        /// not take, then one line with the rest. True — a red line: «Подключить» would refuse.</summary>
        public static List<(string Line, bool Red)> PlannerLines(IEnumerable<Part> parts, int kerbals, CelestialBody body, string biome)
        {
            // the planner draws every frame; a slot's snapshot is a ConfigNode written anew — counted once a second, or at once
            // when the depot, the crew or the parts change
            var list = parts?.Where(p => p != null).ToList() ?? new List<Part>();
            string key = $"{body?.name}|{biome}|{kerbals}|{list.Count}|{list.Sum(p => p.Modules.GetModule<ModuleInventoryPart>()?.storedParts?.Count ?? 0)}";
            if (key == _plannerKey && Time.realtimeSinceStartup - _plannerAt < 1f) return _plannerLines;
            _plannerLines = CountPlannerLines(list, kerbals, body, biome);
            _plannerKey = key;
            _plannerAt = Time.realtimeSinceStartup;
            return _plannerLines;
        }

        static readonly HashSet<string> PlannerErrors = new HashSet<string>();
        static string _plannerKey;
        static float _plannerAt;
        static List<(string, bool)> _plannerLines = new List<(string, bool)>();

        static List<(string Line, bool Red)> CountPlannerLines(List<Part> parts, int kerbals, CelestialBody body, string biome)
        {
            var lines = new List<(string, bool)>();
            var plan = Plan(parts, kerbals, body, biome, "editor");
            if (plan.Slots.Count == 0 && plan.Refusal == null) return lines;
            if (plan.Slots.Count == 0)
            {
                lines.Add((plan.Refusal, true));
                return lines;
            }
            foreach (var s in plan.Slots.Where(s => s.Verdict != PlaceVerdict.Ok))
                lines.Add((Localizer.Format("#LOC_Homestead_Store_PlannerRefused", s.Facts.Title, Reason(s, plan)), true));
            var ok = plan.Slots.Where(s => s.Verdict == PlaceVerdict.Ok)
                .Select(s => s.Quantity > 1 ? $"{s.Facts.Title} ×{s.Quantity}" : s.Facts.Title).ToList();
            if (ok.Count > 0)
                lines.Add((Localizer.Format("#LOC_Homestead_Store_PlannerOk", List(ok)), false));
            return lines;
        }

        /// <summary>Test (MCP): a snapshot written by hand («PART { name = …; MODULE { … ScienceData { … } } }») read as a place —
        /// the science, the decaying resources and the advanced modules inside, the mass of a piece.</summary>
        public static string McpFacts(string partNode)
        {
            var root = ConfigNode.Parse(partNode ?? "");
            var part = root?.GetNode("PART");
            if (part == null) return "no PART node";
            var f = PlaceReader.Read(part, 1);
            return $"«{f.Title}» piece={f.PieceT:0.####} t science={f.Science} decaying={f.Decaying} advanced={f.Advanced}";
        }

        /// <summary>Test (MCP): what the warehouse would take of the active vessel's inventories now, one line a slot.</summary>
        public static string McpPlan()
        {
            var v = FlightGlobals.ActiveVessel;
            if (v == null) return "no active vessel";
            string biome = Homestead_AbstractPartModule.GetVesselBiome(v);
            var plan = Plan(v, biome);
            var lines = new List<string>
            {
                $"{plan.Body}:{plan.Biome} kerbals={plan.Kerbals} lift={plan.Site?.LiftKN:0.###} kN g={plan.Site?.G:0.###} " +
                $"noLimit={plan.Site?.NoWeightLimit} padLock={plan.Site?.PadLock} pad={plan.Site?.HasPad} flown={plan.Flown}",
            };
            foreach (var s in plan.Slots)
                lines.Add($"{s.Holder}: {s.Facts.Title} ×{s.Quantity} piece={s.Facts.PieceT:0.####} t weight=" +
                          $"{WarehouseRules.WeightKN(s.Facts.PieceT, plan.Site.G):0.###} kN science={s.Facts.Science} " +
                          $"decaying={s.Facts.Decaying} advanced={s.Facts.Advanced} ownFlown={s.OwnFlown} -> {s.Verdict}");
            lines.Add("refusal: " + (plan.Refusal ?? "none"));
            return string.Join("\n", lines);
        }
    }
}
