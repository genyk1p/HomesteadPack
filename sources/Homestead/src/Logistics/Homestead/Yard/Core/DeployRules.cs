namespace Homestead.Yard.Core
{
    /// <summary>Why a module of the yard does not deploy here (Y-4).</summary>
    public enum YardDeployRefusal
    {
        None,
        /// <summary>The place is unknown (no biome): nothing is decided without it.</summary>
        Unknown,
        /// <summary>On a surface (РС1, КРБ-1): Kerbin builds in the VAB and SPH, other bodies build no ships.</summary>
        Surface,
        /// <summary>An orbit, but not the node's band («Orbit…» other than the node) or a node with no anchor (Б16).</summary>
        NoAnchor,
        /// <summary>Not Kerbin's low orbit while the switch «Industrial departments» is off (the departments' head, ОТ37: off —
        /// the stub of the yard; <see cref="DeployRules.DepartmentsAllow"/>).</summary>
        Departments,
    }

    /// <summary>
    /// Where a module of the yard deploys (todo/shipyard-roster-tz.md, Y-4; РС1, РС3; todo/departments-tz.md D-7): only at an
    /// orbital node with an anchor (its band, Б16) — of any body since the departments (D-7: the departments a ship needs are the
    /// placing's lock, Y-5, not the module's); with the switch «Industrial departments» off, only at Kerbin's, as before them —
    /// <see cref="DepartmentsAllow"/> is the one point Y-4 and Y-5 ask. A vessel whose recipes include the yard's (the output
    /// ShipyardMass) is asked whatever module's button joins it, and so is the brigades' work «модуль» of the queue (both through
    /// RecipeOnBody). Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class DeployRules
    {
        /// <summary>The orbital node's biome (Б16: «Orbit», the band); other orbits are «Orbit…» with more after it.</summary>
        public const string NodeBiome = "Orbit";

        public static YardDeployRefusal Check(bool yard, string biome, bool anchored, bool homeBody, bool departmentsOn)
        {
            if (!yard) return YardDeployRefusal.None;
            if (string.IsNullOrEmpty(biome)) return YardDeployRefusal.Unknown;
            if (!biome.StartsWith(NodeBiome)) return YardDeployRefusal.Surface;
            if (biome != NodeBiome || !anchored) return YardDeployRefusal.NoAnchor;
            if (!DepartmentsAllow(homeBody, departmentsOn)) return YardDeployRefusal.Departments;
            return YardDeployRefusal.None;
        }

        /// <summary>ОТ3, ОТ37: Kerbin and its low orbit are open from the start (Ф22); elsewhere the yard works while the switch
        /// «Industrial departments» is on (the departments a ship needs are checked at its placing, D-7), off — the stub of
        /// before them.</summary>
        public static bool DepartmentsAllow(bool homeBody, bool departmentsOn) => homeBody || departmentsOn;
    }
}
