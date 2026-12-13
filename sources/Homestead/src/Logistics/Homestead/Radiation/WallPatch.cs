using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Radiation.Core;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// The walls in Kerbalism's radiation (этап 8.6, И20; rules_radiation.txt РД31, РД32, РД35): a Harmony postfix on its
    /// Radiation.Compute — the one place that counts a vessel's radiation, loaded and in the background — changes the number of the
    /// cabins (<c>shieldedRadiation</c>; the radiation around the vessel stays). Kerbalism gives one sum; it is taken apart: the belts
    /// and the emission of planets by the copy (RadiationCopy, the same bodies now), the storm in the cabins and the emitters by
    /// Kerbalism's own methods, the rest is the background. The walls take the belts and the storms (Core/HabitatRadiation). While an
    /// ordinary brigade of the vessel works its kerbals are outside — no wall of the vessel acts (В4-1 A, X20 A): by the share of the
    /// step it worked, from the journal of its record (WallShips). A vessel without walls — one look in a table. Whatever fails leaves
    /// Kerbalism's number (as if without the walls) and is said in KSP.log.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class WallPatch : MonoBehaviour
    {
        /// <summary>The patch stands: the walls act; else they only weigh — the parts' windows say so (<see cref="WhyNot"/>).</summary>
        public static bool Patched { get; private set; }
        /// <summary>Kerbalism is in the game but not as expected (KSP.log says what).</summary>
        static bool _changed;
        /// <summary>The vessels whose last step failed here: Kerbalism's number stayed, without their walls.</summary>
        static readonly HashSet<Guid> _failed = new HashSet<Guid>();

        /// <summary>Why no wall acts in this game, or on this vessel (null — in the VAB), in the player's words; null — they act. An ordinary
        /// brigade at work and a cabin switched off are not here (WallShips.Text).</summary>
        public static string WhyNot(Vessel v)
        {
            if (Walls.Math == null) return Why("Numbers");
            if (!Patched) return Why(_changed ? "Changed" : "NoKerbalism");
            if (!KerbalismRadiation.Available(out _)) return Why("Off");
            return v != null && _failed.Contains(v.id) ? Why("Failed") : null;
        }

        static string Why(string key) => KSP.Localization.Localizer.Format("#LOC_Homestead_Wall_Why" + key);

        static FieldInfo _nominal, _emitterRadiation, _emitterRunning, _emitterEc;
        static Type _emitter;
        static MethodInfo _stormOn, _stormStrength, _emitters, _passive, _resource, _vesselData, _average;
        static PropertyInfo _amount, _habitat;

        void Start()
        {
            DontDestroyOnLoad(this);
            GameEvents.onGameSceneLoadRequested.Add(OnScene);
            try
            {
                var radiation = AccessTools.TypeByName("KERBALISM.Radiation");
                if (radiation == null)
                {
                    Debug.Log("[Homestead] walls: no Kerbalism — a cabin's wall protects from nothing");
                    return;
                }
                string missing = Find(radiation, out MethodInfo compute) ?? KerbalismRadiation.Missing();
                if (missing != null)
                {
                    _changed = true;
                    Debug.LogError($"[Homestead] walls: Kerbalism not as expected ({missing}) — the walls of cabins weigh but do not protect");
                    return;
                }
                new Harmony("Homestead.Radiation.Walls").Patch(compute, postfix: new HarmonyMethod(typeof(WallPatch), nameof(Postfix)));
                Patched = true;
                Debug.Log("[Homestead] walls: the walls of cabins act in Kerbalism's Radiation.Compute");
            }
            catch (Exception e)
            {
                _changed = true;
                Debug.LogError($"[Homestead] walls: Kerbalism's Radiation.Compute not patched — the walls of cabins weigh but do not protect: {e}");
            }
        }

        void OnScene(GameScenes scene)
        {
            WallShips.Clear();
            _last.Clear();
            _failed.Clear();
            _said.Clear();
        }

        static string Find(Type radiation, out MethodInfo compute)
        {
            var vd = AccessTools.TypeByName("KERBALISM.VesselData");
            var storm = AccessTools.TypeByName("KERBALISM.Storm");
            _emitter = AccessTools.TypeByName("KERBALISM.Emitter");
            var passive = AccessTools.TypeByName("KERBALISM.PassiveShield");
            var cache = AccessTools.TypeByName("KERBALISM.ResourceCache");
            var info = AccessTools.TypeByName("KERBALISM.ResourceInfo");
            var db = AccessTools.TypeByName("KERBALISM.DB");
            var missing = new List<string>();
            compute = AccessTools.GetDeclaredMethods(radiation).FirstOrDefault(m => m.Name == "Compute");
            var names = compute?.GetParameters().ToDictionary(p => p.Name, p => p.ParameterType) ?? new Dictionary<string, Type>();
            bool Has(string name, Type type) => names.TryGetValue(name, out var t) && t == type;
            if (compute == null || compute.ReturnType != typeof(double) || !Has("v", typeof(Vessel)) || !Has("position", typeof(Vector3d))
                || !Has("gamma_transparency", typeof(double)) || !Has("magnetosphere", typeof(bool).MakeByRefType())
                || !Has("shieldedRadiation", typeof(double).MakeByRefType()))
                missing.Add("Radiation.Compute(v, position, gamma_transparency, out magnetosphere, out shieldedRadiation)");
            _nominal = AccessTools.Field(radiation, "Nominal");
            if (_nominal?.FieldType != typeof(double) || !_nominal.IsStatic) missing.Add("Radiation.Nominal");
            _stormOn = storm == null ? null : AccessTools.Method(storm, "InProgress", new[] { typeof(Vessel) });
            _stormStrength = storm == null || vd == null ? null : AccessTools.Method(storm, "RadiationStrength", new[] { typeof(Vessel), vd });
            if (_stormOn?.ReturnType != typeof(bool) || _stormStrength?.ReturnType != typeof(double)) missing.Add("Storm.InProgress / RadiationStrength");
            _emitters = _emitter == null ? null : AccessTools.Method(_emitter, "Total", new[] { typeof(Vessel) });
            _emitterRadiation = _emitter == null ? null : AccessTools.Field(_emitter, "radiation");
            _emitterRunning = _emitter == null ? null : AccessTools.Field(_emitter, "running");
            _emitterEc = _emitter == null ? null : AccessTools.Field(_emitter, "ec_rate");
            if (_emitters?.ReturnType != typeof(double) || _emitterRadiation?.FieldType != typeof(double) || _emitterRunning?.FieldType != typeof(bool)
                || _emitterEc?.FieldType != typeof(double))
                missing.Add("Emitter.Total / radiation / running / ec_rate");
            _passive = passive == null ? null : AccessTools.Method(passive, "Total", new[] { typeof(Vessel) });
            if (_passive?.ReturnType != typeof(double)) missing.Add("PassiveShield.Total");
            _resource = cache == null ? null : AccessTools.Method(cache, "GetResource", new[] { typeof(Vessel), typeof(string) });
            _amount = info == null ? null : AccessTools.Property(info, "Amount");
            if (_resource?.ReturnType != info || _amount?.PropertyType != typeof(double)) missing.Add("ResourceCache.GetResource / ResourceInfo.Amount");
            _vesselData = db == null ? null : AccessTools.Method(db, "KerbalismData", new[] { typeof(Vessel) });
            _habitat = vd == null ? null : AccessTools.Property(vd, "EnvHabitatInfo");
            _average = _habitat == null ? null : AccessTools.Method(_habitat.PropertyType, "AverageHabitatRadiation", new[] { typeof(double) });
            if (_vesselData == null || _average?.ReturnType != typeof(double)) missing.Add("EnvHabitatInfo.AverageHabitatRadiation");
            // the cabins themselves (WallShips, Walls read them by name): a state not found would count a folded cabin as a wall
            var hab = AccessTools.TypeByName("KERBALISM.Habitat");
            var state = hab == null ? null : AccessTools.Field(hab, "state");
            if (state == null || !state.FieldType.IsEnum || !Enum.IsDefined(state.FieldType, WallShips.Enabled) || !Enum.IsDefined(state.FieldType, WallShips.EvaKerbal)
                || AccessTools.Field(hab, "volume")?.FieldType != typeof(double) || AccessTools.Field(hab, "surface")?.FieldType != typeof(double))
                missing.Add("Habitat.state / volume / surface");
            return missing.Count == 0 ? null : string.Join(", ", missing.ToArray());
        }

        /// <summary>The UT of a vessel's last step: the share of the step its brigade worked is counted from it.</summary>
        static readonly Dictionary<Guid, double> _last = new Dictionary<Guid, double>();
        static readonly HashSet<string> _said = new HashSet<string>();

        static void Postfix(Vessel v, Vector3d position, double gamma_transparency, bool magnetosphere, double __result, ref double shieldedRadiation)
        {
            if (v == null || v.isEVA) return;
            try
            {
                var ship = WallShips.Of(v);
                if (ship == null || !ship.Any) return;
                double now = Planetarium.GetUniversalTime();
                double from = _last.TryGetValue(v.id, out double last) ? last : double.NaN;
                _last[v.id] = now;
                double worked = WallShips.Worked(ship, from, now);
                if (worked < 1)
                {
                    double with = Take(v, position, gamma_transparency, magnetosphere, __result).With(ship.Share);
                    if (double.IsNaN(with) || double.IsInfinity(with)) throw new InvalidOperationException($"the radiation with the walls is {with}");
                    // a wall never adds (the sum taken apart and put together again may differ in the last digits)
                    shieldedRadiation = WorkShare.Mix(worked, shieldedRadiation, Math.Min(with, shieldedRadiation));
                }
                _failed.Remove(v.id);
            }
            catch (Exception e)
            {
                var inner = KerbalismRadiation.Inner(e);
                bool first = _failed.Add(v.id);
                // the same failure — of one kind at one place — once a scene
                if (_said.Count < 20 && _said.Add(inner.GetType().Name + inner.Message + (inner.StackTrace ?? "").Split('\n')[0]))
                    Debug.LogError($"[Homestead] walls: the radiation of {v.vesselName} counted without its walls (the same failure is logged once a scene): {inner}");
                if (first && v.loaded && v.GetCrewCount() > 0)
                    Messenger.DisplayMessage(KSP.Localization.Localizer.Format("#LOC_Homestead_Wall_FailedSaid", v.vesselName));
            }
        }

        /// <summary>Kerbalism's sum taken apart, rad/s. <paramref name="around"/> — its radiation around the vessel (with the storm and
        /// the emitters, not below the floor).</summary>
        static HabitatRadiation Take(Vessel v, Vector3d position, double gamma, bool magnetosphere, double around)
        {
            double floor = (double)_nominal.GetValue(null);
            double strength = 0, inside = 0;
            if (!magnetosphere && (bool)_stormOn.Invoke(null, new object[] { v }))
            {
                var vd = _vesselData.Invoke(null, new object[] { v });
                strength = (double)_stormStrength.Invoke(null, new[] { v, vd });
                inside = (double)_average.Invoke(_habitat.GetValue(vd, null), new object[] { strength });
            }
            double emitters = (double)_emitters.Invoke(null, new object[] { v }), shield = ActiveShields(v);
            var parts = LiveRadiation.Parts(v, position, out _);
            double belt = Math.Max(0, (parts.Inner + parts.Outer + parts.Emit) * gamma / 3600);
            // at the floor Kerbalism's sum is lost (an active shield took it all): the copy's then
            double copy = parts.Sum * gamma / 3600, outside = around > floor * (1 + 1e-9) ? around - strength - emitters : copy;
            // the two must agree (±2 % seen over the bodies): a formula changed in Kerbalism under the same names would part them
            if (around > floor * 10 && Math.Abs(outside - copy) > Math.Max(0.05 * Math.Abs(outside), 0.002 / 3600) && _said.Add("copy"))
                Debug.LogError($"[Homestead] walls: the copy of Kerbalism's radiation at {v.vesselName} is {copy * 3600:G4} rad/h, Kerbalism's own {outside * 3600:G4} — " +
                               "its formula may have changed: the walls take a wrong share of the belts (logged once a scene)");
            return new HabitatRadiation
            {
                Background = outside - belt, Belt = belt, Storm = inside, Emitters = emitters - shield, Shield = shield,
                Passive = (double)_passive.Invoke(null, new object[] { v }), Floor = floor,
            };
        }

        /// <summary>What the vessel's active shields take away, rad/s, below 0 (Emitter.Total gives one sum with the reactors): the same
        /// emitters by the same condition — running, and the vessel has power if they need it.</summary>
        static double ActiveShields(Vessel v)
        {
            double sum = 0;
            bool? power = null;
            bool Powered(double ec) => ec <= double.Epsilon || (power ?? (power = (double)_amount.GetValue(
                _resource.Invoke(null, new object[] { v, "ElectricCharge" }), null) > double.Epsilon)).Value;
            if (v.loaded)
            {
                foreach (var p in v.parts)
                    foreach (var m in p.Modules)
                        if (m != null && m.isEnabled && _emitter.IsInstanceOfType(m))
                        {
                            double r = (double)_emitterRadiation.GetValue(m);
                            if (r < 0 && (bool)_emitterRunning.GetValue(m) && Powered((double)_emitterEc.GetValue(m))) sum += r;
                        }
            }
            else
                foreach (var p in v.protoVessel.protoPartSnapshots)
                    foreach (var m in p.modules)
                    {
                        if (m?.moduleName != "Emitter" || m.moduleValues == null) continue;
                        double r = Number(m.moduleValues, "radiation");
                        if (r < 0 && bool.TryParse(m.moduleValues.GetValue("running"), out bool runs) && runs && Powered(Number(m.moduleValues, "ec_rate")))
                            sum += r;
                    }
            return sum;
        }

        static double Number(ConfigNode n, string key) =>
            double.TryParse(n.GetValue(key), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x) ? x : 0;

        // ------------------------------------------------------------ tests (MCP)

        /// <summary>
        /// Test (MCP): the walls of a vessel ("" — the active one) and its radiation now, rad/h: Kerbalism's around it and in its cabins,
        /// the parts taken apart, the cabins' without the walls and with them, the brigade's work.
        /// </summary>
        public static string McpShip(string vesselName)
        {
            var v = string.IsNullOrEmpty(vesselName) ? FlightGlobals.ActiveVessel : FlightGlobals.Vessels.FirstOrDefault(x => x.vesselName == vesselName);
            if (v == null) return "no vessel";
            var ship = WallShips.Of(v);
            if (ship == null) return "no walls' numbers, or no parts";
            string text = $"«{v.vesselName}» loaded={v.loaded} patched={Patched}: belts ×{ship.Share.Belt:0.######} storms ×{ship.Share.Storm:0.######} " +
                          $"covered {ship.Share.Covered:0.####}; ordinary brigades aboard {ship.Brigades.Count}, work now {WallShips.WorksNow(ship)} | " +
                          WallShips.Text(v) + "\n" + KerbalismRadiation.VesselNumbers(v);
            if (!Patched) return text;
            double gamma = KerbalismRadiation.Gamma(v.mainBody, v.altitude);
            bool magnetosphere = (bool)AccessTools.Property(_vesselData.ReturnType, "EnvMagnetosphere").GetValue(_vesselData.Invoke(null, new object[] { v }), null);
            var r = Take(v, v.GetWorldPos3D(), gamma, magnetosphere, KerbalismRadiation.VesselRadiation(v) / 3600);
            return text + $"\nparts: background {r.Background * 3600:G6}, belts {r.Belt * 3600:G6}, storm in the cabins {r.Storm * 3600:G6}, " +
                   $"emitters {r.Emitters * 3600:G6}, active shields {r.Shield * 3600:G6}, sandbags {r.Passive * 3600:G6}; " +
                   $"cabins without walls {r.With(WallShare.None) * 3600:G6}, with them {r.With(ship.Share) * 3600:G6}";
        }
    }
}
