using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RelayFormation.Core;

namespace RelayFormation
{
    /// <summary>
    /// What the formation window keeps in the save: per body the relays the player took out of the formation and the
    /// fields of the window (so «count again» takes the same set), and per relay the maneuver nodes and alarms this mod
    /// wrote (they are replaced by the next plan; nodes and alarms of the player are not touched).
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.TRACKSTATION)]
    public class FormationScenario : ScenarioModule
    {
        public static FormationScenario Instance { get; private set; }

        public sealed class BodyPrefs
        {
            /// <summary>Relays out of the formation (persistentId). A new relay at the body is in it.</summary>
            public readonly HashSet<uint> Excluded = new HashSet<uint>();
            /// <summary>Altitude of the formation, km; null — the mean of the relays.</summary>
            public int? AltitudeKm;
            public int Inclination = 90;
            public int TolerancePct = 10;
            public int DriftPerYear = 5;
            public int Revolutions = 3;
            /// <summary>The formation last written (orbit and places): counted again, the relays are led to it while the
            /// set of relays and the altitude and inclination fields stay as they were then. Null — none.</summary>
            public FixedFormation Written;
            /// <summary>The altitude and inclination fields when <see cref="Written"/> was written.</summary>
            public int? WrittenAltitudeKm;
            public int WrittenInclination;

            /// <summary>The written formation, if the fields that make a formation are still the same.</summary>
            public FixedFormation Kept => Written != null && WrittenAltitudeKm == AltitudeKm && WrittenInclination == Inclination ? Written : null;
        }

        public sealed class Written
        {
            /// <summary>Times of the maneuver nodes this mod wrote, s.</summary>
            public readonly List<double> NodeUts = new List<double>();
            /// <summary>Ids of the stock alarms this mod made.</summary>
            public readonly List<uint> Alarms = new List<uint>();
        }

        public readonly Dictionary<string, BodyPrefs> Bodies = new Dictionary<string, BodyPrefs>();
        public readonly Dictionary<uint, Written> Writes = new Dictionary<uint, Written>();
        public string LastBody;

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public BodyPrefs For(string body)
        {
            if (!Bodies.TryGetValue(body, out var p))
            {
                p = new BodyPrefs();
                Bodies[body] = p;
            }
            return p;
        }

        public Written WrittenFor(uint vessel)
        {
            if (!Writes.TryGetValue(vessel, out var w))
            {
                w = new Written();
                Writes[vessel] = w;
            }
            return w;
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            if (!string.IsNullOrEmpty(LastBody)) node.AddValue("lastBody", LastBody);
            foreach (var kv in Bodies)
            {
                var n = node.AddNode("BODY");
                n.AddValue("name", kv.Key);
                var p = kv.Value;
                if (p.AltitudeKm.HasValue) n.AddValue("altitudeKm", p.AltitudeKm.Value);
                n.AddValue("inclination", p.Inclination);
                n.AddValue("tolerancePct", p.TolerancePct);
                n.AddValue("driftPerYear", p.DriftPerYear);
                n.AddValue("revolutions", p.Revolutions);
                foreach (var id in p.Excluded) n.AddValue("excluded", id);
                if (p.Written != null)
                {
                    var f = n.AddNode("FORMATION");
                    f.AddValue("a", p.Written.A.ToString("R", Inv));
                    f.AddValue("inc", p.Written.Inc.ToString("R", Inv));
                    f.AddValue("lan", p.Written.Lan.ToString("R", Inv));
                    f.AddValue("epoch", p.Written.Epoch.ToString("R", Inv));
                    if (p.WrittenAltitudeKm.HasValue) f.AddValue("altitudeKm", p.WrittenAltitudeKm.Value);
                    f.AddValue("inclination", p.WrittenInclination);
                    foreach (var slot in p.Written.Slots)
                    {
                        var sn = f.AddNode("SLOT");
                        sn.AddValue("id", slot.Key);
                        sn.AddValue("phase", slot.Value.ToString("R", Inv));
                    }
                }
            }
            foreach (var kv in Writes)
            {
                if (kv.Value.NodeUts.Count == 0 && kv.Value.Alarms.Count == 0) continue;
                var n = node.AddNode("WRITTEN");
                n.AddValue("vessel", kv.Key);
                foreach (var ut in kv.Value.NodeUts) n.AddValue("node", ut.ToString("R", Inv));
                foreach (var id in kv.Value.Alarms) n.AddValue("alarm", id);
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            Bodies.Clear();
            Writes.Clear();
            LastBody = node.GetValue("lastBody");
            foreach (var n in node.GetNodes("BODY"))
            {
                string name = n.GetValue("name");
                if (string.IsNullOrEmpty(name)) continue;
                var p = For(name);
                if (int.TryParse(n.GetValue("altitudeKm"), NumberStyles.Integer, Inv, out int alt)) p.AltitudeKm = alt;
                if (int.TryParse(n.GetValue("inclination"), NumberStyles.Integer, Inv, out int inc)) p.Inclination = inc;
                if (int.TryParse(n.GetValue("tolerancePct"), NumberStyles.Integer, Inv, out int tol)) p.TolerancePct = tol;
                if (int.TryParse(n.GetValue("driftPerYear"), NumberStyles.Integer, Inv, out int drift)) p.DriftPerYear = drift;
                if (int.TryParse(n.GetValue("revolutions"), NumberStyles.Integer, Inv, out int revs)) p.Revolutions = revs;
                foreach (var s in n.GetValues("excluded"))
                    if (uint.TryParse(s, NumberStyles.Integer, Inv, out uint id)) p.Excluded.Add(id);
                var fn = n.GetNode("FORMATION");
                if (fn != null && D(fn, "a", out double a) && D(fn, "inc", out double fInc) && D(fn, "lan", out double lan)
                    && D(fn, "epoch", out double epoch))
                {
                    var f = new FixedFormation { A = a, Inc = fInc, Lan = lan, Epoch = epoch };
                    foreach (var sn in fn.GetNodes("SLOT"))
                        if (!string.IsNullOrEmpty(sn.GetValue("id")) && D(sn, "phase", out double ph)) f.Slots[sn.GetValue("id")] = ph;
                    p.Written = f;
                    p.WrittenAltitudeKm = int.TryParse(fn.GetValue("altitudeKm"), NumberStyles.Integer, Inv, out int wa) ? wa : (int?)null;
                    p.WrittenInclination = int.TryParse(fn.GetValue("inclination"), NumberStyles.Integer, Inv, out int wi) ? wi : 90;
                }
            }
            foreach (var n in node.GetNodes("WRITTEN"))
            {
                if (!uint.TryParse(n.GetValue("vessel"), NumberStyles.Integer, Inv, out uint v)) continue;
                var w = WrittenFor(v);
                foreach (var s in n.GetValues("node"))
                    if (double.TryParse(s, NumberStyles.Float, Inv, out double ut)) w.NodeUts.Add(ut);
                foreach (var s in n.GetValues("alarm"))
                    if (uint.TryParse(s, NumberStyles.Integer, Inv, out uint id)) w.Alarms.Add(id);
            }
        }

        static bool D(ConfigNode n, string key, out double v) => double.TryParse(n.GetValue(key), NumberStyles.Float, Inv, out v);

        /// <summary>Forgets what was written for vessels that are gone and nodes long past.</summary>
        public void Prune(double now)
        {
            foreach (var key in Writes.Keys.ToList())
            {
                if (FlightGlobals.FindVessel(key, out _)) continue;
                Writes.Remove(key);
            }
            foreach (var w in Writes.Values) w.NodeUts.RemoveAll(ut => ut < now - 86400 * 30);
        }
    }
}
