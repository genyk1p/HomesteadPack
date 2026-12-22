using KSP.Localization;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Склад» of the colonies window (the old window's Construction.WarehouseTab): the nodes with anything of a warehouse
    /// (places, works, parcels, buildings waiting for a berm, solar stations, power lines; the active vessel's node first) and what
    /// can be done there. The node buttons and the rows are worked out and drawn by Construction.WarehouseTab itself (its uGUI part,
    /// WarehouseTabUi.cs); this only passes the window's calls to it.
    /// </summary>
    public class StoreTab : ColonyTab
    {
        readonly ColonyWindow owner;
        readonly Construction.WarehouseTab view = new Construction.WarehouseTab();

        public StoreTab(ColonyWindow owner) => this.owner = owner;

        public override string Id => "store";
        public override string Name => Localizer.Format("#LOC_Homestead_Store_Tab");

        public override void Build(Transform body) => view.BuildUi(Section(body), owner.RefreshNow);

        public override bool Refresh() => view.RefreshUi();

        public override string McpState() => view.McpUiState();

        /// <summary>A line's key (as McpState names it) and a button's label (empty — the line's only one); «node» and a node's
        /// name.</summary>
        public override string McpPress(string what, string arg) => view.McpUiPress(what, arg);
    }
}
