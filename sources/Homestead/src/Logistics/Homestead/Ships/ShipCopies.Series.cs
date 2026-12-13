using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;
using Homestead.Ships.Series.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// Copies of a launcher for its fingerprint (круг «serial», todo/serial-tz.md Н-2, Н-4, Н-6; rules СЕР9, СЕР11): from a live
    /// part in the editor and from a PART node of a craft file — the same numbers for the same copy: the part, TweakScale's scale,
    /// the set of tanks, the dry price without the markup of experience (a live part — <see cref="DryBase(Part)"/>; a craft's —
    /// the part cost + its «modCost» − the markup the record wrote into it − full tanks − stored items), the dry mass (prefab +
    /// module mass) and whether it is a fairing; and the signs of a payload a launcher may not hold (СЕР9) — by the modules of
    /// the part's prefab: a module listed by name or a class it inherits (a stock base class counts its heirs), crew places,
    /// any Homestead_* / WOLF_* module but the price record.
    /// </summary>
    internal static partial class ShipCopies
    {
        static readonly Dictionary<AvailablePart, bool> fairingParts = new Dictionary<AvailablePart, bool>();
        static readonly Dictionary<AvailablePart, string> signParts = new Dictionary<AvailablePart, string>();

        /// <summary>A live part as a copy of a launcher.</summary>
        public static SeriesCopy SeriesOf(Part p, FinanceModel m)
        {
            var info = p.partInfo;
            float prefabMass = info.partPrefab != null ? info.partPrefab.mass : p.mass;
            return new SeriesCopy
            {
                Id = p.persistentId.ToString(Inv),
                Part = info.name,
                Scale = ScaleText(LiveScale(p)),
                Tanks = string.Join(",", p.Resources.Cast<PartResource>().Where(r => r != null && r.maxAmount > 0)
                    .Select(r => r.resourceName).Distinct().OrderBy(n => n, StringComparer.Ordinal)),
                Dry = DryBase(p),
                Mass = prefabMass + p.GetModuleMass(prefabMass, ModifierStagingSituation.CURRENT),
                LaborShare = m.LaborShare(info.name),
                Fairing = IsFairing(info, m),
            };
        }

        /// <summary>A PART node of a craft file as a copy of a launcher; null — a part the game does not know.</summary>
        public static SeriesCopy SeriesOf(ConfigNode pn, FinanceModel m)
        {
            var s = FromNode(pn);
            if (s.Info == null) return null;
            double markup = D(s.Record?.GetValue("markup"), 0);
            float? scale = null;
            foreach (var mn in pn.GetNodes("MODULE"))
                if (mn.GetValue("name") == "TweakScale")
                {
                    if (float.TryParse(mn.GetValue("currentScale"), NumberStyles.Float, Inv, out float f)) scale = f;
                    else WarnOnce("scale file " + s.Info.name, $"{s.Info.name}: TweakScale's currentScale «{mn.GetValue("currentScale")}» of a craft " +
                                                               "not read — its launcher fingerprint may differ from the same copy in the editor");
                }
            var tanks = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var rn in pn.GetNodes("RESOURCE"))
                if (D(rn.GetValue("maxAmount"), 0) > 0 && !string.IsNullOrEmpty(rn.GetValue("name"))) tanks.Add(rn.GetValue("name"));
            float prefabMass = s.Info.partPrefab != null ? s.Info.partPrefab.mass : 0;
            return new SeriesCopy
            {
                Id = (pn.GetValue("part") ?? "").Trim(),
                Part = s.Info.name,
                Scale = ScaleText(scale),
                Tanks = string.Join(",", tanks),
                Dry = OwnDry(s, ItemSources(s)) - markup,
                Mass = prefabMass + s.ModMass,
                LaborShare = m.LaborShare(s.Info.name),
                Fairing = IsFairing(s.Info, m),
            };
        }

        /// <summary>The copies of a craft file and its links (parent «part» -> child «link»).</summary>
        public static SeriesPiece SeriesOfCraft(ConfigNode craft, FinanceModel m, out List<AvailablePart> infos, out int unknown)
        {
            var copies = new List<SeriesCopy>();
            var links = new List<KeyValuePair<string, string>>();
            infos = new List<AvailablePart>();
            unknown = 0;
            foreach (var pn in craft.GetNodes("PART"))
            {
                var c = SeriesOf(pn, m);
                if (c == null)
                {
                    unknown++;
                    continue;
                }
                copies.Add(c);
                infos.Add(PartLoader.getPartInfoByName(c.Part));
                foreach (var link in pn.GetValues("link"))
                    links.Add(new KeyValuePair<string, string>(c.Id, link.Trim()));
            }
            return SeriesPiece.Of(copies, links);
        }

        /// <summary>The copies of live parts and the links among them.</summary>
        public static SeriesPiece SeriesOfParts(ICollection<Part> parts, FinanceModel m)
        {
            var copies = parts.Select(p => SeriesOf(p, m)).ToList();
            var links = parts.Where(p => p.parent != null && parts.Contains(p.parent))
                .Select(p => new KeyValuePair<string, string>(p.parent.persistentId.ToString(Inv), p.persistentId.ToString(Inv)));
            return SeriesPiece.Of(copies, links);
        }

        static float? LiveScale(Part p)
        {
            foreach (PartModule pm in p.Modules)
                if (pm.moduleName == "TweakScale")
                {
                    var f = pm.Fields["currentScale"];
                    try
                    {
                        if (f == null) throw new MissingFieldException("TweakScale", "currentScale");
                        return Convert.ToSingle(f.GetValue(pm), Inv);
                    }
                    catch (Exception e)
                    {
                        WarnOnce("scale live " + p.partInfo?.name, $"{p.partInfo?.name}: TweakScale's currentScale not read ({e.Message}) — its " +
                                                                    "launcher fingerprint may differ from the same copy in a craft file");
                        return null;
                    }
                }
            return null;
        }

        static string ScaleText(float? scale) => scale.HasValue ? scale.Value.ToString("R", Inv) : "";

        /// <summary>The module or one of the classes it inherits has a name of <paramref name="names"/>.</summary>
        static string Hit(PartModule pm, string[] names)
        {
            if (pm == null || names == null) return null;
            if (names.Contains(pm.moduleName)) return pm.moduleName;
            for (var t = pm.GetType(); t != null && t != typeof(PartModule); t = t.BaseType)
                if (names.Contains(t.Name)) return t.Name;
            return null;
        }

        static bool IsFairing(AvailablePart info, FinanceModel m)
        {
            if (info == null) return false;
            if (fairingParts.TryGetValue(info, out bool f)) return f;
            f = info.partPrefab != null && info.partPrefab.Modules.Cast<PartModule>().Any(pm => Hit(pm, m.SerialFairingModules) != null);
            return fairingParts[info] = f;
        }

        /// <summary>
        /// Rules СЕР9: what makes the part a payload, by its prefab — «» (none) or the module that gives it away ("crew" — places
        /// of the crew). Cached per part.
        /// </summary>
        public static string PayloadSign(AvailablePart info, FinanceModel m)
        {
            if (info?.partPrefab == null) return "";
            if (signParts.TryGetValue(info, out string sign)) return sign;
            sign = "";
            var prefab = info.partPrefab;
            if (prefab.CrewCapacity > 0) sign = "crew";
            else
                foreach (PartModule pm in prefab.Modules)
                {
                    string hit = Hit(pm, m.SerialPayloadModules);
                    if (hit == null && pm != null && pm.moduleName != ModuleName &&
                        (pm.moduleName.StartsWith("Homestead_", StringComparison.Ordinal) || pm.moduleName.StartsWith("WOLF_", StringComparison.Ordinal)))
                        hit = pm.moduleName;
                    if (hit != null)
                    {
                        sign = hit;
                        break;
                    }
                }
            return signParts[info] = sign;
        }

        static readonly string[] SignScience = { "Experiment", "ModuleScienceExperiment", "Sensor", "ModuleEnviroSensor", "ModuleGPS",
            "HardDrive", "ModuleKerbNetAccess", "ModuleTrackBodies", "ModuleAsteroidAnalysis", "ModuleCometAnalysis", "SCANsat",
            "KerbalismScansat", "ModuleSCANresourceScanner", "ModuleOrbitalScanner", "ModuleOrbitalSurveyor", "ModuleResourceScanner",
            "ModuleBiomeScanner", "ModuleAnalysisResource", "FNSeismicProbe", "FNMassSpectrometer" };
        static readonly string[] SignDrill = { "Harvester", "ModuleResourceHarvester", "ModuleAsteroidDrill", "ModuleCometDrill" };
        static readonly string[] SignAntenna = { "ModuleDataTransmitter", "ModuleDeployableAntenna" };

        /// <summary>What a sign of <see cref="PayloadSign"/> is, in the game's language («управление», «научный прибор»…).</summary>
        public static string PayloadSignText(string sign)
        {
            string key;
            if (sign == "crew") key = "Crew";
            else if (sign == "ModuleCommand") key = "Command";
            else if (sign == "KerbalSeat") key = "Seat";
            else if (sign == "Habitat") key = "Habitat";
            else if (sign == "Homestead_CargoModule") key = "Container";
            else if (SignScience.Contains(sign)) key = "Science";
            else if (SignDrill.Contains(sign)) key = "Drill";
            else if (SignAntenna.Contains(sign)) key = "Antenna";
            else if (sign.StartsWith("Homestead_", StringComparison.Ordinal) || sign.StartsWith("WOLF_", StringComparison.Ordinal)) key = "Module";
            else return sign;
            return Localizer.Format("#LOC_Homestead_Serial_Sign" + key);
        }

        /// <summary>СЕР9 for live parts: the first part that may not be in a launcher, «title (what)»; null — none.</summary>
        public static string PayloadPart(IEnumerable<Part> parts, FinanceModel m)
        {
            foreach (var p in parts)
            {
                string sign = PayloadSign(p?.partInfo, m);
                if (sign.Length > 0) return Localizer.Format("#LOC_Homestead_Serial_SignPart", p.partInfo.title, PayloadSignText(sign));
            }
            return null;
        }
    }
}
