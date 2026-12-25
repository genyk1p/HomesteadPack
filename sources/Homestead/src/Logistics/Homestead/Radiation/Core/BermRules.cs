using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Training.Core;
using Homestead.Valve.Core;

// Pure logic: the berm of a building with people (этап 8.5, И4, И5; rules_radiation.txt РД3–РД7, РД14, РД28) — who needs one, how much,
// what it holds back of a building that waits for it. No KSP or Unity types: compiled into Homestead.Tests too.
namespace Homestead.Radiation.Core
{
    /// <summary>The berm of a module of a node (РД28), kept in its record (Valve.Core.ModuleRecord.Berm).</summary>
    public enum Berm
    {
        /// <summary>None needed: a machine, a quiet place, or it stood before the switch (no key in the save).</summary>
        None,
        /// <summary>«Ждёт защиты»: set by a brigade, its outputs are held back (ModuleRecord.Held) till the berm is done.</summary>
        Waiting,
        /// <summary>Stood up without the gate (a camp, «Подключить»): it works, its berm is not done — a guest's dose is not reset
        /// at the node meanwhile (РД14).</summary>
        Unshielded,
        Done,
        /// <summary>The switch was turned off while it waited (or stood unshielded): it works, its berm will not be asked again.</summary>
        Released,
    }

    /// <summary>What a berm is made of: regolith of the place (in orbit — Dirt brought there), or water.</summary>
    public enum BermMaterial
    {
        Regolith,
        Water,
    }

    public static class BermRules
    {
        /// <summary>Loose regolith and water, t/m³ (radiation_r3.py RHO_REG, RHO_W).</summary>
        public const double RegolithDensity = 1.5, WaterDensity = 1;

        public static string Key(Berm b)
        {
            switch (b)
            {
                case Berm.Waiting: return "waiting";
                case Berm.Unshielded: return "unshielded";
                case Berm.Done: return "done";
                case Berm.Released: return "released";
                default: return "none";
            }
        }

        public static bool TryKey(string key, out Berm b)
        {
            foreach (Berm x in Enum.GetValues(typeof(Berm)))
                if (Key(x) == key)
                {
                    b = x;
                    return true;
                }
            b = Berm.None;
            return false;
        }

        public static string Key(BermMaterial m) => m == BermMaterial.Water ? "water" : "regolith";

        public static bool TryKey(string key, out BermMaterial m)
        {
            m = key == "water" ? BermMaterial.Water : BermMaterial.Regolith;
            return key == "water" || key == "regolith";
        }

        /// <summary>
        /// РД4: a building with people — it gives places to live, to rest (the club, the dome) or to learn (the academy), or its recipe takes points of a crew; not a power station (a
        /// reactor's operators work from the bermed living quarters, РД8). The same choice as the model's (radiation_r3.py
        /// shielded()), told by the streams: every recipe, its part's or a mod's, needs no list.
        /// </summary>
        public static bool HasPeople(IDictionary<string, int> takes, IDictionary<string, int> gives)
        {
            if (gives != null && gives.TryGetValue("Power", out int power) && power > 0) return false;
            if (gives != null && new[] { "Habitation", "Recreation", "Greenhouse", CourseTable.Places }.Any(r => gives.TryGetValue(r, out int n) && n > 0)) return true;
            return takes != null && takes.Any(kv => kv.Value > 0 && kv.Key != null && kv.Key.EndsWith("CrewPoint", StringComparison.Ordinal));
        }

        /// <summary>Places to live: its berm goes right after its module, before the slabs of the works to come (РД6).</summary>
        public static bool IsHabitat(ModuleRecord m) => m != null && m.Out.TryGetValue("Habitation", out int beds) && beds > 0;

        /// <summary>РД2: a berm has something to take off at this place (counted with Kerbalism; a place not counted — none).</summary>
        public static bool PlaceNeeds(SiteRadiation level) => level != null && level.Ok && level.Class != RadClass.Quiet && level.SigmaRegolith > 0;

        /// <summary>РД5: the berm of one building at the place, t, and its thickness, m.</summary>
        public static double Tons(SiteRadiation level, BermMaterial m, bool orbit, out double thicknessM)
        {
            thicknessM = 0;
            if (!PlaceNeeds(level)) return 0;
            return m == BermMaterial.Water ? SiteLevel.BermTons(level.SigmaWater, WaterDensity, orbit, out thicknessM)
                : SiteLevel.BermTons(level.SigmaRegolith, RegolithDensity, orbit, out thicknessM);
        }

        /// <summary>РД6: the berm's stuff has to come first — water everywhere, the regolith of an orbital node (Dirt): of the tanks
        /// or the node's free stream. On the ground the regolith lies there.</summary>
        public static bool Gathers(BermMaterial m, bool orbit) => m == BermMaterial.Water || orbit;

        /// <summary>
        /// РД6 «очки и места — после засыпки, входы — с шага «модуль»»: what each waiting module of a batch that joined holds back
        /// (its <see cref="ModuleRecord.Held"/>) — its outputs, but for what the batch itself takes of them over what its other
        /// modules give: the batch came in with its sums together (Р33, Р42), and nothing of it may fall short now. The early share is
        /// taken of the waiting modules in their order. <paramref name="otherIn"/>, <paramref name="otherOut"/> — what else the batch
        /// takes and gives at the node (its waste's way).
        /// </summary>
        public static void Withhold(IList<ModuleRecord> batch, IEnumerable<KeyValuePair<string, int>> otherIn = null,
                                    IEnumerable<KeyValuePair<string, int>> otherOut = null)
        {
            var need = new Dictionary<string, int>(StringComparer.Ordinal);
            void Sum(IEnumerable<KeyValuePair<string, int>> items, int sign)
            {
                foreach (var kv in items ?? Enumerable.Empty<KeyValuePair<string, int>>())
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0)
                        need[kv.Key] = (need.TryGetValue(kv.Key, out int v) ? v : 0) + sign * kv.Value;
            }
            foreach (var m in batch) Sum(m.In, +1);
            Sum(otherIn, +1);
            Sum(otherOut, -1);
            foreach (var m in batch.Where(m => m.Berm != Berm.Waiting)) Sum(m.Out, -1);
            foreach (var m in batch.Where(m => m.Berm == Berm.Waiting))
            {
                m.Held.Clear();
                foreach (var kv in m.Out.Where(kv => kv.Value > 0))
                {
                    need.TryGetValue(kv.Key, out int lack);
                    int early = Math.Min(kv.Value, Math.Max(0, lack));
                    need[kv.Key] = lack - early;
                    if (kv.Value > early) m.Held[kv.Key] = kv.Value - early;
                }
            }
        }
    }
}
