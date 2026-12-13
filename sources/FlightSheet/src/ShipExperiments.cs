using System;
using System.Collections.Generic;
using KERBALISM;
using KSP.Localization;

namespace FlightSheet
{
    /// <summary>
    /// Where an experiment can collect, as far as its Kerbalism "requires" go: the limits that depend on the place
    /// (orbit, altitude, belts, light). Limits that depend only on the vessel (crew, parts, buildings) are checked once
    /// in <see cref="ShipExperiments"/>, the experiment is not listed if they fail.
    /// </summary>
    internal sealed class Conditions
    {
        public double IncMin = 0.0, IncMax = 180.0;
        public double EccMin = 0.0, EccMax = double.PositiveInfinity;
        public double AltMin = double.NegativeInfinity, AltMax = double.PositiveInfinity;
        /// <summary>Altitude as a fraction of the atmosphere depth (AtmosphereAltMin/Max).</summary>
        public double AtmAltMin = double.NegativeInfinity, AtmAltMax = double.PositiveInfinity;
        public bool NeedInner, NeedOuter, NeedAnyBelt, NeedMagnetosphere;
        /// <summary>Kerbalism multiplies the data rate by the shadow (or sunlight) fraction.</summary>
        public bool NeedShadow, NeedSunlight;
        /// <summary>Conditions the planner does not model (temperature, radiation level, speed...): shown as notes.</summary>
        public readonly List<string> Notes = new List<string>();

        public bool HasIncLimit => IncMin > 0.0 || IncMax < 180.0;
    }

    /// <summary>One kind of experiment on board (several identical modules are merged: their data rates add up).</summary>
    internal sealed class ShipExperiment
    {
        public ExperimentInfo Info;
        public string Title;
        /// <summary>MB/s of all modules together; +inf for stock instant experiments.</summary>
        public double Rate;
        public bool Instant;
        /// <summary>Done by a kerbal on EVA (from the kerbalEVA part), not by a part of the vessel.</summary>
        public bool Eva;
        public bool IsSample => Info.IsSample;
        /// <summary>MB of sample that can still be taken (sample experiments with a limited sample mass), else +inf.</summary>
        public double SampleDataLeft = double.PositiveInfinity;
        public Conditions Where = new Conditions();
        /// <summary>Things to do before it runs: prepare by crew, reset after a situation change, open the fairing.</summary>
        public readonly List<string> Notes = new List<string>();

        /// <summary>Science still to collect on the body, all situations, and the body's maximum (for the list).</summary>
        public double BodyRemaining, BodyMax;
    }

    internal sealed class UnavailableExperiment
    {
        public string Title;
        public string Reason;
    }

    /// <summary>What a module of one part says about itself: read from the live module of a loaded vessel, or from the saved
    /// module of an unloaded one (Kerbalism's persistent fields, the same names).</summary>
    internal struct ModuleState
    {
        public bool Enabled, Broken, FirstStart, DidPrepare, Shrouded, Inoperable;
        public double RemainingSampleMass;

        public static ModuleState Live(PartModule module, bool eva)
        {
            var s = new ModuleState { Enabled = eva || module.isEnabled && module.enabled };
            if (module is Experiment e)
            {
                s.Broken = !eva && e.Broken;
                s.FirstStart = e.firstStart;
                s.DidPrepare = e.didPrepare;
                s.Shrouded = !eva && e.shrouded;
                s.RemainingSampleMass = e.remainingSampleMass;
            }
            else if (module is ModuleScienceExperiment stock)
                s.Inoperable = !eva && stock.Inoperable;
            return s;
        }

        /// <summary>As Kerbalism reads a saved module (Background, ProtoExperimentDevice): «isEnabled» false or missing — off.</summary>
        public static ModuleState Saved(ProtoPartModuleSnapshot m) => new ModuleState
        {
            Enabled = Lib.Proto.GetBool(m, "isEnabled"),
            Broken = Experiment.IsBroken(Lib.Proto.GetEnum(m, "expState", Experiment.RunningState.Stopped)),
            FirstStart = Lib.Proto.GetBool(m, "firstStart", true),
            DidPrepare = Lib.Proto.GetBool(m, "didPrepare"),
            Shrouded = Lib.Proto.GetBool(m, "shrouded"),
            RemainingSampleMass = Lib.Proto.GetDouble(m, "remainingSampleMass"),
            Inoperable = Lib.Proto.GetBool(m, "Inoperable"),
        };
    }

    /// <summary>Kerbalism experiments a vessel can run, with what keeps the others from running. A loaded vessel — its
    /// parts; an unloaded one (Kerbalism's panel in the space centre, another vessel in flight) — its saved parts, each saved
    /// module matched to the part's prefab module the way Kerbalism's background does (Lib.ModulePrefab: by name, in order).</summary>
    internal static class ShipExperiments
    {
        public static void Collect(Vessel vessel, CelestialBody body, List<ShipExperiment> usable, List<UnavailableExperiment> unusable)
        {
            usable.Clear();
            unusable.Clear();
            var byId = new Dictionary<string, ShipExperiment>();
            var rejected = new Dictionary<string, UnavailableExperiment>();
            VesselData vd = vessel.KerbalismData();

            if (vessel.loaded)
            {
                foreach (Part part in vessel.parts)
                    foreach (PartModule module in part.Modules)
                        AddModule(module, ModuleState.Live(module, false), vessel, vd, body, false, byId, rejected);
            }
            else if (vessel.protoVessel != null)
            {
                var prefabs = new Dictionary<string, Lib.Module_prefab_data>();
                foreach (ProtoPartSnapshot pp in vessel.protoVessel.protoPartSnapshots)
                {
                    Part prefab = pp.partInfo?.partPrefab ?? PartLoader.getPartInfoByName(pp.partName)?.partPrefab;
                    if (prefab == null)
                        continue;
                    prefabs.Clear();
                    foreach (ProtoPartModuleSnapshot m in pp.modules)
                    {
                        PartModule module = Lib.ModulePrefab(prefab.Modules, m.moduleName, prefabs);
                        if (module is Experiment || module is ModuleScienceExperiment)
                            AddModule(module, ModuleState.Saved(m), vessel, vd, body, false, byId, rejected);
                    }
                }
            }

            // Experiments of a kerbal on EVA: any crewed vessel can send one out. The EVA kerbal itself already
            // carries them as parts of its own vessel.
            if (!vessel.isEVA && vessel.GetCrewCount() > 0)
            {
                Part eva = PartLoader.getPartInfoByName("kerbalEVA")?.partPrefab;
                if (eva != null)
                    foreach (PartModule module in eva.Modules)
                        AddModule(module, ModuleState.Live(module, true), vessel, vd, body, true, byId, rejected);
            }

            int bodyIndex = body.flightGlobalsIndex;
            foreach (ShipExperiment exp in byId.Values)
            {
                BodyTotals(exp.Info, bodyIndex, out exp.BodyRemaining, out exp.BodyMax);
                usable.Add(exp);
            }
            foreach (KeyValuePair<string, UnavailableExperiment> pair in rejected)
                if (!byId.ContainsKey(pair.Key))
                    unusable.Add(pair.Value);
            usable.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCulture));
            unusable.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCulture));
        }

        /// <param name="module">The live module, or for a saved one the prefab's (its config: id, rate, crew, requires).</param>
        /// <param name="state">The module's own state (<see cref="ModuleState"/>).</param>
        private static void AddModule(PartModule module, ModuleState state, Vessel vessel, VesselData vd, CelestialBody body, bool eva,
            Dictionary<string, ShipExperiment> byId, Dictionary<string, UnavailableExperiment> rejected)
        {
            ExperimentInfo info;
            double rate, sampleData = double.PositiveInfinity;
            bool instant;
            string reason = null;
            var notes = new List<string>();
            ExperimentRequirements requirements = null;

            if (module is Experiment e)
            {
                if (!state.Enabled)
                    return;   // a configurable part with this experiment not selected
                info = e.ExpInfo ?? ScienceDB.GetExperimentInfo(e.experiment_id);
                if (info == null)
                    return;
                rate = e.data_rate;
                instant = false;
                requirements = e.Requirements ?? new ExperimentRequirements(e.requires);
                if (state.Broken)
                    reason = Localizer.Format("#FlightSheet_Why_Broken");
                if (reason == null && !string.IsNullOrEmpty(e.crew_operate))
                {
                    var spec = new CrewSpecs(e.crew_operate);
                    if (!spec.enabled && vessel.GetCrewCount() > 0)
                        reason = Localizer.Format("#FlightSheet_Why_NoCrewAllowed");
                    else if (spec.enabled && !spec.Check(vessel))
                        reason = CrewWarning(spec);
                }
                if (reason == null && info.SampleMass > 0.0 && !e.sample_collecting)
                {
                    double mass = eva || state.FirstStart ? info.SampleMass * e.sample_amount : state.RemainingSampleMass;
                    if (mass <= 0.0)
                        reason = Localizer.Format("#FlightSheet_Why_NoSamples");
                    else if (info.MassPerMB > 0.0)
                        sampleData = mass / info.MassPerMB;
                }
                if (!string.IsNullOrEmpty(e.crew_prepare) && (eva || !state.DidPrepare))
                    notes.Add(Localizer.Format("#FlightSheet_Note_Prepare", CrewSpecs.LocalizeTraitList(new CrewSpecs(e.crew_prepare).trait)));
                if (!string.IsNullOrEmpty(e.crew_reset))
                    notes.Add(Localizer.Format("#FlightSheet_Note_Reset"));
                if (!e.allow_shrouded && state.Shrouded)
                    notes.Add(Localizer.Format("#FlightSheet_Note_Shrouded"));
            }
            else if (module is ModuleScienceExperiment stock)
            {
                if (!state.Enabled)
                    return;
                info = ScienceDB.GetExperimentInfo(stock.experimentID);
                if (info == null)
                    return;
                rate = double.PositiveInfinity;
                instant = true;
                if (state.Inoperable)
                    reason = Localizer.Format("#FlightSheet_Why_Inoperable");
            }
            else
                return;

            if (!info.HasDBSubjects || info.IsROC)
                return;   // no per-situation subjects (asteroid/comet samples, surface features)
            string title = eva ? Localizer.Format("#FlightSheet_EvaTitle", info.Title) : info.Title;

            if (reason == null && !info.IgnoreBodyRestrictions && !info.ExpBodyConditions.IsBodyAllowed(body))
                reason = Localizer.Format("#FlightSheet_Why_Body");
            var where = new Conditions();
            if (reason == null && requirements != null)
                reason = ReadRequirements(requirements, vessel, vd, where);

            if (reason != null)
            {
                if (!rejected.ContainsKey(info.ExperimentId))
                    rejected[info.ExperimentId] = new UnavailableExperiment { Title = title, Reason = reason };
                return;
            }

            if (byId.TryGetValue(info.ExperimentId, out ShipExperiment existing))
            {
                // Same experiment once more: both collect the same subject at the same time.
                existing.Rate += rate;
                if (!double.IsPositiveInfinity(existing.SampleDataLeft))
                    existing.SampleDataLeft = double.IsPositiveInfinity(sampleData) ? sampleData : existing.SampleDataLeft + sampleData;
                // A part beats a kerbal on EVA: no EVA needed.
                if (existing.Eva && !eva)
                {
                    existing.Eva = false;
                    existing.Title = title;
                }
                foreach (string note in notes)
                    if (!existing.Notes.Contains(note))
                        existing.Notes.Add(note);
                return;
            }
            var exp = new ShipExperiment
            {
                Info = info,
                Title = title,
                Rate = rate,
                Instant = instant,
                Eva = eva,
                SampleDataLeft = sampleData,
                Where = where,
            };
            exp.Notes.AddRange(notes);
            byId[info.ExperimentId] = exp;
        }

        private static string CrewWarning(CrewSpecs spec)
        {
            if (string.IsNullOrEmpty(spec.trait))
                return Localizer.Format("#FlightSheet_Why_NeedCrew");
            if (spec.level == 0)
                return Localizer.Format("#FlightSheet_Why_NeedTrait", CrewSpecs.LocalizeTraitList(spec.trait));
            return Localizer.Format("#FlightSheet_Why_NeedTraitLevel", CrewSpecs.LocalizeTraitList(spec.trait), spec.level.ToString());
        }

        /// <summary>
        /// Splits Kerbalism's "requires": vessel limits are tested now (the reason is returned if one fails), place
        /// limits go into <paramref name="where"/> for the planner, the rest become notes.
        /// </summary>
        private static string ReadRequirements(ExperimentRequirements requirements, Vessel vessel, VesselData vd, Conditions where)
        {
            foreach (ExperimentRequirements.RequireDef def in requirements.Requires)
            {
                object value = def.value;
                switch (def.require)
                {
                    case ExperimentRequirements.Require.OrbitMinInclination: where.IncMin = Math.Max(where.IncMin, (double)value); break;
                    case ExperimentRequirements.Require.OrbitMaxInclination: where.IncMax = Math.Min(where.IncMax, (double)value); break;
                    case ExperimentRequirements.Require.OrbitMinEccentricity: where.EccMin = Math.Max(where.EccMin, (double)value); break;
                    case ExperimentRequirements.Require.OrbitMaxEccentricity: where.EccMax = Math.Min(where.EccMax, (double)value); break;
                    case ExperimentRequirements.Require.AltitudeMin:
                    case ExperimentRequirements.Require.AltAboveGroundMin: where.AltMin = Math.Max(where.AltMin, (double)value); break;
                    case ExperimentRequirements.Require.AltitudeMax:
                    case ExperimentRequirements.Require.AltAboveGroundMax: where.AltMax = Math.Min(where.AltMax, (double)value); break;
                    case ExperimentRequirements.Require.AtmosphereAltMin: where.AtmAltMin = Math.Max(where.AtmAltMin, (double)value); break;
                    case ExperimentRequirements.Require.AtmosphereAltMax: where.AtmAltMax = Math.Min(where.AtmAltMax, (double)value); break;
                    case ExperimentRequirements.Require.InnerBelt: where.NeedInner = true; break;
                    case ExperimentRequirements.Require.OuterBelt: where.NeedOuter = true; break;
                    case ExperimentRequirements.Require.MagneticBelt: where.NeedAnyBelt = true; break;
                    case ExperimentRequirements.Require.Magnetosphere: where.NeedMagnetosphere = true; break;
                    case ExperimentRequirements.Require.Shadow: where.NeedShadow = true; break;
                    case ExperimentRequirements.Require.Sunlight: where.NeedSunlight = true; break;

                    case ExperimentRequirements.Require.CrewMin:
                        if (vd.CrewCount < (int)value) return Localizer.Format("#FlightSheet_Why_CrewMin", value.ToString());
                        break;
                    case ExperimentRequirements.Require.CrewMax:
                        if (vd.CrewCount > (int)value) return Localizer.Format("#FlightSheet_Why_CrewMax", value.ToString());
                        break;
                    case ExperimentRequirements.Require.CrewCapacityMin:
                        if (vd.CrewCapacity < (int)value) return Localizer.Format("#FlightSheet_Why_CapacityMin", value.ToString());
                        break;
                    case ExperimentRequirements.Require.CrewCapacityMax:
                        if (vd.CrewCapacity > (int)value) return Localizer.Format("#FlightSheet_Why_CapacityMax", value.ToString());
                        break;
                    case ExperimentRequirements.Require.VolumePerCrewMin:
                        if (vd.VolumePerCrew < (double)value) return Localizer.Format("#FlightSheet_Why_VolumeMin", ((double)value).ToString("0.#"));
                        break;
                    case ExperimentRequirements.Require.VolumePerCrewMax:
                        if (vd.VolumePerCrew > (double)value) return Localizer.Format("#FlightSheet_Why_VolumeMax", ((double)value).ToString("0.#"));
                        break;
                    case ExperimentRequirements.Require.AstronautComplexLevelMin:
                    case ExperimentRequirements.Require.AstronautComplexLevelMax:
                    case ExperimentRequirements.Require.TrackingStationLevelMin:
                    case ExperimentRequirements.Require.TrackingStationLevelMax:
                    case ExperimentRequirements.Require.MissionControlLevelMin:
                    case ExperimentRequirements.Require.MissionControlLevelMax:
                    case ExperimentRequirements.Require.AdministrationLevelMin:
                    case ExperimentRequirements.Require.AdministrationLevelMax:
                    {
                        string why = FacilityCheck(def.require, (int)value);
                        if (why != null) return why;
                        break;
                    }
                    case ExperimentRequirements.Require.Part:
                        if (!HasPart(vessel, (string)value)) return Localizer.Format("#FlightSheet_Why_Part", PartTitle((string)value));
                        break;
                    case ExperimentRequirements.Require.Module:
                        if (!HasModule(vessel, (string)value)) return Localizer.Format("#FlightSheet_Why_Module", (string)value);
                        break;
                    case ExperimentRequirements.Require.Greenhouse:
                        if (!HasModule(vessel, "Greenhouse")) return Localizer.Format("#FlightSheet_Why_Greenhouse");
                        break;

                    case ExperimentRequirements.Require.MaxAsteroidDistance:
                        return Localizer.Format("#FlightSheet_Why_Asteroid");
                    case ExperimentRequirements.Require.InterStellar:
                    case ExperimentRequirements.Require.HomeStarDistanceMin:
                    case ExperimentRequirements.Require.HomeStarDistanceMax:
                        return Localizer.Format("#FlightSheet_Why_SunOnly");

                    default:
                        where.Notes.Add(Localizer.Format("#FlightSheet_Note_Condition", def.require.ToString(), value?.ToString() ?? string.Empty));
                        break;
                }
            }
            // An eccentric orbit requirement stays: proposed orbits are circular, but the vessel's own orbit may fit it.
            if (where.IncMin > where.IncMax)
                return Localizer.Format("#FlightSheet_Why_Inclination");
            return null;
        }

        private static string FacilityCheck(ExperimentRequirements.Require require, int needed)
        {
            SpaceCenterFacility facility;
            bool min;
            switch (require)
            {
                case ExperimentRequirements.Require.AstronautComplexLevelMin: facility = SpaceCenterFacility.AstronautComplex; min = true; break;
                case ExperimentRequirements.Require.AstronautComplexLevelMax: facility = SpaceCenterFacility.AstronautComplex; min = false; break;
                case ExperimentRequirements.Require.TrackingStationLevelMin: facility = SpaceCenterFacility.TrackingStation; min = true; break;
                case ExperimentRequirements.Require.TrackingStationLevelMax: facility = SpaceCenterFacility.TrackingStation; min = false; break;
                case ExperimentRequirements.Require.MissionControlLevelMin: facility = SpaceCenterFacility.MissionControl; min = true; break;
                case ExperimentRequirements.Require.MissionControlLevelMax: facility = SpaceCenterFacility.MissionControl; min = false; break;
                case ExperimentRequirements.Require.AdministrationLevelMin: facility = SpaceCenterFacility.Administration; min = true; break;
                default: facility = SpaceCenterFacility.Administration; min = false; break;
            }
            int level = FacilityLevel(facility);
            if (min ? level >= needed : level <= needed)
                return null;
            return Localizer.Format(min ? "#FlightSheet_Why_FacilityMin" : "#FlightSheet_Why_FacilityMax",
                ScenarioUpgradeableFacilities.GetFacilityName(facility), needed.ToString());
        }

        /// <summary>Building level counted from 1, as Kerbalism counts it (ExperimentRequirements.GetFacilityLevel).</summary>
        private static int FacilityLevel(SpaceCenterFacility facility)
        {
            if (ScenarioUpgradeableFacilities.Instance == null || !ScenarioUpgradeableFacilities.Instance.enabled)
                return int.MaxValue;
            double count = ScenarioUpgradeableFacilities.GetFacilityLevelCount(facility);
            if (count <= 0.0)
                count = 2.0;
            return (int)Math.Round(ScenarioUpgradeableFacilities.GetFacilityLevel(facility) * count + 1.0);
        }

        private static bool HasPart(Vessel vessel, string name)
        {
            if (!vessel.loaded)
            {
                if (vessel.protoVessel != null)
                    foreach (ProtoPartSnapshot pp in vessel.protoVessel.protoPartSnapshots)
                        if (pp.partName == name)
                            return true;
                return false;
            }
            foreach (Part p in vessel.parts)
                if (p.partInfo != null && p.partInfo.name == name)
                    return true;
            return false;
        }

        private static string PartTitle(string name)
        {
            AvailablePart info = PartLoader.getPartInfoByName(name);
            return info != null ? info.title : name;
        }

        private static bool HasModule(Vessel vessel, string moduleName)
        {
            if (!vessel.loaded)
            {
                if (vessel.protoVessel != null)
                    foreach (ProtoPartSnapshot pp in vessel.protoVessel.protoPartSnapshots)
                        foreach (ProtoPartModuleSnapshot m in pp.modules)
                            if (m.moduleName == moduleName)
                                return true;
                return false;
            }
            foreach (Part p in vessel.parts)
                foreach (PartModule m in p.Modules)
                    if (m.moduleName == moduleName)
                        return true;
            return false;
        }

        /// <summary>Science left and maximum of an experiment on a body, over all its subjects there.</summary>
        private static void BodyTotals(ExperimentInfo info, int bodyIndex, out double remaining, out double max)
        {
            remaining = 0.0;
            max = 0.0;
            ScienceDB.BodiesSituationsBiomesSubject bodies = ScienceDB.GetSubjectsForExperiment(info);
            if (bodies == null || !bodies.TryGetValue(bodyIndex, out ScienceDB.SituationsBiomesSubject situations))
                return;
            foreach (ObjectPair<ScienceSituation, ScienceDB.BiomesSubject> situation in situations)
                foreach (ObjectPair<int, List<SubjectData>> biome in situation.Value)
                    foreach (SubjectData subject in biome.Value)
                    {
                        remaining += subject.ScienceRemainingToCollect;
                        max += subject.ScienceMaxValue;
                    }
        }
    }
}
