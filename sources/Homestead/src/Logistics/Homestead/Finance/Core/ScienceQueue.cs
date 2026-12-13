using System;
using System.Collections.Generic;

namespace Homestead.Finance.Core
{
    /// <summary>A topic of the science queue: one subject (experiment + place) with the science still to study.</summary>
    public sealed class ScienceTopic
    {
        public string Id;
        public string Title;
        /// <summary>All science that came for this topic, and what is left to study.</summary>
        public double Total, Left;
    }

    /// <summary>
    /// The science department's queue (rules_finance.txt ФН14; todo/finance-module-tz.md, Ф-5): science brought or
    /// transmitted does not go to R&amp;D at once — it waits by topics in the order it came and is credited as the department
    /// studies it (units of science of the department's work). Science of a topic already in the queue joins it and keeps its
    /// place. Science does not spoil. Work with nothing to study is lost (ФН16).
    /// </summary>
    public sealed class ScienceQueue
    {
        public readonly List<ScienceTopic> Topics = new List<ScienceTopic>();

        public double Left
        {
            get
            {
                double s = 0;
                foreach (var t in Topics) s += t.Left;
                return s;
            }
        }

        /// <summary>New science for a topic; non-positive amounts are ignored.</summary>
        public void Add(string id, string title, double amount)
        {
            if (!(amount > 0) || string.IsNullOrEmpty(id)) return;
            foreach (var t in Topics)
                if (t.Id == id)
                {
                    t.Total += amount;
                    t.Left += amount;
                    return;
                }
            Topics.Add(new ScienceTopic { Id = id, Title = title ?? id, Total = amount, Left = amount });
        }

        /// <summary>
        /// Study <paramref name="units"/> of science in queue order. Returns the science credited (≤ units); topics finished
        /// go to <paramref name="completed"/> and leave the queue.
        /// </summary>
        public double Study(double units, List<ScienceTopic> completed)
        {
            double credited = 0;
            int i = 0;
            while (units > 1e-12 && i < Topics.Count)
            {
                var t = Topics[i];
                double take = Math.Min(units, t.Left);
                t.Left -= take;
                units -= take;
                credited += take;
                if (t.Left <= 1e-9)
                {
                    t.Left = 0;
                    completed?.Add(t);
                    Topics.RemoveAt(i);
                }
                else
                    i++;
            }
            return credited;
        }
    }
}
