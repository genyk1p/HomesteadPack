using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Radiation.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// The numbers of the thick walls in the game (этап 8.7, И25): the materials and the price of a tonne from Economy/Construction.cfg
    /// (tools/gen_economy.py, the model's tables); the size of a cabin as Kerbalism has it (its Habitat module, found by name: no
    /// reference to Kerbalism); the player's switch.
    /// </summary>
    public static class Walls
    {
        static bool _read;
        static WallMath _math;

        /// <summary>The walls' arithmetic with the model's numbers; null — not read (KSP.log says why, once): no wall acts or weighs.</summary>
        public static WallMath Math
        {
            get
            {
                if (_read) return _math;
                _read = true;
                try
                {
                    var nodes = GameDatabase.Instance?.GetConfigNodes("HOMESTEAD_CONSTRUCTION");
                    if (nodes == null || nodes.Length != 1) throw new Exception($"{nodes?.Length ?? 0} HOMESTEAD_CONSTRUCTION nodes (one expected)");
                    var materials = new List<WallMaterial>();
                    foreach (var line in nodes[0].GetValues("wallMaterial"))
                    {
                        var m = WallMaterial.Parse(line);
                        if (m == null || materials.Exists(x => x.Key == m.Key)) throw new Exception($"wallMaterial «{line}»");
                        materials.Add(m);
                    }
                    if (!double.TryParse(nodes[0].GetValue("wallPricePerT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double price))
                        throw new Exception($"wallPricePerT «{nodes[0].GetValue("wallPricePerT")}»");
                    _math = new WallMath(materials, price);
                }
                catch (Exception e)
                {
                    _math = null;
                    Debug.LogError("[Homestead] walls: the materials of Economy/Construction.cfg not read — no wall is chosen or protects (one that stands weighs " +
                                   "as it did): " + e.Message);
                }
                return _math;
            }
        }

        /// <summary>«Толстая защита жилья» in the difficulty settings (РД44): off — the cabins of other mods (and the stock ones) show no
        /// choice of a wall; a wall that stands keeps its mass and its effect. True without a game (the loading screen).</summary>
        public static bool ChoiceOn => Bases.BasesOptions.ThickWallsOn;

        public static string MaterialTitle(string key) => Localizer.Format("#LOC_Homestead_Wall_M_" + key);

        // ------------------------------------------------------------ Kerbalism's Habitat of a part

        public const string HabitatModule = "Habitat", Shielding = "Shielding";

        /// <summary>The module Habitat of a part (Kerbalism's); null — none.</summary>
        public static PartModule Habitat(Part part)
        {
            if (part == null || part.Modules == null) return null;
            for (int i = 0; i < part.Modules.Count; i++)
                if (part.Modules[i] != null && part.Modules[i].moduleName == HabitatModule) return part.Modules[i];
            return null;
        }

        /// <summary>The cabin's volume, m³, and surface, m², now (TweakScale and the cabin's variants have changed them already). False —
        /// no Habitat, or no such fields in this Kerbalism.</summary>
        public static bool Size(Part part, out double volume, out double surface)
        {
            volume = surface = 0;
            var hab = Habitat(part);
            return hab != null && Number(hab, "volume", out volume) && Number(hab, "surface", out surface) && volume > 0 && surface > 0;
        }

        static bool Number(PartModule m, string field, out double value)
        {
            value = 0;
            var f = m.Fields[field];
            if (f == null) return false;
            try
            {
                value = Convert.ToDouble(f.GetValue(m), CultureInfo.InvariantCulture);
                return !double.IsNaN(value) && !double.IsInfinity(value);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
