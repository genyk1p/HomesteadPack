using System;
using System.Collections.Generic;

namespace Homestead.Colonies.Core
{
    /// <summary>One step of a resource (ECONOMY.md, section 3; А1): a whole number of a depot is one step a day.</summary>
    public struct StepInfo
    {
        /// <summary>Mass of one step, kg.</summary>
        public double StepKg;
        /// <summary>Units of the game's resource in one step (1, except the absurdly big ones: EnrichedUranium 0.0001...).</summary>
        public double StepOfUnit;
    }

    /// <summary>A vein (Economy/Units.cfg, VEIN).</summary>
    public struct VeinInfo
    {
        /// <summary>Kg a day of one point of the vein (7т: 0.1 t; xenon ×0.0001, 7к).</summary>
        public double KgPerPoint;
        /// <summary>The vein's own step, kg — a vein whose resource has no step in the model (Air, Nitrogen, Ammonia: one point,
        /// Y-16 в); 0 — the step of the resource.</summary>
        public double StepKg;
        /// <summary>The map's harvest types the vein is taken from (KSP's HarvestTypes names; Y-16 б: Nitrogen only from the
        /// ground, its air is the body's ATMOSPHERE vein); null or empty — every type a survey looks at.</summary>
        public string[] HarvestTypes;
    }

    /// <summary>A vein of a whole body, not of a map: so many steps a day of the resource's vein at every depot of the body whose
    /// survey looks at <see cref="From"/> — the same in every biome (tools/gen_economy.py writes the steps). Economy/Units.cfg
    /// ATMOSPHERE — the air of the body (Y-16 а: 100 t a day in the recipe's steps, From Atmospheric); REGOLITH — He-3 of its
    /// regolith (ВЭ2 = Б: 1 000 points = 100 t a day in the recipe's steps, rounded down; From Planetary). Not in orbit: an
    /// orbital survey looks at Exospheric only.</summary>
    public struct BodyVein
    {
        public string Body;
        public string Resource;
        public int Steps;
        /// <summary>The harvest type (KSP's HarvestTypes name) a survey must look at to find it.</summary>
        public string From;
    }

    /// <summary>
    /// The steps of the economy model (Economy/Units.cfg, written by tools/gen_economy.py from resources_out.csv), the veins — kg of
    /// a point (7т: 0.1 t a day; xenon ×0.0001, 7к), a vein's own step, the map types it comes from — and the veins of whole bodies
    /// (the air, Y-16; He-3 of the regolith, ВЭ2). Pure: the game reads the config into it (Colonies/Units.cs). A resource without
    /// a step — the abstract ones (Power, Habitation, crew points...), veins, a name the model does not know — has no mass: routes
    /// do not carry it.
    /// </summary>
    public sealed class StepTable
    {
        readonly Dictionary<string, StepInfo> _steps;
        readonly Dictionary<string, VeinInfo> _veins;
        readonly List<BodyVein> _bodyVeins;

        /// <summary>Lines of the config that could not be read (Colonies/Units.cs): a survey with any of them would mark a biome
        /// surveyed without a vein for good (А3), so it is refused (Homestead_DepotModule).</summary>
        public IList<string> Unread { get; }

        public StepTable(IDictionary<string, StepInfo> steps, IDictionary<string, double> veinKgPerPoint)
            : this(steps, ToVeins(veinKgPerPoint), null, null)
        {
        }

        public StepTable(IDictionary<string, StepInfo> steps, IDictionary<string, VeinInfo> veins, IEnumerable<BodyVein> bodyVeins,
                         IEnumerable<string> unread)
        {
            _steps = new Dictionary<string, StepInfo>(steps ?? new Dictionary<string, StepInfo>());
            _veins = new Dictionary<string, VeinInfo>(veins ?? new Dictionary<string, VeinInfo>());
            _bodyVeins = new List<BodyVein>(bodyVeins ?? new BodyVein[0]);
            Unread = new List<string>(unread ?? new string[0]).AsReadOnly();
        }

        static Dictionary<string, VeinInfo> ToVeins(IDictionary<string, double> kgPerPoint)
        {
            var veins = new Dictionary<string, VeinInfo>();
            if (kgPerPoint != null)
                foreach (var v in kgPerPoint)
                    veins[v.Key] = new VeinInfo { KgPerPoint = v.Value };
            return veins;
        }

        public static readonly StepTable Empty = new StepTable(null, null);

        public int Count => _steps.Count;

        public bool TryGet(string resource, out StepInfo info)
        {
            info = default(StepInfo);
            return resource != null && _steps.TryGetValue(resource, out info) && info.StepKg > 0;
        }

        /// <summary>Mass of so many steps, kg; null — the resource has no step (routes do not carry it).</summary>
        public double? MassKg(string resource, int steps)
        {
            if (!TryGet(resource, out var info))
                return null;
            return steps * info.StepKg;
        }

        /// <summary>Kg of the cargo of a route: every resource's steps times its step. A resource without a step adds nothing
        /// (it cannot get on a route: Route.AddResource refuses it).</summary>
        public double CargoKg(IEnumerable<KeyValuePair<string, int>> cargo)
        {
            double kg = 0;
            if (cargo == null)
                return kg;
            foreach (var c in cargo)
                kg += MassKg(c.Key, c.Value) ?? 0;
            return kg;
        }

        public bool HasVein(string resource) => resource != null && _veins.ContainsKey(resource);

        /// <summary>The step of a vein, kg: its own (a vein whose resource has no step), else the resource's.</summary>
        public bool TryVeinStepKg(string resource, out double stepKg)
        {
            stepKg = 0;
            if (resource == null || !_veins.TryGetValue(resource, out var vein))
                return false;
            if (vein.StepKg > 0)
            {
                stepKg = vein.StepKg;
                return true;
            }
            if (!TryGet(resource, out var info))
                return false;
            stepKg = info.StepKg;
            return true;
        }

        /// <summary>Y-16 б: the map's vein of this resource is taken from this harvest type (HarvestTypes name). A resource
        /// without a VEIN entry — true here (VeinSteps refuses it).</summary>
        public bool VeinTakenFrom(string resource, string harvestType)
        {
            if (resource == null || !_veins.TryGetValue(resource, out var vein) || vein.HarvestTypes == null || vein.HarvestTypes.Length == 0)
                return true;
            return Array.IndexOf(vein.HarvestTypes, harvestType) >= 0;
        }

        /// <summary>The veins of the whole <paramref name="body"/> (its internal name) a survey looking at
        /// <paramref name="harvestType"/> (KSP's HarvestTypes name) finds; empty — none.</summary>
        public List<BodyVein> VeinsOfBody(string body, string harvestType)
        {
            return _bodyVeins.FindAll(a => a.Body == body && a.From == harvestType);
        }

        /// <summary>Bodies of the veins of whole bodies (to check them against the game's bodies once).</summary>
        public IEnumerable<string> BodyVeinBodies()
        {
            var seen = new HashSet<string>();
            foreach (var a in _bodyVeins)
                if (seen.Add(a.Body))
                    yield return a.Body;
        }

        /// <summary>Map veins of <paramref name="allowed"/> a survey could not measure: no VEIN entry or no step. A survey with
        /// any of them would mark the biome surveyed with that vein missing for good (А3: later bases share it).</summary>
        public List<string> MissingVeins(IEnumerable<string> allowed)
        {
            var missing = new List<string>();
            if (allowed == null)
                return missing;
            foreach (var r in allowed)
            {
                if (!TryVeinStepKg(r, out _))
                    missing.Add(r);
            }
            return missing;
        }

        /// <summary>
        /// Steps a day of a map vein worth so many points (А3, 7т: a point is kgPerPoint a day), rounded down — a vein is what the
        /// depot gets, an output (R3A-9). -1 — the resource has no vein entry or no step: the survey does not take it.
        /// </summary>
        public int VeinSteps(string resource, int points)
        {
            if (!TryVeinStepKg(resource, out var stepKg))
                return -1;
            if (points <= 0)
                return 0;
            var steps = Math.Floor(points * _veins[resource].KgPerPoint / stepKg + 1e-9);
            return steps >= int.MaxValue ? int.MaxValue : (int)steps;
        }
    }
}
