using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// A place on a warehouse (ECONOMY_draft.txt 24.4, Р28): the snapshot of a cargo part as an inventory slot held it (its
    /// resources and its own items inside), its stack, and the «flown» mark of the vessel it came from or its own (Н11).
    /// </summary>
    public sealed class Place
    {
        public int Id;
        public string Body, Biome;
        /// <summary>The part's snapshot: a PART node as ModuleInventoryPart's STOREDPART keeps it.</summary>
        public ConfigNode Part;
        public int Quantity = 1;
        /// <summary>Н11: the vessel it was unloaded from had flown, or the part had (Homestead_PartRecord.flown); a vessel's
        /// recovery counts it so when it is loaded back.</summary>
        public bool Flown;
        public double UT;
        /// <summary>The vessel it came from, for the player.</summary>
        public string From = "";
        /// <summary>П4 (ПК7, ПК8): K — its heaviest piece, t, kept for the warehouse's window (PlacePieces.Count: on taking the
        /// place, on every change of its snapshot, on every load of the save); NaN — not counted (no list of pieces, a snapshot
        /// that does not read). Written with the place (piece_t…); a parcel counts it anew when it goes.</summary>
        public double PieceT = double.NaN;
        /// <summary>Whose the piece is: the part's name (dots) and a module's recipe key — internal names, not titles (П4).</summary>
        public string PieceOf, PieceRecipe;
        /// <summary>The piece is a part without a record: whole with all it holds (ТК10).</summary>
        public bool PieceNoRecord;

        /// <summary>The part's name in the snapshot.</summary>
        public string PartName => Part?.GetValue("name");
    }

    /// <summary>
    /// The base construction's record in the save (stage 7; todo/wolf-economy-implementation.md, «Этап 7», З3): the warehouse of
    /// every node — places, snapshots of cargo parts (Р28: a record, not a part; its capacity is unlimited); the connected
    /// brigades (7-1в: BrigadeRecord, Brigades) and the bookings of disconnected ones waiting for their depot (RELEASE); the
    /// work queues of the nodes (7-1г: JobRecord, Jobs; the order of the JOB nodes is the queues' order); the plans of the bases —
    /// their slabs and the modules the brigades set (7.2: PlanCell, BasePlan); the size of the vessels on the ground, recorded while they
    /// were loaded (Р89, portion 7-2в: VESSEL_SIZE { id; e0; e1; n0; n1 } — the box round the vessel's point, m east and north,
    /// Core/Footprint). In every scene where Kerbalism counts the background
    /// (SPACECENTER, TRACKSTATION, FLIGHT — the brigades, radiation 8.5): ConstructionScenario { nextId; nextJob; nextCell; WAREHOUSE
    /// { body; biome; PLACE {…} } BRIGADE {…} JOB {…} CELL {…} VESSEL_SIZE {…} }. A PLACE, a BRIGADE, a JOB or a CELL that does not read
    /// is kept as it is and written back, so a fix of the save does not lose it; a VESSEL_SIZE that does not read is dropped (KSP.log
    /// says): its vessel is recorded again when it is loaded next, and holds a disc round its place till then. The cranes deployed at
    /// the nodes (7.3: CraneRecord, Cranes; CRANE {…}) — a CRANE that does not read is kept as it is, as a BRIGADE.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
    public class ConstructionScenario : ScenarioModule
    {
        public static ConstructionScenario Instance { get; private set; }
        public static bool IsLoaded => Instance != null;

        readonly List<Place> _places = new List<Place>();
        /// <summary>PLACE nodes of the save that did not read, with their node's body and biome.</summary>
        readonly List<(string Body, string Biome, ConfigNode Node)> _broken = new List<(string, string, ConfigNode)>();
        int _nextId = 1;
        readonly List<BrigadeRecord> _brigades = new List<BrigadeRecord>();
        /// <summary>BRIGADE nodes of the save that did not read: kept as they are (their bookings stay in the depot — KSP.log says).</summary>
        readonly List<ConfigNode> _brokenBrigades = new List<ConfigNode>();
        /// <summary>Bookings of disconnected brigades whose depot was not there to take them back (its node did not read): given back
        /// once it is (Brigades.Tick). In the save: RELEASE { body; biome; BOOKED { &lt;resource&gt; = &lt;steps&gt; } }.</summary>
        readonly List<(string Body, string Biome, Dictionary<string, int> Booked)> _releases = new List<(string, string, Dictionary<string, int>)>();
        /// <summary>The works of every node's queue, in their order (7-1г).</summary>
        readonly List<JobRecord> _jobs = new List<JobRecord>();
        /// <summary>JOB nodes of the save that did not read: kept as they are (their places and bookings with them — KSP.log says).</summary>
        readonly List<ConfigNode> _brokenJobs = new List<ConfigNode>();
        int _nextJob = 1;
        /// <summary>The plans of the bases (7.2): their slabs and modules.</summary>
        readonly List<PlanCell> _cells = new List<PlanCell>();
        readonly List<ConfigNode> _brokenCells = new List<ConfigNode>();
        int _nextCell = 1;
        /// <summary>Р89: the size of each vessel on the ground as recorded while it was loaded (BasePlan.Record), by its id.</summary>
        readonly Dictionary<Guid, Footprint> _sizes = new Dictionary<Guid, Footprint>();
        public const string SizeNode = "VESSEL_SIZE";
        /// <summary>The cranes deployed (7.3).</summary>
        readonly List<CraneRecord> _cranes = new List<CraneRecord>();
        readonly List<ConfigNode> _brokenCranes = new List<ConfigNode>();
        /// <summary>The parcels on their way (7.4, todo/pieces-tz.md П6: Parcels), in the order they left.</summary>
        readonly List<ParcelRecord> _parcels = new List<ParcelRecord>();
        readonly List<ConfigNode> _brokenParcels = new List<ConfigNode>();
        /// <summary>The power lines between the nodes (7.5: PowerLines).</summary>
        readonly List<PowerLine> _lines = new List<PowerLine>();
        readonly List<ConfigNode> _brokenLines = new List<ConfigNode>();
        int _nextParcel = 1;
        bool _bermsWereOn;

        /// <summary>РД28: the switches the berms need were on at the last look (Radiation/BermSites.Tick) — in the save, so that turning
        /// one off between two sessions lets the waiting buildings go as well.</summary>
        internal static bool BermsWereOn
        {
            get => Instance != null && Instance._bermsWereOn;
            set
            {
                if (Instance != null) Instance._bermsWereOn = value;
            }
        }

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
            // ПК10, ПК13: a change of the fleets checks the parcels on the way; a closed route sends them back
            ScenarioPersister.ParcelsState = Parcels.HoldState;
            ScenarioPersister.ParcelsWorse = Parcels.WorseRefusal;
            ScenarioPersister.RouteClosed = Parcels.RouteClosed;
            // Ф2 (todo/freight-tz.md): when the cargo of a route comes; Update brings it
            Route.CargoArrives = Routes.CargoCarriers.Arrives;
            Route.Clock = Finance.FinanceScenario.Now;
            // Р20: a kerbal leaving a seat of a brigade disconnects it at once — the check runs on these, and every second
            GameEvents.onCrewTransferred.Add(OnCrewTransferred);
            GameEvents.onCrewOnEva.Add(OnCrewOnEva);
            GameEvents.onVesselRecovered.Add(OnVesselRecovered);
            GameEvents.onVesselTerminated.Add(OnVesselTerminated);
            GameEvents.onVesselWasModified.Add(OnVesselWasModified);
            GameEvents.onPartPersistentIdChanged.Add(OnPartIdChanged);
            GameEvents.onVesselGoOnRails.Add(OnVesselGoOnRails);
        }

        void OnDestroy()
        {
            GameEvents.onCrewTransferred.Remove(OnCrewTransferred);
            GameEvents.onCrewOnEva.Remove(OnCrewOnEva);
            GameEvents.onVesselRecovered.Remove(OnVesselRecovered);
            GameEvents.onVesselTerminated.Remove(OnVesselTerminated);
            GameEvents.onVesselWasModified.Remove(OnVesselWasModified);
            GameEvents.onPartPersistentIdChanged.Remove(OnPartIdChanged);
            GameEvents.onVesselGoOnRails.Remove(OnVesselGoOnRails);
            if (Instance == this) Instance = null;
        }

        // instance handlers: a static one breaks EventData.Add (memory reference_ksp_gameevents_instance)
        void OnCrewTransferred(GameEvents.HostedFromToAction<ProtoCrewMember, Part> a) => Poke();
        void OnCrewOnEva(GameEvents.FromToAction<Part, Part> a) => Poke();
        void OnVesselRecovered(ProtoVessel pv, bool quick) => Poke();
        void OnVesselTerminated(ProtoVessel pv) => Poke();
        void OnVesselWasModified(Vessel v) => Poke();

        /// <summary>The brigades (Р20), the cranes (Р49, Р50: the operator aboard, the part still there) and the distributors (Р17 в:
        /// who feeds whom) are looked at at once.</summary>
        static void Poke()
        {
            Brigades.Poke();
            Cranes.Poke();
            Distributors.Poke();
        }
        /// <summary>Р89: a vessel on the ground going on rails (out of the physics' range, the warp, the scene's end) still has its
        /// parts — its size is recorded then.</summary>
        void OnVesselGoOnRails(Vessel v) => BasePlan.Record(v);

        void OnPartIdChanged(uint vessel, uint oldId, uint newId)
        {
            Brigades.PartIdChanged(oldId, newId);
            Cranes.PartIdChanged(oldId, newId);
            Jobs.PartIdChanged(oldId, newId);
        }

        void Update()
        {
            // the cargo of the routes that has come, before all that looks at the depots' streams (Ф2-5)
            try
            {
                Routes.CargoArrivals.Tick();
            }
            catch (Exception e)
            {
                if (_cargoFailed != e.Message)
                {
                    _cargoFailed = e.Message;
                    Debug.LogError($"[Homestead] routes: the cargo on the way failed to come: {e}");
                }
            }
            // the brigades first: their CP of the second go to the queues, which then end, start and pause their works. Each on
            // its own: a failure of one must not stop the other (said once a message — it would repeat every second)
            try
            {
                Brigades.Tick();
            }
            catch (Exception e)
            {
                if (_brigadesFailed != e.Message)
                {
                    _brigadesFailed = e.Message;
                    Debug.LogError($"[Homestead] brigades: the check of the brigades failed: {e}");
                }
            }
            // who feeds whom of the brigades on a distributor's power (Р17 в): after the brigades' check, which drops those gone
            try
            {
                Distributors.Tick();
            }
            catch (Exception e)
            {
                if (_distributorsFailed != e.Message)
                {
                    _distributorsFailed = e.Message;
                    Debug.LogError($"[Homestead] distributors: the look at the distributors failed: {e}");
                }
            }
            // the cranes before the queues: a heavy work asks whether a crane lifts now (Р52 б)
            try
            {
                Cranes.Tick();
            }
            catch (Exception e)
            {
                if (_cranesFailed != e.Message)
                {
                    _cranesFailed = e.Message;
                    Debug.LogError($"[Homestead] cranes: the check of the cranes failed: {e}");
                }
            }
            // the parcels that arrive (7.4): their places onto the warehouses before the queues look at them
            try
            {
                Parcels.Tick();
            }
            catch (Exception e)
            {
                if (_parcelsFailed != e.Message)
                {
                    _parcelsFailed = e.Message;
                    Debug.LogError($"[Homestead] parcels: the check of the parcels failed: {e}");
                }
            }
            // the buildings waiting for their berms, before the queues (8.5; a failure is said inside)
            Radiation.BermSites.Tick();
            try
            {
                Halves.Tick();
                Jobs.Tick();
            }
            catch (Exception e)
            {
                if (_jobsFailed != e.Message)
                {
                    _jobsFailed = e.Message;
                    Debug.LogError($"[Homestead] jobs: the check of the work queues failed: {e}");
                }
            }
        }

        string _cargoFailed, _brigadesFailed, _distributorsFailed, _cranesFailed, _jobsFailed, _parcelsFailed;

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            Homestead.Saves.ConfigSaveNode.Convert(node, "construction", Homestead.Saves.Core.HydrazineSave.Booked);
            _places.Clear();
            _broken.Clear();
            _brigades.Clear();
            _brokenBrigades.Clear();
            _releases.Clear();
            _jobs.Clear();
            _brokenJobs.Clear();
            _cells.Clear();
            _brokenCells.Clear();
            _sizes.Clear();
            _cranes.Clear();
            _brokenCranes.Clear();
            _parcels.Clear();
            _brokenParcels.Clear();
            _lines.Clear();
            _brokenLines.Clear();
            foreach (var ln in node.GetNodes(PowerLine.NodeName))
            {
                var l = PowerLine.Load(ln, out string error);
                if (l != null && _lines.All(x => x.Id != l.Id))
                {
                    _lines.Add(l);
                    continue;
                }
                Debug.LogError($"[Homestead] lines: a {PowerLine.NodeName} in the save is broken ({error ?? "a second line " + l?.Id}) — not shown, kept as it is (its power stays booked):\n{ln}");
                _brokenLines.Add(ln.CreateCopy());
            }
            foreach (var sn in node.GetNodes(SizeNode))
            {
                if (!ReadSize(sn, out Guid id, out Footprint f))
                {
                    Debug.LogError($"[Homestead] plan: a {SizeNode} in the save is broken — dropped (the vessel is recorded again when it is loaded):\n{sn}");
                    continue;
                }
                _sizes[id] = f;
            }
            int nextCell = 1;
            node.TryGetValue("nextCell", ref nextCell);
            foreach (var cn in node.GetNodes(PlanCell.NodeName))
            {
                var c = PlanCell.Load(cn, out string error);
                if (c == null || _cells.Any(x => x.Id == c.Id))
                {
                    Debug.LogError($"[Homestead] plan: a CELL in the save is broken ({error ?? "a second cell " + c.Id}) — not counted, kept as it is:\n{cn}");
                    _brokenCells.Add(cn.CreateCopy());
                }
                else
                    _cells.Add(c);
                int cid = 0;
                if (cn.TryGetValue("id", ref cid) && cid > 0) nextCell = Math.Max(nextCell, cid + 1);
            }
            _nextCell = nextCell;
            foreach (var rel in node.GetNodes("RELEASE"))
            {
                string rb = rel.GetValue("body"), rbi = rel.GetValue("biome");
                var booked = new Dictionary<string, int>(StringComparer.Ordinal);
                var bn = rel.GetNode("BOOKED");
                bool ok = !string.IsNullOrEmpty(rb) && !string.IsNullOrEmpty(rbi) && bn != null;
                if (ok)
                    foreach (ConfigNode.Value v in bn.values)
                    {
                        if (!int.TryParse(v.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int steps) || steps <= 0
                            || booked.ContainsKey(v.name))
                        {
                            ok = false;
                            break;
                        }
                        booked[v.name] = steps;
                    }
                if (ok) _releases.Add((rb, rbi, booked));
                else
                {
                    Debug.LogError($"[Homestead] brigades: a RELEASE in the save is broken — kept as it is:\n{rel}");
                    _brokenBrigades.Add(rel.CreateCopy());
                }
            }
            foreach (var b in node.GetNodes(BrigadeRecord.NodeName))
            {
                var notes = new List<string>();
                var r = BrigadeRecord.Load(b, out string error, notes);
                if (r != null && notes.Count > 0)
                    Debug.LogError($"[Homestead] brigades: the BRIGADE of part {r.PartId} read in part — {string.Join("; ", notes.ToArray())} " +
                                   "(the next save writes these)");
                if (r == null || _brigades.Any(x => x.PartId == r.PartId))
                {
                    Debug.LogError($"[Homestead] brigades: a BRIGADE in the save is broken ({error ?? "a second record of part " + r.PartId}) — " +
                                   $"not counted, kept as it is (what it booked stays held in the depot):\n{b}");
                    _brokenBrigades.Add(b.CreateCopy());
                    continue;
                }
                _brigades.Add(r);
            }
            Brigades.Loaded();
            Distributors.Loaded();
            foreach (var c in node.GetNodes(CraneRecord.NodeName))
            {
                var r = CraneRecord.Load(c, out string error);
                if (r == null || _cranes.Any(x => x.PartId == r.PartId))
                {
                    Debug.LogError($"[Homestead] cranes: a CRANE in the save is broken ({error ?? "a second record of part " + r.PartId}) — " +
                                   $"not counted, kept as it is:\n{c}");
                    _brokenCranes.Add(c.CreateCopy());
                    continue;
                }
                _cranes.Add(r);
            }
            int next = 1;
            node.TryGetValue("nextId", ref next);
            int nextJob = 1;
            node.TryGetValue("nextJob", ref nextJob);
            foreach (var j in node.GetNodes(JobRecord.NodeName))
            {
                var r = JobRecord.Load(j, out string error);
                if (r == null || _jobs.Any(x => x.Id == r.Id))
                {
                    Debug.LogError($"[Homestead] jobs: a JOB in the save is broken ({error ?? "a second work " + r.Id}) — not counted, kept as " +
                                   $"it is (its places stay in it, what it booked stays held in the depot):\n{j}");
                    _brokenJobs.Add(j.CreateCopy());
                }
                else
                    _jobs.Add(r);
                // the ids of its places stay taken: they come back to the warehouse with them
                foreach (var pn in j.GetNodes("PLACE"))
                {
                    int pid = 0;
                    if (pn.TryGetValue("id", ref pid) && pid > 0) next = Math.Max(next, pid + 1);
                }
                int jid = 0;
                if (j.TryGetValue("id", ref jid) && jid > 0) nextJob = Math.Max(nextJob, jid + 1);
            }
            _nextJob = nextJob;
            Jobs.Loaded();
            _bermsWereOn = false;
            node.TryGetValue("bermsWereOn", ref _bermsWereOn);
            Radiation.BermSites.Loaded();
            int nextParcel = 1;
            node.TryGetValue("nextParcel", ref nextParcel);
            foreach (var pn in node.GetNodes(ParcelRecord.NodeName))
            {
                var r = ParcelRecord.Load(pn, out string error);
                if (r == null || _parcels.Any(x => x.Id == r.Id))
                {
                    Debug.LogError($"[Homestead] parcels: a PARCEL in the save is broken ({error ?? "a second parcel " + r.Id}) — not counted, kept " +
                                   $"as it is (its place stays in it):\n{pn}");
                    _brokenParcels.Add(pn.CreateCopy());
                }
                else
                    _parcels.Add(r);
                // the id of its place stays taken: it comes onto a warehouse with it
                var place = pn.GetNode("PLACE");
                int pid = 0, rid = 0;
                if (place != null && place.TryGetValue("id", ref pid) && pid > 0) next = Math.Max(next, pid + 1);
                if (pn.TryGetValue("id", ref rid) && rid > 0) nextParcel = Math.Max(nextParcel, rid + 1);
            }
            _nextParcel = nextParcel;
            Parcels.Loaded();
            foreach (var w in node.GetNodes("WAREHOUSE"))
            {
                string body = w.GetValue("body"), biome = w.GetValue("biome");
                foreach (var p in w.GetNodes("PLACE"))
                {
                    var place = ReadPlace(p, body, biome, out string error);
                    if (place == null)
                    {
                        Debug.LogError($"[Homestead] warehouse: a PLACE of {body}:{biome} in the save is broken ({error}) — not shown, kept as it is:\n{p}");
                        _broken.Add((body, biome, p.CreateCopy()));
                        continue;
                    }
                    if (_places.Any(x => x.Id == place.Id) || _jobs.Any(j => j.Places.Any(x => x.Id == place.Id)))
                    {
                        // two places with one id: the second gets a new one (removing by id must not take both)
                        int old = place.Id;
                        place.Id = Math.Max(next, _places.Select(x => x.Id).DefaultIfEmpty(0).Max() + 1);
                        Debug.LogError($"[Homestead] warehouse: two places with id {old} in the save — the second ({place.PartName}, {body}:{biome}) is now {place.Id}");
                    }
                    _places.Add(place);
                    next = Math.Max(next, place.Id + 1);
                }
            }
            _nextId = next;
        }

        /// <summary>A PLACE node of a warehouse or of a work (JobRecord); null with <paramref name="error"/>.</summary>
        internal static Place ReadPlace(ConfigNode n, string body, string biome, out string error)
        {
            error = null;
            int id = 0, quantity = 1;
            bool flown = false;
            double ut = 0;
            var part = n.GetNode("PART");
            if (string.IsNullOrEmpty(body) || string.IsNullOrEmpty(biome)) error = "the warehouse has no body or biome";
            else if (!n.TryGetValue("id", ref id) || id <= 0) error = "no id";
            else if (part == null || string.IsNullOrEmpty(part.GetValue("name"))) error = "no PART";
            else if (!n.TryGetValue("quantity", ref quantity) || quantity < 1) error = "no quantity";
            if (error != null) return null;
            n.TryGetValue("flown", ref flown);
            n.TryGetValue("ut", ref ut);
            var place = new Place
            {
                Id = id, Body = body, Biome = biome, Part = part.CreateCopy(), Quantity = quantity, Flown = flown, UT = ut,
                From = n.GetValue("from") ?? "",
            };
            // П4: K counted anew on every load, not read from piece_t: the list of pieces and the parts and resources of the game may
            // have changed since the save (a mod updated, removed or back) — the window must not show a K of then. The saved
            // values are the record of the last count (ПК8); a place taken before П4 has none and gets one at the next save.
            PlacePieces.Count(place);
            return place;
        }

        static bool ReadSize(ConfigNode n, out Guid id, out Footprint f)
        {
            id = Guid.Empty;
            f = default(Footprint);
            // TryParse: a bad id (its fields too large throw OverflowException) must not stop the scenario's load
            if (!Guid.TryParse(n.GetValue("id") ?? "", out id)) return false;
            double e0 = 0, e1 = 0, n0 = 0, n1 = 0;
            bool ok = id != Guid.Empty && Dbl(n, "e0", ref e0) && Dbl(n, "e1", ref e1) && Dbl(n, "n0", ref n0) && Dbl(n, "n1", ref n1);
            f = new Footprint(e0, e1, n0, n1);
            return ok && f.Valid;
        }

        static bool Dbl(ConfigNode n, string key, ref double v) =>
            double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            WriteSizes(node);
            node.AddValue("nextId", _nextId);
            node.AddValue("nextJob", _nextJob);
            node.AddValue("nextCell", _nextCell);
            node.AddValue("nextParcel", _nextParcel);
            node.AddValue("bermsWereOn", _bermsWereOn);
            var keys = _places.Select(p => (p.Body, p.Biome)).Concat(_broken.Select(b => (b.Body, b.Biome))).Distinct()
                .OrderBy(k => k.Item1, StringComparer.Ordinal).ThenBy(k => k.Item2, StringComparer.Ordinal);
            foreach (var (body, biome) in keys)
            {
                var w = node.AddNode("WAREHOUSE");
                w.AddValue("body", body ?? "");
                w.AddValue("biome", biome ?? "");
                foreach (var p in _places.Where(p => p.Body == body && p.Biome == biome).OrderBy(p => p.Id))
                    WritePlace(w, p);
                foreach (var b in _broken.Where(b => b.Body == body && b.Biome == biome))
                    w.AddNode(b.Node.CreateCopy());
            }
            foreach (var r in _brigades)
                r.Save(node);
            foreach (var b in _brokenBrigades)
                node.AddNode(b.CreateCopy());
            foreach (var c in _cranes)
                c.Save(node);
            foreach (var c in _brokenCranes)
                node.AddNode(c.CreateCopy());
            foreach (var j in _jobs)
                j.Save(node);
            foreach (var j in _brokenJobs)
                node.AddNode(j.CreateCopy());
            foreach (var c in _cells)
                c.Save(node);
            foreach (var c in _brokenCells)
                node.AddNode(c.CreateCopy());
            foreach (var pr in _parcels)
                pr.Save(node);
            foreach (var pr in _brokenParcels)
                node.AddNode(pr.CreateCopy());
            foreach (var l in _lines)
                l.Save(node);
            foreach (var l in _brokenLines)
                node.AddNode(l.CreateCopy());
            foreach (var (body, biome, booked) in _releases)
            {
                var rel = node.AddNode("RELEASE");
                rel.AddValue("body", body);
                rel.AddValue("biome", biome);
                var bn = rel.AddNode("BOOKED");
                foreach (var kv in booked.OrderBy(k => k.Key, StringComparer.Ordinal))
                    bn.AddValue(kv.Key, kv.Value);
            }
        }

        /// <summary>Р89: the loaded vessels on the ground recorded now (the save is their size when the next scene loads them unloaded);
        /// the records of vessels no longer in the game dropped — only when the game has its vessels (a save of a scene still loading
        /// keeps them all).</summary>
        void WriteSizes(ConfigNode node)
        {
            try
            {
                foreach (var v in BasePlan.Loaded())
                    BasePlan.Record(v);
                var live = new HashSet<Guid>();
                if (FlightGlobals.fetch != null)
                    foreach (var v in FlightGlobals.Vessels ?? new List<Vessel>())
                        if (v != null) live.Add(v.id);
                foreach (var pv in HighLogic.CurrentGame?.flightState?.protoVessels ?? new List<ProtoVessel>())
                    if (pv != null) live.Add(pv.vesselID);
                if (live.Count > 0)
                    foreach (var id in _sizes.Keys.Where(k => !live.Contains(k)).ToList())
                        _sizes.Remove(id);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] plan: the vessels' sizes not brought up to date before the save (the ones there are written): {e}");
            }
            foreach (var kv in _sizes.OrderBy(k => k.Key))
            {
                var n = node.AddNode(SizeNode);
                n.AddValue("id", kv.Key.ToString("N"));
                n.AddValue("e0", kv.Value.E0.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("e1", kv.Value.E1.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("n0", kv.Value.N0.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("n1", kv.Value.N1.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Р89: the size of vessel <paramref name="id"/> recorded while it was loaded; null — none.</summary>
        public static Footprint? SizeOf(Guid id) => Instance != null && Instance._sizes.TryGetValue(id, out var f) ? f : (Footprint?)null;

        internal static void SetSize(Guid id, Footprint f)
        {
            if (Instance != null && f.Valid) Instance._sizes[id] = f;
        }

        /// <summary>A PLACE node under <paramref name="parent"/> (a WAREHOUSE or a JOB).</summary>
        internal static void WritePlace(ConfigNode parent, Place p)
        {
            var n = parent.AddNode("PLACE");
            n.AddValue("id", p.Id);
            n.AddValue("quantity", p.Quantity);
            n.AddValue("flown", p.Flown);
            n.AddValue("ut", p.UT.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("from", p.From ?? "");
            // П4: K and whose it is (not counted — nothing written: counted again when the save loads)
            if (!double.IsNaN(p.PieceT))
            {
                n.AddValue("piece_t", p.PieceT.ToString("R", CultureInfo.InvariantCulture));
                if (!string.IsNullOrEmpty(p.PieceOf)) n.AddValue("piece_of", p.PieceOf);
                if (!string.IsNullOrEmpty(p.PieceRecipe)) n.AddValue("piece_recipe", p.PieceRecipe);
                if (p.PieceNoRecord) n.AddValue("piece_no_record", true);
            }
            n.AddNode(p.Part.CreateCopy());
        }

        // ------------------------------------------------------------------ the work queues (7-1г)

        /// <summary>The works of every node's queue, in their order.</summary>
        public static IReadOnlyList<JobRecord> AllJobs => Instance?._jobs ?? new List<JobRecord>();

        /// <summary>The queue of node body:biome, in its order.</summary>
        public static List<JobRecord> JobsOf(string body, string biome) =>
            Instance?._jobs.Where(j => j.Body == body && j.Biome == biome).ToList() ?? new List<JobRecord>();

        public static JobRecord Job(int id) => Instance?._jobs.FirstOrDefault(j => j.Id == id);

        /// <summary>A new work at the end of its node's queue (its id given here); false — the scenario is not loaded.</summary>
        internal static bool AddJob(JobRecord job) => InsertJob(job, null);

        /// <summary>Where the end of the queue is for this work (ТС11): any work but a road goes before the roads of its node that give way — those the player did not move up —, else
        /// all queued after a road would wait for it most of a year. A road — at the very end.</summary>
        static int EndOfQueue(JobRecord job)
        {
            int at = job.IsRoad ? -1 : Instance._jobs.FindIndex(j => j.IsRoad && !j.Way.Raised && j.Body == job.Body && j.Biome == job.Biome);
            return at < 0 ? Instance._jobs.Count : at;
        }

        /// <summary>The pieces of road the works name, those that did not read among them (RoadsScenario.Add).</summary>
        internal static IEnumerable<int> RoadPiecesOfJobs()
        {
            if (Instance == null) yield break;
            foreach (var j in Instance._jobs)
                if (j.IsRoad) yield return j.Way.PieceId;
            foreach (var n in Instance._brokenJobs)
                if (n.GetValue("kind") == JobRecord.Road && int.TryParse(n.GetValue("piece"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) yield return id;
        }

        /// <summary>A JOB of the save that did not read (kept as it is) is of <paramref name="kind"/> with <paramref name="key"/> =
        /// <paramref name="value"/> (the yard: its order's work is there, only unreadable).</summary>
        internal static bool HasBrokenJob(string kind, string key, string value) =>
            Instance != null && Instance._brokenJobs.Any(n => n.GetValue("kind") == kind && n.GetValue(key) == value);

        /// <summary>Drops a work of the queue (done, cancelled, gone); a crane fixed to it is free again (Р52 б).</summary>
        internal static bool RemoveJob(JobRecord job)
        {
            if (Instance == null || job == null || !Instance._jobs.Remove(job)) return false;
            foreach (var c in Instance._cranes.Where(c => c.Job == job.Id))
            {
                c.Job = 0;
                Debug.Log($"[Homestead] cranes: «{c.Vessel}» (part {c.PartId}) at {c.Node} is free again: work {job.Id} is no more");
            }
            return true;
        }

        /// <summary>A new work of its node's queue right before <paramref name="before"/> (its id given here; null — at the end,
        /// <see cref="EndOfQueue"/>): false — the scenario is not loaded.</summary>
        internal static bool InsertJob(JobRecord job, JobRecord before)
        {
            if (Instance == null || job == null) return false;
            int at = before == null ? -1 : Instance._jobs.IndexOf(before);
            job.Id = Instance._nextJob++;
            Instance._jobs.Insert(at < 0 ? EndOfQueue(job) : at, job);
            return true;
        }

        // ------------------------------------------------------------------ the plans of the bases (7.2)

        /// <summary>Every slab and module of every plan.</summary>
        public static IReadOnlyList<PlanCell> AllCells => Instance?._cells ?? new List<PlanCell>();

        /// <summary>The slabs and modules of node body:biome.</summary>
        public static List<PlanCell> CellsOf(string body, string biome) =>
            Instance?._cells.Where(c => c.Body == body && c.Biome == biome).ToList() ?? new List<PlanCell>();

        public static PlanCell CellRecord(int id) => Instance?._cells.FirstOrDefault(c => c.Id == id);

        /// <summary>A new record of a plan (its id given here); false — the scenario is not loaded.</summary>
        internal static bool AddCell(PlanCell c)
        {
            if (Instance == null || c == null) return false;
            c.Id = Instance._nextCell++;
            Instance._cells.Add(c);
            return true;
        }

        /// <summary>The module of the plan's square is gone (the debt's valve): its slab stays (Р41), a square without one goes.</summary>
        internal static void ClearCell(int id)
        {
            var c = CellRecord(id);
            if (c == null)
            {
                Debug.LogWarning($"[Homestead] plan: the square {id} of a module taken apart is not on the plan");
                return;
            }
            c.Module = "";
            c.ModuleUT = -1;
            c.Field.Clear();
            if (!c.HasSlab) Instance._cells.Remove(c);
        }

        /// <summary>Р44 «игрок меняет порядок»: the work goes before the one above it in its node's queue; false — it is first.</summary>
        internal static bool MoveUp(JobRecord job)
        {
            if (Instance == null || job == null) return false;
            var list = Instance._jobs;
            int at = list.IndexOf(job);
            if (at < 0) return false;
            for (int i = at - 1; i >= 0; i--)
            {
                if (list[i].Body != job.Body || list[i].Biome != job.Biome) continue;
                list.RemoveAt(at);
                list.Insert(i, job);
                return true;
            }
            return false;
        }

        /// <summary>A place of a cancelled work back on its warehouse — with its id, or a new one if that is taken (a fixed save).</summary>
        internal static bool Restore(Place p)
        {
            if (Instance == null || p == null) return false;
            if (Instance._places.Any(x => x.Id == p.Id) || Instance._jobs.Any(j => j.Places.Contains(p) == false && j.Places.Any(x => x.Id == p.Id)))
            {
                int old = p.Id;
                p.Id = Instance._nextId++;
                Debug.LogError($"[Homestead] jobs: place {old} ({p.PartName}) comes back to {p.Body}:{p.Biome} as {p.Id} — its id is taken");
            }
            Instance._nextId = Math.Max(Instance._nextId, p.Id + 1);
            Instance._places.Add(p);
            return true;
        }

        /// <summary>Keeps a disconnected brigade's booking to give back when the depot of body:biome is there.</summary>
        internal static void AddPendingRelease(string body, string biome, IDictionary<string, int> booked)
        {
            if (Instance == null || booked == null || booked.Count == 0) return;
            Instance._releases.Add((body, biome, new Dictionary<string, int>(booked, StringComparer.Ordinal)));
        }

        /// <summary>Gives back the kept bookings whose depot is there now.</summary>
        internal static void TryPendingReleases()
        {
            if (Instance == null || Instance._releases.Count == 0) return;
            var reg = Routes.Fleets.Registry;
            if (reg == null) return;
            for (int i = Instance._releases.Count - 1; i >= 0; i--)
            {
                var (body, biome, booked) = Instance._releases[i];
                if (!reg.TryGetDepot(body, biome, out var depot) || depot == null) continue;
                Brigades.Release(booked, $"{body}:{biome}", "a disconnected brigade", depot);
                Instance._releases.RemoveAt(i);
                Debug.Log($"[Homestead] brigades: the kept booking [{Brigades.BookedText(booked)}] given back to {body}:{biome}");
            }
        }

        /// <summary>The connected brigades (7-1в).</summary>
        public static IReadOnlyList<BrigadeRecord> AllBrigades => Instance?._brigades ?? new List<BrigadeRecord>();

        /// <summary>The brigade of the module part <paramref name="partId"/> (its persistentId), or null — not connected.</summary>
        public static BrigadeRecord BrigadeOf(uint partId) => Instance?._brigades.FirstOrDefault(b => b.PartId == partId);

        /// <summary>Records a connected brigade; false — the scenario is not loaded or the part has one already.</summary>
        internal static bool AddBrigade(BrigadeRecord r)
        {
            if (Instance == null || r == null || BrigadeOf(r.PartId) != null) return false;
            Instance._brigades.Add(r);
            return true;
        }

        internal static bool RemoveBrigade(BrigadeRecord r) => Instance != null && Instance._brigades.Remove(r);

        /// <summary>The cranes deployed (7.3).</summary>
        public static IReadOnlyList<CraneRecord> AllCranes => Instance?._cranes ?? new List<CraneRecord>();

        /// <summary>The crane of part <paramref name="partId"/> (its persistentId), or null — not deployed.</summary>
        public static CraneRecord CraneOf(uint partId) => Instance?._cranes.FirstOrDefault(c => c.PartId == partId);

        /// <summary>Records a deployed crane; false — the scenario is not loaded or the part has one already (Р54).</summary>
        internal static bool AddCrane(CraneRecord r)
        {
            if (Instance == null || r == null || CraneOf(r.PartId) != null) return false;
            Instance._cranes.Add(r);
            return true;
        }

        internal static bool RemoveCrane(CraneRecord r) => Instance != null && Instance._cranes.Remove(r);

        /// <summary>The power lines between the nodes (7.5).</summary>
        public static IReadOnlyList<PowerLine> AllLines => Instance?._lines ?? new List<PowerLine>();

        /// <summary>Adds the pair's record with an id of its own: never one a broken record or a queued work still names.</summary>
        internal static bool AddLine(PowerLine l)
        {
            if (Instance == null) return false;
            int next = 1;
            foreach (var x in Instance._lines) next = Math.Max(next, x.Id + 1);
            foreach (var j in Instance._jobs) next = Math.Max(next, j.LineId + 1);
            foreach (var n in Instance._brokenLines.Concat(Instance._brokenJobs.Where(b => b.HasValue("line"))))
                if (int.TryParse(n.GetValue(n.HasValue("line") ? "line" : "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) next = Math.Max(next, id + 1);
            l.Id = next;
            Instance._lines.Add(l);
            return true;
        }

        internal static bool RemoveLine(PowerLine l) => Instance != null && Instance._lines.Remove(l);

        /// <summary>The places of a node's warehouse, in the order they came.</summary>
        public static List<Place> PlacesOf(string body, string biome) =>
            Instance?._places.Where(p => p.Body == body && p.Biome == biome).OrderBy(p => p.Id).ToList() ?? new List<Place>();

        /// <summary>Every place of every warehouse.</summary>
        public static IReadOnlyList<Place> AllPlaces => Instance?._places ?? new List<Place>();

        /// <summary>A new place on the warehouse of body:biome (a copy of <paramref name="part"/>); null — the scenario is not
        /// loaded (the caller refuses before anything vanishes).</summary>
        public static Place Add(string body, string biome, ConfigNode part, int quantity, bool flown, string from)
        {
            if (Instance == null || part == null) return null;
            var p = new Place
            {
                Id = Instance._nextId++, Body = body, Biome = biome, Part = part.CreateCopy(), Quantity = Math.Max(1, quantity),
                Flown = flown, UT = Planetarium.GetUniversalTime(), From = from ?? "",
            };
            if (p.Part.name != "PART") p.Part.name = "PART";
            PlacePieces.Count(p);   // П4: K on taking the place
            Instance._places.Add(p);
            return p;
        }

        /// <summary>Takes a place off its warehouse; false — no such place.</summary>
        public static bool Remove(int id) => Instance != null && Instance._places.RemoveAll(p => p.Id == id) > 0;

        public static Place Find(int id) => Instance?._places.FirstOrDefault(p => p.Id == id);

        // ------------------------------------------------------------------ the parcels (7.4)

        /// <summary>The parcels on their way, in the order they left. Without the scenario (the editor: it is not registered there) —
        /// the game's last save's (<see cref="SavedParcels"/>): a route's cargo given in the VAB is checked against them too (ТК15).</summary>
        internal static IReadOnlyList<ParcelRecord> AllParcels =>
            Instance != null ? (IReadOnlyList<ParcelRecord>)Instance._parcels : SavedParcels();

        static IReadOnlyList<ParcelRecord> _saved = new List<ParcelRecord>();
        static int _savedFrame = -1;
        static Game _savedGame;

        /// <summary>The parcels in the game's last save, read as OnLoad reads them (a broken PARCEL or a second one of an id counts
        /// nowhere). Nothing changes them where the scenario is not. Read once a frame (the transfers window asks every OnGUI).</summary>
        static IReadOnlyList<ParcelRecord> SavedParcels()
        {
            if (_savedFrame == Time.frameCount && ReferenceEquals(_savedGame, HighLogic.CurrentGame)) return _saved;
            var list = new List<ParcelRecord>();
            var data = HighLogic.CurrentGame?.scenarios?.FirstOrDefault(s => s?.moduleName == nameof(ConstructionScenario))?.GetData();
            if (data != null)
                foreach (var n in data.GetNodes(ParcelRecord.NodeName))
                {
                    var r = ParcelRecord.Load(n, out _);
                    if (r != null && list.All(x => x.Id != r.Id)) list.Add(r);
                }
            _saved = list;
            _savedFrame = Time.frameCount;
            _savedGame = HighLogic.CurrentGame;
            return _saved;
        }

        /// <summary>The parcels over the roads of a body that did not read (their nodes are kept).</summary>
        internal static IEnumerable<ConfigNode> BrokenRoadParcels(string body) =>
            (Instance?._brokenParcels ?? new List<ConfigNode>()).Where(n => n.GetValue("from_body") == body && string.Equals(n.GetValue("road"), "True", StringComparison.OrdinalIgnoreCase));

        internal static ParcelRecord Parcel(int id) => Instance?._parcels.FirstOrDefault(p => p.Id == id);

        /// <summary>Records a parcel that leaves (its id given here) — its place off the warehouse first, the caller's; false — the
        /// scenario is not loaded.</summary>
        internal static bool AddParcel(ParcelRecord r)
        {
            if (Instance == null || r == null) return false;
            r.Id = Instance._nextParcel++;
            Instance._parcels.Add(r);
            return true;
        }

        internal static bool RemoveParcel(ParcelRecord r) => Instance != null && Instance._parcels.Remove(r);

        /// <summary>Test (MCP): the places of a node's warehouse, one line a place — id, part, stack, mass of a piece, flown, from.</summary>
        public static string McpList(string body, string biome)
        {
            if (Instance == null) return "ConstructionScenario not loaded";
            var places = PlacesOf(body, biome);
            var lines = new List<string> { $"{body}:{biome}: {places.Count} places, broken {Instance._broken.Count(b => b.Body == body && b.Biome == biome)}" };
            foreach (var p in places)
            {
                var f = PlaceReader.Read(p.Part, p.Quantity);
                lines.Add($"{p.Id} {p.PartName} «{f.Title}» ×{p.Quantity} piece={f.PieceT:0.####} t flown={p.Flown} from «{p.From}» " +
                          $"science={f.Science} decaying={f.Decaying} advanced={f.Advanced}");
            }
            return string.Join("\n", lines);
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): a place of the prefab's snapshot of <paramref name="partName"/> on a node's
        /// warehouse; «part|RecipeKey» — a module of a colony with that recipe.</summary>
        public static string McpPut(string body, string biome, string partName, int quantity)
        {
            if (Instance == null) return "ConstructionScenario not loaded";
            int bar = partName.IndexOf('|');
            if (bar > 0)
            {
                var m = Add(body, biome, Departments.ModuleBuilds.PlaceNode(partName.Substring(0, bar), partName.Substring(bar + 1), 0), quantity, false, "MCP");
                return m == null ? "not added" : $"place {m.Id} {partName} ×{m.Quantity} on {body}:{biome}";
            }
            var info = PartLoader.getPartInfoByName(partName);
            if (info?.partPrefab == null) return "no part " + partName;
            var node = new ConfigNode("PART");
            new ProtoPartSnapshot(info.partPrefab, null).Save(node);
            var p = Add(body, biome, node, quantity, false, "MCP");
            return p == null ? "not added" : $"place {p.Id} {p.PartName} ×{p.Quantity} on {body}:{biome}";
        }

        /// <summary>Test (MCP): takes a place off its warehouse.</summary>
        public static string McpRemove(int id) => Remove(id) ? $"place {id} removed" : $"no place {id}";
    }
}
