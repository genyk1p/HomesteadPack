using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Radiation.Core;

// The debt valve (todo/departments-tz.md, D-6 = В6; ECONOMY.md section 1, exception 2; ОВ13, ОВ14, ФН21, РС37): pure records. No
// KSP or Unity types here: compiled into Homestead.Tests too.
namespace Homestead.Valve.Core
{
    /// <summary>What a module takes and gives at a node besides its recipe: the share of its waste a repository or the reprocessing
    /// there takes (Е4) — at its own node or, by a waste route, at another.</summary>
    public sealed class NodeFlow
    {
        public string Body, Biome;
        public readonly Dictionary<string, int> In = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Out = new Dictionary<string, int>(StringComparer.Ordinal);
    }

    /// <summary>A module's waste on a route (Е4): the route takes it off its origin and brings it to its destination.</summary>
    public sealed class WasteCargo
    {
        public string FromBody, FromBiome, ToBody, ToBiome, Resource;
        public int Steps;
        /// <summary>It goes over the roads (ТС31), by the hauls of the pair; else — by the pair's route.</summary>
        public bool Haul;
    }

    /// <summary>
    /// A module that joined a node (ОВ14: written from the version with the valve on — a module that joined before has none and the
    /// valve does not see it): everything the valve takes off with it — the recipe as the depot took it, its share of the batch's
    /// waste, the mark «one per biome», the terminal's F and Q, the solar station's record, its square on the base's plan.
    /// </summary>
    public sealed class ModuleRecord
    {
        /// <summary>Its number at its node.</summary>
        public int Id;
        /// <summary>The recipe's key and the module's title for the player, as it joined.</summary>
        public string Key = "", Title = "";
        public double MassT, Ut;
        /// <summary>The recipe, steps a day: what the node gives it and gets of it.</summary>
        public readonly Dictionary<string, int> In = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Out = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly List<NodeFlow> Flows = new List<NodeFlow>();
        public readonly List<WasteCargo> Cargo = new List<WasteCargo>();
        /// <summary>Е2: the «body|real biome» its one-per-biome mark is kept by; "" — the recipe has no such mark.</summary>
        public string PlaceKey = "";
        /// <summary>Б15: a passenger terminal and its F and Q.</summary>
        public bool Terminal;
        public int Seats, InFlight;
        /// <summary>Д5: a solar station's power here, kW; below 0 — not one.</summary>
        public int SolarPower = -1;
        /// <summary>Its square on the base's plan (PlanCell); 0 — none.</summary>
        public int CellId;
        /// <summary>7.5: the field of solar stations it stands in (Solar/SolarFields, the field's name) — not on the base's plan, its power by
        /// the field's light; "" — it stands at the node.</summary>
        public string Field = "";
        /// <summary>РД28: its berm (Radiation.Core.BermRules) — decided once, when it joined.</summary>
        public Berm Berm;
        /// <summary>РД7: the work of its berm was queued by itself once (a camp's, at its first brigade): cancelled by the player it is
        /// not queued again.</summary>
        public bool BermAsked;
        /// <summary>РД6: what it holds back while it waits for its berm, steps a day — not in the node's streams; empty — nothing.</summary>
        public readonly Dictionary<string, int> Held = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>What the node gets of it now: its outputs but for <see cref="Held"/>.</summary>
        public IEnumerable<KeyValuePair<string, int>> Given =>
            Held.Count == 0 ? Out : Out.Select(kv => new KeyValuePair<string, int>(kv.Key, kv.Value - (Held.TryGetValue(kv.Key, out int h) ? h : 0)))
                .Where(kv => kv.Value > 0);

        /// <summary>A building with people (РД4).</summary>
        public bool HasPeople => BermRules.HasPeople(In, Out);
    }
}
