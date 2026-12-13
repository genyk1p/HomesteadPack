using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Homestead.Radiation.Core;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// Kerbalism's radiation data for the copy (этап 8.1, И2): Features.Radiation / SpaceWeather, Radiation.Info(body) — the live
    /// RadiationBody and RadiationModel objects, Settings.ExternRadiation, the save's PreferencesRadiation, Sim.AU,
    /// Sim.GammaTransparency, Lib.IsSun; and, for the checks, a vessel's own numbers (VesselData). Reached by reflection: without
    /// Kerbalism, with its radiation off, or changed — <see cref="Available"/> is false with the reason (logged once) and the places
    /// get no level (rad_ok = False, counted when it is there).
    /// </summary>
    public static class KerbalismRadiation
    {
        static bool _tried;
        static string _missing;
        static FieldInfo _featRadiation, _featWeather, _extern;
        static PropertyInfo _prefInstance, _au;
        static FieldInfo _stormFrequency, _stormHours, _stormRadiation;
        static MethodInfo _info, _isSun, _gamma, _vesselData, _activity;
        static Type _rbType, _modelType;
        static FieldInfo _rbModel, _rbPole;
        /// <summary>RadiationBody's numbers and RadiationModel's shapes the copy reads (found and type-checked once in <see cref="Find"/>).</summary>
        static readonly Dictionary<string, FieldInfo> _rbFields = new Dictionary<string, FieldInfo>(), _modelFields = new Dictionary<string, FieldInfo>();

        static readonly string[] RbNumbers = { "radiation_inner", "radiation_inner_gradient", "radiation_outer", "radiation_outer_gradient",
            "radiation_pause", "radiation_surface", "solar_cycle", "solar_cycle_offset", "geomagnetic_pole_lat", "geomagnetic_pole_lon",
            "geomagnetic_offset" };
        static readonly string[] ModelBools = { "has_inner", "has_outer", "has_pause" };
        static readonly string[] ModelNumbers = { "inner_dist", "inner_radius", "inner_deform_xy", "inner_compression", "inner_extension",
            "inner_border_dist", "inner_border_radius", "inner_border_deform_xy", "inner_deform", "outer_dist", "outer_radius",
            "outer_deform_xy", "outer_compression", "outer_extension", "outer_border_dist", "outer_border_radius", "outer_border_deform_xy",
            "outer_deform", "pause_radius", "pause_compression", "pause_extension", "pause_height_scale", "pause_deform" };

        static bool IsNumber(Type t) => t == typeof(double) || t == typeof(float) || t == typeof(int);

        /// <summary>The real error of a reflected call (not «Exception has been thrown by the target of an invocation»).</summary>
        public static Exception Inner(Exception e) => (e as TargetInvocationException)?.InnerException ?? e;

        /// <summary>What of Kerbalism's radiation is not as the copy needs it; null — all found (the walls' patch asks it once at the start: a
        /// step of Kerbalism would be too late to learn it).</summary>
        internal static string Missing() => Find();

        static string Find()
        {
            if (_tried)
                return _missing;
            _tried = true;
            try
            {
                var features = AccessTools.TypeByName("KERBALISM.Features");
                var settings = AccessTools.TypeByName("KERBALISM.Settings");
                var radiation = AccessTools.TypeByName("KERBALISM.Radiation");
                var prefs = AccessTools.TypeByName("KERBALISM.PreferencesRadiation");
                var sim = AccessTools.TypeByName("KERBALISM.Sim");
                var lib = AccessTools.TypeByName("KERBALISM.Lib");
                var db = AccessTools.TypeByName("KERBALISM.DB");
                _rbType = AccessTools.TypeByName("KERBALISM.RadiationBody");
                _modelType = AccessTools.TypeByName("KERBALISM.RadiationModel");
                if (features == null || radiation == null)
                    return _missing = "no Kerbalism";
                _featRadiation = AccessTools.Field(features, "Radiation");
                _featWeather = AccessTools.Field(features, "SpaceWeather");
                _extern = settings == null ? null : AccessTools.Field(settings, "ExternRadiation");
                _prefInstance = prefs == null ? null : AccessTools.Property(prefs, "Instance");
                _stormFrequency = prefs == null ? null : AccessTools.Field(prefs, "stormFrequency");
                _stormHours = prefs == null ? null : AccessTools.Field(prefs, "stormDurationHours");
                _stormRadiation = prefs == null ? null : AccessTools.Field(prefs, "stormRadiation");
                _au = sim == null ? null : AccessTools.Property(sim, "AU");
                _gamma = sim == null ? null : AccessTools.Method(sim, "GammaTransparency", new[] { typeof(CelestialBody), typeof(double) });
                _info = AccessTools.Method(radiation, "Info", new[] { typeof(CelestialBody) });
                _isSun = lib == null ? null : AccessTools.Method(lib, "IsSun", new[] { typeof(CelestialBody) });
                _vesselData = db == null ? null : AccessTools.Method(db, "KerbalismData", new[] { typeof(Vessel) });
                var missing = new List<string>();
                if (_featRadiation?.FieldType != typeof(bool)) missing.Add("Features.Radiation");
                if (_featWeather?.FieldType != typeof(bool)) missing.Add("Features.SpaceWeather");
                if (_extern == null) missing.Add("Settings.ExternRadiation");
                if (_prefInstance == null || _stormFrequency == null || _stormHours == null || _stormRadiation == null) missing.Add("PreferencesRadiation");
                if (_au?.PropertyType != typeof(double)) missing.Add("Sim.AU");
                if (_gamma?.ReturnType != typeof(double)) missing.Add("Sim.GammaTransparency");
                if (_info == null || _rbType == null || _modelType == null) missing.Add("Radiation.Info / RadiationBody / RadiationModel");
                if (_isSun?.ReturnType != typeof(bool)) missing.Add("Lib.IsSun");
                if (_rbType != null && _modelType != null)
                {
                    _rbModel = AccessTools.Field(_rbType, "model");
                    _rbPole = AccessTools.Field(_rbType, "geomagnetic_pole");
                    _activity = AccessTools.Method(_rbType, "SolarActivity", new[] { typeof(bool) });
                    if (_rbModel?.FieldType != _modelType) missing.Add("RadiationBody.model");
                    if (_rbPole?.FieldType != typeof(Vector3)) missing.Add("RadiationBody.geomagnetic_pole");
                    if (_activity?.ReturnType != typeof(double)) missing.Add("RadiationBody.SolarActivity(bool)");
                    foreach (var name in RbNumbers)
                    {
                        var f = AccessTools.Field(_rbType, name);
                        if (f == null || !IsNumber(f.FieldType)) missing.Add("RadiationBody." + name);
                        else _rbFields[name] = f;
                    }
                    foreach (var name in ModelBools)
                    {
                        var f = AccessTools.Field(_modelType, name);
                        if (f?.FieldType != typeof(bool)) missing.Add("RadiationModel." + name);
                        else _modelFields[name] = f;
                    }
                    foreach (var name in ModelNumbers)
                    {
                        var f = AccessTools.Field(_modelType, name);
                        if (f == null || !IsNumber(f.FieldType)) missing.Add("RadiationModel." + name);
                        else _modelFields[name] = f;
                    }
                }
                if (missing.Count > 0)
                    return _missing = "Kerbalism's radiation not as expected: " + string.Join(", ", missing.ToArray());
            }
            catch (Exception e)
            {
                return _missing = "Kerbalism's radiation not reachable: " + Inner(e);
            }
            return _missing = null;
        }

        static readonly HashSet<string> _said = new HashSet<string>();

        static void SayOnce(string why)
        {
            if (!_said.Add(why))
                return;
            string text = "[Homestead] radiation: " + why + " — places get no level (rad_ok = False; counted when it is there)";
            // no Kerbalism, or its radiation off or not set up yet — the player's choice or a moment; changed or unreadable — an error
            if (why == "no Kerbalism" || why.Contains("is off") || why.Contains("not set up yet"))
                Debug.Log(text);
            else
                Debug.LogError(text);
        }

        /// <summary>A count failed: logged in full once a reason (a changed Kerbalism would fail every place, every scene).</summary>
        public static void CountFailed(string what, Exception e)
        {
            var inner = Inner(e);
            string key = inner.GetType().Name + ": " + inner.Message;
            if (_said.Add("failed " + key))
                Debug.LogError($"[Homestead] radiation: {what} not counted (the same failure is logged once): {inner}");
        }

        /// <summary>The copy can run: Kerbalism is there with its radiation on. <paramref name="why"/> — why not.</summary>
        public static bool Available(out string why)
        {
            why = Find();
            if (why == null)
            {
                try
                {
                    if (!(bool)_featRadiation.GetValue(null))
                        why = "Kerbalism's radiation is off (Features.Radiation)";
                    else if (_info.Invoke(null, new object[] { FlightGlobals.GetHomeBody() }) == null)
                        why = "Kerbalism's radiation is not set up yet (Radiation.Info)";
                }
                catch (Exception e)
                {
                    why = "Kerbalism's radiation not readable: " + Inner(e);
                }
            }
            if (why != null)
                SayOnce(why);
            return why == null;
        }

        /// <summary>Kerbalism's settings of this game (Available first).</summary>
        public static RadSettings Settings()
        {
            var prefs = _prefInstance.GetValue(null, null);
            if (prefs == null)
                throw new InvalidOperationException("PreferencesRadiation.Instance is null");
            return new RadSettings
            {
                ExternPerHour = Convert.ToDouble(_extern.GetValue(null)),
                SpaceWeather = (bool)_featWeather.GetValue(null),
                StormFrequency = Convert.ToDouble(_stormFrequency.GetValue(prefs)),
                StormDurationHours = Convert.ToDouble(_stormHours.GetValue(prefs)),
                StormRadiationPerHour = Convert.ToDouble(_stormRadiation.GetValue(prefs)),
                Au = (double)_au.GetValue(null, null),
            };
        }

        /// <summary>The atmosphere's transparency at an altitude above a body (Sim.GammaTransparency; 1 above the air).</summary>
        public static double Gamma(CelestialBody body, double altitude) => (double)_gamma.Invoke(null, new object[] { body, altitude });

        public static bool IsSun(CelestialBody body) => (bool)_isSun.Invoke(null, new object[] { body });

        /// <summary>
        /// The body and its chain to its star as the copy wants them: radius, orbit and lock from KSP, RadiationBody from Kerbalism
        /// (rad/s × 3600). <paramref name="cache"/> keeps one object per body for one count.
        /// </summary>
        public static RadBody Body(CelestialBody body, Dictionary<CelestialBody, RadBody> cache)
        {
            if (cache.TryGetValue(body, out var known))
                return known;
            bool star = IsSun(body);
            var rb = new RadBody
            {
                Name = body.bodyName,
                Radius = body.Radius,
                IsStar = star,
                Locked = body.tidallyLocked,
            };
            cache[body] = rb;
            if (!star && body.orbit != null)
            {
                rb.Sma = body.orbit.semiMajorAxis;
                rb.Ecc = body.orbit.eccentricity;
                rb.IncDeg = body.orbit.inclination;
            }
            var info = _info.Invoke(null, new object[] { body });
            if (info != null)
            {
                rb.Inner = Rb(info, "radiation_inner") * 3600;
                rb.InnerGradient = Rb(info, "radiation_inner_gradient");
                rb.Outer = Rb(info, "radiation_outer") * 3600;
                rb.OuterGradient = Rb(info, "radiation_outer_gradient");
                rb.Pause = Rb(info, "radiation_pause") * 3600;
                rb.Surface = Rb(info, "radiation_surface") * 3600;
                rb.SolarCycle = Rb(info, "solar_cycle");
                rb.SolarCycleOffset = Rb(info, "solar_cycle_offset");
                rb.PoleLat = Rb(info, "geomagnetic_pole_lat");
                rb.PoleLon = Rb(info, "geomagnetic_pole_lon");
                rb.GeomagneticOffset = Rb(info, "geomagnetic_offset");
                var model = _rbModel.GetValue(info);
                rb.Model = model == null ? null : Model(model);
            }
            if (!star && body.referenceBody != null && body.referenceBody != body)
                rb.Parent = Body(body.referenceBody, cache);
            else if (!star)
                rb.IsStar = true;   // a root that Kerbalism does not call a sun: the chain ends here all the same
            return rb;
        }

        static double Rb(object o, string field) => Convert.ToDouble(_rbFields[field].GetValue(o));
        static double Double(object o, string field) => Convert.ToDouble(_modelFields[field].GetValue(o));
        static bool Bool(object o, string field) => (bool)_modelFields[field].GetValue(o);

        static RadModel Model(object m) => new RadModel
        {
            HasInner = Bool(m, "has_inner"),
            InnerDist = Double(m, "inner_dist"), InnerRadius = Double(m, "inner_radius"), InnerDeformXY = Double(m, "inner_deform_xy"),
            InnerCompression = Double(m, "inner_compression"), InnerExtension = Double(m, "inner_extension"),
            InnerBorderDist = Double(m, "inner_border_dist"), InnerBorderRadius = Double(m, "inner_border_radius"),
            InnerBorderDeformXY = Double(m, "inner_border_deform_xy"), InnerDeform = Double(m, "inner_deform"),
            HasOuter = Bool(m, "has_outer"),
            OuterDist = Double(m, "outer_dist"), OuterRadius = Double(m, "outer_radius"), OuterDeformXY = Double(m, "outer_deform_xy"),
            OuterCompression = Double(m, "outer_compression"), OuterExtension = Double(m, "outer_extension"),
            OuterBorderDist = Double(m, "outer_border_dist"), OuterBorderRadius = Double(m, "outer_border_radius"),
            OuterBorderDeformXY = Double(m, "outer_border_deform_xy"), OuterDeform = Double(m, "outer_deform"),
            HasPause = Bool(m, "has_pause"),
            PauseRadius = Double(m, "pause_radius"), PauseCompression = Double(m, "pause_compression"),
            PauseExtension = Double(m, "pause_extension"), PauseHeightScale = Double(m, "pause_height_scale"), PauseDeform = Double(m, "pause_deform"),
        };

        /// <summary>The geomagnetic pole of a body in the world now: the body's turn × RadiationBody.geomagnetic_pole (Gsm_space).</summary>
        public static V3 MagneticPole(CelestialBody body)
        {
            var info = _info.Invoke(null, new object[] { body });
            var pole = info == null ? Vector3.up : (Vector3)_rbPole.GetValue(info);
            Vector3 w = body.scaledBody != null ? body.scaledBody.transform.rotation * pole : pole;
            return new V3(w.x, w.y, w.z);
        }

        /// <summary>A body's own SolarActivity now, unclamped (0 without a cycle).</summary>
        public static double Activity(CelestialBody body)
        {
            var info = _info.Invoke(null, new object[] { body });
            return info == null ? 0 : (double)_activity.Invoke(info, new object[] { false });
        }

        /// <summary>What Kerbalism itself has for a vessel now (rad/h): its radiation and flags — for the checks (MCP).</summary>
        public static string VesselNumbers(Vessel v)
        {
            if (_vesselData == null)
                return "no VesselData";
            var vd = _vesselData.Invoke(null, new object[] { v });
            string P(string name)
            {
                var p = AccessTools.Property(vd.GetType(), name);
                object x = p?.GetValue(vd, null);
                return x is double d ? (name.Contains("Radiation") ? (d * 3600).ToString("G6") : d.ToString("G6")) : x?.ToString() ?? "?";
            }
            return $"EnvRadiation {P("EnvRadiation")} rad/h, habitat {P("EnvHabitatRadiation")}, storm {P("EnvStorm")} {P("EnvStormRadiation")}, " +
                   $"magnetosphere {P("EnvMagnetosphere")}, inner belt {P("EnvInnerBelt")}, outer belt {P("EnvOuterBelt")}, " +
                   $"interstellar {P("EnvInterstellar")}, gamma {P("EnvGammaTransparency")}";
        }

        /// <summary>Kerbalism's EnvRadiation of a vessel, rad/h (NaN — not readable).</summary>
        public static double VesselRadiation(Vessel v)
        {
            if (_vesselData == null)
                return double.NaN;
            var vd = _vesselData.Invoke(null, new object[] { v });
            var p = AccessTools.Property(vd.GetType(), "EnvRadiation");
            return p?.GetValue(vd, null) is double d ? d * 3600 : double.NaN;
        }
    }
}
