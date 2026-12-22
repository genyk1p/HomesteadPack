using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Service.Core
{
    /// <summary>Where one material of a maintenance in a node's workshop comes from (Э9д, ДП22 kits r3).</summary>
    public sealed class ShopMaterial
    {
        public string Name;
        /// <summary>What it takes, t: out of the ship's tanks at once, and gathered of the node's stream.</summary>
        public double NeedT, TankT;
        public double StreamT => Math.Max(0, NeedT - TankT);
        /// <summary>Steps a day of the stream booked till it is gathered (0 — none).</summary>
        public int Flow;
        /// <summary>Days its stream's part takes.</summary>
        public double Days;
        /// <summary>No stream at all and the tanks short: what is missing, t (then nothing of it is planned).</summary>
        public double ShortT;
    }

    /// <summary>
    /// A ship's maintenance in a node's workshop (todo/eng-tz.md Э9д; ДП21, ДВ9 A): the rate by the node's free Maintenance, the
    /// source of each material, the term. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class ShopRules
    {
        /// <summary>Tonnes of work a day with <paramref name="free"/> Maintenance of the node: a module does <paramref name="tPerDay"/>
        /// with all its <paramref name="output"/>.</summary>
        public static double Rate(double tPerDay, double free, double output) => free > 0 && output > 0 ? tPerDay * free / output : 0;

        /// <summary>
        /// A material of the work that takes <paramref name="days"/>: what the node's free stream (<paramref name="free"/> steps a day of
        /// <paramref name="perStep"/> t) gives in that time is booked — no more than it needs —, what it does not comes of the ship's
        /// tanks; the tanks short too — the rest waits for the stream (the term grows); no stream either — short.
        /// </summary>
        public static ShopMaterial Split(string name, double needT, double perStep, int free, double tankT, double days)
        {
            var m = new ShopMaterial { Name = name, NeedT = Math.Max(0, needT) };
            if (!(m.NeedT > 0)) return m;
            double perDay = free > 0 && perStep > 0 ? free * perStep : 0, tank = Math.Max(0, tankT), tiny = m.NeedT * 1e-6;
            double stream = perDay * Math.Max(0, days);
            m.TankT = stream >= m.NeedT - tiny ? 0 : Math.Min(tank, m.NeedT - stream);
            if (m.StreamT <= tiny)
            {
                m.TankT = m.NeedT;
                return m;
            }
            if (!(perDay > 0))
            {
                m.ShortT = m.NeedT - m.TankT;
                return m;
            }
            // the fewest steps that gather it in the time of the work
            m.Flow = days > 0 ? (int)Math.Min(free, Math.Max(1, Math.Ceiling(m.StreamT / (perStep * days) - 1e-6))) : free;
            m.Days = m.StreamT / (m.Flow * perStep);
            return m;
        }

        /// <summary>The term: the work at its rate, or the slowest material.</summary>
        public static double Days(double workT, double rate, IEnumerable<ShopMaterial> materials) =>
            !(rate > 0) ? double.PositiveInfinity : Math.Max(workT / rate, materials.Select(m => m.Days).DefaultIfEmpty(0).Max());
    }
}
