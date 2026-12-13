using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Surveys.Core;
using UnityEngine;

namespace Homestead.Surveys
{
    /// <summary>
    /// Kerbalism's side of the biome survey's science (todo/survey-timed-tz.md п. 8): the subject of the place, what is left of it,
    /// the scanner's private drive and the file written to it, the survey files a vessel carries. Kerbalism is a soft dependency:
    /// reached by reflection (its API has no file writing), found once; without it — no subject, no file (the survey founds the
    /// base, the veins and the light as before; said once in KSP.log). Nothing here throws to the caller.
    /// </summary>
    internal static class SurveyScience
    {
        /// <summary>The experiment's id (Surveys/SurveyExperiment.cfg, written by tools/gen_finance.py).</summary>
        internal const string ExperimentId = "HomesteadBiomeSurvey";

        const string Log = BiomeSurvey.Log;

        static bool _tried, _ok;
        // internal — the discovery's data (Discovery/DiscoveryScience) are files of Kerbalism's too
        internal static MethodInfo _expInfo, _subject, _vesselData, _partData, _record, _capacity, _drives;
        internal static ConstructorInfo _situation;
        internal static Type _scienceSituation;
        static PropertyInfo _max, _left, _ksc, _perMb, _drive, _title, _subjExp, _expIdProp;
        static FieldInfo _private, _files;
        static readonly HashSet<string> Said = new HashSet<string>();

        static void Once(string key, string text, bool error = false)
        {
            if (Said.Count >= 50 || !Said.Add(key)) return;
            if (error) Debug.LogError(Log + text);
            else Debug.LogWarning(Log + text);
        }

        /// <summary>Kerbalism and every member this needs are there.</summary>
        internal static bool Ready()
        {
            if (_tried) return _ok;
            _tried = true;
            if (!AssemblyLoader.loadedAssemblies.Any(a => a?.name == "Kerbalism"))
            {
                Debug.Log(Log + "no Kerbalism — the survey gives no science file (the base, the veins and the light as before)");
                return false;
            }
            try
            {
                var db = AccessTools.TypeByName("KERBALISM.ScienceDB");
                var expInfo = AccessTools.TypeByName("KERBALISM.ExperimentInfo");
                var situation = AccessTools.TypeByName("KERBALISM.Situation");
                _scienceSituation = AccessTools.TypeByName("KERBALISM.ScienceSituation");
                var subject = AccessTools.TypeByName("KERBALISM.SubjectData");
                var kdb = AccessTools.TypeByName("KERBALISM.DB");
                var vd = AccessTools.TypeByName("KERBALISM.VesselData");
                var pd = AccessTools.TypeByName("KERBALISM.PartData");
                var drive = AccessTools.TypeByName("KERBALISM.Drive");
                _expInfo = AccessTools.Method(db, "GetExperimentInfo", new[] { typeof(string) });
                _subject = AccessTools.Method(db, "GetSubjectData", new[] { expInfo, situation });
                _situation = AccessTools.Constructor(situation, new[] { typeof(int), _scienceSituation, typeof(int) });
                _max = AccessTools.Property(subject, "ScienceMaxValue");
                _left = AccessTools.Property(subject, "ScienceRemainingTotal");
                _ksc = AccessTools.Property(subject, "ScienceRetrievedInKSC");
                _perMb = AccessTools.Property(subject, "SciencePerMB");
                _title = AccessTools.Property(subject, "SituationTitle");
                _subjExp = AccessTools.Property(subject, "ExpInfo");
                _expIdProp = AccessTools.Property(expInfo, "ExperimentId");
                _vesselData = AccessTools.Method(kdb, "KerbalismData", new[] { typeof(Vessel) });
                _partData = AccessTools.Method(vd, "GetPartData", new[] { typeof(uint) });
                _drive = AccessTools.Property(pd, "Drive");
                _record = AccessTools.Method(drive, "Record_file", new[] { subject, typeof(double), typeof(bool), typeof(bool) });
                _capacity = AccessTools.Method(drive, "FileCapacityAvailable", Type.EmptyTypes);
                _drives = AccessTools.Method(drive, "GetDrives", new[] { vd, typeof(bool) });
                _private = AccessTools.Field(drive, "is_private");
                _files = AccessTools.Field(drive, "files");
                var missing = new List<string>();
                void Need(object member, string name) { if (member == null) missing.Add(name); }
                Need(_expInfo, "ScienceDB.GetExperimentInfo"); Need(_subject, "ScienceDB.GetSubjectData(ExperimentInfo, Situation)");
                Need(_situation, "Situation(int, ScienceSituation, int)"); Need(_max, "SubjectData.ScienceMaxValue");
                Need(_left, "SubjectData.ScienceRemainingTotal"); Need(_ksc, "SubjectData.ScienceRetrievedInKSC");
                Need(_perMb, "SubjectData.SciencePerMB"); Need(_title, "SubjectData.SituationTitle"); Need(_subjExp, "SubjectData.ExpInfo");
                Need(_expIdProp, "ExperimentInfo.ExperimentId"); Need(_vesselData, "DB.KerbalismData(Vessel)");
                Need(_partData, "VesselData.GetPartData"); Need(_drive, "PartData.Drive"); Need(_record, "Drive.Record_file");
                Need(_capacity, "Drive.FileCapacityAvailable"); Need(_drives, "Drive.GetDrives(VesselData, bool)");
                Need(_private, "Drive.is_private"); Need(_files, "Drive.files");
                if (missing.Count > 0)
                {
                    Debug.LogError(Log + "Kerbalism's science not reachable (" + string.Join(", ", missing.ToArray()) +
                                   ") — the survey gives no science file");
                    return false;
                }
                _ok = true;
            }
            catch (Exception e)
            {
                Debug.LogError(Log + "Kerbalism's science not reachable — the survey gives no science file: " + e);
            }
            return _ok;
        }

        // ------------------------------------------------------------------ the subject

        /// <summary>
        /// The survey's subject at the vessel's place (п. 8.5): its situation — SrfLanded / SrfSplashed by the depot's real biome
        /// (a base's — its centre's biome in the catalog, DepotRewards.RealBiome; never the base's name), InSpaceLow in orbit (one
        /// per body). Null — none: Kerbin's surface (8.2), no Kerbalism or experiment, a biome the body's map has not.
        /// </summary>
        /// <summary>The place should have a subject: Kerbalism reached, not Kerbin's surface. A null or unread subject there is a
        /// failure (KSP.log), not «nothing to collect».</summary>
        internal static bool Expected(Vessel v) => v?.mainBody != null && Ready() && !Colonies.Places.IsHomeSurface(v);

        internal static object Subject(Vessel v, string depotBiome)
        {
            if (!Expected(v)) return null;
            try
            {
                var body = v.mainBody;
                bool orbit = v.situation == Vessel.Situations.ORBITING;
                string sit = orbit ? "InSpaceLow" : v.situation == Vessel.Situations.SPLASHED ? "SrfSplashed" : "SrfLanded";
                int biomeIndex = -1;
                // a body without a biome map: Kerbalism's subjects there have no biome either (its GetBiomeIndex gives −1)
                if (!orbit && body.BiomeMap != null)
                {
                    string real = Colonies.DepotRewards.RealBiome(body.name, depotBiome,
                        () => ScienceUtil.GetExperimentBiome(body, v.latitude, v.longitude));
                    biomeIndex = BiomeIndex(body, real);
                    if (biomeIndex < 0)
                    {
                        Once("biome " + body.name + real, $"{body.name}: biome «{real}» is not on the body's map — no survey subject there", true);
                        return null;
                    }
                }
                var info = _expInfo.Invoke(null, new object[] { ExperimentId });
                if (info == null)
                {
                    Once("no experiment", $"Kerbalism has no experiment «{ExperimentId}» (Surveys/SurveyExperiment.cfg not loaded?) — no file", true);
                    return null;
                }
                var situation = _situation.Invoke(new object[] { body.flightGlobalsIndex, Enum.Parse(_scienceSituation, sit), biomeIndex });
                var subject = _subject.Invoke(null, new[] { info, situation });
                if (subject == null)
                    Once("no subject " + body.name + sit + biomeIndex, $"{body.name} {sit} biome {biomeIndex}: Kerbalism has no subject of the survey");
                return subject;
            }
            catch (Exception e)
            {
                Once("subject " + e.GetType().Name, $"the survey's subject of «{v.vesselName}» not found — no file: {e}", true);
                return null;
            }
        }

        static int BiomeIndex(CelestialBody body, string biome)
        {
            var attrs = body.BiomeMap?.Attributes;
            if (attrs == null || string.IsNullOrEmpty(biome)) return -1;
            for (int i = 0; i < attrs.Length; i++)
                if (attrs[i] != null && attrs[i].name == biome) return i;
            string bare = biome.Replace(" ", "");
            for (int i = 0; i < attrs.Length; i++)
                if (attrs[i] != null && attrs[i].name?.Replace(" ", "") == bare) return i;
            return -1;
        }

        /// <summary>What Kerbalism knows of <paramref name="subject"/> now (not known — null or unreadable).</summary>
        internal static SurveySubject State(object subject)
        {
            if (subject == null) return new SurveySubject();
            try
            {
                return new SurveySubject
                {
                    Known = true,
                    MaxValue = (double)_max.GetValue(subject, null),
                    RemainingTotal = (double)_left.GetValue(subject, null),
                    RetrievedInKsc = (double)_ksc.GetValue(subject, null),
                    PerMB = (double)_perMb.GetValue(subject, null),
                };
            }
            catch (Exception e)
            {
                Once("state " + e.GetType().Name, "the survey's subject not read — taken as none: " + e, true);
                return new SurveySubject();
            }
        }

        /// <summary>The subject's place as the player reads it — Kerbalism's situation title («Minmus посадка низины»; an orbit has no
        /// biome, so not the biome alone), the gender tag «^pf» of a biome's name taken off.</summary>
        internal static string Title(object subject)
        {
            try
            {
                return subject == null ? "" : (_title.GetValue(subject, null) as string ?? "").LocalizeRemoveGender();
            }
            catch (Exception e)
            {
                Once("title " + e.GetType().Name, "the survey subject's title not read: " + e, true);
                return "";
            }
        }

        // ------------------------------------------------------------------ the drives

        static object VesselData(Vessel v) => v == null ? null : _vesselData.Invoke(null, new object[] { v });

        /// <summary>The scanner's private drive (Kerbalism finds it by the part, as it does itself); null — none: a scanner flown
        /// before the drive was given and not loaded since (it gets it at its first load, 8.11), or Kerbalism did not start its
        /// HardDrive — KSP.log says so once a vessel (TZ 8.5: «не нашлось диска — ошибка в KSP.log с именем корабля»).</summary>
        static object PrivateDrive(Vessel v, uint partFlightId)
        {
            var vd = VesselData(v);
            var pd = vd == null ? null : _partData.Invoke(vd, new object[] { partFlightId });
            var drive = pd == null ? null : _drive.GetValue(pd, null);
            if (drive == null || !(bool)_private.GetValue(drive))
            {
                Once("no drive " + v?.id, $"«{v?.vesselName}»: no survey drive on the scanner (part {partFlightId}; " +
                     (pd == null ? "Kerbalism has no data of the part" : drive == null ? "the part has no drive" : "its drive is not the survey's") +
                     ") — the file goes to another drive if there is room", true);
                return null;
            }
            FixCapacity(v, partFlightId, drive);
            return drive;
        }

        /// <summary>
        /// 8.11: a scanner that flew before its drive was given gets it at its first load with no limit — Kerbalism sets the drive's
        /// capacity from the part only in the editor (HardDrive.effectiveDataCapacity stays −1 in flight). Such a drive takes the
        /// prefab's capacity once (Kerbalism saves the drive's own dataCapacity, so it stays).
        /// </summary>
        static void FixCapacity(Vessel v, uint partFlightId, object drive)
        {
            if (_dataCapacity == null) _dataCapacity = AccessTools.Field(drive.GetType(), "dataCapacity");
            if (_dataCapacity == null || !((double)_dataCapacity.GetValue(drive) < 0)) return;
            string name = v.loaded
                ? v.parts.FirstOrDefault(p => p.flightID == partFlightId)?.partInfo?.name
                : v.protoVessel?.protoPartSnapshots?.FirstOrDefault(p => p.flightID == partFlightId)?.partName;
            var prefab = name == null ? null : PartLoader.getPartInfoByName(name)?.partPrefab;
            if (prefab == null) return;
            foreach (PartModule m in prefab.Modules)
            {
                if (m == null || m.moduleName != "HardDrive" || m.Fields.GetValue<string>("experiment_id") != ExperimentId) continue;
                double cap = m.Fields.GetValue<double>("dataCapacity");
                if (!(cap > 0)) return;
                _dataCapacity.SetValue(drive, cap);
                Debug.Log(Log + $"«{v.vesselName}»: the survey drive of {name} had no limit (the part flew before it was given) — {cap} MB");
                return;
            }
        }

        static FieldInfo _dataCapacity;

        /// <summary>The room on the scanner's private drive, MB; −1 — no such drive known (none, or not readable — KSP.log): the
        /// press does not warn or refuse for it (SurveyFileRules.AtStart), the end writes where it can.</summary>
        internal static double PrivateFreeMB(Vessel v, uint partFlightId)
        {
            if (!Ready()) return -1;
            try
            {
                var drive = PrivateDrive(v, partFlightId);
                return drive == null ? -1 : (double)_capacity.Invoke(drive, null);
            }
            catch (Exception e)
            {
                Debug.LogError(Log + $"the survey drive of «{v?.vesselName}» not read — its room unknown: {e}");
                return -1;
            }
        }

        /// <summary>The noise of comparing room with a file, MB: the file is what is left ÷ science a MB, a hair off its 11 MB at a
        /// career's science multiplier other than 100 % — Kerbalism's Record_file checks the room exactly.</summary>
        const double EpsMB = 1e-9;

        static bool Put(object drive, object subject, double mb)
        {
            double room = (double)_capacity.Invoke(drive, null);
            if (room + EpsMB < mb) return false;
            return (bool)_record.Invoke(drive, new object[] { subject, Math.Min(mb, room), true, false });
        }

        /// <summary>Where the file went (п. 8.5).</summary>
        internal enum Written { Private, OtherDrive, NoRoom, Failed }

        /// <summary>
        /// Writes <paramref name="mb"/> of <paramref name="subject"/> (п. 8.5): on the scanner's private drive; no room there — on
        /// another drive of the vessel with room (not a private one, as Kerbalism's FileDrive); none — NoRoom. The file goes as
        /// Kerbalism's own: sent by the antenna when there is a link. Failed — Kerbalism not reached (KSP.log says).
        /// </summary>
        internal static Written Record(Vessel v, uint partFlightId, object subject, double mb)
        {
            if (!Ready() || subject == null || !(mb > 0)) return Written.Failed;
            try
            {
                var own = PrivateDrive(v, partFlightId);
                if (own != null && Put(own, subject, mb))
                    return Written.Private;
                var vd = VesselData(v);
                if (vd != null && _drives.Invoke(null, new object[] { vd, false }) is IEnumerable drives)
                    foreach (var d in drives)
                        if (d != null && Put(d, subject, mb))
                            return Written.OtherDrive;
                return Written.NoRoom;
            }
            catch (Exception e)
            {
                Debug.LogError(Log + $"the survey file of «{v?.vesselName}» not written: {e}");
                return Written.Failed;
            }
        }

        /// <summary>п. 8.8: the survey files the vessel carries on any of its drives (not yet transmitted or brought home) — their
        /// biome titles; empty — none, or no Kerbalism. Unreadable — logged once, taken as none.</summary>
        internal static List<string> FilesOnBoard(Vessel v)
        {
            var list = new List<string>();
            if (v == null || !Ready()) return list;
            try
            {
                var vd = VesselData(v);
                if (vd == null || !(_drives.Invoke(null, new object[] { vd, true }) is IEnumerable drives)) return list;
                foreach (var d in drives)
                {
                    if (!(_files.GetValue(d) is IDictionary files))
                    {
                        Once("files type", $"Kerbalism's Drive.files of «{v.vesselName}» is not a dictionary (Kerbalism changed?) — survey files on board unseen", true);
                        continue;
                    }
                    foreach (var subject in files.Keys)
                    {
                        var exp = subject == null ? null : _subjExp.GetValue(subject, null);
                        if (exp != null && _expIdProp.GetValue(exp, null) as string == ExperimentId)
                        {
                            string title = Title(subject);
                            list.Add(string.IsNullOrEmpty(title) ? v.mainBody?.name ?? "?" : title);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Once("files " + e.GetType().Name, $"the survey files of «{v.vesselName}» not read — taken as none: {e}", true);
            }
            return list;
        }
    }
}
