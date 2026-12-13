using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using KERBALISM;
using UnityEngine;

namespace MonitorFilterSave
{
    /// <summary>
    /// The vessel type icon at the left of a row in Kerbalism's vessel list (todo/kerbalism-monitor-click-tz.md, player's word
    /// 2026-11-27): in Kerbalism a click on it selects the vessel, as a click on the name does, and only the same icon in the
    /// selected vessel's details asks «go to the vessel?». Here the icon of the list asks at once — the same question, text and
    /// buttons Kerbalism's details use (<c>Monitor.Render_vessel</c>: in flight «go / target / stay», elsewhere «go / stay»), its
    /// tooltip «go to vessel!»; the active vessel's icon (nothing to go to) still selects. The name selects as before.
    /// Kerbalism is not changed: a Harmony postfix after <c>Monitor.Render_vessel</c> gives the icon of the row it has just
    /// added (the panel's last header) another tooltip and click. Kerbalism changed (the method, the panel's headers, the
    /// icon's fields) — one warning in KSP.log, the icon as in Kerbalism.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class VesselJump : MonoBehaviour
    {
        private static FieldInfo _headers, _leftIcon, _tooltip, _click;
        private static bool _patched, _failed, _missedSaid;
        /// <summary>Kerbalism's tooltip «go to vessel!» (read once, see <see cref="Tooltip"/>).</summary>
        private static string _tooltipText;
        /// <summary>List rows whose icon was changed this session — for <see cref="ClickIcon"/>: 0 with vessels listed means the
        /// postfix finds no row to change (see <see cref="Postfix"/>).</summary>
        public static int RowsChanged;

        public void Start()
        {
            DontDestroyOnLoad(this);
            try
            {
                MethodInfo method = AccessTools.Method(typeof(Monitor), "Render_vessel", new[] { typeof(Panel), typeof(Vessel), typeof(bool) });
                Type header = AccessTools.Inner(typeof(Panel), "Header");
                Type icon = AccessTools.Inner(typeof(Panel), "Icon");
                _headers = AccessTools.Field(typeof(Panel), "headers");
                _leftIcon = header != null ? AccessTools.Field(header, "leftIcon") : null;
                _tooltip = icon != null ? AccessTools.Field(icon, "tooltip") : null;
                _click = icon != null ? AccessTools.Field(icon, "click") : null;
                if (method == null || method.ReturnType != typeof(bool) || _headers == null || !typeof(IList).IsAssignableFrom(_headers.FieldType)
                    || _leftIcon == null || _leftIcon.FieldType != icon || _tooltip?.FieldType != typeof(string) || _click?.FieldType != typeof(Action))
                {
                    Log.Warning("vessel jump: Kerbalism is not as expected (Monitor.Render_vessel, Panel.headers, Header.leftIcon, Icon.tooltip " +
                                "and click) — the icon of the vessel list selects the vessel, as in Kerbalism");
                    return;
                }
                new Harmony("MonitorFilterSave.VesselJump").Patch(method,
                    prefix: new HarmonyMethod(typeof(VesselJump), nameof(Prefix)),
                    postfix: new HarmonyMethod(typeof(VesselJump), nameof(Postfix)));
                _patched = true;
                Log.Info("vessel jump: the icon of a vessel in the list asks «go to the vessel?»");
            }
            catch (Exception e)
            {
                Log.Error($"vessel jump: not patched, the icon of the vessel list selects the vessel: {e}");
            }
        }

        /// <summary>The panel's headers before the row: the row is ours to change only if exactly one header came.</summary>
        private static void Prefix(Panel p, out int __state)
        {
            __state = -1;
            if (!_patched || _failed || p == null)
                return;
            try
            {
                __state = (_headers.GetValue(p) as IList)?.Count ?? -1;
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private static void Postfix(Panel p, Vessel v, bool selected, bool __result, int __state)
        {
            // selected: Kerbalism's own details — its icon asks already; false: the vessel was not drawn (filtered out)
            if (__state < 0 || !__result || selected || v == null || _failed)
                return;
            try
            {
                if (v == FlightGlobals.ActiveVessel)
                    return;   // nothing to go to: the icon selects, as in Kerbalism
                var list = _headers.GetValue(p) as IList;
                object icon = list != null && list.Count == __state + 1 ? _leftIcon.GetValue(list[list.Count - 1]) : null;
                if (icon == null)
                {
                    // Kerbalism 3.43 always adds one header with a left icon here: anything else is a changed Kerbalism (or a mod
                    // drawing into the list) and the icon stays «select» — said once, not every frame
                    if (!_missedSaid)
                    {
                        _missedSaid = true;
                        Log.Warning($"vessel jump: a list row of «{v.vesselName}» came without its own header and left icon (headers " +
                                    $"{__state} -> {list?.Count.ToString() ?? "?"}) — such rows keep Kerbalism's «select» (said once)");
                    }
                    return;
                }
                _tooltip.SetValue(icon, Tooltip());
                _click.SetValue(icon, (Action)(() => SafeAsk(v)));
                RowsChanged++;
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>Kerbalism's «go to vessel!», read once; a Kerbalism without it — the icon's own tooltip is replaced by an empty
        /// one, the click still asks. In a method of its own: a missing member fails when that method is compiled, at the call,
        /// inside the caller's try.</summary>
        private static string Tooltip()
        {
            if (_tooltipText != null)
                return _tooltipText;
            try
            {
                _tooltipText = KerbalismTooltip() ?? string.Empty;
            }
            catch (Exception e)
            {
                _tooltipText = string.Empty;
                Log.Warning($"vessel jump: Kerbalism's tooltip «go to vessel» not found: {e.Message}");
            }
            return _tooltipText;
        }

        private static string KerbalismTooltip() => Local.Monitor_Gotovessel;

        /// <summary>
        /// The icon's click. Kerbalism runs the click callbacks inside its panel's render and forgets them only when all succeed:
        /// an exception escaping here would run the click again every frame and break the monitor (as VesselDelete.SafeAsk).
        /// <see cref="Ask"/> uses Kerbalism directly — a changed Kerbalism fails when it is compiled, which is at this call.
        /// </summary>
        private static void SafeAsk(Vessel v)
        {
            try
            {
                Ask(v);
            }
            catch (Exception e)
            {
                Log.Error($"vessel jump: the question «go to the vessel?» not shown: {e}");
            }
        }

        /// <summary>Kerbalism's own question (Monitor.Render_vessel, the selected vessel's icon), word for word.</summary>
        internal static void Ask(Vessel v)
        {
            try
            {
                string name = v.vesselName;
                if (v.isEVA)
                {
                    var crew = Lib.CrewList(v);
                    if (crew != null && crew.Count > 0)
                        name = crew[0].name;
                }
                string msg = Lib.BuildString(Local.Monitor_GoComfirm.Format(name));
                if (Lib.IsFlight())
                    Lib.Popup(Local.Monitor_Warning_title, msg,
                        new DialogGUIButton(Local.Monitor_GoComfirm_button1, () => GotoVessel.JumpToVessel(v)),
                        new DialogGUIButton(Local.Monitor_GoComfirm_button2, () => GotoVessel.SetVesselAsTarget(v)),
                        new DialogGUIButton(Local.Monitor_GoComfirm_button3, () => { }));
                else
                    Lib.Popup(Local.Monitor_Warning_title, msg,
                        new DialogGUIButton(Local.Monitor_GoComfirm_button1, () => GotoVessel.JumpToVessel(v)),
                        new DialogGUIButton(Local.Monitor_GoComfirm_button3, () => { }));
            }
            catch (Exception e)
            {
                Log.Error($"vessel jump: the question «go to the vessel?» not shown: {e}");
            }
        }

        /// <summary>
        /// For tests (the MCP bridge calls it by reflection): what a click on the icon of the vessel <paramref name="name"/> in
        /// the list does — the same question (<see cref="Ask"/>), without the pointer. Answers what happened.
        /// </summary>
        public static string ClickIcon(string name)
        {
            if (!_patched) return "not patched (Kerbalism missing or changed)";
            Vessel v = FlightGlobals.Vessels.Find(x => x != null && x.vesselName == name);
            if (v == null) return $"no vessel «{name}»";
            if (v == FlightGlobals.ActiveVessel) return "the active vessel: the icon selects it";
            SafeAsk(v);
            return $"asked (list rows changed so far: {RowsChanged})";
        }

        /// <summary>Drawn every frame: once in the log, the icons stay as in Kerbalism until the game restarts.</summary>
        private static void Fail(Exception e)
        {
            _failed = true;
            Log.Error($"vessel jump: failed, the icon of the vessel list selects the vessel until the game restarts: {e}");
        }
    }
}
