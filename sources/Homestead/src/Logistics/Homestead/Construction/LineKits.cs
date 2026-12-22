using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Trials;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The kits of power lines (7.5; Р95, Р83): a part with <see cref="Homestead_ModuleLineKit"/>, on a warehouse its snapshot — so many km
    /// of cable and sets of converters. The kits of one warehouse count together (Р83 «складываются по длине»): a line takes what it needs
    /// of them (<see cref="Take"/>, the smallest first, the rest stays in its kit), a line rolled up or a work cancelled gives a kit
    /// (<see cref="Put"/>). Nothing is lost between: cable and converters are counted, not parts.
    /// </summary>
    internal static class LineKits
    {
        public const string PartName = "Homestead.PowerLineKit";
        const double Eps = 1e-6;

        static LineRules _rules;
        static bool _tried;

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        internal static string N(double v, int decimals) => UI.Core.NumberFormat.Number(v, decimals, Ru) ?? "0";
        static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>The numbers of the lines (Economy/PowerLine.cfg); null — they did not read (KSP.log says why, once): no line is laid.</summary>
        internal static LineRules Rules
        {
            get
            {
                if (_tried || GameDatabase.Instance == null) return _rules;
                _tried = true;
                try
                {
                    var nodes = GameDatabase.Instance.GetConfigNodes(LineRules.NodeName);
                    if (nodes == null || nodes.Length != 1)
                        throw new FormatException($"{nodes?.Length ?? 0} {LineRules.NodeName} nodes in GameData (need one, GameData/Homestead/Economy/PowerLine.cfg)");
                    _rules = LineRules.Parse(TrialsScenario.ToRaw(nodes[0]));
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] lines: the numbers of the power lines not read — no line can be laid: {e.Message}");
                }
                return _rules;
            }
        }

        /// <summary>«кабель 5 км, преобразователи на 1 линию, 3,4 т».</summary>
        internal static string Holds(double cableKm, int sets) =>
            Localizer.Format("#LOC_Homestead_Line_Holds", N(cableKm, 1), sets, N(Rules?.MassT(cableKm, sets) ?? 0, 1));

        static ConfigNode Module(ConfigNode part) =>
            part?.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == nameof(Homestead_ModuleLineKit));

        internal static bool IsKit(ConfigNode part) => Module(part) != null;

        /// <summary>What a stored kit holds; false — not a kit, or it does not read (said once).</summary>
        internal static bool Read(ConfigNode part, out double cableKm, out int sets)
        {
            cableKm = 0;
            sets = 0;
            var m = Module(part);
            if (m == null) return false;
            if (double.TryParse(m.GetValue(nameof(Homestead_ModuleLineKit.cableKm)), NumberStyles.Float, CultureInfo.InvariantCulture, out cableKm)
                && cableKm >= 0 && !double.IsNaN(cableKm) && !double.IsInfinity(cableKm)
                && int.TryParse(m.GetValue(nameof(Homestead_ModuleLineKit.sets)), NumberStyles.Integer, CultureInfo.InvariantCulture, out sets) && sets >= 0)
                return true;
            cableKm = 0;
            sets = 0;
            if (_said.Add(m.ToString()))
                Debug.LogError($"[Homestead] lines: a kit's cable or converters do not read — it counts as empty:\n{m}");
            return false;
        }

        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The name of a stored kit in the lists of the warehouse.</summary>
        internal static string Title(ConfigNode part, string title) =>
            Read(part, out double km, out int sets) ? Localizer.Format("#LOC_Homestead_Line_KitTitle", title, N(km, 1), sets) : title;

        static IEnumerable<Place> Kits(string body, string biome) => ConstructionScenario.PlacesOf(body, biome).Where(p => IsKit(p.Part));

        /// <summary>The cable (km) and the sets of converters on the node's warehouse.</summary>
        internal static void On(string body, string biome, out double cableKm, out int sets)
        {
            cableKm = 0;
            sets = 0;
            foreach (var p in Kits(body, biome))
                if (Read(p.Part, out double km, out int s))
                {
                    cableKm += km * p.Quantity;
                    sets += s * p.Quantity;
                }
        }

        /// <summary>Takes cable and converters off the node's warehouse; false — not enough there, nothing taken.</summary>
        internal static bool Take(string body, string biome, double cableKm, int sets)
        {
            On(body, biome, out double hasKm, out int hasSets);
            if (hasKm < cableKm - Eps || hasSets < sets) return false;
            // what every kit is left with first (a snapshot that cannot be changed stops it before anything is taken); a stack is taken
            // kit by kit, the opened ones become places of their own
            var left = new List<(Place Place, List<ConfigNode> Opened, int Whole)>();
            foreach (var p in Kits(body, biome).Select(p => (p, km: Read(p.Part, out double km, out _) ? km : 0)).OrderBy(x => x.km).ThenBy(x => x.p.Id).Select(x => x.p).ToList())
            {
                if (cableKm <= Eps && sets <= 0) break;
                if (!Read(p.Part, out double km, out int s)) continue;
                int whole = p.Quantity;
                var opened = new List<ConfigNode>();
                while (whole > 0 && (cableKm > Eps || sets > 0))
                {
                    double takeKm = Math.Min(km, Math.Max(0, cableKm));
                    int takeSets = Math.Min(s, sets);
                    if (takeKm <= Eps && takeSets == 0) break;   // nothing in it of what is wanted
                    cableKm -= takeKm;
                    sets -= takeSets;
                    whole--;
                    if (km - takeKm <= Eps && s - takeSets <= 0) continue;
                    var rest = p.Part.CreateCopy();
                    Set(rest, Math.Max(0, km - takeKm), s - takeSets);
                    opened.Add(rest);
                }
                if (whole != p.Quantity) left.Add((p, opened, whole));
            }
            if (cableKm > Eps || sets > 0)
            {
                Debug.LogError($"[Homestead] lines: {cableKm:0.###} km and {sets} sets not found in the kits of {body}:{biome} that counted as enough — nothing taken");
                return false;
            }
            foreach (var (p, opened, whole) in left)
            {
                if (whole > 0)
                    p.Quantity = whole;
                else if (opened.Count > 0)
                {
                    p.Quantity = 1;
                    p.Part = opened[0];
                    opened.RemoveAt(0);
                    PlacePieces.Count(p);
                }
                else
                    ConstructionScenario.Remove(p.Id);
                foreach (var rest in opened) ConstructionScenario.Add(body, biome, rest, 1, p.Flown, p.From);
            }
            return true;
        }

        /// <summary>So much cable and converters fall on the node's warehouse: kits of no more cable than the VAB's largest (a brigade or a
        /// ship lifts a place whole), the converters shared among them. The last of them; null — none could be made (KSP.log says why).</summary>
        internal static Place Put(string body, string biome, double cableKm, int sets, string from)
        {
            double most = Rules?.PlainKm ?? 0;
            int kits = most > 0 ? Math.Max(1, (int)Math.Ceiling(cableKm / most - Eps)) : 1;
            Place last = null;
            for (int i = 0; i < kits; i++)
            {
                int its = sets / (kits - i) + (sets % (kits - i) > 0 ? 1 : 0);
                sets -= its;
                last = PutOne(body, biome, cableKm / kits, its, from) ?? last;
            }
            return last;
        }

        static Place PutOne(string body, string biome, double cableKm, int sets, string from)
        {
            var info = PartLoader.getPartInfoByName(PartName);
            if (info?.partPrefab == null)
            {
                Debug.LogError($"[Homestead] lines: no part {PartName} — {cableKm:0.###} km of cable and {sets} sets of converters for {body}:{biome} are lost");
                return null;
            }
            var node = new ConfigNode("PART");
            new ProtoPartSnapshot(info.partPrefab, null).Save(node);
            Set(node, cableKm, sets);
            return ConstructionScenario.Add(body, biome, node, 1, true, from);
        }

        /// <summary>Writes what the packed kit holds, its mass and its price; what was paid for it — as much of it as it holds (a recovery
        /// gives back at most that).</summary>
        static void Set(ConfigNode node, double cableKm, int sets)
        {
            var m = Module(node) ?? throw new InvalidOperationException("no kit's module in the snapshot");
            var info = PartLoader.getPartInfoByName(node.GetValue("name"));
            var rules = Rules;
            if (info?.partPrefab == null || rules == null) throw new InvalidOperationException($"{node.GetValue("name")}: no part or no numbers of the lines");
            double mass = rules.MassT(cableKm, sets), cost = rules.Price(cableKm, sets);
            m.SetValue(nameof(Homestead_ModuleLineKit.cableKm), R(cableKm), true);
            m.SetValue(nameof(Homestead_ModuleLineKit.sets), sets.ToString(CultureInfo.InvariantCulture), true);
            node.SetValue("mass", R(mass), true);
            node.SetValue("modMass", R(mass - info.partPrefab.mass), true);
            node.SetValue("modCost", R(cost - info.cost), true);
            var rec = node.GetNodes("MODULE").FirstOrDefault(x => x.GetValue("name") == Ships.ShipCopies.ModuleName);
            rec?.SetValue("paid", R(cost), true);
        }
    }
}
