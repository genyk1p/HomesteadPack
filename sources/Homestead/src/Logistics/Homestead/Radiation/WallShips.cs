using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction;
using Homestead.Radiation.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// The walls of a vessel (этап 8.6, И20; rules_radiation.txt РД32): its cabins — the capacity of their Shielding while they are on,
    /// their walls, the kerbals in them — loaded or from the snapshot, and the modules of ordinary brigades aboard, whose work switches
    /// the walls of the whole vessel off (В4-1 A, X20 A). Looked at again once a second of real time (a vessel without walls — every ten),
    /// at once when its parts or its loaded state change: folding a cabin or moving a kerbal tells nobody.
    /// </summary>
    public static class WallShips
    {
        public sealed class Ship
        {
            public bool Loaded;
            public int Parts;
            public float LookedAt;
            public WallShare Share;
            /// <summary>The persistentIds of the modules of ordinary brigades (not the drones') aboard.</summary>
            public readonly List<uint> Brigades = new List<uint>();

            /// <summary>Any wall acts on the vessel's dose when no ordinary brigade works.</summary>
            public bool Any => Share.Covered > 0;
            /// <summary>A wall is aboard, its cabin on or not (folded yet: it may be on the next moment).</summary>
            public bool Walled;
        }

        static readonly Dictionary<Guid, Ship> _ships = new Dictionary<Guid, Ship>();
        const float Every = 1f, EveryBare = 10f;

        /// <summary>A scene goes: its vessels' parts with it.</summary>
        public static void Clear() => _ships.Clear();

        /// <summary>The vessel's walls now; null — not known (no numbers of the walls, a vessel with neither parts nor a snapshot).</summary>
        public static Ship Of(Vessel v)
        {
            if (v == null || Walls.Math == null) return null;
            int parts = v.loaded ? v.parts?.Count ?? 0 : v.protoVessel?.protoPartSnapshots?.Count ?? 0;
            if (parts == 0) return null;
            if (_ships.TryGetValue(v.id, out var ship) && ship.Loaded == v.loaded && ship.Parts == parts
                && Time.unscaledTime - ship.LookedAt < (ship.Walled ? Every : EveryBare) && Time.unscaledTime >= ship.LookedAt)
                return ship;
            ship = new Ship { Loaded = v.loaded, Parts = parts, LookedAt = Time.unscaledTime };
            var cabins = new List<WallCabin>();
            int inside = 0, crew = 0;
            if (v.loaded)
                foreach (var p in v.parts)
                {
                    if (p == null) continue;
                    int here = p.protoModuleCrew?.Count ?? 0;
                    crew += here;
                    if (IsOrdinary(p.FindModuleImplementing<Homestead_ModuleBrigade>())) ship.Brigades.Add(p.persistentId);
                    var hab = Walls.Habitat(p);
                    if (hab == null) continue;
                    string state = hab.Fields["state"]?.GetValue(hab)?.ToString();
                    if (state == EvaKerbal) continue;   // a kerbal in an outside seat is a part of the vessel with a Habitat of his own
                    inside += here;
                    var wall = p.FindModuleImplementing<HomesteadWall>();
                    // a wall whose mass could not be counted is not there: no protection for nothing
                    double sigma = wall != null && wall.wallMass > 0 ? wall.sigma : 0;
                    ship.Walled |= sigma > 0;
                    cabins.Add(new WallCabin { Weight = On(state) ? p.Resources?.Get(Walls.Shielding)?.maxAmount ?? 0 : 0, Sigma = sigma });
                }
            else
                foreach (var s in v.protoVessel.protoPartSnapshots)
                {
                    if (s == null) continue;
                    int here = s.protoModuleCrew?.Count ?? 0;
                    crew += here;
                    if (IsOrdinary(Brigades.PrefabModule(s.partName))) ship.Brigades.Add(s.persistentId);
                    var hab = Find(s, Walls.HabitatModule);
                    if (hab == null) continue;
                    string state = hab.moduleValues?.GetValue("state");
                    if (state == EvaKerbal) continue;
                    inside += here;
                    var wall = Find(s, nameof(HomesteadWall));
                    double sigma = Number(wall, nameof(HomesteadWall.wallMass)) > 0 ? Number(wall, nameof(HomesteadWall.sigma)) : 0;
                    ship.Walled |= sigma > 0;
                    cabins.Add(new WallCabin { Weight = On(state) ? s.resources?.FirstOrDefault(r => r.resourceName == Walls.Shielding)?.maxAmount ?? 0 : 0, Sigma = sigma });
                }
            ship.Share = WallShare.Of(cabins, inside, crew, Walls.Math);
            _ships[v.id] = ship;
            return ship;
        }

        /// <summary>Kerbalism's Habitat.State, as it is saved: «enabled» — the cabin is on (its Shielding counts in Kerbalism then too).</summary>
        internal const string Enabled = "enabled", EvaKerbal = "evaKerbal";

        /// <summary>No state kept — the module's own default, on (the gravity ring, off by default, saves its state).</summary>
        static bool On(string state) => string.IsNullOrEmpty(state) || state == Enabled;

        static bool IsOrdinary(Homestead_ModuleBrigade m) => m != null && !m.drones;

        static double Number(ProtoPartModuleSnapshot m, string key) =>
            double.TryParse(m?.moduleValues?.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

        static ProtoPartModuleSnapshot Find(ProtoPartSnapshot part, string module)
        {
            if (part.modules != null)
                foreach (var m in part.modules)
                    if (m?.moduleName == module) return m;
            return null;
        }

        // ------------------------------------------------------------ an ordinary brigade at work (В4-1 A, X20 A)

        /// <summary>The journals of the ordinary brigades aboard that are connected to a node.</summary>
        static List<WorkShare.Journal> Journals(Ship ship)
        {
            var list = new List<WorkShare.Journal>();
            foreach (uint id in ship.Brigades)
            {
                var r = ConstructionScenario.BrigadeOf(id);
                if (r == null) continue;
                var j = new WorkShare.Journal { Now = r.State == BrigadeRecord.Working };
                foreach (var t in r.Transitions) j.Changes.Add(new KeyValuePair<double, bool>(t.Key, t.Value == BrigadeRecord.Working));
                // before its first change it was not connected; before a journal cut to its last changes — the other state
                j.Before = r.Transitions.Count >= BrigadeRecord.TransitionsKept && !j.Changes[0].Value;
                list.Add(j);
            }
            return list;
        }

        /// <summary>The share of the time between the two moments in which an ordinary brigade of the vessel worked: no wall acted then.
        /// The records not loaded yet (the first frames of a scene) — as if it worked: never a wall for people outside.</summary>
        public static double Worked(Ship ship, double from, double to)
        {
            if (ship.Brigades.Count == 0) return 0;
            return ConstructionScenario.IsLoaded ? WorkShare.Of(Journals(ship), from, to) : 1;
        }

        /// <summary>An ordinary brigade of the vessel works now: its walls do not act.</summary>
        public static bool WorksNow(Ship ship) => Worked(ship, double.NaN, double.NaN) > 0;

        /// <summary>What the walls of the vessel let through now — nothing taken (1) without walls, while an ordinary brigade works, or where
        /// they do not act at all (WallPatch.WhyNot).</summary>
        public static WallShare Acting(Vessel v)
        {
            var ship = Of(v);
            return ship == null || !ship.Any || WorksNow(ship) || WallPatch.WhyNot(v) != null ? WallShare.None : ship.Share;
        }

        /// <summary>The line of a part with a wall in flight: the vessel's multiplier, or why no wall acts.</summary>
        public static string Text(Vessel v)
        {
            try
            {
                var why = WallPatch.WhyNot(v);
                if (why != null) return why;
                var ship = Of(v);
                if (ship == null) return "?";
                if (!ship.Any) return Localizer.Format("#LOC_Homestead_Wall_ShipNone");
                if (WorksNow(ship)) return Localizer.Format("#LOC_Homestead_Wall_ShipOff");
                bool comma = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
                string Pct(double x) => UI.Core.NumberFormat.Number(x * 100, x < 0.1 ? 1 : 0, comma);
                string text = Localizer.Format("#LOC_Homestead_Wall_ShipIs", Pct(ship.Share.Belt), Pct(ship.Share.Storm));
                return ship.Share.Covered < 0.995 ? text + Localizer.Format("#LOC_Homestead_Wall_ShipCovered", Pct(ship.Share.Covered)) : text;
            }
            catch (Exception e)
            {
                if (!_textFailed)
                {
                    _textFailed = true;
                    Debug.LogError($"[Homestead] walls: the line of {v?.vesselName} not made (logged once): {e}");
                }
                return "?";
            }
        }

        static bool _textFailed;
    }
}
