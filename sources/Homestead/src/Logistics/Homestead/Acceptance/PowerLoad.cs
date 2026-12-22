using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Homestead.Acceptance
{
    /// <summary>
    /// ПМ12 (Cr2-5): the load of a power station under measurement — its declared power taken from KSPIE's bus Megajoules in every
    /// step, as a transmitter or a refinery of KSPIE takes it (the batteries do not limit it; seen in the game 2026-12-18: 500 kW
    /// whole at ×1000, a load over the generator's is short in every step). Through the fork's module InterstellarPowerSupply, by
    /// name: one added to a part for the time of the measurement and taken off after it. Its priority is the last, so the load
    /// takes nothing from the ship's own systems. The bus hands out what it divided in the step before: the first steps give
    /// less, they are in the trial and the warm-up.
    /// </summary>
    internal sealed class PowerLoad
    {
        const string ModuleName = "InterstellarPowerSupply";

        PartModule module;
        Func<double, double> consume;
        double megawatts;

        /// <summary>The share of the load given in the last step.</summary>
        public double LastShare { get; private set; }

        public static PowerLoad Start(Vessel v, int kW)
        {
            // not on an engine, a decoupler or a parachute: KSPIE activates the part of a module that begins to take power
            var part = v.parts.FirstOrDefault(p => !p.Modules.Cast<PartModule>().Any(m => m is ModuleEngines || m.stagingEnabled && m.IsStageable())) ?? v.rootPart;
            var load = new PowerLoad { megawatts = kW / 1000.0 };
            load.module = part.AddModule(ModuleName, true) ?? throw new MissingMemberException("KSPIE has no module " + ModuleName);
            try
            {
                load.module.OnStart(v.LandedOrSplashed ? PartModule.StartState.Landed : PartModule.StartState.Orbital);
                Set(load.module, "isActivated", true);   // activated already: the part is not
                Set(load.module, "powerPriority", 5f);
                var m = AccessTools.Method(load.module.GetType(), "ConsumeMegajoulesPerSecond", new[] { typeof(double) })
                        ?? throw new MissingMethodException(ModuleName, "ConsumeMegajoulesPerSecond");
                load.consume = (Func<double, double>)Delegate.CreateDelegate(typeof(Func<double, double>), load.module, m);
                Debug.Log($"[Homestead] acceptance: a load of {kW} kW on {part.partInfo?.name} of {v.vesselName}");
                return load;
            }
            catch
            {
                load.Stop();
                throw;
            }
        }

        static void Set(PartModule m, string field, object value) =>
            (AccessTools.Field(m.GetType(), field) ?? throw new MissingFieldException(ModuleName, field)).SetValue(m, value);

        /// <summary>Takes the load of this step.</summary>
        public void Take() => LastShare = consume(megawatts) / megawatts;

        public void Stop()
        {
            if (module != null && module.part != null) module.part.RemoveModule(module);
            module = null;
        }
    }
}
