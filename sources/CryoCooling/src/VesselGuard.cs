using System;
using System.Collections.Generic;
using CryoCooling.Core;
using KSP.Localization;
using UnityEngine;

namespace CryoCooling
{
    /// <summary>
    /// One vessel's cooling guard state. The first CryoPowerGuard Kerbalism calls in a step decides for the whole
    /// vessel (GuardLogic) and switches every tank at once; the guards of the other tanks then find the step done.
    /// Each guard comes before its tank's CryoTankKerbalismUpdater in the part (the patch adds it on an earlier MM
    /// pass, the save migration writes it first), so every updater of the step already sees the new state. KSPIE
    /// cryostats come before their guard (the fork's patch adds it after them on :FINAL): they follow the decision
    /// one step later, which costs at most one step of cooling.
    /// Only tanks whose cooling costs something now (cryogenic fuel present) count: an empty tank left "on" costs
    /// nothing, Kerbalism never cuts it, and switching it off would only produce a false "low EC" message.
    /// </summary>
    internal sealed class VesselGuard
    {
        private static readonly Dictionary<Guid, VesselGuard> All = new Dictionary<Guid, VesselGuard>();

        /// <summary>Loaded vessels: battery rate is measured over at least this much game time.</summary>
        private const double LoadedInterval = 1.0;

        /// <summary>
        /// Loaded vessels: guard list, capacity and cooling costs are refreshed this often, in REAL seconds — at high
        /// warp a game second passes every frame, and walking all parts every frame is what CLAUDE.md problem 7 warns of.
        /// A change of the part count (docking, undocking, a part lost) refreshes at once.
        /// </summary>
        private const float LoadedRefreshReal = 1f;

        /// <summary>Real seconds between two messages / log lines about the same vessel (high warp can act every step).</summary>
        private const float ReportInterval = 10f;

        private readonly BatteryTrend _trend = new BatteryTrend();
        private double _lastStep = double.NaN;
        private bool? _loadedMode;
        private int _partCount = -1;

        private readonly List<CryoPowerGuard> _guards = new List<CryoPowerGuard>();
        private readonly List<double> _rates = new List<double>();
        private float _refreshReal = float.NegativeInfinity;
        private double _capacity;
        private float _lastReport = float.NegativeInfinity;
        private int _unreported;

        /// <summary>Last known flow-enabled ElectricCharge capacity (status line; 0 = no battery or not measured yet).</summary>
        public double Capacity => _capacity;

        public static VesselGuard For(Vessel v)
        {
            if (!All.TryGetValue(v.id, out VesselGuard g))
                All[v.id] = g = new VesselGuard();
            return g;
        }

        /// <summary>Forget all vessels (a new game was loaded: their batteries are another history).</summary>
        public static void Clear() => All.Clear();

        // ---------------------------------------------------------------- loaded vessel

        public void StepLoaded(Vessel v, Dictionary<string, double> available)
        {
            double now = Planetarium.GetUniversalTime();
            if (now == _lastStep)
                return;
            _lastStep = now;
            if (_loadedMode != true || v.parts.Count != _partCount)
            {
                _loadedMode = true;
                _partCount = v.parts.Count;
                _trend.Reset();
                _refreshReal = float.NegativeInfinity;
            }
            if (Time.realtimeSinceStartup - _refreshReal >= LoadedRefreshReal)
                RefreshLoaded(v);

            double cooling = 0, restore = 0;
            bool anyCooling = false, anyOff = false;
            for (int i = 0; i < _guards.Count; i++)
            {
                CryoPowerGuard g = _guards[i];
                if (g == null || g.Tank == null)
                    continue;
                if (g.Tank.IsOn)
                {
                    if (g.offByShortage)
                        g.offByShortage = false; // switched on again (by the player or by us): nothing to restore
                    if (_rates[i] > 0)
                    {
                        anyCooling = true;
                        cooling += _rates[i];
                    }
                }
                else if (g.offByShortage)
                {
                    anyOff = true;
                    restore += _rates[i];
                }
            }

            double amount = Amount(available);
            double elapsed = TimeWarp.fixedDeltaTime;
            _trend.Advance(amount, _capacity, LoadedInterval);
            if (!anyCooling && !anyOff)
            {
                _trend.AddStep(elapsed, 0);
                return;
            }
            GuardAction action = GuardLogic.Decide(Energy(amount, elapsed, cooling, restore), anyCooling, anyOff,
                Settings.OffFraction, Settings.OnFraction);
            int changed = 0;
            if (action != GuardAction.None)
            {
                for (int i = 0; i < _guards.Count; i++)
                {
                    CryoPowerGuard g = _guards[i];
                    if (g == null || g.Tank == null)
                        continue;
                    bool on = g.Tank.IsOn;
                    // Set reports whether anything switched: a tank emptied while off for a shortage keeps its mark
                    if (action == GuardAction.Disable && on && _rates[i] > 0 && g.Tank.Set(false))
                    {
                        g.offByShortage = true;
                        cooling -= _rates[i];
                        changed++;
                    }
                    else if (action == GuardAction.Enable && !on && g.offByShortage && g.Tank.Set(true))
                    {
                        g.offByShortage = false;
                        cooling += _rates[i];
                        changed++;
                    }
                }
                Report(v, action, amount, changed);
            }
            // cooling on during the step that starts now, after the decision
            _trend.AddStep(elapsed, Math.Max(0, cooling));
        }

        private void RefreshLoaded(Vessel v)
        {
            _refreshReal = Time.realtimeSinceStartup;
            _guards.Clear();
            _rates.Clear();
            double capacity = 0;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                PartResource ec = p.Resources.Get(PartResourceLibrary.ElectricityHashcode);
                if (ec != null && ec.flowState)
                    capacity += ec.maxAmount;
                for (int j = 0; j < p.Modules.Count; j++)
                    if (p.Modules[j] is CryoPowerGuard g)
                    {
                        _guards.Add(g);
                        // what its cooling costs now, on or off (fuel present × price); refreshed with the list
                        _rates.Add(g.Tank != null ? g.Tank.Rate : 0);
                    }
            }
            _capacity = capacity;
        }

        // ---------------------------------------------------------------- unloaded vessel (Kerbalism background)

        private struct Tank
        {
            public TankAccess.ProtoTank Unit;
            public ProtoPartModuleSnapshot Guard;
            public double Rate;
        }

        private readonly List<Tank> _tanks = new List<Tank>();

        public void StepBackground(Vessel v, Dictionary<string, double> available, double elapsed)
        {
            double now = Planetarium.GetUniversalTime();
            if (now == _lastStep)
                return;
            _lastStep = now;
            ProtoVessel pv = v.protoVessel;
            if (pv == null)
                return;
            if (_loadedMode != false || pv.protoPartSnapshots.Count != _partCount)
            {
                _loadedMode = false;
                _partCount = pv.protoPartSnapshots.Count;
                _trend.Reset();
            }

            // Unloaded steps are rare (one per vessel every few seconds of real time), the snapshot is read in full.
            _tanks.Clear();
            double capacity = 0, cooling = 0, restore = 0;
            bool anyCooling = false, anyOff = false;
            foreach (ProtoPartSnapshot p in pv.protoPartSnapshots)
            {
                for (int i = 0; i < p.resources.Count; i++)
                {
                    ProtoPartResourceSnapshot r = p.resources[i];
                    if (r.resourceName == "ElectricCharge" && r.flowState)
                        capacity += r.maxAmount;
                }
                ProtoPartModuleSnapshot guard = null;
                for (int i = 0; i < p.modules.Count && guard == null; i++)
                    if (p.modules[i].moduleName == CryoPowerGuard.ModuleName)
                        guard = p.modules[i];
                if (guard == null)
                    continue;
                TankAccess.ProtoTank unit = TankAccess.Find(p);
                if (unit == null)
                    continue;
                double rate = unit.Rate;
                _tanks.Add(new Tank { Unit = unit, Guard = guard, Rate = rate });
                bool on = unit.IsOn;
                bool off = GetBool(guard, "offByShortage");
                if (on)
                {
                    if (off)
                        guard.moduleValues.SetValue("offByShortage", "False", true);
                    if (rate > 0)
                    {
                        anyCooling = true;
                        cooling += rate;
                    }
                }
                else if (off)
                {
                    anyOff = true;
                    restore += rate;
                }
            }
            _capacity = capacity;

            double amount = Amount(available);
            _trend.Advance(amount, capacity, 0);
            if (!anyCooling && !anyOff)
            {
                _trend.AddStep(elapsed, 0);
                return;
            }
            GuardAction action = GuardLogic.Decide(Energy(amount, elapsed, cooling, restore), anyCooling, anyOff,
                Settings.OffFraction, Settings.OnFraction);
            int changed = 0;
            if (action != GuardAction.None)
            {
                foreach (Tank t in _tanks)
                {
                    bool on = t.Unit.IsOn;
                    if (action == GuardAction.Disable && on && t.Rate > 0 && t.Unit.Set(false))
                    {
                        t.Guard.moduleValues.SetValue("offByShortage", "True", true);
                        cooling -= t.Rate;
                        changed++;
                    }
                    else if (action == GuardAction.Enable && !on && GetBool(t.Guard, "offByShortage") && t.Unit.Set(true))
                    {
                        t.Guard.moduleValues.SetValue("offByShortage", "False", true);
                        cooling += t.Rate;
                        changed++;
                    }
                }
                Report(v, action, amount, changed);
            }
            _trend.AddStep(elapsed, Math.Max(0, cooling));
        }

        // ---------------------------------------------------------------- shared

        private VesselEnergy Energy(double amount, double elapsed, double cooling, double restore) => new VesselEnergy
        {
            Amount = amount,
            Capacity = _capacity,
            Elapsed = elapsed,
            CoolingRate = cooling,
            RestoreRate = restore,
            MeasuredRate = _trend.Rate,
            CoolingRateWhileMeasured = _trend.CoolingRateWhileMeasured,
            MeasuredClippedFull = _trend.ClippedFull,
            KnownRest = _trend.KnownRest,
        };

        /// <summary>Kerbalism switched a tank off for lack of EC (Harmony on CryoTankResourceSim): tell the player.</summary>
        public void ReportKerbalismCut(Vessel v)
        {
            if (Time.realtimeSinceStartup - _lastReport < ReportInterval)
            {
                _unreported++;
                return;
            }
            _lastReport = Time.realtimeSinceStartup;
            Messages.Post(v.GetDisplayName(), Localizer.Format("#CryoCooling_MsgOffEmpty", Pct(Settings.OnFraction)));
            Log.Info($"{v.GetDisplayName()}: Kerbalism switched cryo cooling off (battery empty); back on at {Pct(Settings.OnFraction)} % while charging{Suppressed()}");
        }

        /// <summary>One message and one log line per vessel at most every ReportInterval; the rest are counted.</summary>
        private void Report(Vessel v, GuardAction action, double amount, int changed)
        {
            if (changed == 0)
                return;
            if (Time.realtimeSinceStartup - _lastReport < ReportInterval)
            {
                _unreported++;
                return;
            }
            _lastReport = Time.realtimeSinceStartup;
            string pct = _capacity > 0 ? Pct(Math.Max(0, amount) / _capacity) : "?";
            Log.Info($"{v.GetDisplayName()} ({(_loadedMode == true ? "loaded" : "background")}): {action} cooling of {changed} tank(s), battery {pct} % of {_capacity:F0} EC{Suppressed()}");
            Messages.Post(v.GetDisplayName(), action == GuardAction.Disable
                ? Localizer.Format("#CryoCooling_MsgOff", pct, Pct(Settings.OnFraction))
                : Localizer.Format("#CryoCooling_MsgOn", pct));
        }

        private string Suppressed()
        {
            if (_unreported == 0)
                return "";
            string s = $" ({_unreported} more switch(es) since the last report)";
            _unreported = 0;
            return s;
        }

        private static string Pct(double fraction) => (fraction * 100).ToString("F0");

        private static double Amount(Dictionary<string, double> available) =>
            available != null && available.TryGetValue("ElectricCharge", out double a) ? a : 0;

        private static bool GetBool(ProtoPartModuleSnapshot m, string key) =>
            bool.TryParse(m.moduleValues.GetValue(key), out bool b) && b;
    }
}
