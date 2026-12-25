using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// «Склад» tab of the Homestead window (ECONOMY_draft.txt 24.4, Р28, Р29, Р32, Р34; 24.10 Н10; stage 7, portions 7-1б-2 and
    /// 7-1б-3) in flight, at the space center and in the tracking station: the nodes whose warehouse holds anything, and the
    /// active vessel's node in flight (first, picked by itself when the vessel comes to another node). For the picked node —
    /// its places (mass, weight there, «flown», the vessel they came from) with «Погрузить» and «Уничтожить», a container's
    /// items with «Погрузить» and «Вынуть» and its «Вложить вещь»; the active vessel's inventory slots with «Выгрузить» (or
    /// «Вложить» while a container is being filled) and its container parts with «Выгрузить целиком» when the vessel is at that
    /// node. A module of a colony — a place or a slot — has «Развернуть» and «В партию» under its row (Р7, Н7; portion 7-1б-4:
    /// CampDeploy), the batch its line above the slots with «Развернуть партию». A module's place has «Распаковать» too, the
    /// batch «Распаковать партию» (portion 7-1г: Jobs — a brigade's work), a place whose sums do not close «Подобрать партию»
    /// (Р33), the warehouse «Все модули — в партию»; the node's work queue is listed above the batch, each work with its state,
    /// «Выше» and «Отменить»; a module of a colony attached to a loaded vessel at the node has «Упаковать» (into a frame on a
    /// vessel there) and «На склад» (into a frame of the warehouse) — portion 7-1г-2, Р25. Where the brigades set modules on slabs
    /// (7.2) — the concrete's source of the slabs (Р60: the tanks at the base, the node's stream, both) with what there is of each,
    /// and under «Распаковать» the slabs the batch needs. A grey button says why in its tooltip and in a
    /// line under it. A place has «Отправить» when a cargo fleet leaves the node, the node «Посылки» when parcels are on their
    /// way from or to it — both open ParcelWindow (todo/pieces-tz.md П7). The rows are worked out twice a second (Refresh) and
    /// drawn by uGUI in the colonies window (WarehouseTabUi.cs, ColonyUI.StoreTab; the IMGUI drawing went with the old window in
    /// Homestead 0.9.18).
    /// </summary>
    public partial class WarehouseTab
    {
        const float Button = 120f, WideButton = 170f;

        sealed class SlotRow
        {
            public string Line, Refusal, PutRefusal;
            public Part Part;
            public int Slot;
            /// <summary>A module of a colony: «Развернуть» (Р7), why not, a note; null — no module.</summary>
            public DeploySource Deploy;
            public string DeployRefusal, DeployNote;
            /// <summary>What the slot held when shown: «Выгрузить» unloads only that (the player may move items meanwhile).</summary>
            public string PartName;
            public int Quantity;
        }

        sealed class WholeRowUi
        {
            public string Line, Note, Refusal;
            public Part Part;
        }

        sealed class InnerRow
        {
            public int PlaceId, Slot, Quantity;
            public string PartName, Line, Note, LoadRefusal, TakeRefusal;
        }

        sealed class PlaceRow
        {
            public int Id;
            public string Title, Line, Note, LoadRefusal;
            /// <summary>П4 (ПК18 б): K, whose it is, the smallest container that takes it.</summary>
            public string Piece;
            public bool Container;
            /// <summary>Why the container's items cannot be touched (a stack of containers), or null.</summary>
            public string ContainerRefusal;
            /// <summary>A module of a colony: «Развернуть» (Р7), why not, a note; null — no module.</summary>
            public DeploySource Deploy;
            public string DeployRefusal, DeployNote;
            /// <summary>«Распаковать» (Jobs), why not, a note; whether the depot only lacks resources — «Подобрать партию».</summary>
            public string UnpackRefusal, UnpackNote;
            public bool CanPick;
            public readonly List<InnerRow> Inner = new List<InnerRow>();
        }

        /// <summary>Р25: a module of a colony on a loaded vessel at the node — «Упаковать» into a frame on a vessel, «На склад» into
        /// a frame of the warehouse, and why not.</summary>
        sealed class PackRow
        {
            public Part Part;
            public string Line, VesselRefusal, StoreRefusal;
        }

        sealed class JobRow
        {
            public int Id;
            public bool First, Held;
            public string Line, State, Title, Done;
            /// <summary>Р92: the vessel with no kerbal aboard in its square (the button «Отнести»), its name; empty — none.</summary>
            public Guid Carry;
            public string CarryName, CarryTip;
            /// <summary>8.5: a berm — what it is made of and what there is of it here; null — another work. Whether its stuff has to come
            /// («Залить», and why not), whether it is of water (the button of the other stuff).</summary>
            public string Berm, PourRefusal;
            public bool BermPour, BermWater;
            /// <summary>The concrete of a landing pad may be topped up off the tanks (<see cref="PourRefusal"/> — why not now).</summary>
            public bool PadPour;
        }

        /// <summary>8.5: a building of the node that needs a berm and has no work for it.</summary>
        sealed class BareRow
        {
            public int ModuleId;
            public string Line;
        }

        /// <summary>7.5: a solar station of the node that may be taken down; <see cref="Refusal"/> — why not now.</summary>
        sealed class StationRow
        {
            public int ModuleId;
            public string Line, Refusal;
        }

        List<StationRow> _stations = new List<StationRow>();
        /// <summary>7.5: the node's power lines in a line; null — it has none and nowhere to lay one.</summary>
        string _linesLine;

        List<string> _nodes = new List<string>();
        string[] _labels = new string[0];
        string _chosen, _vesselNode;
        /// <summary>Why nothing can be listed (not loaded, failed); null — listed.</summary>
        string _state;
        string _header, _vesselLine, _hint;
        List<SlotRow> _slots = new List<SlotRow>();
        List<WholeRowUi> _wholes = new List<WholeRowUi>();
        List<PlaceRow> _places = new List<PlaceRow>();
        bool _here;
        /// <summary>The container place being filled («Вложить вещь»): the vessel's slots show «Вложить»; 0 — none.</summary>
        int _putInto;
        string _putTitle;
        /// <summary>Р7, Н7: the batch «Развернуть партию» of the shown node (cleared when another node is shown), its line, why not
        /// and a note.</summary>
        readonly List<DeploySource> _batch = new List<DeploySource>();
        string _batchNode, _batchLine, _batchRefusal, _batchNote, _batchUnpackRefusal, _batchUnpackNote;
        /// <summary>The node's work queue (7-1г), and its heading; «Все модули — в партию» when the warehouse holds two or more
        /// modules not all in the batch.</summary>
        List<JobRow> _jobs = new List<JobRow>();
        string _jobsHeader;
        bool _allToBatch;
        List<PackRow> _packs = new List<PackRow>();
        readonly HashSet<uint> _packFailed = new HashSet<uint>();
        /// <summary>7.2: the slabs bind at the node shown — the source's row and what there is of concrete; null — they do not.</summary>
        string _concreteLine;
        string[] _sources = new string[0];
        /// <summary>8.5: buildings with people need a berm at the node shown — the choice's row and what a building takes; null — they do
        /// not. The buildings without one or a work for it.</summary>
        string _bermLine;
        string[] _berms = new string[0];
        List<BareRow> _bare = new List<BareRow>();
        /// <summary>7-2б: the node shown has a base plan («План базы»); and its squares are placed there («На плане»).</summary>
        bool _planHere, _placeHere;
        /// <summary>D-8 (ОТ22): «Построить модуль» at the node shown — any node but Kerbin's surface.</summary>
        bool _buildHere;
        /// <summary>П7: a cargo fleet leaves the node shown (its places have «Отправить»); the line of its parcels on the way, or
        /// null — none.</summary>
        bool _sendHere;
        string _parcelsLine;
        /// <summary>The node shown (Work).</summary>
        string _body, _biome;
        readonly HashSet<string> _deployFailed = new HashSet<string>();
        string _notLoadedSaid;
        readonly HashSet<int> _placeFailed = new HashSet<int>();
        readonly HashSet<uint> _wholeFailed = new HashSet<uint>();

        /// <summary>The rows worked out anew (twice a second, or at once after a click).</summary>
        void Refresh()
        {
            if (!ConstructionScenario.IsLoaded || Routes.Fleets.Registry == null)
            {
                string what = !ConstructionScenario.IsLoaded ? "ConstructionScenario" : "the colonies' registry";
                if (_notLoadedSaid != what)
                {
                    _notLoadedSaid = what;
                    Debug.LogError($"[Homestead] warehouse: the «Склад» tab has nothing to show — {what} is not loaded");
                }
                _state = Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
                _nodes = new List<string>();
                _labels = new string[0];
                return;
            }
            _state = null;
            bool atNode = WarehouseActions.VesselAt(out var v, out var vb, out var vbiome);
            string here = atNode ? Node(vb, vbiome) : null;
            var set = new SortedSet<string>(ConstructionScenario.AllPlaces.Select(p => Node(p.Body, p.Biome))
                .Concat(ConstructionScenario.AllJobs.Select(j => j.Node))
                // П7: a node whose warehouse waits for a parcel (or sent its last place away) is listed for its parcels
                .Concat(ConstructionScenario.AllParcels.SelectMany(p => new[] { p.From, p.To }))
                // 8.5: a node whose buildings wait for a berm and have no work for it (cancelled)
                .Concat(Radiation.BermSites.BareNodes())
                // 7.5: a node with solar stations — they are taken down here
                .Concat(Jobs.StationNodes())
                .Concat(ConstructionScenario.AllLines.SelectMany(l => new[] { l.A, l.B }
                    .Where(end => Solar.SolarFields.Get(l.Body, end) == null).Select(end => Node(l.Body, end)))), StringComparer.Ordinal);
            _nodes = set.Where(n => n != here).ToList();
            if (here != null) _nodes.Insert(0, here);
            _labels = _nodes.ToArray();
            if (here != null && here != _vesselNode) _chosen = here;   // the vessel came to another node: show it
            _vesselNode = here;
            if (_chosen == null || !_nodes.Contains(_chosen)) _chosen = _nodes.FirstOrDefault();
            if (_chosen == null)
            {
                _putInto = 0;
                return;
            }
            int at = _chosen.LastIndexOf(':');
            Work(_chosen.Substring(0, at), _chosen.Substring(at + 1), _chosen == here ? v : null);
        }

        /// <summary>The rows of the node body:biome; <paramref name="vessel"/> — the active vessel when it is at this node.</summary>
        void Work(string body, string biome, Vessel vessel)
        {
            _body = body;
            _biome = biome;
            if (_batchNode != Node(body, biome))
            {
                _batch.Clear();
                _batchNode = Node(body, biome);
            }
            var places = ConstructionScenario.PlacesOf(body, biome);
            // a place that does not read (a broken snapshot) is its own row: the others and its «Уничтожить» still work
            var facts = new Dictionary<int, PlaceFacts>();
            foreach (var p in places)
            {
                try
                {
                    facts[p.Id] = PlaceReader.Read(p.Part, p.Quantity);
                }
                catch (Exception e)
                {
                    if (_placeFailed.Add(p.Id))
                        Debug.LogError($"[Homestead] warehouse: place {p.Id} ({p.PartName}) of {body}:{biome} does not read: {e}");
                }
            }
            _header = Localizer.Format("#LOC_Homestead_Store_Header", Node(body, biome), places.Count,
                Colonies.Units.Tonnes(Math.Round(facts.Values.Sum(f => f.TotalT) * 1000)));
            var bodyRef = FlightGlobals.GetBodyByName(body);
            _here = vessel != null;
            var site = Unloading.Site(bodyRef, biome, vessel?.GetCrewCount() ?? 0, false);
            // the container being filled: still on this warehouse, readable, one piece, and the vessel still here
            var putInto = _putInto != 0 ? places.FirstOrDefault(p => p.Id == _putInto) : null;
            if (putInto == null || !_here || !facts.ContainsKey(putInto.Id) || ContainerPlaces.StackRefusal(putInto) != null)
            {
                _putInto = 0;
                putInto = null;
            }
            _slots = new List<SlotRow>();
            _wholes = new List<WholeRowUi>();
            if (_here)
            {
                int kerbals = vessel.GetCrewCount();
                _vesselLine = Localizer.Format("#LOC_Homestead_Store_Vessel", vessel.vesselName, site.NoWeightLimit
                    ? Localizer.Format("#LOC_Homestead_Store_LiftFree")
                    // Р52 а: a crane with its effect lifts for the vessel (the largest lift counts: it is never below a brigade's)
                    : site.CraneKN > 0 && site.CraneKN >= site.BrigadeKN
                        ? Localizer.Format("#LOC_Homestead_Store_LiftCrane", kerbals, Unloading.Kn(site.LiftKN),
                            bodyRef.displayName.LocalizeRemoveGender(), site.Crane ?? "")
                    : site.BrigadeKN > 0
                        // Р26: a brigade connected to the node lifts for the vessel too
                        ? Localizer.Format("#LOC_Homestead_Store_LiftBrigade", kerbals, Unloading.Kn(site.LiftKN),
                            bodyRef.displayName.LocalizeRemoveGender(), site.Brigade ?? "")
                        : Localizer.Format("#LOC_Homestead_Store_LiftGround", kerbals, Unloading.Kn(site.LiftKN),
                            bodyRef.displayName.LocalizeRemoveGender()));
                // not «vanishing»: a slot that does not read is said once in KSP.log, not twice a second
                var plan = Unloading.Plan(vessel.parts, kerbals, vessel.mainBody, biome, vessel.vesselName);
                foreach (var s in plan.Slots)
                    _slots.Add(new SlotRow
                    {
                        Part = s.PartRef, Slot = s.SlotIndex, PartName = s.Snapshot.GetValue("name"), Quantity = s.Quantity,
                        Line = Localizer.Format("#LOC_Homestead_Store_SlotLine", s.Holder, WarehouseActions.Named(s.Facts.Title, s.Quantity),
                            Measure(s.Facts, site)),
                        Refusal = s.Verdict == PlaceVerdict.Ok ? null : Unloading.Reason(s, plan),
                        PutRefusal = putInto != null ? PutRefusal(putInto, s, plan) : null,
                        Deploy = CampDeploy.IsModule(s.Snapshot) && !Halves.IsHalf(s.Snapshot)
                            ? DeploySource.OfSlot(s.PartRef, s.SlotIndex, s.Snapshot.GetValue("name"), s.Quantity) : null,
                    });
                foreach (var p in WholeParts.Candidates(vessel))
                {
                    // one part that fails is left out (said once): the other rows stay
                    try
                    {
                        var r = WholeParts.Row(p, site, kerbals);
                        _wholes.Add(new WholeRowUi
                        {
                            Part = p,
                            Line = Localizer.Format("#LOC_Homestead_Store_WholeLine", r.Facts.Title, Measure(r.Facts, site)),
                            Note = r.Snapshot != null && Inside(r.Snapshot) is string inside ? Localizer.Format("#LOC_Homestead_Store_Inside", inside) : null,
                            Refusal = r.Refusal,
                        });
                    }
                    catch (Exception e)
                    {
                        if (_wholeFailed.Add(p.flightID))
                            Debug.LogError($"[Homestead] warehouse: the row of {p.partInfo?.name} taken whole not worked out: {e}");
                    }
                }
                _packs = PackRows(body, biome, site);
                // a slot that did not read ends the list: said whenever it happens, the rows read before it stay (a slot the
                // warehouse refuses is no failure: its row says why)
                _hint = plan.Unread ? Localizer.Format("#LOC_Homestead_Store_TabUnread")
                    : plan.Slots.Count == 0 && _wholes.Count == 0 ? Localizer.Format("#LOC_Homestead_Store_VesselEmpty")
                    : null;
            }
            else
            {
                _vesselLine = null;
                _packs = new List<PackRow>();
                _hint = Localizer.Format(HighLogic.LoadedSceneIsFlight ? "#LOC_Homestead_Store_NoVessel" : "#LOC_Homestead_Store_NotFlight");
            }
            _putTitle = putInto != null && facts.TryGetValue(putInto.Id, out var pf) ? pf.Title : null;
            _places = new List<PlaceRow>();
            foreach (var p in places)
            {
                PlaceRow row = null;
                if (facts.TryGetValue(p.Id, out var f))
                {
                    try
                    {
                        row = PlaceRowOf(p, f, site, vessel);
                    }
                    catch (Exception e)
                    {
                        // its items or the vessel's room did not read: a broken row, «Уничтожить» still works
                        if (_placeFailed.Add(p.Id))
                            Debug.LogError($"[Homestead] warehouse: the row of place {p.Id} ({p.PartName}) of {body}:{biome} not worked out: {e}");
                    }
                }
                if (row == null)
                {
                    string broken = Localizer.Format("#LOC_Homestead_Store_PlaceUnread", p.PartName);
                    row = new PlaceRow { Id = p.Id, Title = p.PartName, Line = broken, Note = "", LoadRefusal = broken };
                }
                _places.Add(row);
            }
            Deployables(body, biome);
            JobRows(body, biome);
            ConcreteRow(body, biome);
            BermRows(body, biome);
            _linesLine = PowerLines.TabLine(body, biome);
            _stations = Jobs.Stations(body, biome).Select(m => new StationRow
            {
                ModuleId = m.Id, Refusal = Jobs.StripRefusal(body, biome, m),
                Line = Localizer.Format("#LOC_Homestead_Half_Row", m.Title, HomesteadUnits.Format(m.Out.TryGetValue(Solar.SolarSites.PowerResource, out int kw) ? kw : 0))
                    + (m.Field.Length > 0 ? ", " + Solar.SolarFields.TitleOf(body, m.Field) : ""),
            }).ToList();
            _planHere = BasePlan.SiteOf(body, biome) != null;
            _placeHere = _planHere && BasePlan.Slabs(body, biome);
            // on Kerbin's surface the construction department puts modules up (ФН42): its window, in the Space Center only
            _buildHere = !Colonies.Places.IsHomeSurfaceDepot(body, biome) || HomeSites.SitesWindow.Here;
            _sendHere = Parcels.Destinations(body, biome).Count > 0 || Roads.RoadParcels.Destinations(body, biome).Count > 0;
            int onWay = Parcels.Of(body, biome).Count;
            _parcelsLine = onWay > 0 ? Localizer.Format("#LOC_Homestead_Store_Parcels", onWay) : null;
        }

        /// <summary>Р60: where the slabs bind — the concrete in the tanks of the vessels at the base and the node's free stream of it.</summary>
        void ConcreteRow(string body, string biome)
        {
            _concreteLine = null;
            if (!BasePlan.Slabs(body, biome)) return;
            if (_sources.Length == 0)
                _sources = new[]
                {
                    Localizer.Format("#LOC_Homestead_Slab_SourceTanks"), Localizer.Format("#LOC_Homestead_Slab_SourceStream"),
                    Localizer.Format("#LOC_Homestead_Slab_SourceMix"),
                };
            double tanks = BasePlan.TanksT(body, biome);
            var reg = Routes.Fleets.Registry;
            double stream = reg != null && reg.TryGetDepot(body, biome, out var depot) ? BasePlan.StreamTPerDay(depot, out _) : 0;
            // Н2: what the slabs of the queue have booked of the stream while they gather (not free, but coming)
            double gathering = ConstructionScenario.JobsOf(body, biome).Where(j => j.IsSlab || j.IsPadPour).Sum(j => j.Flow) * BasePlan.StepT;
            _concreteLine = Localizer.Format("#LOC_Homestead_Slab_Have", Colonies.Units.Tonnes(Math.Round(tanks * 10) * 100),
                Colonies.Units.Tonnes(Math.Round(stream * 1000)));
            if (gathering > 0)
                _concreteLine += " " + Localizer.Format("#LOC_Homestead_Slab_HaveGathering", Colonies.Units.Tonnes(Math.Round(gathering * 1000)));
            else if (!(tanks > 0) && !(stream > 0))
                _concreteLine += "\n   " + Localizer.Format("#LOC_Homestead_Slab_HaveNone");
        }

        /// <summary>8.5 (И11): where buildings with people need a berm — the place's class and what a building takes; the buildings of the
        /// node still without one and without a work for it.</summary>
        void BermRows(string body, string biome)
        {
            _bermLine = null;
            _bare = new List<BareRow>();
            // whatever the switches: a building that waits must have its button (a berm is counted by the level kept, not by Kerbalism)
            foreach (var m in Radiation.BermSites.Bare(body, biome))
                _bare.Add(new BareRow
                {
                    ModuleId = m.Id,
                    Line = Localizer.Format(m.Berm == Radiation.Core.Berm.Waiting ? "#LOC_Homestead_Berm_BareWaiting" : "#LOC_Homestead_Berm_BareCamp", m.Title),
                });
            if (!Radiation.BermSites.Applies(body, biome)) return;
            if (_berms.Length == 0)
                _berms = new[] { Localizer.Format("#LOC_Homestead_Berm_ChoiceRegolith"), Localizer.Format("#LOC_Homestead_Berm_ChoiceWater") };
            double reg = Radiation.BermSites.Tons(body, biome, Radiation.Core.BermMaterial.Regolith, out double metres);
            double water = Radiation.BermSites.Tons(body, biome, Radiation.Core.BermMaterial.Water, out _);
            bool belt = Radiation.BermSites.LevelOf(body, biome).Class == Radiation.Core.RadClass.Belt;
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            _bermLine = Localizer.Format(belt ? "#LOC_Homestead_Berm_HaveBelt" : "#LOC_Homestead_Berm_HaveOpen", Jobs.Tonnes(reg),
                UI.Core.NumberFormat.Number(metres, 2, ru), Jobs.Tonnes(water));
        }

        /// <summary>Р25: the modules of a colony on the loaded vessels at the node, a row each — the module, its vessel, its mass and
        /// weight, why «Упаковать» and «На склад» are grey. A part that fails is left out (said once).</summary>
        List<PackRow> PackRows(string body, string biome, WarehouseSite site)
        {
            var rows = new List<PackRow>();
            foreach (var p in Jobs.PackCandidates(body, biome))
            {
                try
                {
                    string toVessel = Jobs.PackRefusal(p, JobRecord.IntoVessel, out var m);
                    string toStore = Jobs.PackRefusal(p, JobRecord.IntoStore, out _);
                    double t = m?.MassT ?? 0;
                    string measure = Colonies.Units.Tonnes(Math.Round(t * 1000));
                    if (!site.NoWeightLimit)
                        measure = Localizer.Format("#LOC_Homestead_Store_MassWeight", measure, Unloading.Kn(WarehouseRules.WeightKN(t, site.G)));
                    // П8: «Упаковать» lifts the module's piece — said when lighter than the module
                    double piece = m != null ? PlacePieces.PieceOf(WholeParts.SnapshotOf(p), "the tab's pack row") : double.NaN;
                    if (PieceRules.IsPiece(piece) && piece < t - 1e-6)
                    {
                        string pm = Colonies.Units.Tonnes(Math.Round(piece * 1000));
                        if (!site.NoWeightLimit)
                            pm = Localizer.Format("#LOC_Homestead_Store_MassWeight", pm, Unloading.Kn(WarehouseRules.WeightKN(piece, site.G)));
                        measure = Localizer.Format("#LOC_Homestead_Job_PackRowPiece", measure, pm);
                    }
                    rows.Add(new PackRow
                    {
                        Part = p, VesselRefusal = toVessel, StoreRefusal = toStore,
                        Line = Localizer.Format("#LOC_Homestead_Job_PackRowLine", m?.LongTitle ?? p.partInfo?.title, p.vessel?.vesselName, measure),
                    });
                }
                catch (Exception e)
                {
                    // the row stays, both buttons grey: the player sees the module and why
                    if (_packFailed.Add(p.flightID))
                        Debug.LogError($"[Homestead] warehouse: the row «Упаковать» of {p.partInfo?.name} not worked out: {e}");
                    string unread = Localizer.Format("#LOC_Homestead_Store_PlaceUnread", p.partInfo?.title ?? p.name);
                    rows.Add(new PackRow
                    {
                        Part = p, VesselRefusal = unread, StoreRefusal = unread,
                        Line = Localizer.Format("#LOC_Homestead_Job_PackRowLine", p.partInfo?.title ?? p.name, p.vessel?.vesselName, "?"),
                    });
                }
            }
            return rows;
        }

        /// <summary>The node's work queue, a row a work: its line, its state, whether it is first and holds inputs.</summary>
        void JobRows(string body, string biome)
        {
            _jobs = new List<JobRow>();
            var queue = ConstructionScenario.JobsOf(body, biome);
            for (int i = 0; i < queue.Count; i++)
            {
                var j = queue[i];
                var row = new JobRow
                {
                    Id = j.Id, First = i == 0, Line = Jobs.Line(j, i + 1), State = j.State, Title = j.Titles,
                    Done = Jobs.Tonnes(j.Done), Held = j.Booked.Count > 0,
                };
                // Р92: a vessel nobody is aboard pauses it — «Отнести» (not the player's own, not one carried already)
                var b = j.Blocker;
                if (b != null && !b.Crewed && !b.Active && !b.Splashed && Jobs.CarryOf(b.Id) == null)
                {
                    row.Carry = b.Id;
                    row.CarryName = b.Name;
                    row.CarryTip = Localizer.Format("#LOC_Homestead_Carry_ButtonTip", b.Name);
                }
                if (j.IsBerm)
                {
                    row.Berm = Jobs.BermLine(j);
                    row.BermWater = j.Material == Radiation.Core.BermMaterial.Water;
                    row.BermPour = !j.BermIn;
                    if (row.BermPour && !(BasePlan.TanksT(body, biome, Jobs.BermResource(j)) > 0))
                        row.PourRefusal = Localizer.Format("#LOC_Homestead_Berm_TanksEmpty", Localizer.Format(row.BermWater ? "#LOC_Homestead_Berm_OfWater" : "#LOC_Homestead_Berm_OfDirt"));
                }
                if (j.IsPadPour && !j.ConcreteIn)
                {
                    row.PadPour = true;
                    if (!(BasePlan.TanksT(body, biome) > 0)) row.PourRefusal = Localizer.Format("#LOC_Homestead_Pad_TanksEmpty");
                }
                _jobs.Add(row);
            }
            _jobsHeader = _jobs.Count > 0 ? Localizer.Format("#LOC_Homestead_Job_Heading", _jobs.Count) : null;
        }

        /// <summary>Р7, Н7: each module's «Развернуть» alone, and the batch — what of it is still there (another node, a place
        /// gone or changed, a slot emptied drops out), checked together.</summary>
        void Deployables(string body, string biome)
        {
            var shown = new Dictionary<string, DeploySource>();
            foreach (var s in _slots.Where(x => x.Deploy != null))
            {
                shown[s.Deploy.Key] = s.Deploy;
                DeployState(new[] { s.Deploy }, body, biome, s.Deploy.Key, out s.DeployRefusal, out s.DeployNote);
            }
            foreach (var p in _places.Where(x => x.Deploy != null))
            {
                shown[p.Deploy.Key] = p.Deploy;
                DeployState(new[] { p.Deploy }, body, biome, p.Deploy.Key, out p.DeployRefusal, out p.DeployNote);
                var unpack = UnpackState(new[] { p.Deploy }, body, biome, p.Deploy.Key, out p.UnpackRefusal, out p.UnpackNote);
                p.CanPick = unpack?.Missing != null && unpack.Missing.Count > 0;
            }
            _allToBatch = _places.Count(x => x.Deploy != null) >= 2 && _places.Any(x => x.Deploy != null && _batch.All(b => b.Key != x.Deploy.Key));
            for (int i = _batch.Count - 1; i >= 0; i--)
            {
                if (shown.TryGetValue(_batch[i].Key, out var now) && now.PartName == _batch[i].PartName && now.Quantity == _batch[i].Quantity)
                    _batch[i] = now;
                else
                    _batch.RemoveAt(i);
            }
            _batchLine = _batchRefusal = _batchNote = _batchUnpackRefusal = _batchUnpackNote = null;
            if (_batch.Count == 0) return;
            var plan = DeployState(_batch, body, biome, "batch", out _batchRefusal, out _batchNote);
            UnpackState(_batch, body, biome, "batch", out _batchUnpackRefusal, out _batchUnpackNote);
            bool read = plan != null && plan.Items.Count > 0;
            _batchLine = Localizer.Format("#LOC_Homestead_Store_BatchLine", read ? plan.Titles : _batch.Count.ToString(),
                read ? CampSites.Tonnes(plan.MassT) : "");
        }

        /// <summary>The check of <paramref name="sources"/> for the tab: why not, or a note on what the press asks first. A failure
        /// is said once per <paramref name="key"/> in KSP.log, the button grey.</summary>
        DeployPlan DeployState(IList<DeploySource> sources, string body, string biome, string key, out string refusal, out string note)
        {
            note = null;
            try
            {
                var plan = CampDeploy.Check(body, biome, sources);
                refusal = plan.Refusal;
                note = plan.LightFor != null ? Localizer.Format("#LOC_Homestead_Store_DeployLight", plan.LightFor)
                    : plan.AskRoutes != null ? Localizer.Format("#LOC_Homestead_Store_DeployRoute")
                    : plan.Notes.Count > 0 ? string.Join(" ", plan.Notes.ToArray())
                    : null;
                return plan;
            }
            catch (Exception e)
            {
                if (_deployFailed.Add(key))
                    Debug.LogError($"[Homestead] warehouse: whether {key} of {body}:{biome} deploys as a camp not worked out: {e}");
                refusal = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
                return null;
            }
        }

        /// <summary>The check of «Распаковать» (a brigade's work, Jobs) for the tab: why not, or a note — what the press asks first,
        /// a module too heavy for the brigade's lift. A failure is said once per <paramref name="key"/> in KSP.log, the button grey.</summary>
        DeployPlan UnpackState(IList<DeploySource> sources, string body, string biome, string key, out string refusal, out string note)
        {
            note = null;
            try
            {
                var plan = Jobs.Check(body, biome, sources, out var slabs);
                refusal = plan.Refusal;
                // П8 (ПК15): the brigade lifts each module by its piece
                var heaviest = plan.Items.Select(i => (Item: i, Lift: Jobs.LiftOf(i, out bool piece), Piece: piece)).OrderByDescending(x => x.Lift).FirstOrDefault();
                note = plan.LightFor != null ? Localizer.Format("#LOC_Homestead_Store_DeployLight", plan.LightFor)
                    : plan.AskRoutes != null ? Localizer.Format("#LOC_Homestead_Store_DeployRoute")
                    : heaviest.Item != null && refusal == null ? Jobs.HeavyNote(body, biome, heaviest.Lift, heaviest.Item.Module.LongTitle, false, heaviest.Piece)
                    : null;
                // 7.2: the slabs it needs (with the refusal too: what it would take)
                if (slabs?.Note != null) note = note == null ? slabs.Note : note + " " + slabs.Note;
                return plan;
            }
            catch (Exception e)
            {
                if (_deployFailed.Add("unpack " + key))
                    Debug.LogError($"[Homestead] warehouse: whether {key} of {body}:{biome} may be unpacked not worked out: {e}");
                refusal = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
                return null;
            }
        }

        /// <summary>Why the vessel's slot may not go into the container being filled; a failure to tell — the place's «not read»
        /// (said once in KSP.log), the button grey.</summary>
        string PutRefusal(Place container, UnloadSlot s, UnloadPlan plan)
        {
            try
            {
                return ContainerPlaces.PutRefusal(container, s, plan);
            }
            catch (Exception e)
            {
                if (_placeFailed.Add(container.Id))
                    Debug.LogError($"[Homestead] warehouse: whether place {container.Id} ({container.PartName}) takes an item not worked out: {e}");
                return Localizer.Format("#LOC_Homestead_Store_PlaceUnread", container.PartName);
            }
        }

        /// <summary>The row of a place that read (<paramref name="f"/>): its line, «flown», where from, why it cannot be loaded, and
        /// a container's items.</summary>
        PlaceRow PlaceRowOf(Place p, PlaceFacts f, WarehouseSite site, Vessel vessel)
        {
            {
                var note = new List<string>
                {
                    Localizer.Format(p.Flown ? "#LOC_Homestead_Store_Flown" : "#LOC_Homestead_Store_NotFlown"),
                };
                if (!string.IsNullOrEmpty(p.From)) note.Add(Localizer.Format("#LOC_Homestead_Store_From", p.From));
                var row = new PlaceRow
                {
                    Id = p.Id, Title = WarehouseActions.Named(f.Title, p.Quantity),
                    Line = Localizer.Format("#LOC_Homestead_Store_PlaceLine", WarehouseActions.Named(f.Title, p.Quantity), Measure(f, site)),
                    Note = string.Join(", ", note),
                    Piece = PlacePieces.Line(p),
                    LoadRefusal = _here ? WarehouseActions.Target(vessel, p, site).Refusal : NotHere,
                    Container = ContainerPlaces.IsContainer(p),
                    ContainerRefusal = ContainerPlaces.StackRefusal(p),
                    Deploy = CampDeploy.IsModule(p.Part) && !Halves.IsHalf(p.Part) ? DeploySource.OfPlace(p) : null,   // 7.5: a half waits for its other
                };
                if (row.Container)
                    foreach (var i in ContainerPlaces.Items(p))
                        row.Inner.Add(new InnerRow
                        {
                            PlaceId = p.Id, Slot = i.SlotIndex, Quantity = i.Quantity, PartName = i.PartName,
                            // the indent in code: Localizer.Format with arguments folds two spaces into one
                            Line = "      " + Localizer.Format("#LOC_Homestead_Store_InnerLine",WarehouseActions.Named(i.Facts.Title, i.Quantity), Measure(i.Facts, site)),
                            Note = Inside(i.Part) is string inner ? Localizer.Format("#LOC_Homestead_Store_Inside", inner) : null,
                            LoadRefusal = row.ContainerRefusal ?? (_here ? ContainerPlaces.Target(vessel, p, i, site).Refusal : NotHere),
                            TakeRefusal = row.ContainerRefusal,
                        });
                return row;
            }
        }

        static string NotHere => Localizer.Format("#LOC_Homestead_Store_NotHere");

        /// <summary>«4 т, вес 5,69 кН» on a ground with weight; «4 т» on orbit and Kerbin. Of one piece of a stack.</summary>
        static string Measure(PlaceFacts f, WarehouseSite site)
        {
            string t = Colonies.Units.Tonnes(Math.Round(f.PieceT * 1000));
            return site.NoWeightLimit ? t
                : Localizer.Format("#LOC_Homestead_Store_MassWeight", t, Unloading.Kn(WarehouseRules.WeightKN(f.PieceT, site.G)));
        }

        /// <summary>The items a container holds (its own inventory, the first level), or null.</summary>
        static string Inside(ConfigNode part)
        {
            var names = new List<string>();
            foreach (var m in part.GetNodes("MODULE"))
            {
                var stored = m.GetValue("name") == "ModuleInventoryPart" ? m.GetNode("STOREDPARTS") : null;
                if (stored == null) continue;
                foreach (var sp in stored.GetNodes("STOREDPART"))
                {
                    var pn = sp.GetNode("PART");
                    if (pn == null) continue;
                    int q = 1;
                    sp.TryGetValue("quantity", ref q);
                    var name = pn.GetValue("name");
                    names.Add(WarehouseActions.Named(PartLoader.getPartInfoByName(name)?.title ?? name, q));
                }
            }
            return names.Count == 0 ? null : string.Join(", ", names);
        }

        /// <summary>Р33: «Подобрать партию» — the batch becomes the place and the warehouse's modules that close its sums (Jobs.Pick).</summary>
        void PickBatch(string body, string biome, int placeId)
        {
            var batch = Jobs.Pick(body, biome, placeId, out string why);
            if (batch == null)
            {
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Job_PickNone", why));
                return;
            }
            _batch.Clear();
            _batch.AddRange(batch);
            _batchNode = Node(body, biome);
            var plan = Jobs.Check(body, biome, batch);
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Job_Picked", plan.Items.Count > 0 ? plan.Titles : batch.Count.ToString()));
        }

        /// <summary>Р46: a cancel loses the work's CP·days — asked first.</summary>
        void AskCancel(JobRow row)
        {
            var job = ConstructionScenario.Job(row.Id);
            if (job == null)
            {
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Job_Gone"));
                return;
            }
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadJobCancel",
                    job.IsSlab
                        ? Localizer.Format(job.ForJob > 0 && ConstructionScenario.Job(job.ForJob) != null ? "#LOC_Homestead_Slab_CancelTextFor" : "#LOC_Homestead_Slab_CancelText",
                            row.Title, job.Node, ConstructionScenario.Job(job.ForJob)?.Titles ?? "")
                        : job.IsBerm ? Localizer.Format("#LOC_Homestead_Berm_CancelText", job.Title, job.Node)
                        : job.IsPadWork ? Localizer.Format("#LOC_Homestead_Pad_CancelText", job.Node)
                        : job.IsCarry ? Localizer.Format("#LOC_Homestead_Carry_CancelText", job.Vessel, job.Node, row.Done)
                        : job.IsCrane ? Localizer.Format("#LOC_Homestead_Crane_CancelText", row.Title, job.Node, row.Done)
                        : job.IsYard ? Yard.YardOrders.CancelText(job)
                        : job.IsModule ? Departments.ModuleBuilds.CancelText(job)
                        : job.IsService ? Jobs.ServiceCancelText(job)
                        : job.IsField ? Localizer.Format("#LOC_Homestead_Field_CancelText", row.Title, job.Node)
                        : job.IsLine ? Localizer.Format(job.IsLineDown ? "#LOC_Homestead_Line_DownCancelText" : "#LOC_Homestead_Line_CancelText", row.Title, job.Node)
                        : job.IsRoad ? Roads.RoadBuilds.CancelText(job)
                        : job.IsStrip ? Localizer.Format("#LOC_Homestead_Half_CancelText", job.Title, job.Node, row.Done)
                        : Localizer.Format(job.IsPack ? "#LOC_Homestead_Job_CancelTextPack" : row.Held ? "#LOC_Homestead_Job_CancelTextHeld" : "#LOC_Homestead_Job_CancelText",
                            row.Title, job.Node, row.Done),
                    Localizer.Format("#LOC_Homestead_Job_CancelTitle"), HighLogic.UISkin,
                    new DialogGUIButton(Localizer.Format("#LOC_Homestead_Job_Cancel"), () =>
                    {
                        // called by the dialog's button: nothing above it would catch or say a failure
                        try
                        {
                            Messenger.DisplayMessage(Jobs.Cancel(row.Id));
                        }
                        catch (Exception e)
                        {
                            Debug.LogError($"[Homestead] jobs: cancelling work {row.Id} failed: {e}");
                            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                        }
                        _uiRefreshNow?.Invoke();
                    }),
                    new DialogGUIButton(Localizer.Format("#LOC_Homestead_Store_Cancel"), () => { })),
                false, HighLogic.UISkin);
        }

        /// <summary>A refusal of the plan's window, if any.</summary>
        static void Said(string refusal)
        {
            if (refusal != null) Messenger.DisplayMessage(refusal);
        }

        static void Show(List<string> lines)
        {
            foreach (var line in lines)
                Messenger.DisplayMessage(line);
        }

        /// <summary>Р34: «уничтожить» gives nothing back — asked first.</summary>
        void AskDestroy(PlaceRow row)
        {
            var place = ConstructionScenario.Find(row.Id);
            if (place == null)
            {
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Store_SlotGone"));
                return;
            }
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadStoreDestroy",
                    Localizer.Format("#LOC_Homestead_Store_DestroyText", row.Title, Node(place.Body, place.Biome)),
                    Localizer.Format("#LOC_Homestead_Store_DestroyTitle"), HighLogic.UISkin,
                    new DialogGUIButton(Localizer.Format("#LOC_Homestead_Store_Destroy"), () =>
                    {
                        // called by the dialog's button: nothing above it would catch or say a failure
                        try
                        {
                            Messenger.DisplayMessage(WarehouseActions.Destroy(row.Id));
                        }
                        catch (Exception e)
                        {
                            Debug.LogError($"[Homestead] warehouse: destroying place {row.Id} failed: {e}");
                            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                        }
                        if (_putInto == row.Id) _putInto = 0;
                        _uiRefreshNow?.Invoke();
                    }),
                    new DialogGUIButton(Localizer.Format("#LOC_Homestead_Store_Cancel"), () => { })),
                false, HighLogic.UISkin);
        }

        static string Node(string body, string biome) => $"{body}:{biome}";
    }
}
