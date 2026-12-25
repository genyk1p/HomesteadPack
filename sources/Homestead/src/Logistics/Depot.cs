using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Colonies;
using UnityEngine;

namespace Homestead
{
    public class Depot : IDepot
    {
        protected Dictionary<string, IResourceStream> _resourceStreams = new Dictionary<string, IResourceStream>();
        protected static readonly string _depotNodeName = "DEPOT";
        protected static readonly string _streamNodeName = "RESOURCE";
        /// <summary>Kerbals settled into this node (Ф-18, ФН50): the names list, in the order they came.</summary>
        readonly List<Resident> _residents = new List<Resident>();
        /// <summary>RESIDENT nodes of the save that did not read: saved back as they were, never dropped.</summary>
        readonly List<ConfigNode> _unreadResidents = new List<ConfigNode>();

        readonly Dictionary<string, int> _needs = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>А8: what this node holds for the kerbals of its settlement (Colonies/Settlements), steps a day by stream — a part of the
        /// stream's Outgoing; only above 0.</summary>
        public IReadOnlyDictionary<string, int> Needs => _needs;

        /// <summary>The steps of <paramref name="stream"/> held for the settlement's kerbals; the stream itself is the caller's.</summary>
        public void SetNeed(string stream, int steps)
        {
            if (steps > 0) _needs[stream] = steps;
            else _needs.Remove(stream);
        }

        public string Body { get; private set; }
        public string Biome { get; private set; }
        public bool IsEstablished { get; private set; } = false;
        public bool IsSurveyed { get; private set; } = false;

        /// <summary>
        /// А3: the veins of a biome are one for all its bases — this is «body|real biome» (DepotRewardRules.BiomeKey) of the
        /// survey that gave this depot its veins; depots of one key hold the same vein stream objects (the registry links them,
        /// ScenarioPersister.ShareVeins), so a harvester of any of them takes from the one vein. Empty — surveyed before 0.8.0 or
        /// not surveyed: the depot's veins are its own.
        /// </summary>
        public string VeinKey { get; private set; } = string.Empty;

        /// <summary>Б16: the orbital node's anchor (Colonies/Core/OrbitBand), m; 0 — none.</summary>
        public double AnchorRadius { get; private set; }

        /// <summary>The radiation level of an orbital node (этап 8.2, И3): counted once when it gets its anchor, by the worst height
        /// of its band; null — none yet (counted at the next scene with Kerbalism, Radiation/RadiationSites.CatchUp).</summary>
        public Homestead.Radiation.Core.SiteRadiation Radiation { get; set; }

        /// <summary>The light for solar stations (этап 5, Д2–Д5) of an orbital node (by its band, when it gets its anchor) or of a
        /// surface depot without a base (at the first solar station connected there); a base keeps its own (BaseSite.Solar). Null —
        /// none yet (Solar/SolarSites).</summary>
        public Homestead.Solar.Core.SiteSolar Solar { get; set; }

        /// <summary>Д5 (ТЗ 6.7 в): the kW of the stations an older light of this place joined, kept when that light was dropped
        /// (sol_prev_*); null — none dropped.</summary>
        public Homestead.Solar.Core.SolarPrev SolarPrev { get; set; }

        /// <summary>sol_prev_* of the save that did not read: written back as they were (the old light is dropped already — they
        /// cannot be counted again).</summary>
        Dictionary<string, string> _unreadSolarPrev;

        /// <summary>The kW of an old light's stations are kept here, read or not: a later drop must not write over them.</summary>
        public bool HasSolarPrev => SolarPrev != null || _unreadSolarPrev != null;

        readonly List<Homestead.Solar.Core.SolarStationRecord> _solarStations = new List<Homestead.Solar.Core.SolarStationRecord>();
        /// <summary>SOLAR_STATION nodes of the save that did not read: saved back as they were.</summary>
        readonly List<ConfigNode> _unreadSolarStations = new List<ConfigNode>();

        /// <summary>Д5 (ТЗ 6.7 б): the solar stations that joined this depot since Homestead 0.8.90, what each gave (Power is kept
        /// only as the sum of the streams).</summary>
        public IList<Homestead.Solar.Core.SolarStationRecord> SolarStations => _solarStations.AsReadOnly();

        /// <summary>A solar station joined (after the depot took its recipe).</summary>
        public void AddSolarStation(string recipe, int power, double ut) =>
            _solarStations.Add(new Homestead.Solar.Core.SolarStationRecord { Recipe = recipe, Power = power, Ut = ut });

        readonly List<Homestead.Valve.Core.ModuleRecord> _modules = new List<Homestead.Valve.Core.ModuleRecord>();
        /// <summary>NODE_MODULE nodes of the save that did not read: saved back as they were.</summary>
        readonly List<ConfigNode> _unreadModules = new List<ConfigNode>();

        /// <summary>The modules that joined this node (ОВ14: since 0.8.136 — the debt valve's list, Valve/DebtValve), in the order
        /// they came.</summary>
        public IList<Homestead.Valve.Core.ModuleRecord> Modules => _modules.AsReadOnly();

        /// <summary>A module joined (after the depot took its recipe): its record, its number given here.</summary>
        public void AddModule(Homestead.Valve.Core.ModuleRecord r)
        {
            r.Id = _modules.Select(m => m.Id).DefaultIfEmpty(0).Max() + 1;
            _modules.Add(r);
        }

        public bool RemoveModule(Homestead.Valve.Core.ModuleRecord r) => _modules.Remove(r);

        /// <summary>Д5: the record of a solar station of this recipe and power goes with its module (the latest of them); false —
        /// none such.</summary>
        public bool RemoveSolarStation(string recipe, int power)
        {
            int at = _solarStations.FindLastIndex(s => s.Recipe == recipe && s.Power == power);
            if (at < 0) return false;
            _solarStations.RemoveAt(at);
            return true;
        }

        /// <summary>The camp's counter (stage 7, Р5), t: the mass of the modules of camp types that joined this node — it only grows
        /// (the debt valve, a dismantling, a move do not lower it), the switch «Стройка базы» on or off
        /// (Construction/CampSites.Count). A node of a save before 0.8.77 starts at 0: it does not remember its modules (CampOld).</summary>
        public double CampT { get; set; }

        /// <summary>The node existed before 0.8.77: its modules of then are not in <see cref="CampT"/>.</summary>
        public bool CampOld { get; private set; }

        /// <summary>The counter missed modules (rules unread at a joining, an unreadable save value): the planner says so.</summary>
        public void MarkCampOld() => CampOld = true;

        public void Anchor(double radiusM)
        {
            if (AnchorRadius <= 0 && radiusM > 0 && !double.IsInfinity(radiusM))
                AnchorRadius = radiusM;
        }

        public Depot(string body, string biome)
        {
            Body = body;
            Biome = biome;
        }

        /// <summary>
        /// Don't use this constructor. It's used only for the persistence layer.
        /// </summary>
        public Depot()
        {
        }

        private Dictionary<string, int> CheckForMissingResources(string resourceName, int quantity)
        {
            var missingResources = new Dictionary<string, int>();

            return missingResources;
        }

        public void Establish()
        {
            // Once a depot is established, it should never be unestablished
            //  So that's why IsEstablished has a private setter
            IsEstablished = true;
        }

        public List<IResourceStream> GetResources()
        {
            return _resourceStreams.Select(s => s.Value).ToList();
        }

        public IReadOnlyList<Resident> Residents => _residents;

        public void AddResident(Resident resident)
        {
            if (resident != null)
                _residents.Add(resident);
        }

        /// <summary>He left the node (Colonies/Unsettling); his streams are the caller's.</summary>
        public bool RemoveResident(Resident resident) => _residents.Remove(resident);

        public NegotiationResult Negotiate(IRecipe recipe)
        {
            return Negotiate(recipe.InputIngredients, recipe.OutputIngredients);
        }

        /// <summary>
        /// Use this method to negotiate multiple recipes at the same time.
        /// </summary>
        /// <param name="recipes"></param>
        /// <returns></returns>
        public NegotiationResult Negotiate(List<IRecipe> recipes)
        {
            // Our goal is to reduce everything down to a single recipe
            // Start by combining all the ins and outs
            var inputIngredients = recipes
                .SelectMany(r => r.InputIngredients)
                .GroupBy(g => g.Key)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Value));
            var outputIngredients = recipes
                .SelectMany(r => r.OutputIngredients)
                .GroupBy(g => g.Key)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Value));

            // Reduce all ingredients down so that resources only appear once
            //   as either an input or an output
            var inputArray = inputIngredients.ToArray();
            var offsets = new Dictionary<string, int>();
            for (int i = 0; i < inputArray.Length; i++)
            {
                var input = inputArray[i];
                var resourceName = input.Key;
                var inputQuantity = input.Value;
                if (outputIngredients.ContainsKey(resourceName))
                {
                    var outputQuantity = outputIngredients[input.Key];
                    if (inputQuantity > outputQuantity)
                    {
                        inputIngredients[resourceName] -= outputQuantity;
                        outputIngredients.Remove(resourceName);
                        offsets.Add(resourceName, outputQuantity);
                    }
                    else
                    {
                        outputIngredients[resourceName] -= inputQuantity;
                        inputIngredients.Remove(resourceName);
                        offsets.Add(resourceName, inputQuantity);
                    }
                }
            }

            Homestead.Roads.RoadPosts.YardComes(this, inputIngredients, outputIngredients.Keys);
            // Now just proceed as if we're negotiating a single recipe!
            var recipe = new Recipe(inputIngredients, outputIngredients);
            var result = Negotiate(recipe);
            if (result is FailedNegotiationResult)
            {
                return result;
            }
            else
            {
                // Add our offsets to the depot just so we can have a full accounting of all the ins and outs
                var inputResult = NegotiateProvider(offsets);
                var outputResult = NegotiateConsumer(offsets);
                if (inputResult is FailedNegotiationResult || outputResult is FailedNegotiationResult)
                {
                    Debug.LogError(string.Format("[Homestead] {0}: Failed to log offsets with the depot.", GetType().Name));
                }

                return result;
            }
        }

        public NegotiationResult Negotiate(Dictionary<string, int> consumedResources, Dictionary<string, int> providedResources)
        {
            var consumerResult = NegotiateConsumer(consumedResources);

            if (consumerResult is FailedNegotiationResult)
                return consumerResult;

            return NegotiateProvider(providedResources);
        }

        public NegotiationResult NegotiateProvider(Dictionary<string, int> providedResources)
        {
            // If any of the quantities are negative, make sure that they won't break consumer dependencies
            var negativeResources = providedResources
                .Where(r => r.Value < 0);
            if (negativeResources.Any())
            {
                var brokenDependencies = new List<string>();
                foreach (var resource in negativeResources)
                {
                    var resourceName = resource.Key;
                    if (!_resourceStreams.ContainsKey(resourceName))
                    {
                        brokenDependencies.Add(resourceName);
                        continue;
                    }

                    var removedQuantity = resource.Value;  // this will be a negative value
                    var stream = _resourceStreams[resourceName];
                    if (stream.Available + removedQuantity < 0)
                    {
                        brokenDependencies.Add(resourceName);
                    }

                    if (brokenDependencies.Any())
                        return new BrokenNegotiationResult(brokenDependencies);
                }
            }

            foreach (var resource in providedResources)
            {
                IResourceStream stream;
                if (_resourceStreams.ContainsKey(resource.Key))
                {
                    stream = _resourceStreams[resource.Key];
                }
                else
                {
                    stream = new ResourceStream(resource.Key);
                    _resourceStreams.Add(resource.Key, stream);
                }

                stream.Incoming += resource.Value;

                // Sanity check
                if (stream.Incoming < 0)
                    stream.Incoming = 0;
            }

            return new OkNegotiationResult();
        }

        public NegotiationResult NegotiateConsumer(Dictionary<string, int> consumedResources)
        {
            var missingResources = new Dictionary<string, int>();
            foreach (var resource in consumedResources)
            {
                var resourceName = resource.Key;
                // Make sure we actually have the requested resource
                if (!_resourceStreams.ContainsKey(resourceName))
                {
                    missingResources.Add(resourceName, resource.Value);
                }
                // Make sure we have enough of the requested resource
                else if (_resourceStreams[resourceName].Available < resource.Value)
                {
                    var stream = _resourceStreams[resourceName];
                    missingResources.Add(resourceName, resource.Value - stream.Available);
                }
            }

            if (missingResources.Count() > 0)
            {
                return new FailedNegotiationResult(missingResources);
            }

            // We have the necessary resources, so proceed with negotiation
            foreach (var resource in consumedResources)
            {
                var stream = _resourceStreams[resource.Key];
                stream.Outgoing += resource.Value;
                if (stream.Outgoing < 0)
                    stream.Outgoing = 0;
            }

            return new OkNegotiationResult();
        }

        public void OnLoad(ConfigNode node)
        {
            Body = node.GetValue("Body");
            Biome = node.GetValue("Biome");
            bool isEstablished = false;
            node.TryGetValue("IsEstablished", ref isEstablished);
            IsEstablished = isEstablished;
            bool isSurveyed = false;
            node.TryGetValue("IsSurveyed", ref isSurveyed);
            IsSurveyed = isSurveyed;
            VeinKey = node.GetValue("VeinKey") ?? string.Empty;
            // Б16, optional: a depot of a save before 0.8.60 has none (anchored at its first suitable connection)
            double anchor = 0;
            if (node.TryGetValue("AnchorRadius", ref anchor) && anchor > 0 && !double.IsInfinity(anchor))
                AnchorRadius = anchor;
            else if (node.HasValue("AnchorRadius"))
                UnityEngine.Debug.LogError($"[Homestead] depot {Body}:{Biome}: AnchorRadius «{node.GetValue("AnchorRadius")}» unreadable — " +
                                           "no anchor, the next suitable orbit sets a new one");

            // И3, optional: the node's radiation level (before 0.8.71 none; unreadable — counted again at the catch-up)
            var radBad = new List<string>();
            Radiation = Homestead.Radiation.Core.SiteRadiation.Load(k => node.GetValue(k), radBad);
            if (radBad.Count > 0)
                Debug.LogError($"[Homestead] depot {Body}:{Biome}: radiation level not read ({string.Join(", ", radBad)}) — counted again");
            // Р5, optional: the camp's counter (before 0.8.77 none — 0, the node marked old; unreadable — 0 with an error)
            double camp = 0;
            if (node.HasValue("CampT"))
            {
                if (!node.TryGetValue("CampT", ref camp) || camp < 0 || double.IsNaN(camp) || double.IsInfinity(camp))
                {
                    Debug.LogError($"[Homestead] depot {Body}:{Biome}: CampT «{node.GetValue("CampT")}» unreadable — the camp's counter starts at 0");
                    camp = 0;
                    CampOld = true;
                }
                bool old = false;
                node.TryGetValue("CampOld", ref old);
                CampOld |= old;
            }
            else
                CampOld = IsEstablished;
            CampT = camp;
            // Д3, optional: the light for solar stations (before 0.8.74 none; unreadable — counted again)
            var solBad = new List<string>();
            Solar = Homestead.Solar.Core.SiteSolar.Load(k => node.GetValue(k), solBad);
            if (solBad.Count > 0)
                Debug.LogError($"[Homestead] depot {Body}:{Biome}: the light not read ({string.Join(", ", solBad)}) — counted again");
            // Д5, optional: the kW of the stations an older light joined (since 0.8.90; unreadable — none, said)
            var prevBad = new List<string>();
            SolarPrev = Homestead.Solar.Core.SolarPrev.Load(k => node.GetValue(k), prevBad);
            _unreadSolarPrev = null;
            if (prevBad.Count > 0)
            {
                _unreadSolarPrev = new Dictionary<string, string>();
                foreach (var key in Homestead.Solar.Core.SolarPrev.Keys)
                    if (node.HasValue(key))
                        _unreadSolarPrev[key] = node.GetValue(key);
                Debug.LogError($"[Homestead] depot {Body}:{Biome}: the kW of the old light's stations not read ({string.Join(", ", prevBad)}) — " +
                               "kept in the save as they were; a station without its record would be taken off by the light now");
            }
            // Д5: the solar stations that joined (since 0.8.90); one not read is kept as it was
            _solarStations.Clear();
            _unreadSolarStations.Clear();
            foreach (var st in node.GetNodes(Homestead.Solar.Core.SolarStationRecord.NodeName))
            {
                var bad = new List<string>();
                var rec = Homestead.Solar.Core.SolarStationRecord.Load(k => st.GetValue(k), bad);
                if (rec != null)
                    _solarStations.Add(rec);
                else
                {
                    _unreadSolarStations.Add(st.CreateCopy());
                    Debug.LogError($"[Homestead] depot {Body}:{Biome}: a solar station's record not read ({string.Join(", ", bad)}) — kept as it was in the save");
                }
            }

            // ОВ14: the modules that joined (since 0.8.136); one not read is kept as it was — the valve does not see it
            _modules.Clear();
            _unreadModules.Clear();
            foreach (var mn in node.GetNodes(Homestead.Valve.ModuleNodes.NodeName))
            {
                var rec = Homestead.Valve.ModuleNodes.Load(mn, out string error);
                if (rec == null)
                {
                    _unreadModules.Add(mn.CreateCopy());
                    Debug.LogError($"[Homestead] depot {Body}:{Biome}: a module's record not read ({error}) — kept as it was in the save");
                }
                else if (_modules.Any(m => m.Id == rec.Id))
                    AddModule(rec);   // a record unread for a while: its number went to another meanwhile — a new one
                else
                    _modules.Add(rec);
            }

            // Only RESOURCE nodes are streams (the depot node also holds RESIDENT nodes since Ф-18).
            var streamNodes = node.GetNodes(_streamNodeName);
            foreach (var streamNode in streamNodes)
            {
                var resourceName = streamNode.GetValue("ResourceName");
                if (resourceName != null && !_resourceStreams.ContainsKey(resourceName))
                {
                    var stream = new ResourceStream(resourceName);
                    stream.Incoming = int.Parse(streamNode.GetValue("Incoming"));
                    stream.Outgoing = int.Parse(streamNode.GetValue("Outgoing"));

                    _resourceStreams.Add(resourceName, stream);
                }
            }

            // А8, optional (since 0.9.14): what the node holds for its settlement's kerbals
            _needs.Clear();
            foreach (ConfigNode.Value v in node.GetNode("NEEDS")?.values ?? new ConfigNode.ValueList())
            {
                if (int.TryParse(v.value, out int steps) && steps > 0)
                    _needs[v.name] = steps;
                else
                    Debug.LogError($"[Homestead] depot {Body}:{Biome}: NEEDS {v.name} «{v.value}» not read — it stays taken in the stream, the settlement " +
                                   "will hold it once more");
            }

            _residents.Clear();
            _unreadResidents.Clear();
            foreach (var residentNode in node.GetNodes(Resident.NodeName))
            {
                var bad = new List<string>();
                Resident resident = null;
                try
                {
                    resident = Resident.Load(residentNode, bad);
                }
                catch (Exception e)
                {
                    bad.Add(e.Message);
                }
                if (resident == null)
                {
                    _unreadResidents.Add(residentNode.CreateCopy());
                    Debug.LogError($"[Homestead] {Body}:{Biome}: a resident of the node not read ({string.Join(", ", bad)}) — kept as it was in the save, not in the game");
                    continue;
                }
                if (bad.Count > 0)
                    Debug.LogError($"[Homestead] {Body}:{Biome}: resident {resident.Name}: not read — {string.Join(", ", bad)}; for these the game takes neutral values " +
                                   "(level 0, no reputation mark, no term), the save keeps the node as it was");
                _residents.Add(resident);
            }
        }

        public void OnSave(ConfigNode node)
        {
            var depotNode = node.AddNode(_depotNodeName);
            depotNode.AddValue("Body", Body);
            depotNode.AddValue("Biome", Biome);
            depotNode.AddValue("IsEstablished", IsEstablished);
            depotNode.AddValue("IsSurveyed", IsSurveyed);
            if (!string.IsNullOrEmpty(VeinKey))
                depotNode.AddValue("VeinKey", VeinKey);
            if (AnchorRadius > 0)
                depotNode.AddValue("AnchorRadius", AnchorRadius.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            Radiation?.Save((k, v) => depotNode.AddValue(k, v));
            Solar?.Save((k, v) => depotNode.AddValue(k, v));
            if (SolarPrev != null)
                SolarPrev.Save((k, v) => depotNode.AddValue(k, v));
            else if (_unreadSolarPrev != null)
                foreach (var kv in _unreadSolarPrev)
                    depotNode.AddValue(kv.Key, kv.Value);
            foreach (var st in _solarStations)
            {
                var stNode = depotNode.AddNode(Homestead.Solar.Core.SolarStationRecord.NodeName);
                st.Save((k, v) => stNode.AddValue(k, v));
            }
            foreach (var unread in _unreadSolarStations)
                depotNode.AddNode(unread.CreateCopy());
            foreach (var m in _modules)
                Homestead.Valve.ModuleNodes.Save(m, depotNode);
            foreach (var unread in _unreadModules)
                depotNode.AddNode(unread.CreateCopy());
            depotNode.AddValue("CampT", CampT.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            if (CampOld)
                depotNode.AddValue("CampOld", true);

            if (_resourceStreams.Count > 0)
            {
                foreach (var stream in _resourceStreams)
                {
                    var streamNode = depotNode.AddNode(_streamNodeName);
                    var streamValue = stream.Value;
                    streamNode.AddValue("ResourceName", streamValue.ResourceName);
                    streamNode.AddValue("Incoming", streamValue.Incoming);
                    streamNode.AddValue("Outgoing", streamValue.Outgoing);
                }
            }

            if (_needs.Count > 0)
            {
                var needs = depotNode.AddNode("NEEDS");
                foreach (var kv in _needs) needs.AddValue(kv.Key, kv.Value);
            }

            foreach (var resident in _residents)
            {
                resident.Save(depotNode);
            }
            foreach (var unread in _unreadResidents)
            {
                depotNode.AddNode(unread.CreateCopy());
            }
        }

        public void Survey()
        {
            // Once a biome has been surveyed, it should never be unsurveyed
            //  So that's why IsSurveyed has a private setter
            IsSurveyed = true;
        }

        public static bool IsVein(string resourceName) =>
            resourceName != null && resourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX);

        /// <summary>
        /// А3: join the vein pool of <paramref name="key"/> (its streams by vein name, kept by the registry). A vein of this depot
        /// the pool lacks goes into the pool; a vein the pool has replaces this depot's own stream — when the two differ (a save
        /// edited by hand, two copies of one pool that drifted), the pool keeps the larger Incoming and the larger Outgoing, so
        /// no harvester loses what it holds; a pool vein this depot lacks is added. Afterwards every vein stream of this depot is
        /// the pool's object.
        /// </summary>
        public void ShareVeins(string key, Dictionary<string, IResourceStream> pool)
        {
            VeinKey = key ?? string.Empty;
            foreach (var own in _resourceStreams.Values.Where(s => IsVein(s.ResourceName)).ToList())
            {
                if (!pool.TryGetValue(own.ResourceName, out var shared))
                {
                    pool[own.ResourceName] = own;
                    continue;
                }
                if (ReferenceEquals(shared, own))
                    continue;
                if (shared.Incoming != own.Incoming || shared.Outgoing != own.Outgoing)
                {
                    Debug.LogWarning($"[Homestead] {Body}:{Biome}: vein {own.ResourceName} differs from its pool {VeinKey} " +
                                     $"({own.Incoming}/{own.Outgoing} against {shared.Incoming}/{shared.Outgoing}): the larger kept");
                    shared.Incoming = Math.Max(shared.Incoming, own.Incoming);
                    shared.Outgoing = Math.Max(shared.Outgoing, own.Outgoing);
                }
            }
            foreach (var shared in pool.Values)
                _resourceStreams[shared.ResourceName] = shared;
        }
    }
}
