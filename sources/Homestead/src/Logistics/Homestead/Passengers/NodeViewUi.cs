using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.UI;
using TMPro;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// The node's passengers drawn by uGUI (roadmap item 36, step 7; the IMGUI drawing went with the old window in Homestead
    /// 0.9.18) — worked out by <see cref="Tick"/>, the buttons the same Press methods (queued, run by the next Tick) — for the
    /// «Пассажиры» tab of the colonies window (ColonyUI.PassengersTab) and the space center's flights window. <see cref="BuildUi"/> once, then
    /// <see cref="RefreshUi"/> after every Tick: the rows are rebuilt when what they list changes (who, which routes and tickets,
    /// what is picked or open), their texts written in place.
    /// </summary>
    public sealed partial class NodeView
    {
        const float UiButtonWidth = 150, UiNarrowButton = 120, UiIndent = 16;

        RectTransform _uiRoot;
        string _uiSignature;
        readonly List<Action> _uiRefreshers = new List<Action>();

        /// <summary>Make the view's place in <paramref name="parent"/> (its rows come at the first <see cref="RefreshUi"/>).</summary>
        public void BuildUi(Transform parent)
        {
            var v = HsUi.Vertical(parent, "passengers", 0);
            HsUi.Layout(v, -1, -1, 1);
            _uiRoot = (RectTransform)v.transform;
        }

        /// <summary>Show what <see cref="Tick"/> worked out; true when the rows were rebuilt (the window fits its height).</summary>
        public bool RefreshUi()
        {
            if (_uiRoot == null) return false;
            _drawn = this;   // MCP presses the view shown last
            string sig = UiSignature();
            bool changed = false;
            if (sig != _uiSignature)
            {
                _uiSignature = null;
                UiRebuild();
                _uiSignature = sig;
                changed = true;
            }
            foreach (var r in _uiRefreshers) r();
            return changed;
        }

        string UiSignature()
        {
            var sb = new StringBuilder();
            sb.Append(Body).Append(':').Append(Biome).Append('|').Append(_state != null).Append(_message != null)
              .Append(_inFlight).Append(AtSpaceCenter).Append('|').Append(string.Join(",", _broken.OrderBy(x => x).ToArray()))
              .Append('|').Append(_lifeSupport != null);
            foreach (var g in _guests) sb.Append("|g").Append(g.Name).Append(g.ExitRefusal != null).Append(g.Ticket != null);
            sb.Append("|v").Append(_vesselName).Append(_aboardCommon != null);
            foreach (var a in _aboard) sb.Append("|a").Append(a.Kerbal.name).Append(a.Refusal != null);
            foreach (var d in _departures)
            {
                sb.Append("|d").Append(d.Key).Append(d.Key == _route).Append(d.Ready);
                if (d.Key == _route && d.Ready) foreach (var k in d.Waiting) sb.Append(',').Append(k.name);
            }
            foreach (var t in _tickets) sb.Append("|t").Append(t.Name);
            foreach (var n in _notes) sb.Append("|n").Append(n.Name);
            sb.Append("|b").Append(_buyOpen);
            if (_buyOpen)
            {
                foreach (var k in _buyWaiting) sb.Append(",w").Append(k.name);
                foreach (var d in _destinations) sb.Append(",p").Append(d);
                sb.Append(",o").Append(_offers.Count).Append(_buyNote != null);
            }
            sb.Append("|e").Append(_enroute.Count);
            return sb.ToString();
        }

        TextMeshProUGUI UiText(Transform t, Func<string> text, float size = HsStyle.SizeTable, Color? color = null, int indent = 0)
        {
            var holder = t;
            if (indent > 0)
            {
                var h = HsUi.Vertical(t, "line", 0, new RectOffset((int)(UiIndent * indent), 0, 0, 0));
                HsUi.Layout(h, -1, -1, 1);
                holder = h.transform;
            }
            var label = HsUi.Text(holder, "", size, color ?? HsStyle.Birch);
            _uiRefreshers.Add(() => HsUi.Set(label, text() ?? ""));
            return label;
        }

        void UiHeader(Transform t, string text, string hint = null)
        {
            HsUi.Gap(t, HsStyle.GroupGap);
            var label = new HsRow(t, false).Label(text, -1, HsStyle.SizeHeader, HsStyle.Birch, true);
            if (hint != null) HsHint.On(label, hint);
        }

        /// <summary>A line with a button at its right: grey with its reason when <paramref name="why"/> gives one.</summary>
        void UiButtonRow(Transform t, Func<string> text, string button, Action press, Func<string> why, float width, bool stripe = false)
        {
            var row = new HsRow(t, stripe, HsStyle.ButtonHeight).FlushRight();
            var label = row.Label("", -1);
            var b = HsButton.Create(row.T, button, () =>
            {
                press();
                Tick();
            }, false, width);
            _uiRefreshers.Add(() =>
            {
                HsUi.Set(label, text() ?? "");
                string no = why?.Invoke();
                b.SetEnabled(no == null, no);
            });
        }

        /// <summary>A switch line (a route picked, a kerbal ticked, a node chosen).</summary>
        void UiToggle(Transform t, string label, Func<bool> on, Action press, int indent = 0)
        {
            var holder = t;
            if (indent > 0)
            {
                var h = HsUi.Vertical(t, "line", 0, new RectOffset((int)(UiIndent * indent), 0, 0, 0));
                HsUi.Layout(h, -1, -1, 1);
                holder = h.transform;
            }
            var toggle = HsToggle.Create(holder, label, on, _ =>
            {
                press();
                Tick();
            });
            _uiRefreshers.Add(toggle.Refresh);
        }

        string UiBroken(string section) => _broken.Contains(section) ? Loc.T("#LOC_Homestead_UI_ActionFailedPlain") : null;

        void UiRebuild()
        {
            _uiRefreshers.Clear();
            for (int i = _uiRoot.childCount - 1; i >= 0; i--)
            {
                var child = _uiRoot.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
            var t = _uiRoot.transform;
            if (_message != null) UiText(t, () => _message, HsStyle.SizeTable, HsStyle.Ember);
            if (_state != null)
            {
                UiText(t, () => _state);
                return;
            }
            UiText(t, () => UiBroken("terminal") ?? _terminal);
            if (!AtSpaceCenter)
            {
                UiHeader(t, Loc.T("#LOC_Homestead_PAX_VIEW_SHARES"), "Pax_Beds");
                UiText(t, () => UiBroken("beds") ?? _beds);
                if (_lifeSupport != null && !_broken.Contains("beds")) UiText(t, () => _lifeSupport);
                UiGuests(t);
            }
            UiAboard(t);
            UiDepartures(t);
            UiTickets(t);
            UiEnroute(t);
        }

        void UiGuests(Transform t)
        {
            UiHeader(t, Loc.T("#LOC_Homestead_PAX_VIEW_GUESTS", _guests.Count), "Pax_Guests");
            if (UiBroken("guests") is string failed)
            {
                UiText(t, () => failed);
                return;
            }
            if (_guests.Count == 0)
            {
                UiText(t, () => Loc.T("#LOC_Homestead_PAX_VIEW_NO_GUESTS"), HsStyle.SizeLabel, HsStyle.Lichen);
                return;
            }
            for (int i = 0; i < _guests.Count; i++)
            {
                int at = i;
                GuestRow G() => at < _guests.Count ? _guests[at] : null;
                if (_inFlight)
                    UiButtonRow(t, () => G()?.Line, Loc.T("#LOC_Homestead_PAX_VIEW_EXIT"), () => { var g = G(); if (g != null) PressExit(g); },
                        () => G()?.ExitRefusal, UiButtonWidth, i % 2 == 1);
                else UiText(t, () => G()?.Line);
                UiText(t, () => G()?.Health, HsStyle.SizeLabel, HsStyle.Lichen, 1);
                if (_guests[i].Ticket != null) UiText(t, () => G()?.Ticket, HsStyle.SizeLabel, HsStyle.Lichen, 1);
                if (_inFlight && _guests[i].ExitRefusal != null) UiText(t, () => G()?.ExitRefusal, HsStyle.SizeLabel, HsStyle.Lichen, 1);
            }
        }

        void UiAboard(Transform t)
        {
            if (UiBroken("aboard") is string failed)
            {
                UiText(t, () => failed);
                return;
            }
            if (_vesselName == null) return;
            UiHeader(t, Loc.T("#LOC_Homestead_PAX_VIEW_ABOARD", _vesselName), "Pax_Aboard");
            if (_aboardCommon != null) UiText(t, () => _aboardCommon, HsStyle.SizeLabel, HsStyle.Lichen);
            for (int i = 0; i < _aboard.Count; i++)
            {
                int at = i;
                AboardRow A() => at < _aboard.Count ? _aboard[at] : null;
                UiButtonRow(t, () => A()?.Line, Loc.T("#LOC_Homestead_PAX_VIEW_ENTER"), () => { var a = A(); if (a != null) PressEnter(a); },
                    () => A()?.Refusal ?? _aboardCommon, UiButtonWidth, i % 2 == 1);
                if (_aboard[i].Refusal != null) UiText(t, () => A()?.Refusal, HsStyle.SizeLabel, HsStyle.Lichen, 1);
            }
        }

        void UiDepartures(Transform t)
        {
            UiHeader(t, Loc.T("#LOC_Homestead_PAX_VIEW_DEPARTURES"), "Pax_Departures");
            if (UiBroken("departures") is string failed)
            {
                UiText(t, () => failed);
                return;
            }
            if (_departures.Count == 0)
            {
                UiText(t, () => Loc.T("#LOC_Homestead_PAX_VIEW_NO_DEPARTURES"), HsStyle.SizeLabel, HsStyle.Lichen);
                return;
            }
            for (int i = 0; i < _departures.Count; i++)
            {
                int at = i;
                var d = _departures[i];
                string key = d.Key;
                DepartureRow D() => at < _departures.Count ? _departures[at] : null;
                UiToggle(t, d.Line, () => _route == key, () => { var x = D(); if (x != null) PressRoute(x); });
                UiText(t, () => D()?.State, HsStyle.SizeLabel, HsStyle.Lichen, 1);
                if (_route != key || !d.Ready) continue;
                if (d.Waiting.Count == 0)
                {
                    string none = Loc.T(AtSpaceCenter ? "#LOC_Homestead_KscWindow_NoFreeKerbals" : "#LOC_Homestead_PAX_VIEW_NO_WAITING");
                    UiText(t, () => none, HsStyle.SizeLabel, HsStyle.Lichen, 1);
                    continue;
                }
                foreach (var k in d.Waiting)
                {
                    string name = k.name;
                    UiToggle(t, $"{k.displayName}, {Trait(k)}", () => _picked.Contains(name), () => PressPick(name), 1);
                }
                UiButtonRow(t, () => { var x = D(); return x == null ? "" : Loc.T("#LOC_Homestead_PAX_VIEW_SELECTED", _picked.Count, x.Max); },
                    Loc.T("#LOC_Homestead_PAX_VIEW_LAUNCH"), () => { var x = D(); if (x != null) PressLaunch(x); },
                    () =>
                    {
                        var x = D();
                        if (x == null) return "";
                        return _picked.Count == 0 ? Loc.T("#LOC_Homestead_PAX_VIEW_PICK_NONE")
                            : _picked.Count > x.Max ? Loc.T("#LOC_Homestead_PAX_VIEW_PICK_TOO_MANY", x.Max) : null;
                    }, UiNarrowButton);
            }
        }

        void UiTickets(Transform t)
        {
            UiHeader(t, Loc.T("#LOC_Homestead_PAX_VIEW_TICKETS"), "Pax_Tickets");
            if (UiBroken("tickets") is string failed) UiText(t, () => failed);
            else if (_tickets.Count == 0 && _notes.Count == 0)
                UiText(t, () => Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_NONE"), HsStyle.SizeLabel, HsStyle.Lichen);
            for (int i = 0; i < _tickets.Count; i++)
            {
                int at = i;
                string name = _tickets[i].Name;
                UiButtonRow(t, () => at < _tickets.Count ? _tickets[at].Line : "", Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_CANCEL"),
                    () => PressCancel(name), null, UiNarrowButton, i % 2 == 1);
            }
            for (int i = 0; i < _notes.Count; i++)
            {
                int at = i;
                var note = _notes[i];
                UiText(t, () => at < _notes.Count ? _notes[at].Line : "", HsStyle.SizeTable, HsStyle.Ember);
                var row = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
                row.Label("", -1);
                HsButton.Create(row.T, Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_NEW"), () => { PressNewPath(note); Tick(); }, false, 140);
                HsButton.Create(row.T, Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_DISMISS"), () => { PressDismiss(note.Name); Tick(); }, false, UiNarrowButton);
            }
            UiToggle(t, Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_BUY_OPEN"), () => _buyOpen, PressBuyOpen);
            if (!_buyOpen) return;
            if (UiBroken("buy") is string buyFailed)
            {
                UiText(t, () => buyFailed, HsStyle.SizeLabel, HsStyle.Lichen, 1);
                return;
            }
            UiText(t, () => Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_WHO"), HsStyle.SizeTable, HsStyle.Birch, 1);
            if (_buyWaiting.Count == 0)
            {
                string none = Loc.T(AtSpaceCenter ? "#LOC_Homestead_KscWindow_NoFreeKerbals" : "#LOC_Homestead_PAX_VIEW_TICKET_NO_WAITING");
                UiText(t, () => none, HsStyle.SizeLabel, HsStyle.Lichen, 1);
            }
            foreach (var k in _buyWaiting)
            {
                string name = k.name;
                UiToggle(t, $"{k.displayName}, {Trait(k)}", () => _buyWho.Contains(name), () => PressBuyPick(name), 1);
            }
            UiText(t, () => Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_WHERE"), HsStyle.SizeTable, HsStyle.Birch, 1);
            if (_destinations.Count == 0)
                UiText(t, () => Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_NO_DEST"), HsStyle.SizeLabel, HsStyle.Lichen, 1);
            foreach (var d in _destinations)
            {
                string node = d;
                UiToggle(t, node, () => _buyGoal == node, () => PressBuyGoal(node), 1);
            }
            if (_buyNote != null) UiText(t, () => _buyNote, HsStyle.SizeLabel, HsStyle.Lichen, 1);
            for (int i = 0; i < _offers.Count; i++)
            {
                int at = i;
                var holder = HsUi.Vertical(t, "offer", 0, new RectOffset((int)UiIndent, 0, 0, 0));
                HsUi.Layout(holder, -1, -1, 1);
                UiButtonRow(holder.transform, () => at < _offers.Count ? _offers[at].Line : "", Loc.T("#LOC_Homestead_PAX_VIEW_TICKET_BUY"),
                    () => { if (at < _offers.Count) PressBuy(_offers[at]); }, null, UiNarrowButton, i % 2 == 1);
            }
        }

        void UiEnroute(Transform t)
        {
            UiHeader(t, Loc.T("#LOC_Homestead_PAX_VIEW_ENROUTE"));
            if (UiBroken("enroute") is string failed)
            {
                UiText(t, () => failed);
                return;
            }
            if (_enroute.Count == 0)
            {
                UiText(t, () => Loc.T("#LOC_Homestead_PAX_VIEW_NO_ENROUTE"), HsStyle.SizeLabel, HsStyle.Lichen);
                return;
            }
            for (int i = 0; i < _enroute.Count; i++)
            {
                int at = i;
                UiText(t, () => at < _enroute.Count ? _enroute[at] : "");
            }
        }
    }
}
