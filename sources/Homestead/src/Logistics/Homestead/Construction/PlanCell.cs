using System;
using System.Collections.Generic;
using System.Globalization;

namespace Homestead.Construction
{
    /// <summary>
    /// What stands in a cell of a base's plan (ECONOMY_draft.txt 24.5, 24.11: Р41, Р47, Р87–Р89; stage 7, portion 7.2), the record of
    /// ConstructionScenario: a slab and when it has set, a module set there by a brigade. A slab stays when its module goes (Р41: «плита под
    /// разобранным модулем остаётся») and a later module on it needs none. A node with no plan (bases with coordinates off) keeps its
    /// slabs without a cell (<see cref="HasCell"/> false): a later module of that node takes any free one.
    /// In the save: CELL { id; body; biome; [x; y]; slab = t; cured = UT; [angle]; [field = x,y …]; module = title; ut }.
    /// </summary>
    public sealed class PlanCell
    {
        public const string NodeName = "CELL";

        public int Id;
        public string Body, Biome;
        public bool HasCell;
        public int X, Y;
        /// <summary>The slab's concrete, t; 0 — no slab.</summary>
        public double SlabT;
        /// <summary>UT the slab has set (Р41: 3 days after its work); -1 — no slab.</summary>
        public double CuredUT = -1;
        /// <summary>The slab's long side, degrees from the north to the east (SlabRules.Angle); 0 — along the meridian (every slab before
        /// 0.9.9).</summary>
        public double Angle;
        /// <summary>The other cells the module holds (7.5: a reactor's radiators, a solar station's panels — AreaRules); none — a module of
        /// one cell, or one set before 0.9.9.</summary>
        public List<Core.GridCell> Field = new List<Core.GridCell>();
        /// <summary>The module standing there, as the player sees it; "" — none.</summary>
        public string Module = "";
        /// <summary>UT the module stood up; -1 — none.</summary>
        public double ModuleUT = -1;

        public string Node => $"{Body}:{Biome}";
        public bool HasSlab => SlabT > 0;
        public bool HasModule => !string.IsNullOrEmpty(Module);
        public Core.GridCell Cell => new Core.GridCell(X, Y);
        public string Where => HasCell ? $"{X},{Y}" : "-";

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("id", Id);
            n.AddValue("body", Body ?? "");
            n.AddValue("biome", Biome ?? "");
            if (HasCell)
            {
                n.AddValue("x", X);
                n.AddValue("y", Y);
            }
            n.AddValue("slab", SlabT.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("cured", CuredUT.ToString("R", CultureInfo.InvariantCulture));
            if (Angle != 0) n.AddValue("angle", Angle.ToString("R", CultureInfo.InvariantCulture));
            if (Field.Count > 0) n.AddValue("field", Core.AreaRules.Text(Field));
            n.AddValue("module", Module ?? "");
            n.AddValue("ut", ModuleUT.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>A CELL node; null with <paramref name="error"/> (the scenario keeps the node as it is).</summary>
        public static PlanCell Load(ConfigNode n, out string error)
        {
            error = null;
            var c = new PlanCell { Body = n.GetValue("body"), Biome = n.GetValue("biome"), Module = n.GetValue("module") ?? "" };
            bool hasX = n.HasValue("x"), hasY = n.HasValue("y");
            if (!n.TryGetValue("id", ref c.Id) || c.Id <= 0) error = "no id";
            else if (string.IsNullOrEmpty(c.Body) || string.IsNullOrEmpty(c.Biome)) error = "no body or biome";
            else if (hasX != hasY) error = "x without y";
            else if (hasX && (!int.TryParse(n.GetValue("x"), NumberStyles.Integer, CultureInfo.InvariantCulture, out c.X)
                              || !int.TryParse(n.GetValue("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out c.Y)))
                error = $"cell «{n.GetValue("x")},{n.GetValue("y")}»";
            else if (!Number(n, "slab", out c.SlabT) || c.SlabT < 0) error = $"slab «{n.GetValue("slab")}»";
            else if (!Number(n, "cured", out c.CuredUT)) error = $"cured «{n.GetValue("cured")}»";
            else if (!Number(n, "ut", out c.ModuleUT)) error = $"ut «{n.GetValue("ut")}»";
            else if (n.HasValue("angle") && !Number(n, "angle", out c.Angle)) error = $"angle «{n.GetValue("angle")}»";
            else if (!Core.AreaRules.TryParse(n.GetValue("field"), out c.Field)) error = $"field «{n.GetValue("field")}»";
            else if (c.SlabT <= 0 && string.IsNullOrEmpty(c.Module)) error = "neither a slab nor a module";
            else if (!hasX && c.SlabT <= 0) error = "a module without a cell";
            c.HasCell = hasX;
            return error == null ? c : null;
        }

        static bool Number(ConfigNode n, string key, out double v)
        {
            v = 0;
            return double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
