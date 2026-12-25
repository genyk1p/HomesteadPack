namespace Homestead.Acceptance.Core
{
    /// <summary>
    /// СГ16 (rules_scoop.txt; Economy/Acceptance.cfg SCOOP_BASE): how high the orbital base of a body may stand to take a ship with a gas scoop —
    /// the band of the base (±2 % of its radius) has to reach the heights the scoop works at. Advice only: a base founded higher is a base all the same.
    /// </summary>
    internal sealed class ScoopBase
    {
        /// <summary>Km over the body; <see cref="MinAltKm"/> 0 — any height below the top will do.</summary>
        internal double MinAltKm, MaxAltKm;

        internal bool Fits(double altKm) => altKm >= MinAltKm && altKm <= MaxAltKm;
        internal bool HasFloor => MinAltKm > 0;
    }
}
