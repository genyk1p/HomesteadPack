using System;
using System.Globalization;

namespace Homestead.Construction
{
    /// <summary>
    /// A crane deployed at a node (ECONOMY_draft.txt 24.6, Р49–Р56; stage 7, portion 7.3), the record of ConstructionScenario. Its key
    /// is the persistentId of the crane's PART (one part — one deployed crane, Р54); the record is the only mark of the deployment —
    /// made at the end of the queue's work «развернуть», dropped at the end of «свернуть» or when the part is no more (Р49, Р56: the
    /// vessel recovered, destroyed; the part taken into an inventory by the stock EVA construction has another id — Ч7). Its vessel
    /// may leave: the crane stands, without effect till the vessel is back in the base's circle (Р49).
    /// In the save: CRANE { part_pid; part; body; biome; vessel; kn; mass; since; job }.
    /// </summary>
    public sealed class CraneRecord
    {
        public const string NodeName = "CRANE";

        public uint PartId;
        public string PartName = "";
        public string Body, Biome;
        /// <summary>The vessel's name at the deployment, for the player.</summary>
        public string Vessel = "";
        /// <summary>Р53: what it lifts, kN (the part's capacity, set in the VAB), and its mass, t.</summary>
        public double KN, MassT;
        public double Since;
        /// <summary>Р52 б: the work of the node's queue it is fixed to for that work's whole term; 0 — none.</summary>
        public int Job;

        // not saved: the check's (Cranes.Tick)
        /// <summary>The check has looked at it since the scene loaded: <see cref="Here"/> and <see cref="Operator"/> are known.</summary>
        public bool Checked;
        /// <summary>Its vessel stands at the node (Р49).</summary>
        public bool Here;
        /// <summary>Р50: the mechanic who works it (his name); null — none aboard who is free of a brigade's points.</summary>
        public string Operator;
        /// <summary>Its last check failed (KSP.log says why, once): it lifts nothing till a check passes.</summary>
        public bool Failed;

        /// <summary>Р49: it lifts now — its vessel at the node, a crane operator aboard.</summary>
        public bool Effect => Checked && Here && Operator != null;

        public string Node => $"{Body}:{Biome}";

        static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("part_pid", PartId);
            n.AddValue("part", PartName ?? "");
            n.AddValue("body", Body ?? "");
            n.AddValue("biome", Biome ?? "");
            n.AddValue("vessel", Vessel ?? "");
            n.AddValue("kn", R(KN));
            n.AddValue("mass", R(MassT));
            n.AddValue("since", R(Since));
            n.AddValue("job", Job);
        }

        /// <summary>A CRANE node; null with <paramref name="error"/> when it does not read (the scenario keeps the node as it is).</summary>
        public static CraneRecord Load(ConfigNode n, out string error)
        {
            error = null;
            var r = new CraneRecord
            {
                PartName = n.GetValue("part") ?? "", Body = n.GetValue("body"), Biome = n.GetValue("biome"), Vessel = n.GetValue("vessel") ?? "",
            };
            if (!uint.TryParse(n.GetValue("part_pid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.PartId) || r.PartId == 0)
                error = $"part_pid «{n.GetValue("part_pid")}»";
            else if (string.IsNullOrEmpty(r.Body) || string.IsNullOrEmpty(r.Biome)) error = "no body or biome";
            else if (!Number(n, "kn", out r.KN) || !(r.KN > 0)) error = $"kn «{n.GetValue("kn")}»";
            else if (!Number(n, "mass", out r.MassT) || !(r.MassT > 0)) error = $"mass «{n.GetValue("mass")}»";
            // no «job» — fixed to none
            else if (n.HasValue("job") && (!n.TryGetValue("job", ref r.Job) || r.Job < 0)) error = $"job «{n.GetValue("job")}»";
            if (error != null) return null;
            if (!Number(n, "since", out r.Since)) r.Since = 0;
            return r;
        }

        static bool Number(ConfigNode n, string key, out double v)
        {
            v = 0;
            return double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
