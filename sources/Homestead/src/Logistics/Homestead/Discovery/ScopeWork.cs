using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Discovery.Core;
using UnityEngine;

namespace Homestead.Discovery
{
    /// <summary>What stops a telescope's observation (the first of these).</summary>
    internal enum ScopeHalt
    {
        None,
        /// <summary>The discovery is off in this game (the switch, Research Bodies, no numbers).</summary>
        Off,
        /// <summary>No hidden planet of another star is left.</summary>
        NothingLeft,
        /// <summary>The hidden planets left are beyond this instrument, however long it watches.</summary>
        Beyond,
        /// <summary>The player has not switched it on.</summary>
        Idle,
        /// <summary>Another telescope of the vessel observes (the stronger).</summary>
        Other,
        /// <summary>Not in an orbit clear of the air.</summary>
        Orbit,
        Optics,
        Attitude,
    }

    /// <summary>
    /// A telescope's step of observing (todo/discovery-tz.md ДС-4; the conditions are the telescope contract's, Homestead 0.8.115):
    /// in an orbit clear of the air, its optics not broken (Kerbalism's Reliability node of type ModuleTrackBodies,
    /// zzz_ScienceFailures — a label kept from the module it was), the vessel able to hold a direction (a reaction wheel on and not
    /// broken; or RCS that turns it, not broken, with its propellants) — and electricity, asked of Kerbalism as the biome survey
    /// does (a step is credited at the next one, if the charge was there). A loaded vessel is read by its modules, an unloaded one
    /// by its save.
    /// </summary>
    internal static class ScopeWork
    {
        internal const string ModuleName = nameof(Homestead_DiscoveryTelescope);
        /// <summary>The label of a telescope's optics node in zzz_ScienceFailures (it is in the saves: not to be renamed).</summary>
        const string OpticsType = "ModuleTrackBodies";
        const string Reliability = "Reliability", Wheel = "ModuleReactionWheel", Charge = "ElectricCharge";
        const double Crumb = 0.01;
        /// <summary>A loaded vessel's conditions are read this often, s (Kerbalism steps it every physics frame).</summary>
        const float ReadEvery = 1;
        /// <summary>The seconds credited are passed on in portions of this, game seconds (the drives are not written every frame).</summary>
        const double Portion = 30;

        sealed class Kept
        {
            public float At;
            public ScopeHalt Halt;
            public double CreditS;
        }

        static readonly Dictionary<uint, Kept> _kept = new Dictionary<uint, Kept>();
        static readonly Dictionary<uint, BrigadeStep> _background = new Dictionary<uint, BrigadeStep>();
        static Game _game;

        /// <summary>Another game is loaded (or the same anew): nothing kept is of it.</summary>
        static void Fresh()
        {
            if (ReferenceEquals(_game, HighLogic.CurrentGame)) return;
            _game = HighLogic.CurrentGame;
            _kept.Clear();
            _background.Clear();
        }

        internal static BrigadeStep Background(uint partId)
        {
            Fresh();
            if (!_background.TryGetValue(partId, out var s)) _background[partId] = s = new BrigadeStep();
            return s;
        }

        static Kept Of(uint partId)
        {
            Fresh();
            if (!_kept.TryGetValue(partId, out var k)) _kept[partId] = k = new Kept { At = float.NegativeInfinity };
            return k;
        }

        /// <summary>What stopped the telescope at its last step in this game; none yet — nothing.</summary>
        internal static ScopeHalt HaltOf(uint partId)
        {
            Fresh();
            return _kept.TryGetValue(partId, out var k) ? k.Halt : ScopeHalt.None;
        }

        // ------------------------------------------------------------------ the step

        /// <summary>One Kerbalism step of the telescope <paramref name="partId"/> (its flightID) on the vessel. Returns what stops it.</summary>
        internal static ScopeHalt Step(Vessel v, uint partId, ScopeInstrument i, bool observing, BrigadeStep step,
                                       IDictionary<string, double> available, List<KeyValuePair<string, double>> requests, double elapsed)
        {
            var k = Of(partId);
            var star = Discoveries.Active ? Discoveries.TargetStar() : null;
            ScopeHalt halt;
            if (!observing) halt = ScopeHalt.Idle;
            else if (!Discoveries.Active) halt = ScopeHalt.Off;
            else if (star == null) halt = ScopeHalt.NothingLeft;
            else if (v.loaded && Time.realtimeSinceStartup - k.At < ReadEvery && k.Halt != ScopeHalt.Idle && k.Halt != ScopeHalt.Off) halt = k.Halt;
            else
            {
                k.At = Time.realtimeSinceStartup;
                halt = Discoveries.MayFind(star, i) ? Read(v, partId) : ScopeHalt.Beyond;
            }
            k.Halt = halt;
            step.LastStepUT = Planetarium.GetUniversalTime();
            if (elapsed > 0 && !double.IsInfinity(elapsed)) step.LastStepS = elapsed;
            bool charged = available != null && available.TryGetValue(Charge, out double ec) && ec > BrigadeEnergy.Empty;
            k.CreditS += BrigadeEnergy.Advance(step, halt == ScopeHalt.None, charged, true, elapsed, out bool ask);
            if (ask) requests.Add(new KeyValuePair<string, double>(Charge, -i.EcPerS));
            if (k.CreditS >= Portion && star != null)
            {
                double s = k.CreditS;
                k.CreditS = 0;
                DiscoveryScenario.Instance.Observe(v, partId, i, star, s);
            }
            return halt;
        }

        /// <summary>Why the telescope cannot observe now, its switch and power aside.</summary>
        static ScopeHalt Read(Vessel v, uint partId)
        {
            if (Leader(v) != partId) return ScopeHalt.Other;
            if (!InOrbit(v)) return ScopeHalt.Orbit;
            return v.loaded ? ReadLoaded(v, partId) : v.protoVessel != null ? ReadSaved(v.protoVessel, partId) : ScopeHalt.Orbit;
        }

        static bool InOrbit(Vessel v)
        {
            if (v.mainBody == null || v.orbit == null) return false;
            if (v.situation != Vessel.Situations.ORBITING && v.situation != Vessel.Situations.ESCAPING) return false;
            return v.altitude > (v.mainBody.atmosphere ? v.mainBody.atmosphereDepth : 0);
        }

        /// <summary>The telescope of the vessel that observes: switched on, its optics not broken, the strongest instrument (then the
        /// older part); all broken — the first of them (it says so); 0 — none is on.</summary>
        internal static uint Leader(Vessel v)
        {
            var all = new List<(uint Id, ScopeInstrument I, bool Broken)>();
            if (v.loaded)
                foreach (var m in v.FindPartModulesImplementing<Homestead_DiscoveryTelescope>())
                {
                    if (m.observing && m.Instrument != null) all.Add((m.part.flightID, m.Instrument, Broken(m.part, OpticsType)));
                }
            else
                foreach (var p in v.protoVessel?.protoPartSnapshots ?? new List<ProtoPartSnapshot>())
                {
                    var m = p?.modules?.FirstOrDefault(x => x != null && x.moduleName == ModuleName);
                    if (m != null && Bool(m, nameof(Homestead_DiscoveryTelescope.observing), false) && Discoveries.InstrumentOf(p.partName) is ScopeInstrument i)
                        all.Add((p.flightID, i, Broken(p, OpticsType)));
                }
            return all.OrderBy(x => x.Broken).ThenBy(x => x.I.SigmaMas).ThenByDescending(x => x.I.SciencePerMonth).ThenBy(x => x.Id).Select(x => x.Id).FirstOrDefault();
        }

        // ------------------------------------------------------------------ a loaded vessel

        static ScopeHalt ReadLoaded(Vessel v, uint partId)
        {
            var amounts = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var p in v.parts)
                foreach (PartResource r in p.Resources)
                    Add(amounts, r.resourceName, r.amount);
            var scope = v.parts.FirstOrDefault(p => p.flightID == partId);
            if (scope == null || Broken(scope, OpticsType)) return ScopeHalt.Optics;
            foreach (var p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (m is ModuleReactionWheel w && w.isEnabled && w.enabled && w.State == ModuleReactionWheel.WheelState.Active && !Broken(p, w.moduleName))
                        return ScopeHalt.None;
                    if (m is ModuleRCS r && r.isEnabled && r.enabled && r.rcsEnabled && (r.enablePitch || r.enableYaw || r.enableRoll)
                        && !Broken(p, r.moduleName) && Fed(r.propellants, amounts))
                        return ScopeHalt.None;
                }
            return ScopeHalt.Attitude;
        }

        static bool Broken(Part p, string type)
        {
            foreach (PartModule m in p.Modules)
                if (m != null && m.moduleName == Reliability && m.Fields?["type"]?.GetValue(m) as string == type
                    && m.Fields?["broken"]?.GetValue(m) is bool b && b)
                    return true;
            return false;
        }

        // ------------------------------------------------------------------ an unloaded one

        static ScopeHalt ReadSaved(ProtoVessel pv, uint partId)
        {
            var amounts = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var p in pv.protoPartSnapshots)
                foreach (var r in p.resources)
                    Add(amounts, r.resourceName, r.amount);
            var scope = pv.protoPartSnapshots.FirstOrDefault(p => p.flightID == partId);
            if (scope == null || Broken(scope, OpticsType)) return ScopeHalt.Optics;
            foreach (var p in pv.protoPartSnapshots)
            {
                var place = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var m in p.modules)
                {
                    if (m?.moduleName == null) continue;
                    place.TryGetValue(m.moduleName, out int at);
                    place[m.moduleName] = at + 1;
                    if (!Bool(m, "isEnabled", true)) continue;
                    if (m.moduleName == Wheel)
                    {
                        if ((m.moduleValues.GetValue("WheelState") ?? "Active") == "Active" && !Broken(p, Wheel)) return ScopeHalt.None;
                    }
                    // an unloaded RCS's propellants are its part's own (a fuel switch is seen only while it is loaded)
                    else if (m.moduleName.StartsWith("ModuleRCS", StringComparison.Ordinal) && Bool(m, "rcsEnabled", true)
                             && (Bool(m, "enablePitch", true) || Bool(m, "enableYaw", true) || Bool(m, "enableRoll", true))
                             && !Broken(p, m.moduleName) && Prefab(p.partInfo?.partPrefab, m.moduleName, at) is ModuleRCS rcs && Fed(rcs.propellants, amounts))
                        return ScopeHalt.None;
                }
            }
            return ScopeHalt.Attitude;
        }

        static bool Broken(ProtoPartSnapshot p, string type) => p.modules.Any(m =>
            m?.moduleValues != null && m.moduleName == Reliability && m.moduleValues.GetValue("type") == type && Bool(m, "broken", false));

        static bool Bool(ProtoPartModuleSnapshot m, string key, bool other) => bool.TryParse(m.moduleValues?.GetValue(key), out bool b) ? b : other;

        /// <summary>The prefab module of a saved one: the same name at the same place among the modules of that name.</summary>
        static PartModule Prefab(Part prefab, string name, int at)
        {
            if (prefab == null) return null;
            foreach (PartModule m in prefab.Modules)
                if (m != null && m.moduleName == name && at-- == 0) return m;
            return null;
        }

        static void Add(Dictionary<string, double> amounts, string name, double amount)
        {
            if (string.IsNullOrEmpty(name) || double.IsNaN(amount) || double.IsInfinity(amount)) return;
            amounts.TryGetValue(name, out double had);
            amounts[name] = had + amount;
        }

        static bool Fed(List<Propellant> propellants, Dictionary<string, double> amounts) =>
            propellants != null && propellants.Count > 0
            && propellants.All(p => p != null && amounts.TryGetValue(p.name, out double a) && a > Crumb);
    }
}
