using System;
using System.Collections.Generic;

namespace Homestead.Messages.Core
{
    /// <summary>Kerbalism's severity of a message (KERBALISM.Severity, same numbers); None — a message without one.</summary>
    public enum MessageSeverity
    {
        None = -1,
        Relax = 0,
        Warning = 1,
        Danger = 2,
        Fatality = 3,
        Breakdown = 4,
    }

    /// <summary>Who posted a message: Kerbalism (its Message.Post) or the game's screen messages (ScreenMessages).</summary>
    public enum MessageSource
    {
        Kerbalism,
        Game,
    }

    /// <summary>A row of the log: one message, and how many times it came.</summary>
    public sealed class LogRow
    {
        /// <summary>The kind of the message (MessageKinds): Kerbalism — call site and severity, with the words when its
        /// text comes from data; the game — the skeleton of the text.</summary>
        public string Kind;
        /// <summary>The kind without the offset of the call (MessageKinds.KerbalismLoose), or null (the game's messages).</summary>
        public string Loose;
        /// <summary>Vessel.persistentId of the vessel that sent it; 0 — no vessel known.</summary>
        public uint Vessel;
        /// <summary>The vessel's name when the message came.</summary>
        public string VesselName;
        public MessageSource Source;
        public MessageSeverity Severity;
        /// <summary>The message, plain (MessageText.Plain); Sub — Kerbalism's explanation under it, or empty. The last
        /// one posted: messages of a row may differ in their numbers.</summary>
        public string Text, Sub;
        /// <summary>Text and Sub without numbers (MessageText.Skeleton): what makes messages of one kind one row.</summary>
        public string Shape;
        /// <summary>Real time (seconds since the game started) of the first and of the last post.</summary>
        public double First, Last;
        /// <summary>How many times it came (the first time is 1): posts closer than MessageLog.RepeatGap to the last one
        /// are one (a mod that posts its message every frame, the steps of one time warp).</summary>
        public int Count;
        /// <summary>The last post was hidden by the filter (not shown on the screen).</summary>
        public bool Suppressed;
    }

    /// <summary>
    /// The log of this game session (not saved; emptied when another game is loaded): newest first, at most
    /// <see cref="Capacity"/> rows. A message like one in the log (kind, vessel, and its words without numbers) moves that
    /// row up, counts again (if <see cref="RepeatGap"/> has passed) and shows the new text instead of making a new row:
    /// the game's «Time warp: 1x», «2x»... «100000x» of one warp are one row, not dozens pushing the other messages out
    /// (seen in the game).
    /// </summary>
    public sealed class MessageLog
    {
        public const int Capacity = 200;
        /// <summary>Seconds of real time: a post sooner than this after the last one of its row is the same appearance.</summary>
        public const double RepeatGap = 1.0;

        readonly List<LogRow> rows = new List<LogRow>();

        /// <summary>Grows on every change the window shows (a new row, a text, a count, an order, a hidden mark).</summary>
        public int Version { get; private set; }

        public IReadOnlyList<LogRow> Rows => rows;

        /// <summary>What makes messages of one kind and vessel one row: text and explanation without numbers.</summary>
        public static string ShapeOf(string text, string sub) => MessageText.Skeleton(text) + "|" + MessageText.Skeleton(sub);

        /// <param name="shape"><see cref="ShapeOf"/>(text, sub) if the caller has it already (a message posted every frame).</param>
        public LogRow Add(string kind, string loose, uint vessel, string vesselName, MessageSource source, MessageSeverity severity,
                          string text, string sub, double now, bool suppressed, string shape = null)
        {
            kind = kind ?? "";
            text = text ?? "";
            sub = sub ?? "";
            shape = shape ?? ShapeOf(text, sub);
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.Vessel != vessel || r.Kind != kind || r.Shape != shape) continue;
                bool changed = false;
                if (r.Text != text || r.Sub != sub)
                {
                    r.Text = text;
                    r.Sub = sub;
                    changed = true;
                }
                if (now - r.Last >= RepeatGap)
                {
                    r.Count++;
                    changed = true;
                }
                r.Last = now;
                if (r.Suppressed != suppressed)
                {
                    r.Suppressed = suppressed;
                    changed = true;
                }
                if (!string.IsNullOrEmpty(vesselName) && r.VesselName != vesselName)
                {
                    r.VesselName = vesselName;
                    changed = true;
                }
                if (loose != null) r.Loose = loose;
                if (i > 0 && changed)
                {
                    rows.RemoveAt(i);
                    rows.Insert(0, r);
                }
                if (changed) Version++;
                return r;
            }
            var row = new LogRow
            {
                Kind = kind, Loose = loose, Vessel = vessel, VesselName = vesselName ?? "", Source = source, Severity = severity,
                Text = text, Sub = sub, Shape = shape, First = now, Last = now, Count = 1, Suppressed = suppressed,
            };
            rows.Insert(0, row);
            if (rows.Count > Capacity) rows.RemoveRange(Capacity, rows.Count - Capacity);
            Version++;
            return row;
        }

        public void Clear()
        {
            if (rows.Count == 0) return;
            rows.Clear();
            Version++;
        }
    }

    /// <summary>A hidden kind of message: of one vessel, or (Vessel 0) of all.</summary>
    public sealed class HiddenKind
    {
        public string Kind;
        /// <summary>The kind without the offset of the call, or null (MessageKinds.KerbalismLoose).</summary>
        public string Loose;
        public uint Vessel;
        /// <summary>The vessel's name and a sample of the message, for the list of hidden ones (plain, one line).</summary>
        public string VesselName, Text;
        /// <summary>Messages it kept off the screen in this game session (not saved).</summary>
        public int Count;
    }

    /// <summary>
    /// The kinds of messages the player hid, of one saved game (MessageStore keeps them in a file). Hidden for one vessel —
    /// only that vessel's messages of the kind; hidden with vessel 0 (a message that came without a vessel) — the kind of
    /// every vessel and of none, as the button's tooltip promises.
    /// </summary>
    public sealed class MessageFilter
    {
        readonly List<HiddenKind> list = new List<HiddenKind>();
        readonly Dictionary<(string, uint), HiddenKind> byKey = new Dictionary<(string, uint), HiddenKind>();

        /// <summary>Grows on every change (the window follows it; MessageStore.Save writes the file at the click).</summary>
        public int Version { get; private set; }

        public IReadOnlyList<HiddenKind> All => list;

        /// <summary>The entry that hides this kind of this vessel: its own, else the one of all vessels.</summary>
        public HiddenKind Find(string kind, uint vessel)
        {
            if (kind == null) return null;
            if (byKey.TryGetValue((kind, vessel), out var h)) return h;
            return vessel != 0 && byKey.TryGetValue((kind, 0u), out h) ? h : null;
        }

        public bool IsHidden(string kind, uint vessel) => Find(kind, vessel) != null;

        /// <summary>The entry whose loose kind is this (its own vessel first, then all vessels); null if none.</summary>
        public HiddenKind FindLoose(string loose, uint vessel)
        {
            if (string.IsNullOrEmpty(loose)) return null;
            HiddenKind all = null;
            foreach (var h in list)
            {
                if (h.Loose != loose) continue;
                if (h.Vessel == vessel) return h;
                if (h.Vessel == 0) all = h;
            }
            return all;
        }

        /// <summary>Hide a kind (again: its names refreshed). Returns the entry.</summary>
        public HiddenKind Hide(string kind, string loose, uint vessel, string vesselName, string text)
        {
            if (string.IsNullOrEmpty(kind)) throw new ArgumentException("no kind of message", nameof(kind));
            if (!byKey.TryGetValue((kind, vessel), out var h))
            {
                h = new HiddenKind { Kind = kind, Vessel = vessel };
                list.Add(h);
                byKey[(kind, vessel)] = h;
            }
            if (!string.IsNullOrEmpty(loose)) h.Loose = loose;
            h.VesselName = MessageText.ConfigSafe(vesselName, MessageText.MaxSample);
            h.Text = MessageText.ConfigSafe(text, MessageText.MaxSample);
            Version++;
            return h;
        }

        /// <summary>The kind of an entry found by its loose kind becomes the kind of now (the same entry, no copy).</summary>
        public void Rekey(HiddenKind h, string kind)
        {
            if (h == null || string.IsNullOrEmpty(kind) || h.Kind == kind || !list.Contains(h)) return;
            byKey.Remove((h.Kind, h.Vessel));
            if (byKey.ContainsKey((kind, h.Vessel)))
                list.Remove(h);   // the new kind is hidden already: the old entry is left over
            else
            {
                h.Kind = kind;
                byKey[(kind, h.Vessel)] = h;
            }
            Version++;
        }

        /// <summary>Show again what hides this kind of this vessel (<see cref="Find"/>: of all vessels, if that is what
        /// hides it). False — nothing hid it.</summary>
        public bool Show(string kind, uint vessel)
        {
            var h = Find(kind, vessel);
            if (h == null) return false;
            list.Remove(h);
            byKey.Remove((h.Kind, h.Vessel));
            Version++;
            return true;
        }

        public void Clear()
        {
            list.Clear();
            byKey.Clear();
            Version++;
        }
    }
}
