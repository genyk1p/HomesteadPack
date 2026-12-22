using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;

// Pure numbers of the power lines (7.5, ECONOMY.md section 11а «ЛЭП»). No KSP or Unity types here: compiled into Homestead.Tests too.
namespace Homestead.Construction.Core
{
    /// <summary>
    /// The power line of 500 kW (construction_proposals_r3.txt Р95, Р83; r1 С37–С44): node HOMESTEAD_POWERLINE of
    /// GameData/Homestead/Economy/PowerLine.cfg, written from the model by tools/gen_construction.py. A line is whole: its converters
    /// (one set — both ends) and its cable from the centre of one place to the centre of the other. Up to the first STEP a km of cable
    /// weighs the same; a longer line has a thicker cable — here: more km of the same cable (<see cref="CableKm"/>), so a kit is only
    /// its km of cable and its sets of converters, and kits of one warehouse add up.
    /// </summary>
    public sealed class LineRules
    {
        public const string NodeName = "HOMESTEAD_POWERLINE";

        /// <summary>What a line carries, kW (steps of Power).</summary>
        public int CapacityKW;
        /// <summary>A km of its cable: t, f; a set of converters: t, f.</summary>
        public double CableT, CablePrice, ConverterT, ConverterPrice;
        /// <summary>С42: a brigade of <see cref="BrigadeCp"/> CP a day lays so many km a day.</summary>
        public double LayKmPerDay, BrigadeCp;
        /// <summary>The cable of a whole line by its length: km -> t, the shortest first.</summary>
        public readonly List<KeyValuePair<double, double>> Steps = new List<KeyValuePair<double, double>>();

        /// <summary>The longest line the model has numbers for, km.</summary>
        public double MaxKm => Steps[Steps.Count - 1].Key;
        /// <summary>Up to this length the cable is the kit's own, km.</summary>
        public double PlainKm => Steps[0].Key;

        static double Number(RawNode n, string key)
        {
            string text = n.Get(key);
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || double.IsNaN(v) || double.IsInfinity(v) || !(v > 0))
                throw new FormatException($"{NodeName}: {key} «{text ?? "missing"}» is not a number above 0");
            return v;
        }

        /// <summary>Reads the node; throws FormatException with what is wrong.</summary>
        public static LineRules Parse(RawNode n)
        {
            if (n == null) throw new FormatException($"no {NodeName} node");
            var r = new LineRules
            {
                CapacityKW = (int)Math.Round(Number(n, "capacityKW")), CableT = Number(n, "cableT"), CablePrice = Number(n, "cablePrice"),
                ConverterT = Number(n, "converterT"), ConverterPrice = Number(n, "converterPrice"), LayKmPerDay = Number(n, "layKmPerDay"),
                BrigadeCp = Number(n, "brigadeCp"),
            };
            foreach (var s in n.All("STEP"))
                r.Steps.Add(new KeyValuePair<double, double>(Number(s, "km"), Number(s, "cable")));
            if (r.Steps.Count == 0) throw new FormatException($"{NodeName}: no STEP");
            for (int i = 1; i < r.Steps.Count; i++)
                if (!(r.Steps[i].Key > r.Steps[i - 1].Key) || !(r.Steps[i].Value > r.Steps[i - 1].Value))
                    throw new FormatException($"{NodeName}: STEP {r.Steps[i].Key} km does not grow over the one before it");
            if (Math.Abs(r.Steps[0].Value - r.CableT * r.Steps[0].Key) > 1e-3 * r.Steps[0].Value)
                throw new FormatException($"{NodeName}: the first STEP is not cableT × its km");
            return r;
        }

        /// <summary>The kit's cable one line of <paramref name="km"/> takes, km: its own length up to <see cref="PlainKm"/>, more over it
        /// (between two STEPs the mass goes as a power of the length). NaN — no such line (not a length, longer than <see cref="MaxKm"/>).</summary>
        public double CableKm(double km)
        {
            if (!(km > 0) || km > MaxKm) return double.NaN;
            if (km <= PlainKm) return km;
            int i = 1;
            while (km > Steps[i].Key) i++;
            double p = Math.Log(Steps[i].Value / Steps[i - 1].Value) / Math.Log(Steps[i].Key / Steps[i - 1].Key);
            return Steps[i - 1].Value * Math.Pow(km / Steps[i - 1].Key, p) / CableT;
        }

        /// <summary>The mass of a kit, t.</summary>
        public double MassT(double cableKm, double sets) => Math.Max(0, cableKm) * CableT + Math.Max(0, sets) * ConverterT;

        /// <summary>The price of a kit, f.</summary>
        public double Price(double cableKm, double sets) => Math.Max(0, cableKm) * CablePrice + Math.Max(0, sets) * ConverterPrice;

        /// <summary>С42: the work of laying <paramref name="lines"/> lines of one way (or of rolling them up), CP·days: their tonnes, but no
        /// less than the way itself — a brigade goes <see cref="LayKmPerDay"/> km a day however light the cable; all the lines in one pass.</summary>
        public double Work(double km, double cableKm, int lines) => Math.Max(MassT(cableKm, lines), km / LayKmPerDay * BrigadeCp);

        /// <summary>The most lines the cable and the converters on a warehouse give over <paramref name="km"/>.</summary>
        public int Fits(double km, double cableKm, int sets)
        {
            double one = CableKm(km);
            return double.IsNaN(one) ? 0 : Math.Max(0, Math.Min(sets, (int)Math.Floor(cableKm / one + 1e-6)));
        }

        /// <summary>
        /// С43: what the flow <paramref name="now"/> -> <paramref name="then"/> (kW, above 0 — from the line's first end to its second, below
        /// 0 — back) changes at an end: <paramref name="incoming"/> — what the end is given more, <paramref name="outgoing"/> — what is taken of
        /// it more (either may be below 0).
        /// </summary>
        public static void Change(int now, int then, bool first, out int incoming, out int outgoing)
        {
            if (!first)
            {
                now = -now;
                then = -then;
            }
            outgoing = Math.Max(then, 0) - Math.Max(now, 0);
            incoming = Math.Max(-then, 0) - Math.Max(-now, 0);
        }
    }
}
