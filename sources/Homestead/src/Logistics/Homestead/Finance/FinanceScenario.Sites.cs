using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Finance.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// What the construction department puts up on Kerbin's surface, in the save (Ф-19; ФН42): a JOB of BUILDING_QUEUE with
    /// «facility = site:N» — its work as a building's, and SITE { kind = depot | module; body; biome; part; recipe; mass; paid; slab;
    /// slabWork; setFor; setAt; waste; told; [depot:] lat; lon; center }. A SITE that does not read is kept as it is and written back:
    /// its money is paid. The rest — HomeSites.Sites.
    /// </summary>
    public partial class FinanceScenario
    {
        /// <summary>The journal's article of the department's work on Kerbin: the price at the queueing, its return at a cancel.</summary>
        public const string SiteArticle = "kerbin_site";

        const string SiteNode = "SITE";
        readonly List<ConfigNode> unreadSites = new List<ConfigNode>();

        void LoadSite(ConfigNode job)
        {
            string why = null;
            var n = job.GetNode(SiteNode);
            var j = new SiteJob { FacilityId = job.GetValue("facility"), Name = job.GetValue("name") ?? "" };
            job.TryGetValue("done", ref j.Done);
            bool Num(ConfigNode from, string key, out double v)
            {
                if (double.TryParse(from.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v)
                    && !double.IsInfinity(v)) return true;
                why = $"{key} «{from.GetValue(key)}»";
                return false;
            }
            if (n == null) why = "no " + SiteNode;
            else
            {
                string kind = n.GetValue("kind");
                j.IsDepot = kind == "depot";
                j.Body = n.GetValue("body");
                j.Biome = n.GetValue("biome");
                j.Part = n.GetValue("part");
                j.RecipeKey = n.GetValue("recipe") ?? "";
                j.Waste = n.GetValue("waste") ?? "";
                n.TryGetValue("told", ref j.Told);
                n.TryGetValue("center", ref j.Center);
                if (kind != "depot" && kind != "module") why = $"kind «{kind}»";
                else if (string.IsNullOrEmpty(j.Body) || string.IsNullOrEmpty(j.Biome) || string.IsNullOrEmpty(j.Part)) why = "no body, biome or part";
                else if (Num(job, "total", out j.Total) && Num(job, "left", out j.Left) && Num(n, "mass", out j.MassT) && Num(n, "paid", out j.Paid)
                         && Num(n, "slab", out j.SlabT) && Num(n, "slabWork", out j.SlabWork) && Num(n, "setFor", out j.SetSeconds)
                         && Num(n, "setAt", out j.SetUT) && (!j.IsDepot || Num(n, "lat", out j.Lat) && Num(n, "lon", out j.Lon))
                         && (j.Paid < 0 || j.Left < 0 || j.Left > j.Total + 1e-6))
                    why = $"paid {j.Paid}, left {j.Left} of {j.Total}";
            }
            if (why != null)
            {
                unreadSites.Add(job.CreateCopy());
                Debug.LogError($"[Homestead] finance: {j.FacilityId} «{j.Name}» of the construction department's queue not read ({why}) — kept in " +
                               "the save as it is, it is not built");
                return;
            }
            j.Price = j.Paid;
            Buildings.Jobs.Add(j);
        }

        static void SaveSite(SiteJob j, ConfigNode job)
        {
            string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            var n = job.AddNode(SiteNode);
            n.AddValue("kind", j.IsDepot ? "depot" : "module");
            n.AddValue("body", j.Body);
            n.AddValue("biome", j.Biome);
            n.AddValue("part", j.Part);
            n.AddValue("recipe", j.RecipeKey ?? "");
            n.AddValue("mass", R(j.MassT));
            n.AddValue("paid", R(j.Paid));
            n.AddValue("slab", R(j.SlabT));
            n.AddValue("slabWork", R(j.SlabWork));
            n.AddValue("setFor", R(j.SetSeconds));
            n.AddValue("setAt", R(j.SetUT));
            n.AddValue("waste", j.Waste ?? "");
            n.AddValue("told", j.Told);
            if (!j.IsDepot) return;
            n.AddValue("lat", R(j.Lat));
            n.AddValue("lon", R(j.Lon));
            n.AddValue("center", j.Center);
        }

        /// <summary>Takes the price of <paramref name="j"/> and queues it. Null — queued; else why not (nothing taken).</summary>
        internal string QueueSite(SiteJob j)
        {
            string why = YardPay(j.Paid, j.Name, SiteArticle);
            if (why != null) return why;
            Buildings.AddSite(j);
            Autopause.Autopauses.Changed = true;
            return null;
        }

        /// <summary>The job leaves the queue, its price is given back. False — there is no money in this game (nothing changed).</summary>
        internal bool CancelSite(SiteJob j)
        {
            if (!YardRefund(j.Paid, j.Name, SiteArticle)) return false;
            DropSite(j);
            return true;
        }

        /// <summary>The job leaves the queue: it stands, or it is cancelled.</summary>
        internal void DropSite(SiteJob j)
        {
            bool hadWork = Buildings.Jobs.Exists(x => !x.Done);
            Buildings.Jobs.Remove(j);
            Autopause.Autopauses.Changed = true;
            CheckIdle(Dept.Construction, hadWork, Buildings.Jobs.Exists(x => !x.Done));
        }

        /// <summary>A line of the month's report: what was finished.</summary>
        internal void NoteDone(string text) => DoneThisMonth.Add(text);
    }
}
