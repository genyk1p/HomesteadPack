using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.Construction.Core;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The «Склад» tab on the new interface (roadmap item 36, step 7, portion 4; skill homestead-ui), shown by ColonyUI.StoreTab in
    /// the colonies window. The rows <see cref="Refresh"/> works out are turned into lines — a text and its buttons, in the order
    /// of the old IMGUI Draw (gone in Homestead 0.9.18; a few of its rows joined or split: todo/homestead-ui-design.md, step 7, portion 4) — and drawn one
    /// row each. The lines are rebuilt only when their set changes (<see cref="UiSignature"/>: the lines' keys, looks, indents,
    /// stripes, whether they have a text, their buttons' labels, widths and which is picked — a pick of a node, of the concrete's
    /// source or the berm's stuff rebuilds them); else the texts and the buttons' state are written in place, and a button calls the action of its line as last worked out. A press is done at
    /// once, then the window works the tab out anew. A grey button says why in its tooltip; the reasons the old tab wrote under
    /// a row stay lines under it.
    /// </summary>
    public partial class WarehouseTab
    {
        const int NodesPerRow = 3;
        const float IndentWidth = 24, UiSectionGap = 8;

        enum Look { Head, Text, Note, Picker, Gap }

        sealed class UiButton
        {
            public string Label, Refusal, Tip;
            public float Width;
            /// <summary>The picked one of a choice (the node shown, the concrete's source, the berm's stuff): Wheat.</summary>
            public bool Main;
            public Action Act;
        }

        /// <summary>A row of the tab: <see cref="Text"/> (null — buttons only: at the right, or on a line of nodes a third of the
        /// row each) and its buttons. <see cref="Key"/>
        /// names the row for MCP and the signature: «place:12», «slot:&lt;flightID&gt;:&lt;slot&gt;», «job:3», a row under another
        /// — its key and «/what».</summary>
        sealed class UiLine
        {
            public string Key, Text;
            public Look Look;
            public int Indent;
            public bool Stripe;
            public readonly List<UiButton> Buttons = new List<UiButton>();

            public UiLine With(string label, Action act, float width, string refusal = null, string tip = null, bool main = false)
            {
                Buttons.Add(new UiButton { Label = label, Act = act, Width = width, Refusal = refusal, Tip = tip, Main = main });
                return this;
            }
        }

        /// <summary>What a line was drawn into; <see cref="Line"/> — the line as last worked out (its buttons call its acts).</summary>
        sealed class UiBuilt
        {
            public UiLine Line;
            public TextMeshProUGUI Text;
            public readonly List<HsButton> Buttons = new List<HsButton>();
        }

        RectTransform _ui;
        Action _uiRefreshNow;
        string _uiSignature;
        readonly List<UiBuilt> _uiBuilt = new List<UiBuilt>();
        List<UiLine> _uiLines = new List<UiLine>();

        static string L(string key) => Localizer.Format(key);

        /// <summary>Build the tab under <paramref name="parent"/>; <paramref name="refreshNow"/> — the window works the tab out at
        /// once (called after a press).</summary>
        public void BuildUi(Transform parent, Action refreshNow)
        {
            _uiRefreshNow = refreshNow;
            var v = HsUi.Vertical(parent, "store", 0);
            HsUi.Layout(v, -1, -1, 1);
            _ui = (RectTransform)v.transform;
        }

        /// <summary>Work the rows out and draw them; true when the rows were rebuilt. A failure goes up to the window, which says
        /// over the tab that what it shows is not up to date.</summary>
        public bool RefreshUi()
        {
            Refresh();
            var lines = UiLines();
            string sig = UiSignature(lines);
            bool rebuilt = sig != _uiSignature;
            if (rebuilt)
            {
                _uiSignature = null;   // a rebuild that fails is tried again at the next pass
                UiRebuild(lines);
                _uiSignature = sig;
            }
            else
                for (int i = 0; i < lines.Count; i++) UiWrite(_uiBuilt[i], lines[i]);
            _uiLines = lines;
            return rebuilt;
        }

        static string UiSignature(List<UiLine> lines)
        {
            var sb = new StringBuilder();
            foreach (var l in lines)
            {
                sb.Append(l.Key).Append('#').Append((int)l.Look).Append(l.Indent).Append(l.Stripe ? 's' : '-').Append(l.Text != null ? 't' : '-');
                foreach (var b in l.Buttons) sb.Append('[').Append(b.Label).Append(b.Main ? "*" : "").Append(b.Width).Append(']');
                sb.Append('\n');
            }
            return sb.ToString();
        }

        void UiRebuild(List<UiLine> lines)
        {
            _uiBuilt.Clear();
            for (int i = _ui.childCount - 1; i >= 0; i--)
            {
                var child = _ui.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
            foreach (var l in lines)
            {
                var b = new UiBuilt();
                _uiBuilt.Add(b);
                UiBuild(b, l);
                UiWrite(b, l);
            }
        }

        void UiBuild(UiBuilt b, UiLine l)
        {
            if (l.Look == Look.Gap)
            {
                HsUi.Gap(_ui, UiSectionGap);
                return;
            }
            bool picker = l.Look == Look.Picker;
            var row = new HsRow(_ui, l.Stripe, picker ? HsStyle.ButtonHeight : -1);
            row.Group.padding = new RectOffset(HsStyle.Step + (int)(l.Indent * IndentWidth), 0, 0, 0);
            // as tall as its wrapped text (a refusal may take two lines), never below a table row
            if (!picker) HsUi.Layout(row.Group, -1, -1, 1, HsStyle.RowHeight);
            if (l.Text != null)
                b.Text = HsUi.Text(row.T, "", l.Look == Look.Head ? HsStyle.SizeHeader : l.Look == Look.Note ? HsStyle.SizeLabel : HsStyle.SizeTable,
                    l.Look == Look.Note ? HsStyle.Lichen : HsStyle.Birch, l.Look == Look.Head, TextAlignmentOptions.MidlineLeft, -1, true);
            else if (!picker && l.Buttons.Count > 0)
                // the buttons stand at the right, under those of the rows above
                HsUi.Layout(HsUi.Node(row.T, "space"), -1, HsStyle.ButtonHeight, 1);
            for (int j = 0; j < l.Buttons.Count; j++)
            {
                int k = j;
                var btn = HsButton.Create(row.T, l.Buttons[j].Label, () => UiPress(b, k), l.Buttons[j].Main, picker ? -1 : l.Buttons[j].Width);
                // a node's button takes a third of the row
                if (picker) HsUi.Layout(btn, -1, HsStyle.ButtonHeight, 1);
                b.Buttons.Add(btn);
            }
            // the last row of nodes keeps its buttons a third wide
            if (picker)
                for (int j = l.Buttons.Count; j < NodesPerRow; j++)
                    HsUi.Layout(HsUi.Node(row.T, "empty"), -1, HsStyle.ButtonHeight, 1);
        }

        static void UiWrite(UiBuilt b, UiLine l)
        {
            b.Line = l;
            if (b.Text != null) HsUi.Set(b.Text, l.Text);
            for (int j = 0; j < b.Buttons.Count; j++)
            {
                var d = l.Buttons[j];
                b.Buttons[j].SetText(d.Label);
                b.Buttons[j].SetEnabled(d.Refusal == null, d.Refusal);
                if (d.Refusal == null) b.Buttons[j].SetTip(d.Tip);
            }
        }

        /// <summary>A button of a drawn line pressed: its line's act as last worked out, then the tab at once (a failure is said
        /// by the button).</summary>
        void UiPress(UiBuilt b, int j)
        {
            var act = b.Line != null && j < b.Line.Buttons.Count ? b.Line.Buttons[j].Act : null;
            if (act == null) return;
            try
            {
                act();
            }
            finally
            {
                _uiRefreshNow?.Invoke();
            }
        }

        static UiLine Add(List<UiLine> to, string key, string text, Look look = Look.Text, int indent = 0, bool stripe = false)
        {
            var l = new UiLine { Key = key, Text = text, Look = look, Indent = indent, Stripe = stripe };
            to.Add(l);
            return l;
        }

        /// <summary>The lines of the rows worked out, in the order the old tab drew them.</summary>
        List<UiLine> UiLines()
        {
            var o = new List<UiLine>();
            if (_state != null || _labels.Length == 0)
            {
                Add(o, "state", _state ?? L("#LOC_Homestead_Store_NoNodes"), Look.Note);
                return o;
            }
            for (int i = 0; i < _labels.Length; i += NodesPerRow)
            {
                var row = Add(o, "nodes" + i / NodesPerRow, null, Look.Picker);
                for (int k = i; k < Math.Min(i + NodesPerRow, _labels.Length); k++)
                {
                    string node = _labels[k];
                    row.With(node, () => _chosen = node, -1, main: node == _chosen);
                }
            }
            Add(o, "gap-head", null, Look.Gap);
            Add(o, "header", _header, Look.Head);
            string body = _body, biome = _biome;
            if (_planHere || _buildHere)
            {
                var open = Add(o, "open", null);
                if (_planHere) open.With(L("#LOC_Homestead_Plan_Open"), () => Said(BasePlanWindow.Show(body, biome)), WideButton);
                if (_buildHere)
                    open.With(L("#LOC_Homestead_Dept_BuildOpen"), () => Said(Departments.ModuleBuildWindow.Show(body, biome)), WideButton,
                        tip: L("#LOC_Homestead_Dept_BuildOpenTip"));
            }
            if (_parcelsLine != null)
                Add(o, "parcels", _parcelsLine).With(L("#LOC_Homestead_Store_ParcelsOpen"), () => Said(ParcelWindow.Show(body, biome)), WideButton);
            if (_linesLine != null)
                Add(o, "lines", _linesLine).With(L("#LOC_Homestead_Line_Open"), () => Said(PowerLineWindow.Show(body, biome)), WideButton);
            if (_vesselLine != null) Add(o, "vessel", _vesselLine);
            if (_hint != null) Add(o, "hint", _hint, Look.Note);
            if (_putTitle != null)
                Add(o, "put", Localizer.Format("#LOC_Homestead_Store_PutHint", _putTitle)).With(L("#LOC_Homestead_Store_Cancel"), () => _putInto = 0, Button);
            if (_concreteLine != null)
            {
                Add(o, "gap-concrete", null, Look.Gap);
                var src = Add(o, "concrete", L("#LOC_Homestead_Slab_SourceLabel"));
                for (int k = 0; k < _sources.Length; k++)
                {
                    var to = (ConcreteSource)k;
                    src.With(_sources[k], () => Jobs.Source = to, Button, main: Jobs.Source == to);
                }
                // the IMGUI text's second line (no concrete here: how to get it, #LOC_Homestead_Slab_HaveNone) is indented by spaces:
                // here a row of its own, further in
                var have = _concreteLine.Split('\n');
                for (int k = 0; k < have.Length; k++)
                    Add(o, k == 0 ? "concrete/have" : "concrete/have" + k, have[k].TrimStart(' '), Look.Note, k == 0 ? 1 : 2);
            }
            if (_bermLine != null)
            {
                Add(o, "gap-berm", null, Look.Gap);
                var choice = Add(o, "berm", L("#LOC_Homestead_Berm_ChoiceLabel"));
                var chosen = Jobs.BermChoice(biome);
                for (int k = 0; k < _berms.Length; k++)
                {
                    var to = (Radiation.Core.BermMaterial)k;
                    choice.With(_berms[k], () => Jobs.ChooseBerm(biome, to), Button, main: chosen == to);
                }
                Add(o, "berm/have", _bermLine, Look.Note, 1);
            }
            if (_jobsHeader != null) JobLines(o, body, biome);
            if (_bare.Count > 0)
            {
                Add(o, "gap-bare", null, Look.Gap);
                Add(o, "bare", Localizer.Format("#LOC_Homestead_Berm_BareHeader", _bare.Count), Look.Head);
                bool stripe = false;
                foreach (var b in _bare)
                {
                    int id = b.ModuleId;
                    Add(o, "bare:" + id, b.Line, Look.Text, 0, stripe).With(L("#LOC_Homestead_Berm_Queue"), () => Show(Jobs.QueueBerm(body, biome, id)), Button,
                        tip: L("#LOC_Homestead_Berm_QueueTip"));
                    stripe = !stripe;
                }
            }
            if (_stations.Count > 0)
            {
                Add(o, "gap-stations", null, Look.Gap);
                Add(o, "stations", Localizer.Format("#LOC_Homestead_Half_Header", _stations.Count), Look.Head);
                bool stripe = false;
                foreach (var s in _stations)
                {
                    int id = s.ModuleId;
                    Add(o, "station:" + id, s.Line, Look.Text, 0, stripe).With(L("#LOC_Homestead_Half_Strip"),
                        () => Messenger.DisplayMessage(Jobs.QueueStrip(body, biome, id)), Button, s.Refusal, L("#LOC_Homestead_Half_StripTip"));
                    stripe = !stripe;
                }
            }
            if (_batchLine != null)
            {
                Add(o, "gap-batch", null, Look.Gap);
                Add(o, "batch", _batchLine);
                var list = _batch.ToList();
                var buttons = Add(o, "batch/buttons", null)
                    .With(L("#LOC_Homestead_Store_BatchDeploy"), () => Show(CampDeploy.Deploy(body, biome, list)), WideButton, _batchRefusal,
                        L("#LOC_Homestead_Store_DeployTip"))
                    .With(L("#LOC_Homestead_Job_BatchUnpack"), () => Show(Jobs.Queue(body, biome, list)), WideButton, _batchUnpackRefusal,
                        L("#LOC_Homestead_Job_UnpackTip"));
                if (_placeHere)
                    buttons.With(L("#LOC_Homestead_Plan_PlaceBatch"), () => Said(BasePlanWindow.Place(body, biome, list)), WideButton,
                        tip: L("#LOC_Homestead_Plan_PlaceTip"));
                buttons.With(L("#LOC_Homestead_Store_BatchClear"), () => _batch.Clear(), Button);
                Reasons(o, "batch", false, _batchRefusal, _batchNote, _batchUnpackRefusal, _batchUnpackNote);
            }
            VesselLines(o, body, biome);
            Add(o, "gap-places", null, Look.Gap);
            if (_places.Count == 0) Add(o, "empty", L("#LOC_Homestead_Store_Empty"), Look.Note);
            if (_allToBatch)
            {
                var all = _places.Where(x => x.Deploy != null).Select(x => x.Deploy).ToList();
                Add(o, "all", null).With(L("#LOC_Homestead_Job_AllToBatch"), () =>
                {
                    foreach (var d in all)
                        if (_batch.All(x => x.Key != d.Key)) _batch.Add(d);
                }, WideButton, tip: L("#LOC_Homestead_Job_AllToBatchTip"));
            }
            bool odd = false;
            foreach (var p in _places)
            {
                PlaceLines(o, p, odd, body, biome);
                odd = !odd;
            }
            return o;
        }

        /// <summary>The node's work queue: a heading, each work with «Выше» (not the first) and «Отменить», its state, a berm's stuff
        /// with «Залить» and the other stuff, «Отнести» for a vessel nobody is aboard.</summary>
        void JobLines(List<UiLine> o, string body, string biome)
        {
            Add(o, "gap-jobs", null, Look.Gap);
            Add(o, "jobs", _jobsHeader, Look.Head);
            bool stripe = false;
            foreach (var j in _jobs)
            {
                int id = j.Id;
                string key = "job:" + id;
                var row = Add(o, key, j.Line, Look.Text, 0, stripe);
                if (!j.First)
                    row.With(L("#LOC_Homestead_Job_Up"), () =>
                    {
                        var said = Jobs.Up(id);
                        if (said != null) Messenger.DisplayMessage(said);
                    }, Button, tip: L("#LOC_Homestead_Job_UpTip"));
                var job = j;
                row.With(L("#LOC_Homestead_Job_Cancel"), () => AskCancel(job), Button);
                if (j.State != null) Add(o, key + "/state", j.State, Look.Note, 1, stripe);
                if (j.Berm != null)
                {
                    var berm = Add(o, key + "/berm", j.Berm, Look.Note, 1, stripe);
                    if (j.BermPour)
                        berm.With(L("#LOC_Homestead_Berm_Pour"), () => Said(Jobs.PourBerm(id)), Button, j.PourRefusal, L("#LOC_Homestead_Berm_PourTip"));
                    berm.With(L(j.BermWater ? "#LOC_Homestead_Berm_ToRegolith" : "#LOC_Homestead_Berm_ToWater"), () => Said(Jobs.SwitchBerm(id)), Button,
                        tip: L(j.BermWater ? "#LOC_Homestead_Berm_ToRegolithTip" : "#LOC_Homestead_Berm_ToWaterTip"));
                }
                if (j.PadPour)
                    Add(o, key + "/pour", null, Look.Note, 1, stripe).With(L("#LOC_Homestead_Pad_PourButton"), () => Said(Jobs.PourPad(id)), WideButton, j.PourRefusal, L("#LOC_Homestead_Pad_PourTip"));
                if (j.Carry != Guid.Empty)
                {
                    var carry = j.Carry;
                    Add(o, key + "/carry", Localizer.Format("#LOC_Homestead_Carry_Row", j.CarryName), Look.Note, 1, stripe)
                        .With(L("#LOC_Homestead_Carry_Button"), () => Show(Jobs.Carry(body, biome, carry, id)), Button, tip: j.CarryTip);
                }
                stripe = !stripe;
            }
        }

        /// <summary>The active vessel at the node: its slots («Выгрузить», or «Вложить» while a container is filled), its parts taken
        /// whole, the modules of a colony on the vessels there («Упаковать», «На склад»).</summary>
        void VesselLines(List<UiLine> o, string body, string biome)
        {
            bool put = _putTitle != null;
            if (_slots.Count > 0 || _wholes.Count > 0) Add(o, "gap-vessel", null, Look.Gap);
            bool stripe = false;
            foreach (var s in _slots)
            {
                string refusal = put ? s.PutRefusal : s.Refusal;
                var slot = s;
                int into = _putInto;
                string key = $"slot:{s.Part?.flightID}:{s.Slot}";
                Add(o, key, s.Line, Look.Text, 0, stripe).With(L(put ? "#LOC_Homestead_Store_PutIn" : "#LOC_Homestead_Store_Unload"), put
                    ? (Action)(() =>
                    {
                        Messenger.DisplayMessage(ContainerPlaces.PutIn(into, slot.Part, slot.Slot, slot.PartName, slot.Quantity));
                        _putInto = 0;
                    })
                    : () => Messenger.DisplayMessage(WarehouseActions.Unload(slot.Part, slot.Slot, slot.PartName, slot.Quantity)), Button, refusal);
                if (refusal != null) Add(o, key + "/why", refusal, Look.Note, 1, stripe);
                if (!put && s.Deploy != null) DeployLines(o, key, s.Deploy, s.DeployRefusal, s.DeployNote, null, stripe, body, biome);
                stripe = !stripe;
            }
            foreach (var w in _wholes)
            {
                var part = w.Part;
                string key = "whole:" + part?.flightID;
                Add(o, key, w.Line, Look.Text, 0, stripe).With(L("#LOC_Homestead_Store_UnloadWhole"), () => Messenger.DisplayMessage(WholeParts.Unload(part)),
                    WideButton, w.Refusal);
                if (w.Note != null) Add(o, key + "/inside", w.Note, Look.Note, 1, stripe);
                if (w.Refusal != null) Add(o, key + "/why", w.Refusal, Look.Note, 1, stripe);
                stripe = !stripe;
            }
            if (_packs.Count == 0) return;
            Add(o, "gap-packs", null, Look.Gap);
            Add(o, "packs", L("#LOC_Homestead_Job_PackHeader"), Look.Head);
            stripe = false;
            foreach (var r in _packs)
            {
                var part = r.Part;
                string key = "pack:" + part?.flightID;
                Add(o, key, r.Line, Look.Text, 0, stripe)
                    .With(L("#LOC_Homestead_Job_Pack"), () => Show(Jobs.Pack(part, JobRecord.IntoVessel)), Button, r.VesselRefusal, L("#LOC_Homestead_Job_PackTip"))
                    .With(L("#LOC_Homestead_Job_PackStore"), () => Show(Jobs.Pack(part, JobRecord.IntoStore)), Button, r.StoreRefusal,
                        L("#LOC_Homestead_Job_PackStoreTip"));
                if (r.VesselRefusal != null && r.VesselRefusal == r.StoreRefusal)
                    Add(o, key + "/why", r.VesselRefusal, Look.Note, 1, stripe);
                else
                {
                    if (r.VesselRefusal != null)
                        Add(o, key + "/why-vessel", Localizer.Format("#LOC_Homestead_Job_PackVesselPrefix", r.VesselRefusal), Look.Note, 1, stripe);
                    if (r.StoreRefusal != null)
                        Add(o, key + "/why-store", Localizer.Format("#LOC_Homestead_Job_PackStorePrefix", r.StoreRefusal), Look.Note, 1, stripe);
                }
                stripe = !stripe;
            }
        }

        /// <summary>A place of the warehouse: «Погрузить», «Отправить» (a cargo fleet leaves the node), «Уничтожить»; whether it flew,
        /// where from, its piece, why it cannot be loaded; a module's buttons; a container's «Вложить вещь» and its items.</summary>
        void PlaceLines(List<UiLine> o, PlaceRow p, bool stripe, string body, string biome)
        {
            int id = p.Id;
            string key = "place:" + id;
            var row = Add(o, key, p.Line, Look.Text, 0, stripe)
                .With(L("#LOC_Homestead_Store_Load"), () => Messenger.DisplayMessage(WarehouseActions.Load(id)), Button, p.LoadRefusal);
            if (_sendHere && p.Piece != null)
                row.With(L("#LOC_Homestead_Store_Send"), () => Said(ParcelWindow.Show(id)), Button, tip: L("#LOC_Homestead_Store_SendTip"));
            var place = p;
            row.With(L("#LOC_Homestead_Store_Destroy"), () => AskDestroy(place), Button);
            if (!string.IsNullOrEmpty(p.Note)) Add(o, key + "/note", p.Note, Look.Note, 1, stripe);
            // П4: its piece, a line each (one text: the rows under it keep their place)
            if (!string.IsNullOrEmpty(p.Piece)) Add(o, key + "/piece", p.Piece, Look.Note, 1, stripe);
            // why it cannot be loaded (not when the vessel is not here: the hint above says it once)
            if (_here && p.LoadRefusal != null) Add(o, key + "/why", p.LoadRefusal, Look.Note, 1, stripe);
            if (p.Deploy != null) DeployLines(o, key, p.Deploy, p.DeployRefusal, p.DeployNote, p, stripe, body, biome);
            if (!p.Container) return;
            if (_here)
            {
                if (p.Id == _putInto) Add(o, key + "/waiting", L("#LOC_Homestead_Store_PutWaiting"), Look.Note, 1, stripe);
                else Add(o, key + "/put", null, Look.Text, 0, stripe).With(L("#LOC_Homestead_Store_PutStart"), () => _putInto = id, WideButton, p.ContainerRefusal);
            }
            if (p.ContainerRefusal != null) Add(o, key + "/stack", p.ContainerRefusal, Look.Note, 1, stripe);
            foreach (var i in p.Inner)
            {
                var item = i;
                string ik = $"inner:{i.PlaceId}:{i.Slot}";
                // the IMGUI line's indent in spaces is the row's indent here
                Add(o, ik, i.Line.TrimStart(' '), Look.Text, 1, stripe)
                    .With(L("#LOC_Homestead_Store_Load"), () => Messenger.DisplayMessage(ContainerPlaces.Load(item.PlaceId, item.Slot, item.PartName, item.Quantity)),
                        Button, i.LoadRefusal)
                    .With(L("#LOC_Homestead_Store_TakeOut"), () => Messenger.DisplayMessage(ContainerPlaces.TakeOut(item.PlaceId, item.Slot, item.PartName, item.Quantity)),
                        Button, i.TakeRefusal);
                if (i.Note != null) Add(o, ik + "/inside", i.Note, Look.Note, 2, stripe);
                // the stack's refusal is said once above, under the container
                if (_here && i.LoadRefusal != null && i.LoadRefusal != p.ContainerRefusal) Add(o, ik + "/why", i.LoadRefusal, Look.Note, 2, stripe);
            }
        }

        /// <summary>Р7: under a module's row — «Развернуть» alone and «В партию» / «Из партии»; a place of the warehouse
        /// (<paramref name="place"/>) also «Распаковать», «На плане» (a base plan with slabs here) and, when the depot only lacks resources,
        /// «Подобрать партию»; why not, or a note, as lines.</summary>
        void DeployLines(List<UiLine> o, string parentKey, DeploySource src, string refusal, string note, PlaceRow place, bool stripe, string body, string biome)
        {
            bool inBatch = _batch.Any(b => b.Key == src.Key);
            string key = parentKey + "/deploy";
            var row = Add(o, key, null, Look.Text, 0, stripe)
                .With(L("#LOC_Homestead_Store_Deploy"), () => Show(CampDeploy.Deploy(body, biome, new[] { src })), Button, refusal, L("#LOC_Homestead_Store_DeployTip"))
                .With(L(inBatch ? "#LOC_Homestead_Store_BatchRemove" : "#LOC_Homestead_Store_BatchAdd"), () =>
                {
                    if (_batch.RemoveAll(b => b.Key == src.Key) == 0)
                        _batch.Add(src);
                }, Button, tip: L("#LOC_Homestead_Store_BatchTip"));
            if (place != null)
            {
                row.With(L("#LOC_Homestead_Job_Unpack"), () => Show(Jobs.Queue(body, biome, new[] { src })), Button, place.UnpackRefusal,
                    L("#LOC_Homestead_Job_UnpackTip"));
                // 7-2б: its squares placed on the base plan first (Р33 «игрок может подвинуть»)
                if (_placeHere)
                    row.With(L("#LOC_Homestead_Plan_Place"), () => Said(BasePlanWindow.Place(body, biome, new[] { src })), Button,
                        tip: L("#LOC_Homestead_Plan_PlaceTip"));
            }
            Reasons(o, key, stripe, refusal, note, place?.UnpackRefusal, place?.UnpackNote);
            if (place != null && place.CanPick)
            {
                int id = place.Id;
                Add(o, key + "/pick", null, Look.Text, 0, stripe).With(L("#LOC_Homestead_Job_Pick"), () => PickBatch(body, biome, id), WideButton,
                    tip: L("#LOC_Homestead_Job_PickTip"));
            }
        }

        /// <summary>Why «Развернуть» and «Распаковать» are grey and their notes, a line each — prefixed with the button when the two
        /// differ (both refusals; of the notes only «Распаковать»'s), once when they say the same (as the old tab's Reasons).</summary>
        static void Reasons(List<UiLine> o, string key, bool stripe, string deployRefusal, string deployNote, string unpackRefusal, string unpackNote)
        {
            void Note(string what, string text) => Add(o, key + "/" + what, text, Look.Note, 1, stripe);
            if (unpackRefusal == null && unpackNote == null)
            {
                if (deployRefusal != null) Note("why", deployRefusal);
                if (deployNote != null) Note("note", deployNote);
                return;
            }
            if (deployRefusal != null && deployRefusal == unpackRefusal)
                Note("why", deployRefusal);
            else
            {
                if (deployRefusal != null) Note("why-deploy", Localizer.Format("#LOC_Homestead_Job_DeployPrefix", deployRefusal));
                if (unpackRefusal != null) Note("why-unpack", Localizer.Format("#LOC_Homestead_Job_UnpackPrefix", unpackRefusal));
            }
            if (deployNote != null && deployNote == unpackNote)
                Note("note", deployNote);
            else
            {
                if (deployNote != null) Note("note-deploy", deployNote);
                if (unpackNote != null) Note("note-unpack", Localizer.Format("#LOC_Homestead_Job_UnpackPrefix", unpackNote));
            }
        }

        // ------------------------------------------------------------------ MCP

        /// <summary>Test (MCP): the lines as last drawn — key, text, buttons («*» — the picked one, grey with why).</summary>
        public string McpUiState()
        {
            var sb = new StringBuilder();
            foreach (var l in _uiLines)
            {
                if (l.Look == Look.Gap) continue;
                sb.Append(l.Key).Append(": ").Append(l.Text ?? "");
                foreach (var b in l.Buttons)
                    sb.Append(" [").Append(b.Main ? "*" : "").Append(b.Label).Append(b.Refusal != null ? " (grey: " + b.Refusal + ")" : "").Append(']');
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Test (MCP): press the button <paramref name="label"/> (empty — the line's only one) of the line
        /// <paramref name="key"/>, as McpUiState names them; «node» with a node's name — its button at the top. Null — pressed,
        /// else why not. «Уничтожить» and «Отменить» ask in a dialog (MCP dialogs / dialog_choose).</summary>
        public string McpUiPress(string key, string label)
        {
            if (key == "node")
            {
                var nodes = _uiLines.FirstOrDefault(l => l.Look == Look.Picker && l.Buttons.Any(b => b.Label == label));
                if (nodes == null) return "no node «" + label + "» on the tab";
                key = nodes.Key;
            }
            var line = _uiLines.FirstOrDefault(l => l.Key == key);
            if (line == null) return "no line «" + key + "» on the tab";
            var btn = string.IsNullOrEmpty(label) && line.Buttons.Count == 1 ? line.Buttons[0] : line.Buttons.FirstOrDefault(b => b.Label == label);
            if (btn == null)
                return "no button «" + label + "» on line «" + key + "» (" + string.Join(", ", line.Buttons.Select(b => b.Label).ToArray()) + ")";
            if (btn.Refusal != null) return "grey: " + btn.Refusal;
            btn.Act();
            return null;
        }
    }
}
