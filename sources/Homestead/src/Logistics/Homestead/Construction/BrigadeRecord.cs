using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Homestead.Construction
{
    /// <summary>
    /// A construction brigade connected to a node (ECONOMY_draft.txt 24.3, Р16–Р23; stage 7, portion 7-1в), the record of
    /// ConstructionScenario. Its key is the persistentId of the brigade module's PART, not of the vessel: a vessel's id changes
    /// at docking and undocking (the radiation model's РАД5-C3). The record is the only mark of the connection — the part holds
    /// the player's choice of energy and kits, not whether it is connected.
    /// In the save (radiation 8.6 reads state and TRANSITION — РАД5-C1, radiation_merge_tz.txt Т7):
    ///   BRIGADE { part_pid; part; body; biome; vessel; energy = node|own|distributor; feed; kits = node|own; since; state = working|waiting; cpDays; cp;
    ///             counted; BOOKED { &lt;resource&gt; = &lt;steps&gt; } TRANSITION { ut; state } … }
    /// </summary>
    public sealed class BrigadeRecord
    {
        public const string NodeName = "BRIGADE";
        public const string Working = "working", Waiting = "waiting";
        /// <summary>The last state changes kept (radiation 8.6 trims older ones itself; a cap so a long game does not grow the save).</summary>
        public const int TransitionsKept = 64;

        public uint PartId;
        /// <summary>The module part's name (its prefab's numbers: the lift for the node's warehouse, Р26; the window's lines); ""
        /// — a record of Homestead before 0.8.85, filled at the next check.</summary>
        public string PartName = "";
        public string Body, Biome;
        /// <summary>The vessel's name at the connection, for the player.</summary>
        public string Vessel = "";
        /// <summary>Р17: the node's power (а, booked), the vessel's own EC (б), a cable distributor's (в, Distributors).</summary>
        public Core.EnergySource Energy;
        /// <summary>Р17 а — the node's power.</summary>
        public bool NodeEnergy => Energy == Core.EnergySource.Node;
        /// <summary>Р17 в: the persistentId of the «Кабельный раздатчик» part feeding the brigade now (Distributors.Tick checks it
        /// each second, keeps it while it fits, else picks the nearest that does); 0 — none, <see cref="FeedWhy"/> says why. Saved,
        /// so that a load does not cost the brigade the steps until the distributors are looked at again.</summary>
        public uint Feed;
        /// <summary>Р19 а — the node's MaterialKits (booked), else the vessel's tanks (б).</summary>
        public bool NodeKits;
        /// <summary>What the brigade holds in its node's depot (Р17 а, Р19 а), depot steps by resource: given back when it
        /// disconnects (Р20), never earlier — a shortage elsewhere does not take it.</summary>
        public readonly Dictionary<string, int> Booked = new Dictionary<string, int>(StringComparer.Ordinal);
        public double Since;
        /// <summary>The brigade's state for radiation (8.6): working — connected, at its node, the node has work for its CP, and
        /// both its power and its MaterialKits are there (Brigades.StateOf); else waiting.</summary>
        public string State = Waiting;
        /// <summary>CP·days the brigade has worked (Р22), all the time it was connected.</summary>
        public double CpDays;
        /// <summary>The brigade's CP (Р15, the part's at the connection; 0 — taken from the part at the next check): its CP·days
        /// are counted with it, also at a disconnection when the part is gone.</summary>
        public double Points;
        /// <summary>The state changes with their UT, oldest first.</summary>
        public readonly List<KeyValuePair<double, string>> Transitions = new List<KeyValuePair<double, string>>();

        /// <summary>The UT the CP were last counted to (saved: a scene change or a reload loses no time); &lt; 0 — not yet.</summary>
        public double CountedTo = -1;

        // not saved
        /// <summary>The UT since which the vessel has not been at the node (Р20: ≥ 10 s disconnects); &lt; 0 — it is there.</summary>
        public double AwaySince = -1;
        /// <summary>The Kerbalism steps of a brigade on the vessel's own power or kits, or a distributor's power (Р18; Brigades.Step).</summary>
        public readonly Core.BrigadeStep Step = new Core.BrigadeStep();
        /// <summary>Why no distributor feeds it (the player's words); null — one does, or not yet looked for.</summary>
        public string FeedWhy;

        public string Node => $"{Body}:{Biome}";

        /// <summary>Sets the state; a change is journaled at <paramref name="ut"/>.</summary>
        public void SetState(string state, double ut)
        {
            if (state == State && Transitions.Count > 0) return;
            State = state;
            Transitions.Add(new KeyValuePair<double, string>(ut, state));
            if (Transitions.Count > TransitionsKept)
                Transitions.RemoveRange(0, Transitions.Count - TransitionsKept);
        }

        static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("part_pid", PartId);
            if (!string.IsNullOrEmpty(PartName)) n.AddValue("part", PartName);
            n.AddValue("body", Body ?? "");
            n.AddValue("biome", Biome ?? "");
            n.AddValue("vessel", Vessel ?? "");
            n.AddValue("energy", Core.EnergySources.Word(Energy));
            if (Feed != 0) n.AddValue("feed", Feed);
            n.AddValue("kits", NodeKits ? "node" : "own");
            n.AddValue("since", R(Since));
            n.AddValue("state", State);
            n.AddValue("cpDays", R(CpDays));
            n.AddValue("cp", R(Points));
            if (CountedTo >= 0) n.AddValue("counted", R(CountedTo));
            if (Booked.Count > 0)
            {
                var b = n.AddNode("BOOKED");
                foreach (var kv in Booked.OrderBy(k => k.Key, StringComparer.Ordinal))
                    b.AddValue(kv.Key, kv.Value);
            }
            foreach (var t in Transitions)
            {
                var tn = n.AddNode("TRANSITION");
                tn.AddValue("ut", R(t.Key));
                tn.AddValue("state", t.Value);
            }
        }

        /// <summary>A BRIGADE node; null with <paramref name="error"/> when it does not read (the scenario keeps the node as it is).
        /// <paramref name="notes"/> gets what read only in part and was taken at a default (the caller logs it: the next save
        /// writes the default).</summary>
        public static BrigadeRecord Load(ConfigNode n, out string error, List<string> notes)
        {
            error = null;
            var r = new BrigadeRecord
            {
                Body = n.GetValue("body"), Biome = n.GetValue("biome"), Vessel = n.GetValue("vessel") ?? "", PartName = n.GetValue("part") ?? "",
            };
            if (!uint.TryParse(n.GetValue("part_pid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.PartId) || r.PartId == 0)
                error = "no part_pid";
            else if (string.IsNullOrEmpty(r.Body) || string.IsNullOrEmpty(r.Biome))
                error = "no body or biome";
            else if (!Core.EnergySources.TryParse(n.GetValue("energy"), out r.Energy) || !Choice(n.GetValue("kits"), out r.NodeKits))
                error = $"energy «{n.GetValue("energy")}» not node, own or distributor, or kits «{n.GetValue("kits")}» not node or own";
            if (error != null) return null;
            if (n.HasValue("since") && !n.TryGetValue("since", ref r.Since))
                notes.Add($"since «{n.GetValue("since")}» → 0");
            if (n.HasValue("cpDays") && (!n.TryGetValue("cpDays", ref r.CpDays) || double.IsNaN(r.CpDays) || double.IsInfinity(r.CpDays) || r.CpDays < 0))
            {
                notes.Add($"cpDays «{n.GetValue("cpDays")}» → 0");
                r.CpDays = 0;
            }
            if (n.HasValue("cp") && (!n.TryGetValue("cp", ref r.Points) || !(r.Points >= 0) || double.IsInfinity(r.Points)))
            {
                notes.Add($"cp «{n.GetValue("cp")}» → the part's");
                r.Points = 0;
            }
            if (n.HasValue("feed") && !uint.TryParse(n.GetValue("feed"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.Feed))
                notes.Add($"feed «{n.GetValue("feed")}» → none (picked again in a second)");
            double counted = -1;
            if (n.HasValue("counted"))
            {
                if (n.TryGetValue("counted", ref counted) && counted >= 0 && !double.IsInfinity(counted)) r.CountedTo = counted;
                else notes.Add($"counted «{n.GetValue("counted")}» → from now");
            }
            var state = n.GetValue("state");
            r.State = state == Working ? Working : Waiting;
            if (state != Working && state != Waiting) notes.Add($"state «{state}» → {Waiting}");
            var booked = n.GetNode("BOOKED");
            if (booked != null)
                foreach (ConfigNode.Value v in booked.values)
                {
                    if (!int.TryParse(v.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int steps) || steps < 0)
                    {
                        error = $"BOOKED {v.name} «{v.value}» not a whole number ≥ 0";
                        return null;
                    }
                    if (r.Booked.ContainsKey(v.name))
                    {
                        // which one the depot holds is not known: kept broken, as it is
                        error = $"BOOKED {v.name} twice";
                        return null;
                    }
                    if (steps > 0) r.Booked[v.name] = steps;
                }
            foreach (var t in n.GetNodes("TRANSITION"))
            {
                double ut = 0;
                var s = t.GetValue("state");
                if (t.TryGetValue("ut", ref ut) && (s == Working || s == Waiting))
                    r.Transitions.Add(new KeyValuePair<double, string>(ut, s));
                else
                    notes.Add($"TRANSITION ut «{t.GetValue("ut")}» state «{s}» dropped");
            }
            return r;
        }

        static bool Choice(string v, out bool node)
        {
            node = v == "node";
            return v == "node" || v == "own";
        }
    }
}
