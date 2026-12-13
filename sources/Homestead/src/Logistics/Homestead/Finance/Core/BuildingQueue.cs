using System;
using System.Collections.Generic;

namespace Homestead.Finance.Core
{
    /// <summary>A building upgrade in the construction department's queue.</summary>
    public sealed class BuildingJob
    {
        /// <summary>Facility id (SpaceCenter/VehicleAssemblyBuilding...) and its short name for texts.</summary>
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
    /// The construction department's queue (rules_finance.txt ФН15; todo/finance-module-tz.md, Ф-6): the upgrade button puts
    /// a building into the queue, money is not taken (the department's sum pays). Work of a level in tonnes = price ÷
    /// (point price ÷ month days), so at a sum not above the norm 1 fund of the sum builds 1 fund of the price. The queue goes
    /// in order; the player can move a job up. One job per building.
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

        /// <summary>Build with <paramref name="tonnes"/> of work in queue order; returns the work used. Jobs whose work
        /// ends go to <paramref name="finished"/> (marked Done, still in the queue until the level is set).</summary>
        public double Build(double tonnes, List<BuildingJob> finished)
        {
            double used = 0;
            foreach (var j in Jobs)
            {
                if (tonnes <= 1e-12) break;
                if (j.Done) continue;
                double take = Math.Min(tonnes, j.Left);
                j.Left -= take;
                tonnes -= take;
                used += take;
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

        /// <summary>The work done on a job so far, tonnes.</summary>
        public static double WorkDone(BuildingJob j) => j == null ? 0 : Math.Max(0, j.Total - j.Left);
    }
}
