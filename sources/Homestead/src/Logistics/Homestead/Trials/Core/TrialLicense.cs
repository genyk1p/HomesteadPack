using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;

namespace Homestead.Trials.Core
{
    /// <summary>
    /// A reactor's license (todo/trials-tz.md, Т6; rules ПИ11–ПИ15 of economy/rules_trials.txt): the power recipe of a KSPIE reactor
    /// it opens, once a reactor of its parts, on one of its fuel modes, ran at the trial's power long enough for the trial's data
    /// (a Kerbalism experiment) to come home. Numbers and lists are the model's — the LICENSE nodes of Trials.cfg, written by
    /// tools/gen_economy.py: trials_out.csv, the generator's efficiency from trials_chains_out.csv (gen_eff), the fuel modes from
    /// the generator's LICENSE_MODES (checked against the model's words).
    /// </summary>
    public sealed class TrialLicense
    {
        /// <summary>The RecipeKey of the power recipe it opens — also the license's name in the save.</summary>
        public string Key;
        /// <summary>ПИ15: science of the whole trial, given as its data comes home (share × this).</summary>
        public double Science;
        /// <summary>ПИ11: the reactor parts that run the trial (cfg names).</summary>
        public List<string> Parts = new List<string>();
        /// <summary>ПИ11: the fuel modes that count — cfg names of REACTOR_FUEL_MODE (a reactor's fuel_mode_variant).</summary>
        public List<string> Modes = new List<string>();
        /// <summary>ПИ12: the trial's thermal power, MW — the station's (ИС-К5) or the reactor's minimum throttle (ИС-К8).</summary>
        public double TrialMW;
        /// <summary>ПИ12: time goes while the reactor gives at least this (95 % of <see cref="TrialMW"/>).</summary>
        public double CountMinMW;
        /// <summary>ИС-К8 (the reactor's minimum throttle is above the station's power): its generators must give at least
        /// <see cref="CountMinMW"/> × this, MW electric; 0 — not asked (ИС-К5: the reactor follows the load).</summary>
        public double ElectricShare;
        /// <summary>The trial's time, days of the model (the window's).</summary>
        public double Days;
        /// <summary>ПИ14: MB/s of the experiment while it runs, and the trial's volume, MB (the share = MB home ÷ this).</summary>
        public double DataRate, DataMB;
        /// <summary>The Kerbalism experiment (Trials/Experiments.cfg) on its parts.</summary>
        public string Experiment;
        /// <summary>ИС-К10: a type the KSPIE fork must have for the license to be introduced (the background model of fusion and
        /// MHD reactors, step Т6-0); null — none asked.</summary>
        public string Fork;

        /// <summary>A LICENSE node of Trials.cfg (tools/gen_economy.py writes it). A missing number reads as NaN, so
        /// <see cref="Invalid"/> refuses it; a missing electricShare is 0 (ИС-К5).</summary>
        public static TrialLicense From(RawNode n)
        {
            IEnumerable<string> All(string key) => n.Values.Where(v => v.Key == key).Select(v => (v.Value ?? "").Trim());
            double Num(string key)
            {
                var s = n.Get(key);
                return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
            }
            return new TrialLicense
            {
                Key = n.Get("key"),
                Science = Num("science"),
                Parts = All("part").ToList(),
                Modes = All("mode").ToList(),
                TrialMW = Num("trialMW"),
                CountMinMW = Num("countMinMW"),
                ElectricShare = n.Get("electricShare") != null ? Num("electricShare") : 0,
                Days = Num("days"),
                DataRate = Num("dataRate"),
                DataMB = Num("dataMB"),
                Experiment = n.Get("experiment"),
                Fork = n.Get("fork"),
            };
        }

        /// <summary>ИС-К8: the trial needs its generators' electric output, not only the reactor's power.</summary>
        public bool MinimumThrottle => ElectricShare > 0;

        /// <summary>ИС-К8: the electric MW the reactor's generators must give (0 — not asked).</summary>
        public double ElectricMinMW => CountMinMW * ElectricShare;

        HashSet<string> parts, modes;

        /// <summary>The part is one of the license's reactors. KSP loads «a_b» parts as «a.b»: both match.</summary>
        public bool HasPart(string partName)
        {
            if (string.IsNullOrEmpty(partName))
                return false;
            if (parts == null)
            {
                parts = new HashSet<string>(StringComparer.Ordinal);
                foreach (var p in Parts)
                {
                    parts.Add(p);
                    parts.Add(p.Replace('_', '.'));
                }
            }
            return parts.Contains(partName);
        }

        /// <summary>The fuel mode (cfg name) counts towards the license.</summary>
        public bool HasMode(string mode)
        {
            if (string.IsNullOrEmpty(mode))
                return false;
            if (modes == null)
                modes = new HashSet<string>(Modes, StringComparer.Ordinal);
            return modes.Contains(mode);
        }

        /// <summary>Why the license is not usable as written, or null: a key, the experiment, parts and modes, numbers above 0 (the
        /// share 0 or above; above 1 a generator could not give it).</summary>
        public string Invalid()
        {
            if (string.IsNullOrEmpty(Key))
                return "a license without a key";
            if (string.IsNullOrEmpty(Experiment))
                return $"license {Key}: no experiment";
            if (Parts == null || Parts.Count == 0 || Parts.Exists(string.IsNullOrEmpty))
                return $"license {Key}: no part";
            if (Modes == null || Modes.Count == 0 || Modes.Exists(string.IsNullOrEmpty))
                return $"license {Key}: no fuel mode";
            foreach (var (name, v) in new[] { ("science", Science), ("trialMW", TrialMW), ("countMinMW", CountMinMW), ("days", Days),
                         ("dataRate", DataRate), ("dataMB", DataMB) })
                if (!(v > 0) || double.IsInfinity(v))
                    return $"license {Key}: {name} {v} — above 0 expected";
            if (CountMinMW > TrialMW)
                return $"license {Key}: countMinMW {CountMinMW} above trialMW {TrialMW}";
            if (!(ElectricShare >= 0) || ElectricShare > 1)
                return $"license {Key}: electricShare {ElectricShare} — 0 to 1 expected";
            return null;
        }
    }
}
