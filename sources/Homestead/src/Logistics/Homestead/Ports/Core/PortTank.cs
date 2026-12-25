using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Yard.Core;

namespace Homestead.Ports.Core
{
    /// <summary>
    /// A resource a fuel port pours into a visiting ship (ГМ23, ГМ24; todo/freight-tz.md Ф4-3). <see cref="Tank"/> counts what the port gives, not what the
    /// tanks hold — the ship burns and breathes meanwhile: Got — poured by the clock since the order began, Need — asked for in all, Capacity — Got and what
    /// there is room for still. <see cref="Applied"/> — how much of it is in the tanks: the rest waits for the ship to be loaded. Pure: compiled into
    /// Homestead.Tests too.
    /// </summary>
    public sealed class PortTank
    {
        /// <summary>Units below this are the rounding of the tanks.</summary>
        public const double Small = 1e-6;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public readonly YardTank Tank;
        public double Applied;
        /// <summary>The ship's open tanks of the resource when last looked at, units: in them, they hold.</summary>
        public double Amount, Max;

        public PortTank(string resource, string stream, double densityT)
        {
            Tank = new YardTank { Resource = resource, Stream = stream, DensityT = densityT };
            Tank.Stock.Name = resource;
        }

        /// <summary>Poured and not in the tanks yet.</summary>
        public double Pending => Math.Max(0, Tank.Stock.Got - Applied);

        /// <summary>Nothing of it goes on.</summary>
        public bool Done => !Tank.Refuelling && Tank.Stock.Flow <= 0 && Pending <= Small;

        /// <summary>The ship's open tanks now: what is asked for goes down to what they still take (they fill from elsewhere too, a tank is closed or
        /// undocked) — never up again.</summary>
        public void Look(double amount, double max)
        {
            Amount = Math.Max(0, amount);
            Max = Math.Max(0, max);
            Tank.Capacity = Tank.Stock.Got + Math.Max(0, Max - Amount - Pending);
            if (Tank.Stock.Need > Tank.Capacity)
                Tank.Stock.Need = Math.Max(Tank.Stock.Got, Tank.Capacity);
        }

        /// <summary>The tanks took <paramref name="units"/> of what was pending; less than all — they are full: the rest is not poured and the refuelling of
        /// the resource is over (true).</summary>
        public bool Took(double units)
        {
            Applied += Math.Max(0, units);
            Amount += Math.Max(0, units);
            if (Pending <= Small)
                return false;
            Tank.Stock.Got = Tank.Stock.Need = Tank.Capacity = Applied;
            return true;
        }

        public void Save(Action<string, string> set)
        {
            set("name", Tank.Resource);
            set("stream", Tank.Stream);
            set("want", Tank.Stock.Need.ToString("R", Inv));
            set("got", Tank.Stock.Got.ToString("R", Inv));
            set("applied", Applied.ToString("R", Inv));
            if (Tank.Stock.Flow > 0)
            {
                set("flow", Tank.Stock.Flow.ToString(Inv));
                set("flowAt", Tank.Stock.FlowUT.ToString("R", Inv));
            }
        }

        /// <summary>Null and <paramref name="bad"/> — the keys that did not read. The density is the game's: the caller's.</summary>
        public static PortTank Load(Func<string, string> get, Func<string, double> densityT, out string bad)
        {
            var wrong = new List<string>();
            string name = get("name"), stream = get("stream");
            if (string.IsNullOrEmpty(name)) wrong.Add("name");
            if (string.IsNullOrEmpty(stream)) wrong.Add("stream");
            double Num(string key)
            {
                if (double.TryParse(get(key), NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v) && v >= 0)
                    return v;
                wrong.Add(key);
                return 0;
            }
            double want = Num("want"), got = Num("got"), applied = Num("applied"), at = -1;
            int flow = 0;
            if (get("flow") != null)
            {
                if (!int.TryParse(get("flow"), NumberStyles.Integer, Inv, out flow) || flow <= 0) wrong.Add("flow");
                at = Num("flowAt");
            }
            bad = wrong.Count > 0 ? string.Join(", ", wrong.ToArray()) : null;
            if (bad != null)
                return null;
            var t = new PortTank(name, stream, densityT(name)) { Applied = Math.Min(applied, got) };
            t.Tank.Stock.Got = got;
            t.Tank.Stock.Need = t.Tank.Capacity = Math.Max(want, got);
            t.Tank.Stock.Flow = flow;
            t.Tank.Stock.FlowUT = at;
            return t;
        }
    }
}
