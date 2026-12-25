using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Radiation.Core;

namespace Homestead.Construction
{
    /// <summary>
    /// A work of a node's queue (ECONOMY_draft.txt 24.5, Р25, Р40–Р46; stage 7, portion 7-1г), the record of ConstructionScenario.
    /// «unpack» — a batch of packed modules taken off the node's warehouse (Р33, Р34) that the brigades' CP put into the
    /// depot. The places it holds are off the warehouse while it waits and runs (nothing else of the warehouse touches them),
    /// and go back there when it is cancelled (Р46). «pack» (Р25, portion 7-1г-2) — a module of a colony attached to a vessel at
    /// the node, its part known by its persistentId; the part stays on its vessel while the work waits and runs, and goes into a
    /// frame at its end — a frame on a vessel at the node, or a frame of the warehouse (<see cref="Into"/>). Its order in the
    /// queue is its order in the scenario's list. «slab» (Р41, Р43, Р60; 24.10 Н2, Н8; portion 7.2) — the concrete slab of a square of
    /// an unpack (<see cref="ForJob"/>): its concrete — taken of the tanks at the queueing (<see cref="TankT"/>) and gathered by the
    /// node's free stream (<see cref="StreamT"/>, <see cref="GotT"/> so far, <see cref="Flow"/> steps a day booked while it gathers) —
    /// then the brigades' work (<see cref="Work"/> — 0,2 CP·day a tonne); done, the cell holds the slab (PlanCell), set 3 days later.
    /// An unpack on slabs (<see cref="Squares"/>, 7.2) begins its step «модуль» only when the slabs of its squares have set.
    /// «carry» (Р92, portion 7-2в) — «Отнести»: a vessel with no kerbal aboard, or debris, standing in a square of the queue
    /// (<see cref="VesselId"/>, its name and mass at the queueing), set by the brigades on the nearest free place outside the works;
    /// <see cref="ForJob"/> — the work it stood in the way of when it was queued (its place in the queue: before that one; 0 — none;
    /// nothing reads it later, and it is not reset when that work goes).
    /// «crane_up», «crane_down» (Р54; portion 7.3) — the brigades deploy or fold the crane of a part (<see cref="PartId"/>) of a vessel
    /// at the node: the crane's tonnes in CP·days; deployed — ConstructionScenario's CRANE record (Cranes), folded — none.
    /// «yard» (todo/shipyard-roster-tz.md, Y-6; rules_roster.txt РС7, РС11, РС37; portion 7-6в-3) — a ship of the yard's order
    /// <see cref="OrderId"/> (YardScenario): its work — the order's (dry mass + 1 t a part, КЛВ2); begun at the queueing (it holds
    /// nothing of the depot: its materials gather by the order's own reserves); it takes CP while its work done is below the whole
    /// work × the smallest share of a material gathered (JobsYard), done — the order is built.
    /// «module» (todo/departments-tz.md, D-4; rules_departments.txt ОТ21–ОТ30) — a module of a colony built on the spot: its order
    /// (<see cref="Build"/>: the pair part + recipe, paid, the departments it needs, its materials and their reserves) lives in the
    /// work; begun at the queueing, it holds nothing of the depot; it takes CP while its body has the departments it needs (ОТ35)
    /// and its work done is below its mass × the smallest share of a material gathered (ОТ28, as «yard»), done — the module falls
    /// on the node's warehouse (JobsModule, D-5).
    /// «berm» (stage 8, 8.5; rules_radiation.txt РД6) — the berm of a building with people of the node (<see cref="ModuleId"/>, its record
    /// Valve.Core.ModuleRecord): regolith of the place — the brigades' work, 0,1 CP·day a tonne; water (and the Dirt of an orbital
    /// node) comes of the tanks and the node's free stream first (<see cref="GotT"/>, <see cref="Flow"/>); water needs no CP: its
    /// <see cref="Done"/> is its tonnes in. Done — the building's berm is done (JobsBerm).
    /// «service» (todo/eng-tz.md Э9г, Э9д) — the maintenance of a ship at the node (<see cref="Upkeep"/>, the ship and its nodes, their
    /// materials and reserves): by the yard — the brigades' CP, as «yard»; by the node's workshops — their own rate while the node's
    /// Maintenance is booked for them, no CP (JobsService). Begun at the queueing; done — the nodes are as new.
    /// «strip» (7.5; Р79–Р82) — a solar station of the node (<see cref="ModuleId"/>) taken down by the brigades: its power is held of the
    /// depot from the step's start (BOOKED); done — its half falls on the warehouse (JobsStrip, Halves).
    /// «line», «line_down» (7.5; Р95, Р83) — power lines to another node of the body laid (their cable and converters are off the
    /// warehouse from the queueing) or one of them rolled up (JobsLine, PowerLines); they hold nothing of the depot.
    /// «field» (7.5; С33, Р96) — a solar station of the warehouse (its PLACE) put up in a field of the node (JobsField, Solar/SolarFields);
    /// BOOKED — what the station takes a day, from the step's start.
    /// In the save:
    ///   JOB { id; kind = unpack | pack | slab | carry | crane_up | crane_down | yard | module | berm | service | strip | line | line_down | field; body; biome; work; done; started; queued; startedAt; waste;
    ///         placeKey; terminalOk;
    ///         [pack:] part_pid; part; vessel; title; mass; [piece_t — the module's piece, П8]; into = vessel | store;
    ///         [slab:] [x; y]; slab; [angle]; tank; stream; got; flow; flowAt; for;
    ///         [carry:] vessel_id; vessel; mass; for;
    ///         [crane_up, crane_down:] part_pid; part; vessel; kn; mass;
    ///         [yard:] order;
    ///         [module:] BUILD {…} (Departments.ModuleOrder);
    ///         [strip:] module; title; recipe; mass;
    ///         [line, line_down:] to; count; km; cable; [line];
    ///         [field:] field; title; recipe; mass;
    ///         [service:] SERVICE {…} (Service.ServiceOrder);
    ///         [road:] piece; ROADWORK {…} (Roads.RoadOrder);
    ///         [padsoil, pad:] lat; lon; top; bottom; reach; pqsMin; pqsMax; cells; soil; [pad:] slab; tank; stream; got; flow; flowAt; for;
    ///         [berm:] [x; y]; module; title; material = regolith | water; tons; got; flow; flowAt;
    ///         BOOKED { &lt;resource&gt; = &lt;steps&gt; } PLACE {…} … SQUARE { [x; y]; slab; title; [key; people; field]; slabJob; cell } … }
    /// started — its step «модуль» began: BOOKED is what it holds of the depot (Р42), given back at the end, when the whole batch
    /// joins, or at a cancel (a pack holds nothing); a slab's — its concrete is all there and its work began. waste — the way of the
    /// batch's waste the player picked (WasteSites.Signature), or "".
    /// </summary>
    public sealed class JobRecord
    {
        public const string NodeName = "JOB";
        public const string Unpack = "unpack", Pack = "pack", Slab = "slab", Carry = "carry", CraneUp = "crane_up", CraneDown = "crane_down",
            Yard = "yard", Module = "module", Berm = "berm", Service = "service", Strip = "strip", Line = "line", LineDown = "line_down", Field = "field", Road = "road", PadSoil = "padsoil", PadPour = "pad";
        public const string IntoVessel = "vessel", IntoStore = "store";

        public int Id;
        public string Kind = Unpack;
        public string Body, Biome;
        /// <summary>CP·days the work needs (Р40: the batch's tonnes) and has had.</summary>
        public double Work, Done;
        /// <summary>Р42: the step began — the depot holds <see cref="Booked"/> for it.</summary>
        public bool Started;
        public double QueuedUT, StartedUT = -1;
        public string Waste = "";
        /// <summary>What the check at the queueing found with the vessel at the node, kept for the checks at its start and end
        /// (in the background no vessel is there): the one-per-biome key (DepotRewards.PlaceKey; "" — none) and that the
        /// batch's terminal was accepted at its site (on Kerbin a stock site under the vessel).</summary>
        public string PlaceKey = "";
        public bool TerminalOk;
        public readonly Dictionary<string, int> Booked = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>The places of the batch, with their warehouse ids (they come back with them).</summary>
        public readonly List<Place> Places = new List<Place>();
        /// <summary>A pack: the module's part (persistentId), its name, the vessel's name at the queueing, the module's title and
        /// mass (А2: its recipe's), t; where it goes — a frame on a vessel at the node, or a frame of the warehouse.</summary>
        public uint PartId;
        public string PartName = "", Vessel = "", Title = "", Into = IntoVessel;
        public double PackT;
        /// <summary>A pack: the module's indivisible piece, t (П8, ПК15: «Упаковать» lifts it by its piece, the work stays by its
        /// mass); NaN — not counted (no list of pieces, a save before 0.8.127): it lifts whole.</summary>
        public double PackPieceT = double.NaN;

        public bool IsPack => Kind == Pack;
        public bool IsSlab => Kind == Slab;
        public bool IsCarry => Kind == Carry;
        /// <summary>A crane's deployment or folding (7.3).</summary>
        public bool IsCrane => Kind == CraneUp || Kind == CraneDown;
        /// <summary>A ship of the yard (7-6в-3).</summary>
        public bool IsYard => Kind == Yard;
        /// <summary>A module built on the spot (D-4).</summary>
        public bool IsModule => Kind == Module;
        /// <summary>The berm of a building with people (8.5).</summary>
        public bool IsBerm => Kind == Berm;
        /// <summary>A ship's maintenance (Э9г, Э9д).</summary>
        public bool IsService => Kind == Service;

        /// <summary>A solar station taken down (7.5): the station's record (<see cref="ModuleId"/>), its title and mass (<see cref="Title"/>,
        /// <see cref="PackT"/>), its recipe.</summary>
        public bool IsStrip => Kind == Strip;

        /// <summary>Power lines laid or one rolled up (7.5): the other node, how many, the way from centre to centre, km, the kits' cable
        /// in them, km; a line rolled up — the pair's record (PowerLine.Id).</summary>
        public bool IsLine => Kind == Line || Kind == LineDown;
        public bool IsLineDown => Kind == LineDown;
        public string LineTo = "";
        public int LineCount, LineId;
        public double LineKm, LineCableKm;

        /// <summary>A solar station put up in a field (7.5): the field's name (BaseSite.Name); its title, recipe and mass — <see cref="Title"/>,
        /// <see cref="RecipeKey"/>, <see cref="PackT"/>.</summary>
        public bool IsField => Kind == Field;
        public string FieldName = "";
        public string RecipeKey = "";

        /// <summary>A road or a ropeway to another base (ДО-3): its order (null for the other kinds).</summary>
        public bool IsRoad => Kind == Road;
        public Homestead.Roads.RoadOrder Way;

        /// <summary>A landing pad of concrete (todo/pad-tz.md З5): the soil first, then the concrete — its tonnes, the tanks' and the stream's as a slab's
        /// (<see cref="SlabT"/>, <see cref="TankT"/>, <see cref="StreamT"/>, <see cref="GotT"/>, <see cref="Flow"/>), <see cref="ForJob"/> — the work of its
        /// soil while that is not done. Where it lies, its height and the cells under it are written at the order (Passengers.Core.Pad).</summary>
        public bool IsPadSoil => Kind == PadSoil;
        public bool IsPadPour => Kind == PadPour;
        public bool IsPadWork => IsPadSoil || IsPadPour;
        public double PadLat, PadLon, PadTop, PadBottom, PadReach, PadSoilT;
        public int PqsMin, PqsMax;
        public List<Core.GridCell> PadCells = new List<Core.GridCell>();

        /// <summary>A ship's maintenance: what of which ship (null for the other kinds).</summary>
        public Homestead.Service.ServiceOrder Upkeep;

        /// <summary>A berm: the building's record at its node (ModuleRecord.Id; its title — <see cref="Title"/>), what it is made of,
        /// its tonnes; <see cref="GotT"/>, <see cref="Flow"/>, <see cref="FlowUT"/> — what came of the tanks and the stream
        /// (as a slab's concrete), where its stuff has to come (<see cref="BermGathers"/>).</summary>
        public int ModuleId;
        public BermMaterial Material;
        public double BermT;

        /// <summary>The berm's stuff comes of the tanks and the stream: water, or the Dirt of an orbital node.</summary>
        public bool BermGathers => BermRules.Gathers(Material, Biome != null && Biome.StartsWith("Orbit", StringComparison.Ordinal));

        /// <summary>A berm's stuff is all there.</summary>
        public bool BermIn => !BermGathers || GotT >= BermT - Core.SlabRules.Eps;

        /// <summary>A module built on the spot: its order (null for the other kinds).</summary>
        public Departments.ModuleOrder Build;

        /// <summary>A ship of the yard: its order's id (YardOrder.Id).</summary>
        public string OrderId = "";
        /// <summary>A ship of the yard, a module built on the spot, a ship's maintenance or a road (not saved): the work it may have had so far — the whole × the
        /// smallest share of a material gathered (РС7, ОТ28; JobsYard, JobsModule set it every check, the CP never go over it). 0 —
        /// not looked at yet.</summary>
        public double YardCap;

        /// <summary>A crane's work: what the crane lifts, kN, and its mass, t (the part's at the queueing: set in the VAB only).</summary>
        public double CraneKN, CraneT;

        /// <summary>A carry: the vessel (its id; <see cref="Vessel"/> — its name at the queueing) and its mass then, t.</summary>
        public Guid VesselId;
        public double CarryT;

        /// <summary>A square of an unpack's module (7.2, Р43: held from the queueing): its cell of the plan (none — a node without a
        /// plan), whether the module stands on a slab, the module's title, the slab's work still to do (its id; 0 — none) and the
        /// plan's record of the slab it stands on (PlanCell id; 0 — none yet, or no slab).</summary>
        public sealed class Square
        {
            public bool HasCell;
            public int X, Y;
            public bool NeedsSlab;
            public string Title = "";
            public int SlabJob, CellId;
            /// <summary>8.5 (РД8): the module's recipe and whether it is a building with people — what the reactors' zones mind; "" — queued
            /// before 0.9.2.</summary>
            public string Key = "";
            public bool People;
            /// <summary>7.5: the other cells the module holds (AreaRules); none — of one cell, or queued before 0.9.9.</summary>
            public List<Core.GridCell> Field = new List<Core.GridCell>();

            /// <summary>Every cell of the plan it holds.</summary>
            public IEnumerable<Core.GridCell> Cells => HasCell ? new[] { Cell }.Concat(Field) : Enumerable.Empty<Core.GridCell>();
            public Core.GridCell Cell => new Core.GridCell(X, Y);
            public string Where => HasCell ? $"{X},{Y}" : "-";
        }

        /// <summary>An unpack's squares, a module a square (in the order of its places and their stacks); empty — queued before 7.2,
        /// or with «Стройка базы» off (no slabs, no squares).</summary>
        public readonly List<Square> Squares = new List<Square>();

        /// <summary>A slab: its cell (none — a node without a plan), its concrete, t — of the tanks, by the stream, gathered so far;
        /// the steps a day of the node's concrete booked while it gathers (0 — none) and the UT gathered up to; the unpack it is
        /// for (0 — none: that one was cancelled).</summary>
        public bool HasCell;
        public int X, Y;
        public double SlabT, TankT, StreamT, GotT;
        /// <summary>A slab's long side, degrees from the north to the east (SlabRules.Angle); 0 — along the meridian.</summary>
        public double Angle;
        public int Flow;
        public double FlowUT = -1;
        public int ForJob;

        /// <summary>A slab's concrete is all there: its work may begin.</summary>
        public bool ConcreteIn => TankT + GotT >= SlabT - Core.SlabRules.Eps;
        public Core.GridCell Cell => new Core.GridCell(X, Y);
        public string Where => HasCell ? $"{X},{Y}" : "-";

        // not saved
        /// <summary>What it does now, as the window says it — runs, stands, waits and why (Jobs.Tick); null — not looked at yet.</summary>
        public string State;
        /// <summary>It takes CP now (Jobs.Tick: begun, nothing pauses it, not done) — the brigades of its node work.</summary>
        public bool Goes;
        /// <summary>What the work lifts, t (Р52 б: heavier than the brigade lifts — a crane): an unpack — its heaviest module's piece
        /// (П8), a pack — the module's piece, a carry — the vessel; &lt; 0 — not read yet.</summary>
        public double HeaviestT = -1;
        public string HeaviestTitle;
        /// <summary>П8: <see cref="HeaviestT"/> is a module's counted piece — the texts say «its piece weighs»; false — the whole
        /// module or vessel («weighs»).</summary>
        public bool HeaviestIsPiece;
        /// <summary>The titles of the batch, «Жилой модуль, Модуль ЖО ×2» (Jobs fills it).</summary>
        public string Titles;
        /// <summary>The batch's mass, t, as the camp and the work count it.</summary>
        public double MassT;
        /// <summary>Р92: the vessel standing in its square now (Jobs: SquaresWait, LookAtSlab); null — none.</summary>
        internal BasePlan.PlanVessel Blocker;

        public string Node => $"{Body}:{Biome}";
        public double Left => Math.Max(0, Work - Done);

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("id", Id);
            n.AddValue("kind", Kind ?? Unpack);
            n.AddValue("body", Body ?? "");
            n.AddValue("biome", Biome ?? "");
            n.AddValue("work", Work.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("done", Done.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("started", Started);
            n.AddValue("queued", QueuedUT.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("startedAt", StartedUT.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("waste", Waste ?? "");
            n.AddValue("placeKey", PlaceKey ?? "");
            n.AddValue("terminalOk", TerminalOk);
            if (IsPack)
            {
                n.AddValue("part_pid", PartId);
                n.AddValue("part", PartName ?? "");
                n.AddValue("vessel", Vessel ?? "");
                n.AddValue("title", Title ?? "");
                n.AddValue("mass", PackT.ToString("R", CultureInfo.InvariantCulture));
                if (!double.IsNaN(PackPieceT)) n.AddValue("piece_t", PackPieceT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("into", Into ?? IntoVessel);
            }
            if (IsSlab)
            {
                if (HasCell)
                {
                    n.AddValue("x", X);
                    n.AddValue("y", Y);
                }
                n.AddValue("slab", SlabT.ToString("R", CultureInfo.InvariantCulture));
                if (Angle != 0) n.AddValue("angle", Angle.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("tank", TankT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("stream", StreamT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("got", GotT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("flow", Flow);
                n.AddValue("flowAt", FlowUT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("for", ForJob);
            }
            if (IsPadWork)
            {
                foreach (var (key, v) in new[] { ("lat", PadLat), ("lon", PadLon), ("top", PadTop), ("bottom", PadBottom), ("reach", PadReach), ("soil", PadSoilT) })
                    n.AddValue(key, v.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("pqsMin", PqsMin);
                n.AddValue("pqsMax", PqsMax);
                n.AddValue("cells", Core.AreaRules.Text(PadCells));
            }
            if (IsPadPour)
            {
                foreach (var (key, v) in new[] { ("slab", SlabT), ("tank", TankT), ("stream", StreamT), ("got", GotT), ("flowAt", FlowUT) })
                    n.AddValue(key, v.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("flow", Flow);
                n.AddValue("for", ForJob);
            }
            if (IsCrane)
            {
                n.AddValue("part_pid", PartId);
                n.AddValue("part", PartName ?? "");
                n.AddValue("vessel", Vessel ?? "");
                n.AddValue("kn", CraneKN.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("mass", CraneT.ToString("R", CultureInfo.InvariantCulture));
            }
            if (IsYard)
                n.AddValue("order", OrderId ?? "");
            if (IsModule)
                Build?.Save(n);
            if (IsService)
                Upkeep?.Save(n);
            if (IsRoad)
                Way?.Save(n);
            if (IsBerm)
            {
                if (HasCell)
                {
                    n.AddValue("x", X);
                    n.AddValue("y", Y);
                }
                n.AddValue("module", ModuleId);
                n.AddValue("title", Title ?? "");
                n.AddValue("material", BermRules.Key(Material));
                n.AddValue("tons", BermT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("got", GotT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("flow", Flow);
                n.AddValue("flowAt", FlowUT.ToString("R", CultureInfo.InvariantCulture));
            }
            if (IsLine)
            {
                n.AddValue("to", LineTo ?? "");
                n.AddValue("count", LineCount);
                n.AddValue("km", LineKm.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("cable", LineCableKm.ToString("R", CultureInfo.InvariantCulture));
                if (IsLineDown) n.AddValue("line", LineId);
            }
            if (IsField)
            {
                n.AddValue("field", FieldName ?? "");
                n.AddValue("title", Title ?? "");
                n.AddValue("recipe", RecipeKey ?? "");
                n.AddValue("mass", PackT.ToString("R", CultureInfo.InvariantCulture));
            }
            if (IsStrip)
            {
                n.AddValue("module", ModuleId);
                n.AddValue("title", Title ?? "");
                n.AddValue("recipe", RecipeKey ?? "");
                n.AddValue("mass", PackT.ToString("R", CultureInfo.InvariantCulture));
            }
            if (IsCarry)
            {
                n.AddValue("vessel_id", VesselId.ToString("N"));
                n.AddValue("vessel", Vessel ?? "");
                n.AddValue("mass", CarryT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("for", ForJob);
            }
            var b = n.AddNode("BOOKED");
            foreach (var kv in Booked.OrderBy(k => k.Key, StringComparer.Ordinal))
                b.AddValue(kv.Key, kv.Value);
            foreach (var p in Places)
                ConstructionScenario.WritePlace(n, p);
            foreach (var q in Squares)
            {
                var sq = n.AddNode("SQUARE");
                if (q.HasCell)
                {
                    sq.AddValue("x", q.X);
                    sq.AddValue("y", q.Y);
                }
                sq.AddValue("slab", q.NeedsSlab);
                sq.AddValue("title", q.Title ?? "");
                if (!string.IsNullOrEmpty(q.Key)) sq.AddValue("key", q.Key);
                if (q.People) sq.AddValue("people", true);
                if (q.Field.Count > 0) sq.AddValue("field", Core.AreaRules.Text(q.Field));
                sq.AddValue("slabJob", q.SlabJob);
                sq.AddValue("cell", q.CellId);
            }
        }

        /// <summary>A JOB node; null with <paramref name="error"/> when it does not read (the scenario keeps the node as it is,
        /// with its places and what it holds of the depot: KSP.log says).</summary>
        public static JobRecord Load(ConfigNode n, out string error)
        {
            error = null;
            var r = new JobRecord
            {
                Body = n.GetValue("body"), Biome = n.GetValue("biome"), Kind = n.GetValue("kind"), Waste = n.GetValue("waste") ?? "",
                PlaceKey = n.GetValue("placeKey") ?? "",
            };
            n.TryGetValue("terminalOk", ref r.TerminalOk);
            if (!n.TryGetValue("id", ref r.Id) || r.Id <= 0) error = "no id";
            else if (string.IsNullOrEmpty(r.Body) || string.IsNullOrEmpty(r.Biome)) error = "no body or biome";
            else if (r.Kind != Unpack && r.Kind != Pack && r.Kind != Slab && r.Kind != Carry && !r.IsCrane && !r.IsYard && !r.IsModule && !r.IsBerm && !r.IsService && !r.IsStrip && !r.IsLine && !r.IsField && !r.IsRoad && !r.IsPadWork) error = $"kind «{r.Kind}» unknown";
            else if (!Number(n, "work", out r.Work) || !(r.Work > 0)) error = $"work «{n.GetValue("work")}»";
            else if (!Number(n, "done", out r.Done) || r.Done < 0) error = $"done «{n.GetValue("done")}»";
            else if (!n.TryGetValue("started", ref r.Started)) error = $"started «{n.GetValue("started")}»";
            if (error != null) return null;
            Number(n, "queued", out r.QueuedUT);
            if (!Number(n, "startedAt", out r.StartedUT)) r.StartedUT = -1;
            var booked = n.GetNode("BOOKED");
            if (booked != null)
                foreach (ConfigNode.Value v in booked.values)
                {
                    if (!int.TryParse(v.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int steps) || steps < 0 || r.Booked.ContainsKey(v.name))
                    {
                        error = $"BOOKED {v.name} «{v.value}»";
                        return null;
                    }
                    if (steps > 0) r.Booked[v.name] = steps;
                }
            if (!r.Started && r.Booked.Count > 0)
            {
                error = "BOOKED of a work not started";
                return null;
            }
            foreach (var pn in n.GetNodes("PLACE"))
            {
                var p = ConstructionScenario.ReadPlace(pn, r.Body, r.Biome, out string why);
                if (p == null)
                {
                    error = $"a PLACE: {why}";
                    return null;
                }
                r.Places.Add(p);
            }
            if (r.IsPack)
            {
                r.PartName = n.GetValue("part") ?? "";
                r.Vessel = n.GetValue("vessel") ?? "";
                r.Title = n.GetValue("title") ?? r.PartName;
                r.Into = n.GetValue("into");
                if (!uint.TryParse(n.GetValue("part_pid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.PartId) || r.PartId == 0)
                    error = "a pack without part_pid";
                else if (r.Into != IntoVessel && r.Into != IntoStore)
                    error = $"into «{r.Into}»";
                else if (!Number(n, "mass", out r.PackT) || !(r.PackT > 0))
                    error = $"mass «{n.GetValue("mass")}»";
                else if (r.Places.Count > 0 || r.Booked.Count > 0)
                    error = "a pack with places or a booking";
                // П8: its piece; missing (a save before 0.8.127) — NaN, counted again when its part is seen (Jobs.PackModuleHere);
                // there but broken — the same, said
                else if (!Number(n, "piece_t", out r.PackPieceT) || !Core.PieceRules.IsPiece(r.PackPieceT))
                {
                    if (n.HasValue("piece_t"))
                        UnityEngine.Debug.LogWarning($"[Homestead] jobs: work {r.Id}: the piece of its pack «{n.GetValue("piece_t")}» does not read — " +
                                                     "counted again when its module is seen, till then it lifts whole");
                    r.PackPieceT = double.NaN;
                }
            }
            else if (r.IsSlab)
            {
                r.HasCell = n.HasValue("x");
                if (r.HasCell != n.HasValue("y")) error = "x without y";
                else if (r.HasCell && (!int.TryParse(n.GetValue("x"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.X)
                                       || !int.TryParse(n.GetValue("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.Y)))
                    error = $"cell «{n.GetValue("x")},{n.GetValue("y")}»";
                else if (!Number(n, "slab", out r.SlabT) || !(r.SlabT > 0)) error = $"slab «{n.GetValue("slab")}»";
                else if (n.HasValue("angle") && !Number(n, "angle", out r.Angle)) error = $"angle «{n.GetValue("angle")}»";
                else if (!Number(n, "tank", out r.TankT) || r.TankT < 0) error = $"tank «{n.GetValue("tank")}»";
                else if (!Number(n, "stream", out r.StreamT) || r.StreamT < 0) error = $"stream «{n.GetValue("stream")}»";
                else if (Math.Abs(r.TankT + r.StreamT - r.SlabT) > 1e-3) error = $"tank {r.TankT} + stream {r.StreamT} is not the slab's {r.SlabT}";
                else if (!Number(n, "got", out r.GotT) || r.GotT < 0 || r.GotT > r.StreamT + 1e-6) error = $"got «{n.GetValue("got")}»";
                else if (!n.TryGetValue("flow", ref r.Flow) || r.Flow < 0) error = $"flow «{n.GetValue("flow")}»";
                else if (!Number(n, "flowAt", out r.FlowUT)) error = $"flowAt «{n.GetValue("flowAt")}»";
                else if (!n.TryGetValue("for", ref r.ForJob) || r.ForJob < 0) error = $"for «{n.GetValue("for")}»";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a slab with places or a booking";
                if (error == null)
                {
                    // within the tolerance above: the stream's part is what the tanks do not give, exactly (Gather ends on it)
                    r.StreamT = Math.Max(0, r.SlabT - r.TankT);
                    r.GotT = Math.Min(r.GotT, r.StreamT);
                }
            }
            else if (r.IsPadWork)
            {
                error = Unread(n, ("lat", v => r.PadLat = v), ("lon", v => r.PadLon = v), ("top", v => r.PadTop = v), ("bottom", v => r.PadBottom = v), ("reach", v => r.PadReach = v), ("soil", v => r.PadSoilT = v));
                if (error != null) { }
                else if (!(r.PadBottom < r.PadTop) || r.PadReach < 0 || r.PadSoilT < 0) error = $"top {r.PadTop}, bottom {r.PadBottom}, reach {r.PadReach}, soil {r.PadSoilT}";
                else if (!n.TryGetValue("pqsMin", ref r.PqsMin) || !n.TryGetValue("pqsMax", ref r.PqsMax)) error = $"pqs «{n.GetValue("pqsMin")}», «{n.GetValue("pqsMax")}»";
                else if (!Core.AreaRules.TryParse(n.GetValue("cells"), out r.PadCells) || r.PadCells.Count == 0) error = $"cells «{n.GetValue("cells")}»";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a landing pad with places or a booking";
                else if (r.IsPadPour)
                {
                    error = Unread(n, ("slab", v => r.SlabT = v), ("tank", v => r.TankT = v), ("stream", v => r.StreamT = v), ("got", v => r.GotT = v), ("flowAt", v => r.FlowUT = v));
                    if (error != null) { }
                    else if (!(r.SlabT > 0) || r.TankT < 0 || r.StreamT < 0 || Math.Abs(r.TankT + r.StreamT - r.SlabT) > 1e-3 || r.GotT < 0 || r.GotT > r.StreamT + 1e-6)
                        error = $"concrete {r.SlabT}: tank {r.TankT}, stream {r.StreamT}, got {r.GotT}";
                    else if (!n.TryGetValue("flow", ref r.Flow) || r.Flow < 0) error = $"flow «{n.GetValue("flow")}»";
                    else if (!n.TryGetValue("for", ref r.ForJob) || r.ForJob < 0) error = $"for «{n.GetValue("for")}»";
                    else
                    {
                        r.StreamT = Math.Max(0, r.SlabT - r.TankT);
                        r.GotT = Math.Min(r.GotT, r.StreamT);
                    }
                }
            }
            else if (r.IsCarry)
            {
                r.Vessel = n.GetValue("vessel") ?? "";
                if (!TryGuid(n.GetValue("vessel_id"), out r.VesselId)) error = $"vessel_id «{n.GetValue("vessel_id")}»";
                else if (!Number(n, "mass", out r.CarryT) || !(r.CarryT > 0)) error = $"mass «{n.GetValue("mass")}»";
                else if (!n.TryGetValue("for", ref r.ForJob) || r.ForJob < 0) error = $"for «{n.GetValue("for")}»";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a carry with places or a booking";
            }
            else if (r.IsCrane)
            {
                r.PartName = n.GetValue("part") ?? "";
                r.Vessel = n.GetValue("vessel") ?? "";
                if (!uint.TryParse(n.GetValue("part_pid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.PartId) || r.PartId == 0)
                    error = "a crane's work without part_pid";
                else if (!Number(n, "kn", out r.CraneKN) || !(r.CraneKN > 0)) error = $"kn «{n.GetValue("kn")}»";
                else if (!Number(n, "mass", out r.CraneT) || !(r.CraneT > 0)) error = $"mass «{n.GetValue("mass")}»";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a crane's work with places or a booking";
            }
            else if (r.IsYard)
            {
                r.OrderId = n.GetValue("order") ?? "";
                if (string.IsNullOrEmpty(r.OrderId)) error = "a ship of the yard without its order";
                else if (!r.Started) error = "a ship of the yard not begun";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a ship of the yard with places or a booking";
            }
            else if (r.IsModule)
            {
                r.Build = Departments.ModuleOrder.Load(n.GetNode(Departments.ModuleOrder.NodeName), out string why);
                if (r.Build == null) error = "a module's build: " + why;
                else if (!r.Started) error = "a module's build not begun";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a module's build with places or a booking";
                else
                {
                    r.Build.Body = r.Body;
                    r.Build.Biome = r.Biome;
                    r.Build.JobId = r.Id;
                }
            }
            else if (r.IsService)
            {
                r.Upkeep = Homestead.Service.ServiceOrder.Load(n.GetNode(Homestead.Service.ServiceOrder.NodeName), out string why);
                if (r.Upkeep == null) error = "a ship's maintenance: " + why;
                else if (!r.Started) error = "a ship's maintenance not begun";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a ship's maintenance with places or a booking";
                else
                {
                    r.Upkeep.Body = r.Body;
                    r.Upkeep.Biome = r.Biome;
                    r.Upkeep.JobId = r.Id;
                }
            }
            else if (r.IsRoad)
            {
                r.Way = Homestead.Roads.RoadOrder.Load(n.GetNode(Homestead.Roads.RoadOrder.NodeName), out string why);
                if (r.Way == null) error = "a road: " + why;
                else if (!r.Started) error = "a road not begun";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a road with places or a booking";
                else
                {
                    r.Way.Body = r.Body;
                    r.Way.Biome = r.Biome;
                    r.Way.JobId = r.Id;
                }
            }
            else if (r.IsLine)
            {
                r.LineTo = n.GetValue("to");
                if (string.IsNullOrEmpty(r.LineTo) || r.LineTo == r.Biome) error = $"to «{r.LineTo}»";
                else if (!n.TryGetValue("count", ref r.LineCount) || r.LineCount <= 0) error = $"count «{n.GetValue("count")}»";
                else if (!Number(n, "km", out r.LineKm) || !(r.LineKm > 0)) error = $"km «{n.GetValue("km")}»";
                else if (!Number(n, "cable", out r.LineCableKm) || !(r.LineCableKm > 0)) error = $"cable «{n.GetValue("cable")}»";
                else if (r.IsLineDown && (!n.TryGetValue("line", ref r.LineId) || r.LineId <= 0)) error = $"line «{n.GetValue("line")}»";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a power line with places or a booking";
            }
            else if (r.IsField)
            {
                r.Title = n.GetValue("title") ?? "";
                r.RecipeKey = n.GetValue("recipe") ?? "";
                r.FieldName = n.GetValue("field");
                if (string.IsNullOrEmpty(r.FieldName)) error = "no field";
                else if (!Number(n, "mass", out r.PackT) || !(r.PackT > 0)) error = $"mass «{n.GetValue("mass")}»";
                else if (r.Places.Count != 1) error = $"a station for a field with {r.Places.Count} places";
            }
            else if (r.IsStrip)
            {
                r.Title = n.GetValue("title") ?? "";
                r.RecipeKey = n.GetValue("recipe") ?? "";
                if (!n.TryGetValue("module", ref r.ModuleId) || r.ModuleId <= 0) error = $"module «{n.GetValue("module")}»";
                else if (!Number(n, "mass", out r.PackT) || !(r.PackT > 0)) error = $"mass «{n.GetValue("mass")}»";
                else if (r.Places.Count > 0) error = "a station taken down with places";
            }
            else if (r.IsBerm)
            {
                r.Title = n.GetValue("title") ?? "";
                r.HasCell = n.HasValue("x");
                if (r.HasCell != n.HasValue("y")) error = "x without y";
                else if (r.HasCell && (!int.TryParse(n.GetValue("x"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.X)
                                       || !int.TryParse(n.GetValue("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.Y)))
                    error = $"cell «{n.GetValue("x")},{n.GetValue("y")}»";
                else if (!n.TryGetValue("module", ref r.ModuleId) || r.ModuleId <= 0) error = $"module «{n.GetValue("module")}»";
                else if (!BermRules.TryKey(n.GetValue("material"), out r.Material)) error = $"material «{n.GetValue("material")}»";
                else if (!Number(n, "tons", out r.BermT) || !(r.BermT > 0)) error = $"tons «{n.GetValue("tons")}»";
                else if (!Number(n, "got", out r.GotT) || r.GotT < 0 || r.GotT > r.BermT + 1e-6) error = $"got «{n.GetValue("got")}»";
                else if (!n.TryGetValue("flow", ref r.Flow) || r.Flow < 0) error = $"flow «{n.GetValue("flow")}»";
                else if (!Number(n, "flowAt", out r.FlowUT)) error = $"flowAt «{n.GetValue("flowAt")}»";
                else if (r.Places.Count > 0 || r.Booked.Count > 0) error = "a berm with places or a booking";
            }
            else if (r.Places.Count == 0) error = "no PLACE";
            if (error == null && !r.IsSlab && !r.IsCarry && !r.IsCrane && !r.IsYard && !r.IsModule && !r.IsBerm && !r.IsService && !r.IsStrip && !r.IsLine && !r.IsField && !r.IsRoad && !r.IsPadWork)
                foreach (var sn in n.GetNodes("SQUARE"))
                {
                    var q = new Square { HasCell = sn.HasValue("x"), Title = sn.GetValue("title") ?? "", Key = sn.GetValue("key") ?? "" };
                    sn.TryGetValue("people", ref q.People);
                    if (q.HasCell != sn.HasValue("y")
                        || q.HasCell && (!int.TryParse(sn.GetValue("x"), NumberStyles.Integer, CultureInfo.InvariantCulture, out q.X)
                                         || !int.TryParse(sn.GetValue("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out q.Y))
                        || !sn.TryGetValue("slab", ref q.NeedsSlab) || !sn.TryGetValue("slabJob", ref q.SlabJob) || q.SlabJob < 0
                        || !sn.TryGetValue("cell", ref q.CellId) || q.CellId < 0
                        || !Core.AreaRules.TryParse(sn.GetValue("field"), out q.Field))
                    {
                        error = $"a SQUARE «{sn.GetValue("x")},{sn.GetValue("y")}» slab «{sn.GetValue("slab")}» field «{sn.GetValue("field")}» slabJob «{sn.GetValue("slabJob")}» cell «{sn.GetValue("cell")}»";
                        break;
                    }
                    r.Squares.Add(q);
                }
            return error == null ? r : null;
        }

        static bool TryGuid(string s, out Guid id) => Guid.TryParse(s ?? "", out id) && id != Guid.Empty;

        /// <summary>Every number read into its place; the first that does not — said, null — all did.</summary>
        static string Unread(ConfigNode n, params (string Key, Action<double> To)[] numbers)
        {
            foreach (var (key, to) in numbers)
            {
                if (!Number(n, key, out double v)) return $"{key} «{n.GetValue(key)}»";
                to(v);
            }
            return null;
        }

        static bool Number(ConfigNode n, string key, out double v)
        {
            v = 0;
            return double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
