using System;
using System.Reflection;

namespace FlightSheet
{
    /// <summary>
    /// The vessel's Δv in vacuum (the game's own count, <c>VesselDeltaV.TotalDeltaVVac</c>) kept in the save with the time it
    /// was counted (todo/flightsheet-kerbalism-panel-tz.md, «Как считать», п. 5): while the vessel is loaded — counted again
    /// every few seconds; when it is not — the last number, for the advice in Kerbalism's panel. When the game's count does
    /// not see the vessel's engines (KSP Interstellar Extended) the kept number is replaced by a mark (-2): an old one (of stages dropped
    /// since) must not pass for the vessel's. A save made with this mod loads without it as before; but saved again without it,
    /// the numbers are gone (KSP drops an unknown vessel module's node — checked in game 2026-11-19): with the mod back, each
    /// vessel's Δv is unknown until it is loaded once.
    /// </summary>
    public class FlightSheetShipDv : VesselModule
    {
        /// <summary>m/s; -1 — not counted yet; -2 — the game's count does not see the engines (<see cref="NotSeenMark"/>).</summary>
        [KSPField(isPersistant = true)] public double dv = -1.0;

        public const double NotSeenMark = -2.0;
        /// <summary>Universal time of the count.</summary>
        [KSPField(isPersistant = true)] public double dvUT = -1.0;

        private const float Every = 2f;
        private float _next;

        public void Update()
        {
            if (vessel == null || !vessel.loaded || UnityEngine.Time.unscaledTime < _next)
                return;
            _next = UnityEngine.Time.unscaledTime + Every;
            double now = ShipDv.Stock(vessel, out bool unseen);
            if (double.IsNaN(now) && !unseen)
                return;   // the game's count is not ready: the last number stays
            dv = double.IsNaN(now) ? NotSeenMark : now;
            dvUT = Planetarium.GetUniversalTime();
        }
    }

    internal static class ShipDv
    {
        /// <summary>The vessel's Δv in vacuum, m/s, and when it was counted (UT); NaN — not known (never counted with this
        /// mod, the game's count not ready, or the game's count does not see the engines). 0 — the game counts no engines or no
        /// fuel.</summary>
        public static double Get(Vessel v, out double ut)
        {
            ut = double.NaN;
            if (v == null)
                return double.NaN;
            if (v.loaded)
            {
                double now = Stock(v, out bool unseen);
                if (!double.IsNaN(now))
                {
                    ut = Planetarium.GetUniversalTime();
                    return now;
                }
                if (unseen)
                    return double.NaN;   // not the kept number: it may be of stages dropped since
            }
            FlightSheetShipDv m = v.FindVesselModuleImplementing<FlightSheetShipDv>();
            if (m == null || m.dv < 0.0)
                return double.NaN;
            ut = m.dvUT;
            return m.dv;
        }

        /// <summary>The vessel's Δv is unknown because the game's count does not see its engines: a loaded vessel — now; an
        /// unloaded one — when it was last loaded (the mark in its module).</summary>
        public static bool NotSeen(Vessel v)
        {
            if (v == null)
                return false;
            if (v.loaded)
            {
                Stock(v, out bool unseen);
                return unseen;
            }
            FlightSheetShipDv m = v.FindVesselModuleImplementing<FlightSheetShipDv>();
            return m != null && m.dv == FlightSheetShipDv.NotSeenMark;
        }

        /// <summary>The game's count of a loaded vessel. NaN when it is not ready (<paramref name="unseen"/> false), or when it
        /// gives 0 while an engine of KSP Interstellar Extended is on board (<paramref name="unseen"/> true): the game's count
        /// does not see those (the TZ: «unknown», not 0).</summary>
        public static double Stock(Vessel v, out bool unseen)
        {
            unseen = false;
            VesselDeltaV stock = v.VesselDeltaV;
            if (stock == null || !stock.IsReady)
                return double.NaN;
            double dv = Math.Max(0.0, stock.TotalDeltaVVac);
            if (dv > 0.0)
                return dv;
            foreach (Part part in v.parts)
                if (part.FindModuleImplementing<ModuleEngines>() != null && IsKspie(part))
                {
                    unseen = true;
                    return double.NaN;
                }
            return 0.0;
        }

        /// <summary>A part of KSP Interstellar Extended, or a stock part it drives (the LV-N with its ThermalEngineController):
        /// from its folder, or a module from its assembly (Interstellar.dll).</summary>
        private static bool IsKspie(Part part)
        {
            if (part.partInfo?.partUrl != null && part.partInfo.partUrl.StartsWith("WarpPlugin/", StringComparison.Ordinal))
                return true;
            Assembly kspie = Kspie();
            if (kspie == null)
                return false;
            foreach (PartModule m in part.Modules)
                if (m != null && m.GetType().Assembly == kspie)
                    return true;
            return false;
        }

        private static Assembly _kspie;
        private static bool _kspieLooked;

        private static Assembly Kspie()
        {
            if (!_kspieLooked)
            {
                _kspieLooked = true;
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                    if (a.name == "Interstellar")
                    {
                        _kspie = a.assembly;
                        break;
                    }
            }
            return _kspie;
        }
    }
}
