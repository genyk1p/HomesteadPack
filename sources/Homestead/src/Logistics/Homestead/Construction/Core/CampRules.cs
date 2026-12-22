using System;
using System.Collections.Generic;
using System.Linq;

// The camp of a base (ECONOMY_draft.txt 24.2, Р3, Р5, Р6 а; stage 7, З1): no KSP or Unity types, compiled into Homestead.Tests too.
// The game's side — Construction/CampSites.cs (the rules of Economy/Construction.cfg, the vessel's batch, the switch).
namespace Homestead.Construction.Core
{
    /// <summary>A module of a colony in a batch «Подключить» brings: its recipe's key, what the player sees, its mass.</summary>
    public sealed class CampModule
    {
        public string Key;
        public string Title;
        public double MassT;
    }

    public enum CampVerdict
    {
        /// <summary>The batch may deploy at once.</summary>
        Ok,
        /// <summary>A module of the batch is not of a camp type: with the construction on a brigade sets it up from the warehouse.</summary>
        NotCamp,
        /// <summary>The batch is over what is left of the camp's ceiling.</summary>
        OverCap,
    }

    public sealed class CampCheck
    {
        public CampVerdict Verdict;
        /// <summary>The modules that are no camp (NotCamp).</summary>
        public readonly List<CampModule> NotCamp = new List<CampModule>();
        /// <summary>The batch's mass, t.</summary>
        public double BatchT;
        /// <summary>The camp's ceiling and what the base has used of it, t.</summary>
        public double CapT, UsedT;
        public double LeftT => Math.Max(0, CapT - UsedT);
    }

    /// <summary>
    /// The camp (Р3): the modules of camp types — habitation, life support, the workshop's Maintenance, the club, the two solar
    /// stations, the small fission plant, the harvesters but those of He-3 and xenon (the model's rule, construction_r3.py
    /// camp_type; the keys come from Economy/Construction.cfg) — deploy at once, without a brigade, while their sum in the base is
    /// within the ceiling (50 t). The counter (Р5) only grows: the debt valve, a dismantling or a move do not lower it; it grows by
    /// every camp module that joins, the switch «Стройка базы» on or off, so that switching it on later finds the base as it is.
    /// Whether the batch's inputs and outputs add up is the depot's own Negotiate, as for any batch.
    /// </summary>
    public sealed class CampRules
    {
        /// <summary>Tonnes the sums may exceed the ceiling by: masses come as floats.</summary>
        public const double Tolerance = 1e-6;

        public double CapT;
        public readonly HashSet<string> Keys = new HashSet<string>();
        /// <summary>7.2, Р58: the recipes a brigade sets on a concrete slab (the model's needs_slab; a camp's module deployed at once
        /// stands on its legs, Р8, whatever this says).</summary>
        public readonly HashSet<string> SlabKeys = new HashSet<string>();
        /// <summary>The slab's numbers (Р41, Р58, Р90).</summary>
        public SlabNumbers Slab;
        /// <summary>8.5 (РД6): CP·days a tonne of a berm of regolith.</summary>
        public double BermCpPerT;
        /// <summary>8.5 (РД8): the reactors and the zone of each where no building with people may stand.</summary>
        public readonly Dictionary<string, ReactorZone> Zones = new Dictionary<string, ReactorZone>();
        /// <summary>7.5: the ground of a solar station by the body; a body without a line — <see cref="OtherStation"/>, the first one's.</summary>
        public readonly Dictionary<string, StationCells> Stations = new Dictionary<string, StationCells>();
        public StationCells OtherStation;

        public StationCells StationOn(string body) => body != null && Stations.TryGetValue(body, out var c) ? c : OtherStation;

        public bool IsCamp(string key) => !string.IsNullOrEmpty(key) && Keys.Contains(key);

        /// <summary>Р58: a brigade sets a module of this recipe on a slab.</summary>
        public bool NeedsSlab(string key) => !string.IsNullOrEmpty(key) && SlabKeys.Contains(key);

        /// <summary>The mass of the camp modules of a batch, t — what the counter grows by when it joins (Р5).</summary>
        public double CampMass(IEnumerable<CampModule> batch) =>
            batch?.Where(m => m != null && IsCamp(m.Key)).Sum(m => m.MassT) ?? 0;

        /// <summary>Whether a batch may deploy at once at a base that has used <paramref name="usedT"/> of the ceiling (Р6 а):
        /// every module of a camp type and the batch within what is left; a ship with a crew alone always may. Only with the construction on (the caller asks).</summary>
        public CampCheck Check(IEnumerable<CampModule> batch, double usedT)
        {
            var c = new CampCheck { CapT = CapT, UsedT = Math.Max(0, usedT) };
            foreach (var m in batch ?? Enumerable.Empty<CampModule>())
            {
                if (m == null) continue;
                c.BatchT += m.MassT;
                if (!IsCamp(m.Key)) c.NotCamp.Add(m);
            }
            c.Verdict = c.NotCamp.Count > 0 ? CampVerdict.NotCamp
                : c.BatchT > 0 && c.UsedT + c.BatchT > CapT + Tolerance ? CampVerdict.OverCap   // a crew alone adds nothing to a camp over the ceiling
                : CampVerdict.Ok;
            return c;
        }
    }
}
