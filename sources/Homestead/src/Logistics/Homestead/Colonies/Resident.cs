using System.Collections.Generic;
using System.Globalization;
using Homestead.Colonies.Core;

namespace Homestead.Colonies
{
    /// <summary>
    /// One kerbal settled into a node (todo/finance-module-tz.md, Ф-18; rules_finance.txt ФН50 «нода запоминает имя и звёзды
    /// при заселении», КРБ-5). Kept in the depot's node of the save (Depot.cs, node RESIDENT): the names list a later
    /// unsettling (Ф-20: ФН51, ФН53–ФН56) works from — what the kerbal was (the stock roster node and Kerbalism's data, taken
    /// just before Poof erases the kerbal from the game), when they settled, their service term from the finance module and the
    /// reputation the settling gave (КРБ-7). Read back when he leaves the node (Unsettling.cs).
    /// </summary>
    public sealed class Resident
    {
        public const string NodeName = "RESIDENT";
        public const string KerbalNode = "KERBAL";
        public const string KerbalismNode = "KERBALISM";

        public string Name;
        /// <summary>Stock trait (Pilot, Engineer, Scientist, Tourist…) and stars — at the settling, then with those of the base's courses (Training.TrainingScenario): the crew points the node has of him
        /// (<see cref="Points"/>).</summary>
        public string Trait;
        public int Level;
        /// <summary>A crew kerbal (stock type Crew), not a tourist.</summary>
        public bool Crew;
        /// <summary>Reputation the settling gave — the mark «получил +1» of КРБ-7 (ФН52): an unsettling takes back exactly this;
        /// 0 — none (home world, tourist, the cap).</summary>
        public double Rep;
        public double SettledAt;
        /// <summary>Hire and retirement UT of the finance module (CrewBook, ФН30); NaN when it did not know the kerbal (module
        /// off, model missing). ФН54, ФН55: the term stands in a node outside Kerbin and goes on after the unsettling.</summary>
        public double HiredAt = double.NaN, RetireAt = double.NaN;
        /// <summary>РД23, ФН55: the mark that Aevumin has made the term ten times longer already (CrewRecord.LengthenedAt); NaN —
        /// not yet: the unsettling does it once.</summary>
        public double LengthenedAt = double.NaN;
        /// <summary>The stock roster node of the kerbal (ProtoCrewMember.Save, node KERBAL) just before the settling, made anew at each star of a course: career and
        /// flight log, experience, inventory — ФН50 «настоящий кербал хранится как есть». Null if the game could not save it
        /// (error in KSP.log).</summary>
        public ConfigNode Kerbal;
        /// <summary>Kerbalism's data of the kerbal (KERBALISM.KerbalData.Save: radiation, stress…, node KERBALISM); null without
        /// Kerbalism or its data — ФН53, Б13: the copy an early unsettling gives back.</summary>
        public ConfigNode Kerbalism;

        /// <summary>ФН48: settled into a node on Kerbin's surface that had no life support free: he holds a bed only (and eats Aevumin at the
        /// Space Center's cost, ФН49). Everyone else holds 1 LifeSupport too.</summary>
        public bool NoLifeSupport;

        public int Points => ResidentRules.Points(Level);

        /// <summary>His node of the save read whole (<see cref="raw"/>): only such a resident may leave — nothing of him would be lost.</summary>
        public bool Whole => raw == null;

        /// <summary>The save node as it was read, when part of it did not read (<see cref="Load"/>): saved back unchanged, so a
        /// value this version could not read is not overwritten by its neutral stand-in.</summary>
        ConfigNode raw;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public void Save(ConfigNode parent)
        {
            if (raw != null)
            {
                parent.AddNode(Copy(raw, NodeName));
                return;
            }
            var n = parent.AddNode(NodeName);
            n.AddValue("name", Name);
            n.AddValue("trait", Trait ?? "");
            n.AddValue("level", Level.ToString(Inv));
            n.AddValue("crew", Crew);
            n.AddValue("rep", Rep.ToString("R", Inv));
            n.AddValue("settledAt", SettledAt.ToString("R", Inv));
            if (NoLifeSupport) n.AddValue("noLifeSupport", true);
            if (!double.IsNaN(HiredAt)) n.AddValue("hiredAt", HiredAt.ToString("R", Inv));
            if (!double.IsNaN(RetireAt)) n.AddValue("retireAt", RetireAt.ToString("R", Inv));
            if (!double.IsNaN(LengthenedAt)) n.AddValue("lengthenedAt", LengthenedAt.ToString("R", Inv));
            if (Kerbal != null) n.AddNode(Copy(Kerbal, KerbalNode));
            if (Kerbalism != null) n.AddNode(Copy(Kerbalism, KerbalismNode));
        }

        /// <summary>A resident from its save node; null when the node has no name (<paramref name="bad"/> says so). Values that
        /// are missing or do not read are listed in <paramref name="bad"/> (the caller logs them) and take a neutral value in the
        /// game — level 0, no reputation mark; the node is then saved back as it was read.</summary>
        public static Resident Load(ConfigNode n, List<string> bad)
        {
            string name = n.GetValue("name");
            if (string.IsNullOrEmpty(name))
            {
                bad.Add("no name");
                return null;
            }
            var r = new Resident { Name = name, Trait = n.GetValue("trait") };
            if (string.IsNullOrEmpty(r.Trait)) { r.Trait = ""; bad.Add("trait"); }
            string level = n.GetValue("level");
            if (!int.TryParse(level, NumberStyles.Integer, Inv, out r.Level)) { r.Level = 0; bad.Add("level " + (level ?? "missing")); }
            string crew = n.GetValue("crew");
            if (!bool.TryParse(crew, out r.Crew)) bad.Add("crew " + (crew ?? "missing"));
            string noLife = n.GetValue("noLifeSupport");
            if (noLife != null && !bool.TryParse(noLife, out r.NoLifeSupport)) bad.Add("noLifeSupport " + noLife);
            r.Rep = Number(n, "rep", 0, true, bad);
            r.SettledAt = Number(n, "settledAt", 0, true, bad);
            r.HiredAt = Number(n, "hiredAt", double.NaN, false, bad);
            r.RetireAt = Number(n, "retireAt", double.NaN, false, bad);
            r.LengthenedAt = Number(n, "lengthenedAt", double.NaN, false, bad);
            var k = n.GetNode(KerbalNode);
            if (k != null) r.Kerbal = Copy(k, KerbalNode);
            var kd = n.GetNode(KerbalismNode);
            if (kd != null) r.Kerbalism = Copy(kd, KerbalismNode);
            if (r.Kerbal == null) bad.Add(KerbalNode + " node");
            if (bad.Count > 0) r.raw = n.CreateCopy();
            return r;
        }

        static double Number(ConfigNode n, string key, double absent, bool required, List<string> bad)
        {
            string s = n.GetValue(key);
            if (s == null)
            {
                if (required) bad.Add(key + " missing");
                return absent;
            }
            if (double.TryParse(s, NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)) return v;
            bad.Add(key + " " + s);
            return absent;
        }

        static ConfigNode Copy(ConfigNode node, string name)
        {
            var c = node.CreateCopy();
            c.name = name;
            return c;
        }
    }
}
