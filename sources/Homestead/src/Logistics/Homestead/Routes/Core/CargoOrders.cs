using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Homestead.Routes.Core
{
    /// <summary>A flow given to a route that has not come to depot B yet (ГМ1): so many steps a day of the resource from <see cref="ArrivesUT"/> on.
    /// Depot A gives it from the order's day, B has it from the arrival.</summary>
    public sealed class CargoOrder
    {
        public string Resource;
        public int Steps;
        public double PlacedUT, ArrivesUT;
        /// <summary>The arrival of the first order in it: later orders join it only within an hour of this one (ГМ6) — the record does not creep.</summary>
        public double FirstUT;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public void Save(Action<string, string> set)
        {
            set("resource", Resource);
            set("steps", Steps.ToString(Inv));
            set("placed", PlacedUT.ToString("R", Inv));
            set("arrives", ArrivesUT.ToString("R", Inv));
            set("first", FirstUT.ToString("R", Inv));
        }

        /// <summary>Null — it does not read; <paramref name="resource"/> and <paramref name="steps"/> — what could be read all the same (null, 0 — not),
        /// <paramref name="bad"/> — the keys that did not.</summary>
        public static CargoOrder Load(Func<string, string> get, out string resource, out int steps, out string bad)
        {
            var wrong = new List<string>();
            resource = get("resource");
            if (string.IsNullOrEmpty(resource))
            {
                resource = null;
                wrong.Add("resource");
            }
            if (!int.TryParse(get("steps"), NumberStyles.Integer, Inv, out steps) || steps <= 0)
            {
                steps = 0;
                wrong.Add("steps");
            }
            double Time(string key)
            {
                if (double.TryParse(get(key), NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v))
                    return v;
                wrong.Add(key);
                return double.NaN;
            }
            var o = new CargoOrder { Resource = resource, Steps = steps, PlacedUT = Time("placed"), ArrivesUT = Time("arrives"), FirstUT = Time("first") };
            bad = wrong.Count > 0 ? string.Join(", ", wrong.ToArray()) : null;
            return bad == null ? o : null;
        }
    }

    /// <summary>The cargo of a route on its way (ГМ1, ГМ6, ГМ7; todo/freight-tz.md Ф2-1). The route's own list of cargo stays the whole of what was given —
    /// come and on the way: capacity, cancelling, the taking out of a ship count by it. Pure: compiled into Homestead.Tests too.</summary>
    public sealed class CargoOrders
    {
        /// <summary>Orders of one resource that come within so much of each other are one record, s.</summary>
        public const double MergeS = 3600;

        readonly List<CargoOrder> _list = new List<CargoOrder>();

        /// <summary>By arrival.</summary>
        public IReadOnlyList<CargoOrder> All => _list;
        public int Count => _list.Count;
        /// <summary>The nearest arrival; +∞ — nothing is on the way.</summary>
        public double NextUT => _list.Count > 0 ? _list[0].ArrivesUT : double.PositiveInfinity;

        /// <summary>A new order. It joins a record of the same resource whose first arrival is within an hour of its own (the record then comes at the
        /// later of the two), else it is a record of its own — one that comes sooner too: the date the player was told holds.</summary>
        public void Add(string resource, int steps, double placedUT, double arrivesUT)
        {
            if (steps <= 0)
                return;
            var same = _list.FirstOrDefault(o => o.Resource == resource && Math.Abs(arrivesUT - o.FirstUT) <= MergeS);
            if (same != null)
            {
                same.Steps += steps;
                same.ArrivesUT = Math.Max(same.ArrivesUT, arrivesUT);
            }
            else
                _list.Add(new CargoOrder { Resource = resource, Steps = steps, PlacedUT = placedUT, ArrivesUT = arrivesUT, FirstUT = arrivesUT });
            Sort();
        }

        /// <summary>A record as it was saved.</summary>
        public void Restore(CargoOrder o)
        {
            _list.Add(o);
            Sort();
        }

        public int Of(string resource) => _list.Where(o => o.Resource == resource).Sum(o => o.Steps);

        /// <summary>Takes up to <paramref name="steps"/> of the resource off, what comes last first (ГМ7: nobody has it yet). How much was taken.</summary>
        public int Cut(string resource, int steps)
        {
            int left = Math.Max(0, steps);
            for (int i = _list.Count - 1; i >= 0 && left > 0; i--)
            {
                var o = _list[i];
                if (o.Resource != resource)
                    continue;
                int take = Math.Min(left, o.Steps);
                o.Steps -= take;
                left -= take;
                if (o.Steps == 0)
                    _list.RemoveAt(i);
            }
            return Math.Max(0, steps) - left;
        }

        /// <summary>Those that have come by <paramref name="ut"/>, out of the list.</summary>
        public List<CargoOrder> Due(double ut)
        {
            var due = _list.TakeWhile(o => o.ArrivesUT <= ut).ToList();
            _list.RemoveRange(0, due.Count);
            return due;
        }

        void Sort()
        {
            // List.Sort is not stable: orders of one moment keep their order
            var sorted = _list.OrderBy(o => o.ArrivesUT).ToList();
            _list.Clear();
            _list.AddRange(sorted);
        }
    }

    /// <summary>A part of a route's capacity and when cargo given to it now comes to depot B.</summary>
    public sealed class CargoCarrier
    {
        public double KgPerDay;
        public double ArrivesUT;
        /// <summary>Its way, days; 0 — the capacity from before the fleets has none.</summary>
        public double LegDays;
        /// <summary>Its launch window: when it opens (NaN — none needed, or it is open now) and closes; <see cref="WindowLost"/> — not found, half a period
        /// is waited.</summary>
        public double OpensUT = double.NaN, ClosesUT = double.NaN;
        public bool WindowLost;
    }

    /// <summary>
    /// When an order comes (ГМ2–ГМ4): the cargo lies on the route's carriers by their arrival, the soonest first, what was given before under what is given now;
    /// an order comes with the last carrier it reaches. So a slow ship with a window does not delay an order the fast ones carry. Pure.
    /// </summary>
    public static class CargoDelay
    {
        /// <summary>The carrier the cargo reaches when the route carries <paramref name="kgAfter"/> a day with the order; more than they carry together (the
        /// rounding of the capacity) — the last; null — no carriers.</summary>
        public static CargoCarrier Reaches(IEnumerable<CargoCarrier> carriers, double kgAfter)
        {
            CargoCarrier last = null;
            double sum = 0;
            foreach (var c in carriers.Where(c => c.KgPerDay > 0).OrderBy(c => c.ArrivesUT))
            {
                last = c;
                sum += c.KgPerDay;
                if (sum >= kgAfter - 1e-6)
                    break;
            }
            return last;
        }
    }
}
