using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace ClearAlarmNames
{
    /// <summary>
    /// The stock alarm clock names its alarms by their kind only («Манёвр», «Изменение СТ»): here every alarm of a vessel's
    /// event — maneuver, change of the sphere of influence, apoapsis, periapsis — and the transfer window gets a name with its
    /// vessel and event («минмус_турист: вход в СТ (Minmus)») and notes with the details (body, Δv, burn time, where the
    /// maneuver leads, altitude). The notes go into the message when the alarm fires. A name or notes the player wrote stay:
    /// only the stock default name, empty notes, and what this mod wrote itself (kept in the save) are replaced. The details are
    /// refreshed every few seconds (the stock maneuver alarm follows its node). Raw alarms (other mods', ExperimentAlarm,
    /// paydays) are left alone.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
    public class AlarmNamesScenario : ScenarioModule
    {
        const float RefreshEvery = 5;

        /// <summary>
        /// What this mod wrote into an alarm: the last title and notes (saved; null — not ours: the player's) and every one it wrote
        /// this session. The stock «edit» pane works on a copy of the alarm and puts back the text it opened with, which may be an
        /// older text of the mod (it refreshes every few seconds) — still the mod's own, not the player's.
        /// </summary>
        sealed class Written
        {
            public string Title, Notes;
            readonly HashSet<string> titles = new HashSet<string>(), notes = new HashSet<string>();

            public bool OwnsTitle(string t) => t != null && titles.Contains(t);
            public bool OwnsNotes(string n) => n != null && notes.Contains(Breaks(n));

            public void WroteTitle(string t)
            {
                Title = t;
                if (t != null) titles.Add(t);
            }

            public void WroteNotes(string n)
            {
                Notes = n;
                if (n != null) notes.Add(Breaks(n));
            }
        }

        readonly Dictionary<uint, Written> written = new Dictionary<uint, Written>();
        float nextRefresh;
        static readonly HashSet<string> Failed = new HashSet<string>();

        public override void OnAwake()
        {
            base.OnAwake();
            GameEvents.onAlarmAdded.Add(OnAlarmAdded);
        }

        void OnDestroy() => GameEvents.onAlarmAdded.Remove(OnAlarmAdded);

        void OnAlarmAdded(AlarmTypeBase alarm)
        {
            try
            {
                if (Name(alarm, true)) AlarmRows.Refresh(alarm);
            }
            catch (Exception e)
            {
                Once("added", $"naming a new alarm failed: {e}");
            }
        }

        void Update()
        {
            if (Time.realtimeSinceStartup < nextRefresh) return;
            nextRefresh = Time.realtimeSinceStartup + RefreshEvery;
            var clock = AlarmClockScenario.Instance;
            if (clock?.alarms == null) return;
            bool any = false;
            foreach (var alarm in clock.alarms.Values.ToList())
            {
                try
                {
                    any |= Name(alarm, false);
                }
                catch (Exception e)
                {
                    Once(alarm?.TypeName ?? "null", $"naming an alarm ({alarm?.TypeName}) failed: {e}");
                }
            }
            if (any) AlarmRows.Refresh(null);
            foreach (var id in written.Keys.ToList())
                if (!clock.alarms.Keys.Contains(id)) written.Remove(id);
        }

        /// <summary>
        /// Names the alarm and writes its notes where they are not the player's. True — the name changed. The periodic pass
        /// (<paramref name="adding"/> false) leaves a fired alarm as it is (its vessel's orbit has moved on to the next event), and
        /// does not replace the mod's own text with a poorer one: a text made without the live data (another scene, the node
        /// executed — <see cref="AlarmText.Partial"/>) stays out while the alarm carries what the mod wrote with it.
        /// </summary>
        bool Name(AlarmTypeBase alarm, bool adding)
        {
            if (alarm == null) return false;
            if (!written.TryGetValue(alarm.Id, out var w)) written[alarm.Id] = w = new Written();
            bool titleOurs = string.IsNullOrEmpty(alarm.title) || alarm.title == alarm.GetDefaultTitle() || w.OwnsTitle(alarm.title);
            bool notesOurs = string.IsNullOrEmpty(alarm.description) || w.OwnsNotes(alarm.description);
            if (!titleOurs) w.Title = null;   // the player's: never touched again
            if (!notesOurs) w.Notes = null;
            if (!titleOurs && !notesOurs) return false;
            if (alarm.Triggered && !adding) return false;
            var text = Describe.Of(alarm);
            if (text == null) return false;
            bool carriesOwn = (titleOurs && w.OwnsTitle(alarm.title)) || (notesOurs && w.OwnsNotes(alarm.description));
            if (text.Partial && carriesOwn) return false;
            bool renamed = false;
            if (titleOurs)
            {
                if (alarm.title != text.Title)
                {
                    alarm.title = text.Title;
                    renamed = true;
                }
                w.WroteTitle(text.Title);
            }
            if (notesOurs)
            {
                if (!Same(alarm.description, text.Notes))
                    alarm.description = text.Notes;
                w.WroteNotes(text.Notes);
            }
            return renamed;
        }

        /// <summary>
        /// The same notes: the stock save writes a line break of the notes as the two characters «\n» and reads them back so (the
        /// alarm window and its message show them as a break all the same — TextMeshPro parses them): after a save and a load the
        /// notes this mod wrote come back with «\n» instead of breaks, and are still its own.
        /// </summary>
        static bool Same(string a, string b) => Breaks(a) == Breaks(b);

        static string Breaks(string s) => s?.Replace("\\n", "\n");

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            foreach (var p in written)
            {
                if (p.Value.Title == null && p.Value.Notes == null) continue;
                var n = node.AddNode("ALARM");
                n.AddValue("id", p.Key.ToString(CultureInfo.InvariantCulture));
                if (p.Value.Title != null) n.AddValue("title", Escape(p.Value.Title));
                if (p.Value.Notes != null) n.AddValue("notes", Escape(p.Value.Notes));
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            written.Clear();
            foreach (var n in node.GetNodes("ALARM"))
            {
                if (!uint.TryParse(n.GetValue("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id))
                {
                    Once("load", $"an alarm record without a readable id is skipped: {n}");
                    continue;
                }
                var w = new Written();
                w.WroteTitle(Unescape(n.GetValue("title")));
                w.WroteNotes(Unescape(n.GetValue("notes")));
                written[id] = w;
            }
        }

        // A config value is one line, and «//» starts a comment: the notes' line breaks and slashes are kept escaped.
        static string Escape(string s) => s?.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("/", "\\s");

        static string Unescape(string s)
        {
            if (s == null) return null;
            var sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char c = s[++i];
                    sb.Append(c == 'n' ? '\n' : c == 's' ? '/' : c);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        internal static void Once(string key, string message)
        {
            if (Failed.Add(key)) Log.Error(message + " (said once)");
        }

        /// <summary>
        /// For tests (the MCP bridge calls it by reflection): a maneuver alarm on the active vessel's first maneuver node, with the
        /// stock default name and margin, added as the alarm window adds it (AlarmClockScenario.AddAlarm, which fires
        /// onAlarmAdded). Answers the alarm's name and notes after this mod named it.
        /// </summary>
        public static string TestAddManeuverAlarm()
        {
            var v = FlightGlobals.ActiveVessel;
            var node = v?.patchedConicSolver?.maneuverNodes?.FirstOrDefault();
            if (node == null) return "no maneuver node on the active vessel";
            var alarm = new AlarmTypeManeuver { vesselId = v.persistentId, vesselName = v.vesselName };
            alarm.title = alarm.GetDefaultTitle();
            alarm.Maneuver = node;
            if (!AlarmClockScenario.AddAlarm(alarm)) return "the alarm clock refused the alarm (see KSP.log)";
            return $"{alarm.title}\n{alarm.description}";
        }
    }

    /// <summary>The name and the notes of an alarm.</summary>
    internal sealed class AlarmText
    {
        public string Title, Notes;
        /// <summary>Made without the live data (the orbit's next patch, the maneuver node): it does not replace a text the mod
        /// wrote with it.</summary>
        public bool Partial;
    }

    /// <summary>What an alarm is about, in words; null — not an alarm this mod names (raw, unknown kind, no vessel).</summary>
    internal static class Describe
    {
        static readonly FieldInfo ManeuverField = typeof(AlarmTypeManeuver).GetField("maneuver", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo ManeuverUT = typeof(AlarmTypeManeuver).GetField("maneuverUT", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo StartBurnUT = typeof(AlarmTypeManeuver).GetField("maneuverStartBurnUT", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo OrbitCache = typeof(AlarmTypeFlightNodeBase).GetField("orbitCache", BindingFlags.Instance | BindingFlags.NonPublic);

        static string L(string key, params object[] args) => Localizer.Format("#ClearAlarmNames_" + key, args);

        public static AlarmText Of(AlarmTypeBase alarm)
        {
            switch (alarm)
            {
                case AlarmTypeManeuver m: return Maneuver(m);
                case AlarmTypeSOI s: return Soi(s);
                case AlarmTypeApoapsis a: return Apsis(a, true);
                case AlarmTypePeriapsis p: return Apsis(p, false);
                case AlarmTypeTransferWindow t: return Transfer(t);
                default: return null;
            }
        }

        static string VesselName(AlarmTypeBase a)
        {
            var v = a.Vessel;
            string name = v != null ? v.vesselName : a.vesselName;
            return string.IsNullOrEmpty(name) ? null : name;
        }

        /// <summary>A body's name for the player, without the grammar mark of its display name («Кербин^N»).</summary>
        static string Body(CelestialBody b) => b == null ? "?" : Localizer.Format("<<1>>", b.displayName);

        static string Lines(params string[] lines) => string.Join("\n", lines.Where(l => !string.IsNullOrEmpty(l)));

        static AlarmText Maneuver(AlarmTypeManeuver a)
        {
            string vessel = VesselName(a);
            if (vessel == null) return null;
            var v = a.Vessel;
            var node = ManeuverField?.GetValue(a) as ManeuverNode;
            double nodeUT = node?.UT ?? (ManeuverUT?.GetValue(a) is double u ? u : 0);
            double startUT = StartBurnUT?.GetValue(a) is double s ? s : 0;

            double dv = node != null ? node.DeltaV.magnitude : SavedDeltaV(v, nodeUT);
            CelestialBody body = node?.patch?.referenceBody ?? v?.mainBody;
            string where = node != null ? Leads(node.nextPatch) : null;
            if (where == null && v != null && v == FlightGlobals.ActiveVessel && v.targetObject != null)
                where = L("Target", Localizer.Format("<<1>>", v.targetObject.GetDisplayName()));
            // The burn time as the navball shows it (its estimate for the first node of the active vessel); otherwise how long
            // before the node the burn starts — what the alarm itself counts by (the navball's «burn before» split of the node).
            double burn = NavballBurn(v, node);
            double lead = nodeUT > 0 && startUT > 0 && nodeUT > startUT ? nodeUT - startUT : 0;

            return new AlarmText
            {
                Partial = node == null,
                Title = L("TitleManeuver", vessel),
                Notes = Lines(L("Vessel", vessel), L("Near", Body(body)),
                    dv > 0 ? L("DeltaV", dv.ToString("0.0", CultureInfo.InvariantCulture)) : L("DeltaVUnknown"),
                    burn > 0 ? L("Burn", KSPUtil.PrintTime(burn, 2, false))
                        : lead > 0 ? L("BurnStart", KSPUtil.PrintTime(lead, 2, false)) : null,
                    where),
            };
        }

        static KSP.UI.Screens.Flight.NavBallBurnVector navball;

        /// <summary>The navball's estimated burn time when <paramref name="node"/> is the first node of the active vessel; 0 —
        /// no estimate here (another vessel, a later node, no navball).</summary>
        static double NavballBurn(Vessel v, ManeuverNode node)
        {
            if (node == null || v == null || v != FlightGlobals.ActiveVessel) return 0;
            var nodes = v.patchedConicSolver?.maneuverNodes;
            if (nodes == null || nodes.Count == 0 || nodes[0] != node) return 0;
            if (navball == null) navball = UnityEngine.Object.FindObjectOfType<KSP.UI.Screens.Flight.NavBallBurnVector>();
            double t = navball != null ? navball.estimatedBurnTime : 0;
            return t > 0 && !double.IsInfinity(t) ? t : 0;
        }

        /// <summary>Δv of the node at <paramref name="ut"/> in a vessel's saved flight plan (an unloaded vessel has no solver).</summary>
        static double SavedDeltaV(Vessel v, double ut)
        {
            var plan = v?.flightPlanNode;
            if (plan == null || ut <= 0) return 0;
            foreach (var n in plan.GetNodes("MANEUVER"))
            {
                if (!double.TryParse(n.GetValue("UT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double nut) || Math.Abs(nut - ut) > 1)
                    continue;
                var dv = ConfigNode.ParseVector3D(n.GetValue("dV"));
                return dv.magnitude;
            }
            return 0;
        }

        /// <summary>Where the orbit after a maneuver leads: the first change of the sphere of influence within a few patches.</summary>
        static string Leads(Orbit after)
        {
            var o = after;
            for (int i = 0; i < 4 && o != null; i++, o = o.nextPatch)
            {
                if (o.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER && o.nextPatch?.referenceBody != null)
                    return L("LeadsTo", Body(o.nextPatch.referenceBody));
                if (o.patchEndTransition == Orbit.PatchTransitionType.ESCAPE && o.referenceBody != null)
                    return L("LeadsOut", Body(o.referenceBody));
                if (o.patchEndTransition != Orbit.PatchTransitionType.MANEUVER) break;
            }
            return null;
        }

        static AlarmText Soi(AlarmTypeSOI a)
        {
            string vessel = VesselName(a);
            if (vessel == null) return null;
            var o = OrbitCache?.GetValue(a) as Orbit ?? a.Vessel?.orbit;
            CelestialBody from = o?.referenceBody, to = null;
            bool escape = false;
            if (o != null && o.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER)
                to = o.nextPatch?.referenceBody;
            else if (o != null && o.patchEndTransition == Orbit.PatchTransitionType.ESCAPE)
            {
                escape = true;
                to = o.nextPatch?.referenceBody ?? from?.referenceBody;
            }
            string title = to == null ? L("TitleSoi", vessel)
                : escape ? L("TitleSoiOut", vessel, Body(from)) : L("TitleSoiIn", vessel, Body(to));
            return new AlarmText
            {
                Partial = to == null,
                Title = title,
                Notes = Lines(L("Vessel", vessel), L("From", Body(from)), to != null ? L("To", Body(to)) : L("ToUnknown")),
            };
        }

        static AlarmText Apsis(AlarmTypeFlightNodeBase a, bool apoapsis)
        {
            string vessel = VesselName(a);
            if (vessel == null) return null;
            var cached = OrbitCache?.GetValue(a) as Orbit;   // the patch of the event, while the vessel is the active one
            var o = cached ?? a.Vessel?.orbit;
            double alt = o == null ? double.NaN : apoapsis ? o.ApA : o.PeA;
            string body = Body(o?.referenceBody);
            return new AlarmText
            {
                Partial = cached == null,
                Title = L(apoapsis ? "TitleAp" : "TitlePe", vessel, body),
                Notes = Lines(L("Vessel", vessel), L("Body", body),
                    double.IsNaN(alt) || double.IsInfinity(alt) ? null : L("Altitude", Km(alt))),
            };
        }

        static AlarmText Transfer(AlarmTypeTransferWindow a)
        {
            CelestialBody from = a.source, to = a.dest;
            if (from == null || to == null) return null;
            string vessel = VesselName(a);
            return new AlarmText
            {
                Title = vessel == null ? L("TitleTransfer", Body(from), Body(to)) : L("TitleTransferVessel", vessel, Body(from), Body(to)),
                Notes = Lines(vessel != null ? L("Vessel", vessel) : null, L("From", Body(from)), L("To", Body(to))),
            };
        }

        static string Km(double m)
        {
            var f = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
            f.NumberGroupSeparator = "\u00A0";
            return L("Km", (m / 1000).ToString(Math.Abs(m) < 10000 ? "#,0.0" : "#,0", f));
        }
    }

    /// <summary>
    /// The stock alarm list writes a row's name once, when it makes the row (AlarmClockUIAlarmRow.Setup): a renamed alarm's
    /// open row gets its new name here.
    /// </summary>
    internal static class AlarmRows
    {
        static readonly FieldInfo RowAlarm = typeof(AlarmClockUIAlarmRow).GetField("alarm", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        static readonly FieldInfo RowName = typeof(AlarmClockUIAlarmRow).GetField("nameLabel", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>Every open row (of <paramref name="only"/>, when given) shows its alarm's name now.</summary>
        public static void Refresh(AlarmTypeBase only)
        {
            if (RowAlarm == null || RowName == null)
            {
                AlarmNamesScenario.Once("rows", "the alarm list's rows are not as expected (alarm, nameLabel): an open list shows a new name after it is reopened");
                return;
            }
            foreach (var row in UnityEngine.Object.FindObjectsOfType<AlarmClockUIAlarmRow>())
            {
                if (!(RowAlarm.GetValue(row) is AlarmTypeBase a) || (only != null && a.Id != only.Id)) continue;
                if (RowName.GetValue(row) is TMP_Text label && label.text != a.title) label.text = a.title;
            }
        }
    }
}
