using System;
using System.Collections.Generic;

namespace Homestead.Finance.Core
{
    /// <summary>A building upgrade in the construction department's queue (or a <see cref="SiteJob"/>).</summary>
    public class BuildingJob
    {
        /// <summary>Facility id (SpaceCenter/VehicleAssemblyBuilding...) and its short name for texts; a <see cref="SiteJob"/> — its
        /// own id in the queue («site:3») and its title.</summary>
        public string FacilityId, Name;
        /// <summary>1-based level the upgrade leads to.</summary>
        public int ToLevel;
        /// <summary>Price of the upgrade (UpgradeableFacility.GetUpgradeCost at the time it was queued), funds.</summary>
        public double Price;
        /// <summary>Work of the upgrade and what is left, tonnes (1 point of the department = 1 t a day).</summary>
        public double Total, Left;
        /// <summary>The work is done; the level is set when the building is loaded (Space Center).</summary>
        public bool Done;
    }

    /// <summary>
    /// What the construction department puts up on Kerbin's surface (rules_finance.txt ФН42, ФН43, ФН46; Ф-19): a depot at a point, or a
    /// module of a colony at a depot — by its kerbals alone, no ship. Paid when it is queued (<see cref="Paid"/>; a cancel before it
    /// stands gives it back); its work is its mass, t, and the slab's before it, from the pool of the buildings. The slab cast, it sets
    /// (<see cref="SetUT"/>) while the department works on the jobs after it. The work done, it stands up when its place takes it
    /// (the depot's sums close) — till then it waits, <see cref="Why"/>.
    /// </summary>
    public sealed class SiteJob : BuildingJob
    {
        public const string IdPrefix = "site:";

        /// <summary>A depot to found; else a module of the depot <see cref="Body"/>:<see cref="Biome"/>.</summary>
        public bool IsDepot;
        /// <summary>The body; the depot's name in the registry (a module), or the real biome of the point (a depot).</summary>
        public string Body, Biome;
        /// <summary>A depot: its point, and that it is the Space Center's own (named as a vessel on its pads names it, no point).</summary>
        public double Lat, Lon;
        public bool Center;
        /// <summary>The part (the game's dotted name), its mass and a module's recipe.</summary>
        public string Part, RecipeKey = "";
        public double MassT;
        /// <summary>Funds the queueing took, and the concrete of the slab in them, t (0 — no slab).</summary>
        public double Paid, SlabT;
        /// <summary>The slab's share of <see cref="BuildingJob.Total"/>, t of work; how long it sets, s; the UT it has set (-1 — not cast yet).</summary>
        public double SlabWork, SetSeconds, SetUT = -1;
        /// <summary>The way of the module's waste the player picked (a waste plan's signature), or "".</summary>
        public string Waste = "";

        /// <summary>Not saved: why it does not stand up, its work done, or cannot at all (its part gone from the game), for the player;
        /// null — not tried yet, nothing wrong.</summary>
        public string Why;
        /// <summary>Not saved: the reason is the depot's sums (with the others that wait there it may stand).</summary>
        public bool BySums;
        /// <summary>The player was told that it waits.</summary>
        public bool Told;

        public bool SlabToCast => SlabWork > 0 && SetUT < 0;
        /// <summary>The slab's work left, t.</summary>
        public double SlabLeft => SlabToCast ? Math.Max(0, SlabWork - (Total - Left)) : 0;
        public bool Setting(double now) => SlabWork > 0 && SetUT > now;
    }

    /// <summary>
    /// The construction department's queue (rules_finance.txt ФН15; todo/finance-module-tz.md, Ф-6): the upgrade button puts
    /// a building into the queue, money is not taken (the department's sum pays). Work of a level in tonnes = price ÷
    /// (point price ÷ month days), so at a sum not above the norm 1 fund of the sum builds 1 fund of the price. The queue goes
    /// in order; the player can move a job up. One job per building. What the department puts up on Kerbin's surface stands in the same
    /// queue (ФН42: one pool with the buildings) — <see cref="SiteJob"/>.
    /// </summary>
    public sealed class BuildingQueue
    {
        public readonly List<BuildingJob> Jobs = new List<BuildingJob>();

        public static double WorkTonnes(FinanceModel m, double price) =>
            Math.Max(0, price) / (m[Dept.Construction].PointPrice / m.MonthDays);

        public bool Has(string facilityId) => Jobs.Exists(j => j.FacilityId == facilityId);

        /// <summary>Queue an upgrade; null when the building is already in the queue.</summary>
        public BuildingJob Add(FinanceModel m, string facilityId, string name, int toLevel, double price)
        {
            if (string.IsNullOrEmpty(facilityId) || Has(facilityId)) return null;
            double w = WorkTonnes(m, price);
            var j = new BuildingJob { FacilityId = facilityId, Name = name ?? facilityId, ToLevel = toLevel, Price = price, Total = w, Left = w };
            if (w <= 0) j.Done = true;
            Jobs.Add(j);
            return j;
        }

        /// <summary>The number of the last <see cref="SiteJob"/> queued in this game (saved): an id never comes again.</summary>
        public int LastSite;

        /// <summary>A job of the save (one kept unread too): its number is taken.</summary>
        public void SeenSite(string id)
        {
            if (id != null && id.StartsWith(SiteJob.IdPrefix, StringComparison.Ordinal)
                && int.TryParse(id.Substring(SiteJob.IdPrefix.Length), out int n) && n > LastSite)
                LastSite = n;
        }

        /// <summary>Queue what the department puts up on Kerbin (its place, part, masses and money set by the caller): its work — its
        /// mass and the slab's.</summary>
        public SiteJob AddSite(SiteJob j)
        {
            j.FacilityId = SiteJob.IdPrefix + ++LastSite;
            j.Price = j.Paid;
            j.SlabWork = Math.Max(0, j.SlabWork);
            j.Total = j.Left = Math.Max(0, j.MassT) + j.SlabWork;
            if (j.Total <= 0) j.Done = true;
            Jobs.Add(j);
            return j;
        }

        /// <summary>Build with <paramref name="tonnes"/> of work in queue order; returns the work used. Jobs whose work
        /// ends go to <paramref name="finished"/> (marked Done, still in the queue until the level is set — or until it stands up, a
        /// <see cref="SiteJob"/>). A job whose slab sets at <paramref name="now"/> takes none: the work goes to the next.</summary>
        public double Build(double tonnes, List<BuildingJob> finished, double now = 0)
        {
            double used = 0;
            foreach (var j in Jobs)
            {
                if (tonnes <= 1e-12) break;
                if (j.Done) continue;
                var site = j as SiteJob;
                if (site != null && site.Setting(now)) continue;
                bool slab = site != null && site.SlabToCast;
                double take = Math.Min(tonnes, slab ? site.SlabLeft : j.Left);
                j.Left -= take;
                tonnes -= take;
                used += take;
                if (slab && site.SlabLeft <= 1e-9)
                {
                    site.SetUT = now + Math.Max(0, site.SetSeconds);
                    continue;   // it sets: the module's work begins after
                }
                if (j.Left <= 1e-9)
                {
                    j.Left = 0;
                    j.Done = true;
                    finished?.Add(j);
                }
            }
            return used;
        }

        /// <summary>Move the job of a building one place up (ФН15: the queue has priorities).</summary>
        public bool MoveUp(string facilityId)
        {
            int i = Jobs.FindIndex(j => j.FacilityId == facilityId);
            if (i <= 0) return false;
            var j0 = Jobs[i];
            Jobs[i] = Jobs[i - 1];
            Jobs[i - 1] = j0;
            return true;
        }

        public bool Remove(string facilityId) => Jobs.RemoveAll(j => j.FacilityId == facilityId) > 0;

        /// <summary>The player cancels an upgrade (ФН15, Ф40 = А): the line leaves, the work done on it is lost, no money
        /// moves (none was taken when it was queued). A job built and waiting for the building's level is not cancelled.
        /// Returns the cancelled job, or null when there is none or it is built.</summary>
        public BuildingJob Cancel(string facilityId)
        {
            var j = Jobs.Find(x => x.FacilityId == facilityId);
            if (j == null || j.Done) return null;
            Jobs.Remove(j);
            return j;
        }

        /// <summary>Work from <paramref name="now"/> to the first job that ends, t (for the autopause): a job whose slab sets takes none,
        /// one with a slab to cast takes the slab's and lets the next ones work; -1 — none ends by work alone.</summary>
        public double WorkToFirst(double now)
        {
            double sum = 0;
            foreach (var j in Jobs)
            {
                if (j.Done) continue;
                var site = j as SiteJob;
                if (site != null && site.Setting(now)) continue;
                if (site == null || !site.SlabToCast) return sum + j.Left;
                sum += site.SlabLeft;
            }
            return -1;
        }

        /// <summary>A slab is to be cast or sets: the queue does not end by its work alone.</summary>
        public bool SlabsAhead(double now) => Jobs.Exists(j => !j.Done && j is SiteJob s && (s.SlabToCast || s.Setting(now)));

        /// <summary>The work done on a job so far, tonnes.</summary>
        public static double WorkDone(BuildingJob j) => j == null ? 0 : Math.Max(0, j.Total - j.Left);
    }
}
