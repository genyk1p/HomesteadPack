using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Colonies
{
    /// <summary>
    /// The window «Жители» of a node (Ф-20, ФН50–ФН56; skill homestead-ui): who lives there — profession, stars, crew points, years to the
    /// retirement — with «Снять», grey with the reason; its guests with «Поселить» (ТУ16); on a node of Kerbin's surface also the kerbals of the Space Center with «Поселить».
    /// Both ask first. The node is picked from those with residents and those of Kerbin's surface. Opened from a node of the colonies
    /// window. Away from Kerbin's surface — the settlement of the node and its norms (А8, Settlements). Refreshed twice a second while open;
    /// rebuilt when the node, its people or the list of norms change.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class ResidentsWindow : MonoBehaviour
    {
        const float Width = 780, TraitWidth = 120, StarsWidth = 60, PointsWidth = 60, TermWidth = 100, ButtonWidth = 110, NodeWidth = 320, QuestionWidth = 420, NormWidth = 110;
        static ResidentsWindow instance;

        HsWindow window;
        HsButton pick;
        /// <summary>The nodes the guests may go to over the roads; empty — no «По дороге» and no column of it.</summary>
        List<string> goals = new List<string>();
        TextMeshProUGUI roadColumn;
        TextMeshProUGUI head, note, none, guestHead, joinHead, joinNone, townHead, townNote;
        HsRow columns, townColumns;
        RectTransform rows, guests, joins, town, norms;
        readonly List<TextMeshProUGUI[]> normCells = new List<TextMeshProUGUI[]>();
        string body, biome, signature, failed;
        float refreshedAt;
        readonly List<Action> refreshers = new List<Action>();
        /// <summary>Why each button is grey now, by the kerbal's name; null — on (for McpState).</summary>
        readonly Dictionary<string, string> why = new Dictionary<string, string>();
        PopupDialog dialog;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Live_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static List<Depot> Nodes() =>
            Routes.Fleets.Registry?.GetDepots().OfType<Depot>().Where(d => d.IsEstablished && (d.Residents.Count > 0 || Unsettling.AtHome(d) || Guests.At(d.Body, d.Biome).Count > 0))
                .OrderBy(d => d.Body, StringComparer.Ordinal).ThenBy(d => d.Biome, StringComparer.Ordinal).ToList() ?? new List<Depot>();

        /// <summary>The node picked — also when its last resident has left.</summary>
        Depot Node() => body == null ? null : Routes.Fleets.Registry?.GetDepots().OfType<Depot>().FirstOrDefault(d => d.Body == body && d.Biome == biome);

        void Start()
        {
            var scene = HighLogic.LoadedScene;
            if (scene != GameScenes.SPACECENTER && scene != GameScenes.FLIGHT && scene != GameScenes.TRACKSTATION)
            {
                Destroy(this);
                return;
            }
            instance = this;
        }

        void OnDestroy()
        {
            Closed();
            window?.Destroy();
            window = null;
            if (instance == this) instance = null;
        }

        void Update()
        {
            if (window == null || !window.Visible || Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        // ------------------------------------------------------------------ opening

        internal static void Open(string b, string bi)
        {
            string no = Show(b, bi);
            if (no != null) Messenger.DisplayMessage(no);
        }

        /// <summary>Null — open; else why not (for the player).</summary>
        internal static string Show(string b, string bi)
        {
            if (instance == null || HsCanvas.Get() == null)
            {
                Debug.LogError($"[Homestead] residents window: {(instance == null ? "its object is not in this scene" : "the UI canvas is not up")}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            try
            {
                if (instance.window == null) instance.Build();
                instance.Pick(b, bi);
                instance.window.Visible = true;
                instance.Refresh();
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] residents window: {b}:{bi} did not open: {e}");
                instance.Closed();
                instance.window?.Destroy();   // half built: made anew at the next open
                instance.window = null;
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
        }

        void Pick(string b, string bi)
        {
            CloseDialog();   // a question of the other node must not move anyone here
            body = b;
            biome = bi;
            signature = null;
            failed = null;
        }

        void Closed()
        {
            CloseDialog();
            HsDropdown.Close();
        }

        void CloseDialog()
        {
            if (dialog != null) dialog.Dismiss();
            dialog = null;
        }

        void Build()
        {
            window = new HsWindow("residents", L("Title"), GameDatabase.Instance.GetTexture("Homestead/Icons/House", false), Width, false);
            window.Closed += Closed;
            var root = HsUi.Vertical(window.Body, "residents", 0);
            HsUi.Layout(root, -1, -1, 1);
            var t = root.transform;
            head = HsUi.Text(t, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            note = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.GroupGap);
            var nodeRow = new HsRow(t, false, HsStyle.ButtonHeight);
            nodeRow.Label(L("Node"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            pick = HsButton.Create(nodeRow.T, "", PickNode, false, NodeWidth);
            HsUi.Gap(t, HsStyle.Step * 2);
            columns = new HsRow(t, false).FlushRight();
            columns.Label(L("ColName"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            columns.Label(L("ColTrait"), TraitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            columns.Number(StarsWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColStars");
            columns.Number(PointsWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColPoints");
            columns.Number(TermWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColTerm");
            roadColumn = columns.Label("", ButtonWidth);
            columns.Label("", ButtonWidth);
            rows = (RectTransform)HsUi.Vertical(t, "living", 0).transform;
            none = HsUi.Text(t, L("None"), HsStyle.SizeLabel, HsStyle.Lichen);
            guestHead = HsUi.Text(t, L("GuestHead"), HsStyle.SizeLabel, HsStyle.Lichen);
            guestHead.margin = new Vector4(0, HsStyle.GroupGap, 0, 0);
            guests = (RectTransform)HsUi.Vertical(t, "guests", 0).transform;
            town = (RectTransform)HsUi.Vertical(t, "town", 0).transform;
            HsUi.Gap(town, HsStyle.GroupGap);
            townHead = HsUi.Text(town, "", HsStyle.SizeLabel, HsStyle.Lichen);
            townColumns = new HsRow(town, false);
            townColumns.Label(S("ColNorm"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            foreach (string col in new[] { "ColHas", "ColNow", "ColNext" })
                townColumns.Number(NormWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = S(col);
            norms = (RectTransform)HsUi.Vertical(town, "norms", 0).transform;
            townNote = HsUi.Text(town, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.GroupGap);
            joinHead = HsUi.Text(t, L("JoinHead"), HsStyle.SizeLabel, HsStyle.Lichen);
            joins = (RectTransform)HsUi.Vertical(t, "joining", 0).transform;
            joinNone = HsUi.Text(t, L("JoinNone"), HsStyle.SizeLabel, HsStyle.Lichen);
        }

        void PickNode()
        {
            var nodes = Nodes();
            if (nodes.Count == 0) return;
            HsDropdown.Open((RectTransform)pick.transform, nodes.Select(d => new HsDropdown.Item
            {
                Text = d.Body + ":" + d.Biome, Note = L("Count", d.Residents.Count, Guests.At(d.Body, d.Biome).Count), Current = d.Body == body && d.Biome == biome,
            }).ToList(), i =>
            {
                Pick(nodes[i].Body, nodes[i].Biome);
                Refresh();
            });
        }

        // ------------------------------------------------------------------ refresh

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                var depot = Node();
                bool home = depot != null && Unsettling.AtHome(depot);
                var there = home ? Unsettling.AtSpaceCenter() : new List<ProtoCrewMember>();
                var staying = depot == null ? new List<Guest>() : Guests.At(body, biome).Where(g => Kerbal(g) != null).ToList();
                goals = staying.Count == 0 ? new List<string>() : Guests.RoadGoals(body, biome);
                List<Depot> nodes = null;
                var norm = depot == null ? null : Settlements.NormsOf(depot, out nodes);
                string sig = $"{body}:{biome}|" + string.Join("#", goals.ToArray()) + "|" + (norm == null ? "-" : string.Join("#", norm.Select(n => n.Title).ToArray())) + "|" + (depot == null ? "-" : string.Join("#", depot.Residents.Select(r => r.Name + r.Level).ToArray())) + "|" +
                             string.Join("#", staying.Select(g => g.Name + Kerbal(g).experienceLevel).ToArray()) + "|" +
                             string.Join("#", there.Select(k => k.name + k.experienceLevel).ToArray());
                if (sig != signature)
                {
                    signature = null;   // set only after a rebuild that went through
                    Rebuild(depot, staying, there, home);
                    RebuildTown(norm);
                    signature = sig;
                    window.FitHeight();
                }
                HsUi.Set(head, depot == null ? L("NoNode") : L("Head", depot.Residents.Count, depot.Residents.Sum(r => r.Points)), HsStyle.Birch);
                HsUi.Set(note, depot == null ? "" : L(home ? "NoteHome" : "Note", NumberFormat.Whole(depot.Residents.Sum(FinanceScenario.WageOf), Ru)));
                foreach (var r in refreshers) r();
                Town(norm, nodes);
                failed = null;
            }
            catch (Exception e)
            {
                if (failed != e.Message)
                {
                    failed = e.Message;
                    Debug.LogError($"[Homestead] residents window: {body}:{biome} not refreshed: {e}");
                }
                HsUi.Set(head, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), HsStyle.Ember);
            }
        }

        static ProtoCrewMember Kerbal(Guest g) => HighLogic.CurrentGame?.CrewRoster?[g.Name];

        void Rebuild(Depot depot, List<Guest> staying, List<ProtoCrewMember> there, bool home)
        {
            refreshers.Clear();
            why.Clear();
            foreach (var t in new[] { rows, guests, joins })
                for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
            pick.SetText(depot == null ? L("NoNode") : body + ":" + biome);
            bool any = depot != null && depot.Residents.Count > 0;
            HsUi.Show(columns.Group, any || staying.Count > 0);
            HsUi.Show(roadColumn, goals.Count > 0);
            HsUi.Show(rows, any);
            HsUi.Show(none, !any);
            HsUi.Show(guestHead, staying.Count > 0);
            HsUi.Show(guests, staying.Count > 0);
            HsUi.Show(joinHead, home);
            HsUi.Show(joins, home && there.Count > 0);
            HsUi.Show(joinNone, home && there.Count == 0);
            if (depot == null) return;
            int n = 0;
            foreach (var r in depot.Residents.OrderBy(r => Residents.TraitTitle(r.Trait), StringComparer.CurrentCulture).ThenByDescending(r => r.Level)
                         .ThenBy(r => r.Name, StringComparer.CurrentCulture))
                Living(depot, r, n++ % 2 == 1);
            n = 0;
            foreach (var g in staying.OrderBy(g => Residents.TraitTitle(Kerbal(g).trait), StringComparer.CurrentCulture).ThenByDescending(g => Kerbal(g).experienceLevel)
                         .ThenBy(g => g.Name, StringComparer.CurrentCulture))
                Staying(depot, g, n++ % 2 == 1);
            n = 0;
            foreach (var k in there) Joining(depot, k, n++ % 2 == 1);
        }

        static string S(string key, params object[] args) => HsText.Format("#LOC_Homestead_Settle_" + key, args);

        void RebuildTown(List<Settlements.Norm> list)
        {
            normCells.Clear();
            for (int i = norms.childCount - 1; i >= 0; i--) Destroy(norms.GetChild(i).gameObject);
            HsUi.Show(town, list != null);
            HsUi.Show(townColumns.Group, list != null && list.Count > 0);
            HsUi.Show(norms, list != null && list.Count > 0);
            for (int i = 0; i < (list?.Count ?? 0); i++)
            {
                var row = new HsRow(norms, i % 2 == 1);
                row.Label(list[i].Title);
                normCells.Add(new[] { row.Number(NormWidth), row.Number(NormWidth), row.Number(NormWidth) });
            }
        }

        /// <summary>What there is of each norm; short of what one kerbal more needs — Ember and the note.</summary>
        void Town(List<Settlements.Norm> list, List<Depot> nodes)
        {
            if (list == null) return;
            HsUi.Set(townHead, Settlements.Heading(nodes));
            for (int i = 0; i < normCells.Count; i++)
            {
                HsUi.Set(normCells[i][0], list[i].Has, list[i].Short ? HsStyle.Ember : HsStyle.Birch);
                HsUi.Set(normCells[i][1], list[i].Now);
                HsUi.Set(normCells[i][2], list[i].Next);
            }
            HsUi.Set(townNote, S(list.Count == 0 ? "NoNorms" : list.Any(n => n.Short) ? "Stands" : "Grows"));
        }

        HsRow Cells(Transform t, bool stripe, string name, string trait, int level, double retireAt)
        {
            var row = new HsRow(t, stripe, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            row.Label(name);
            row.Label(Residents.TraitTitle(trait), TraitWidth);
            row.Number(StarsWidth).text = level.ToString();
            row.Number(PointsWidth).text = Core.ResidentRules.Points(level).ToString();
            double years = (retireAt - Planetarium.GetUniversalTime()) / KSPUtil.dateTimeFormatter.Year;
            row.Number(TermWidth).text = double.IsNaN(retireAt) ? L("NoTerm") : NumberFormat.Number(Math.Max(0, years), 1, Ru);
            return row;
        }

        void Living(Depot depot, Resident r, bool stripe)
        {
            bool home = Unsettling.AtHome(depot);
            // off the home world the term stands from the day of settling
            double term = Core.UnsettleRules.RetireAt(r.RetireAt, r.SettledAt, Planetarium.GetUniversalTime(), depot.Body == FlightGlobals.GetHomeBodyName());
            var row = Cells(rows, stripe, r.Name, r.Trait, r.Level, term);
            if (goals.Count > 0) row.Label("", ButtonWidth);
            var b = HsButton.Create(row.T, L("Leave"), () => AskLeave(depot, r), false, ButtonWidth);
            refreshers.Add(() =>
            {
                // at home with the Astronaut Complex full he may still go as a guest of the node
                string no = Unsettling.LeaveRefusal(depot, r, !home);
                bool guest = home && no != null && Unsettling.LeaveRefusal(depot, r, true) == null;
                why[r.Name] = guest ? null : no;
                b.SetText(L(guest ? "LeaveGuest" : "Leave"));
                b.SetEnabled(no == null || guest, no);
                if (no == null) b.SetTip(L(home ? "LeaveHomeTip" : "LeaveTip"));
                else if (guest) b.SetTip(no);
            });
        }

        void Staying(Depot depot, Guest g, bool stripe)
        {
            var k = Kerbal(g);
            var row = Cells(guests, stripe, k.displayName, k.trait, k.experienceLevel, FinanceScenario.Instance?.Crew.Get(g.Name)?.RetireAt ?? double.NaN);
            HsButton road = null;
            if (goals.Count > 0) road = HsButton.Create(row.T, L("Road"), () => PickRoad(road, g), false, ButtonWidth);
            var b = HsButton.Create(row.T, L("Join"), () => AskSettle(depot, g), false, ButtonWidth);
            refreshers.Add(() =>
            {
                if (road != null)
                {
                    string stays = Guests.RoadRefusal(g);
                    road.SetEnabled(stays == null, stays);
                    if (stays == null) road.SetTip(L("RoadTip"));
                }
                string no = Unsettling.SettleGuestRefusal(depot, g, true);
                why[g.Name] = no;
                b.SetEnabled(no == null, no);
                if (no == null) b.SetTip(L("SettleTip"));
            });
        }

        void Joining(Depot depot, ProtoCrewMember k, bool stripe)
        {
            var row = Cells(joins, stripe, k.displayName, k.trait, k.experienceLevel, FinanceScenario.Instance?.Crew.Get(k.name)?.RetireAt ?? double.NaN);
            var b = HsButton.Create(row.T, L("Join"), () => AskJoin(depot, k), false, ButtonWidth);
            refreshers.Add(() =>
            {
                string no = Unsettling.JoinRefusal(depot, k);
                why[k.name] = no;
                b.SetEnabled(no == null, no);
                if (no == null) b.SetTip(L("JoinTip"));
            });
        }

        // ------------------------------------------------------------------ questions

        void AskLeave(Depot depot, Resident r)
        {
            bool home = Unsettling.AtHome(depot), guest = !home || Unsettling.LeaveRefusal(depot, r, false) != null;
            string no = Unsettling.LeaveRefusal(depot, r, guest);
            if (no != null)
            {
                Messenger.DisplayMessage(no);
                return;
            }
            string node = depot.Body + ":" + depot.Biome, text = L(guest ? "AskGuest" : "AskHome", r.Name, node, r.Points);
            if (depot.Body == FlightGlobals.GetHomeBodyName() && r.RetireAt <= Planetarium.GetUniversalTime()) text += "\n" + L("AskTermOver");
            if (r.Rep > 0) text += "\n" + L("AskRep", NumberFormat.Number(r.Rep, 1, Ru));
            if (guest && !Passengers.PassengersScenario.HasTerminal(depot.Body, depot.Biome)) text += "\n" + L("AskNoTerminal");
            if (!home) text += Unsettling.SettleAgainText(depot, r);
            Ask(L("AskLeaveTitle"), text, L("Leave"), () =>
            {
                string failure = Unsettling.Leave(depot, r, guest, out string said);
                return failure ?? said;
            });
        }

        void AskSettle(Depot depot, Guest g)
        {
            string no = Unsettling.SettleGuestRefusal(depot, g);
            if (no != null)
            {
                Messenger.DisplayMessage(no);
                return;
            }
            var k = Kerbal(g);
            string text = L("AskSettle", k.displayName, depot.Body + ":" + depot.Biome, Core.ResidentRules.Points(k.experienceLevel),
                NumberFormat.Whole(Finances.Model == null ? 0 : Finance.Core.Costs.Wage(Finances.Model, k.experienceLevel), Ru));
            Ask(L("AskJoinTitle"), text, L("Join"), () =>
            {
                string failure = Unsettling.SettleGuest(depot, g, out string said);
                return failure ?? said;
            });
        }

        /// <summary>«По дороге…»: where to — the nodes of the network with their free beds and life support.</summary>
        void PickRoad(HsButton button, Guest g)
        {
            var to = goals.ToList();
            HsDropdown.Open((RectTransform)button.transform, to.Select(b => new HsDropdown.Item { Text = g.Body + ":" + b, Note = Trips.IsSpaceCenter(g.Body, b) ? L("RoadHome") : L("RoadFree", FreeBeds(g.Body, b)) }).ToList(),
                i => AskRoad(g, to[i]));
        }

        static int FreeBeds(string body, string biome)
        {
            if (!(Valve.DebtValve.DepotOf(body, biome) is Depot d)) return 0;
            int Free(string stream) => d.GetResources().Where(r => r.ResourceName == stream).Sum(r => r.Available);
            return Math.Max(0, Math.Min(Free("Habitation"), Free("LifeSupport")));
        }

        void AskRoad(Guest g, string to) =>
            Ask(L("AskRoadTitle"), L(Trips.IsSpaceCenter(g.Body, to) ? "AskRoadHome" : "AskRoad", Kerbal(g)?.displayName ?? g.Name, g.Body + ":" + to), L("RoadGo"), () => Guests.MoveByRoad(g.Name, to, out string said) ?? said);

        void AskJoin(Depot depot, ProtoCrewMember k) =>
            Ask(L("AskJoinTitle"), L("AskJoin", k.displayName, depot.Body + ":" + depot.Biome, Core.ResidentRules.Points(k.experienceLevel),
                NumberFormat.Whole(Finances.Model == null ? 0 : Finance.Core.Costs.Wage(Finances.Model, k.experienceLevel), Ru)), L("Join"), () =>
            {
                string failure = Unsettling.Join(depot, k, out string said);
                return failure ?? said;
            });

        void Ask(string title, string text, string yes, Func<string> act)
        {
            CloseDialog();
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadLive", TextLayout.Indented(text), title, HighLogic.UISkin, QuestionWidth,
                    new DialogGUIButton(yes, () =>
                    {
                        dialog = null;
                        // called by the dialog's button: nothing above it would catch or say a failure
                        try
                        {
                            Messenger.DisplayMessage(act());
                        }
                        catch (Exception e)
                        {
                            Debug.LogError($"[Homestead] residents window: «{title}» at {body}:{biome} failed: {e}");
                            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                        }
                        Refresh();
                    }),
                    new DialogGUIButton(L("No"), () => dialog = null)),
                false, HighLogic.UISkin);
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Colonies.ResidentsWindow)

        /// <summary>Test (MCP): the window at the node, and what it shows.</summary>
        public static string McpShow(string b, string bi) => Show(b, bi) ?? McpState();

        /// <summary>Test (MCP): «Снять» of a resident, «Поселить» of a guest or of a kerbal at the Space Center — the question it asks (answer it with dialog_choose «HomesteadLive»).</summary>
        public static string McpPress(string name)
        {
            if (instance?.window == null || !instance.window.Visible) return "closed";
            if (!instance.why.TryGetValue(name, out string no)) return "no row of " + name;
            if (no != null) return "grey: " + no;
            var depot = instance.Node();
            var r = depot.Residents.FirstOrDefault(x => x.Name == name);
            var g = Guests.At(depot.Body, depot.Biome).FirstOrDefault(x => x.Name == name);
            if (r != null) instance.AskLeave(depot, r);
            else if (g != null) instance.AskSettle(depot, g);
            else instance.AskJoin(depot, Unsettling.AtSpaceCenter().First(k => k.name == name));
            return instance.dialog != null ? "asked" : "not asked";
        }

        /// <summary>Test (MCP): «По дороге…» of a guest and the node picked — the question (answer it with dialog_choose «HomesteadLive»).</summary>
        public static string McpRoad(string name, string to)
        {
            if (instance?.window == null || !instance.window.Visible) return "closed";
            var g = Guests.At(instance.body, instance.biome).FirstOrDefault(x => x.Name == name);
            if (g == null || !instance.goals.Contains(to)) return "no such guest or node; nodes: " + string.Join(", ", instance.goals.ToArray());
            string no = Guests.RoadRefusal(g);
            if (no != null) return "grey: " + no;
            instance.AskRoad(g, to);
            return instance.dialog != null ? "asked" : "not asked";
        }

        /// <summary>Test (MCP): what the window shows.</summary>
        public static string McpState()
        {
            var w = instance;
            if (w == null) return "no window object in this scene";
            if (w.window == null || !w.window.Visible) return "closed";
            var lines = new List<string> { w.pick.Label.text, w.head.text, w.note.text };
            if (w.town.gameObject.activeSelf)
            {
                lines.Add(w.townHead.text);
                for (int i = 0; i < w.normCells.Count; i++)
                    lines.Add("  " + w.norms.GetChild(i).GetComponentInChildren<TextMeshProUGUI>().text + ": " + string.Join(" / ", w.normCells[i].Select(c => c.text).ToArray()));
                lines.Add(w.townNote.text);
            }
            lines.AddRange(w.why.Select(x => $"  {x.Key}: {x.Value ?? "on"}"));
            if (w.failed != null) lines.Add("failed: " + w.failed);
            return string.Join("\n", lines.ToArray());
        }
    }
}
