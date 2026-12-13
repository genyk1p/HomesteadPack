using System.Collections.Generic;

namespace KerbinNuclearBan
{
    /// <summary>
    /// For other mods, called by name through reflection (no reference to this mod needed): what keeps a craft from launching
    /// off Kerbin, by the same rule as the lock on the pad (Settings.cfg: the kinds that block, minAmount, sealed fuel, items at
    /// any depth, the crew's personal inventories). A ship list that takes money before a launch (Homestead's ship department)
    /// asks it, so no money is taken for a ship that will stay on the pad. A virtual flight of kerbals (Homestead's passenger
    /// routes) asks about their personal inventories: nothing that blocks may leave Kerbin, nothing punished on landing may come down.
    /// </summary>
    public static class LaunchCheck
    {
        /// <summary>Parts as they are (the editor's ship) and the personal inventories of a crew going with them (may be null):
        /// the blocking cargo as lines for a window («Resource 12.5 (Part)», at most <paramref name="maxLines"/>), or null
        /// when nothing blocks the launch.</summary>
        public static string BlockingParts(IEnumerable<Part> parts, IEnumerable<ProtoCrewMember> crew, int maxLines)
        {
            Settings.Load();
            return Text(Cargo.Of(parts ?? new Part[0], crew).Blocking(), maxLines);
        }

        /// <summary>A saved craft (the root node of a .craft file: PART nodes with their RESOURCE and MODULE nodes) and the
        /// personal inventories of a crew going with it (may be null): as <see cref="BlockingParts"/>.</summary>
        public static string BlockingCraft(ConfigNode craft, IEnumerable<ProtoCrewMember> crew, int maxLines)
        {
            Settings.Load();
            return Text(Cargo.OfCraft(craft, crew).Blocking(), maxLines);
        }

        /// <summary>A kerbal's personal inventory alone (a passenger of a virtual flight — Homestead's passenger routes, П37): what
        /// keeps it from leaving Kerbin, as <see cref="BlockingParts"/>, or null.</summary>
        public static string BlockingKerbal(ProtoCrewMember kerbal, int maxLines)
        {
            Settings.Load();
            return Text(Cargo.Of(new Part[0], new[] { kerbal }).Blocking(), maxLines);
        }

        /// <summary>A kerbal's personal inventory alone: what a landing on Kerbin is punished for (Settings.cfg landing penalties
        /// above 0) — what a virtual flight must not bring down — as lines, or null.</summary>
        public static string LandingKerbal(ProtoCrewMember kerbal, int maxLines)
        {
            Settings.Load();
            return Text(Cargo.Of(new Part[0], new[] { kerbal }).Landing(), maxLines);
        }

        /// <summary>A part's snapshot alone (a PART node as an inventory slot keeps it: a place of Homestead's warehouse leaving
        /// Kerbin as a parcel by a route, 7.4) and the stack it stands for (<paramref name="quantity"/> copies): what keeps it on
        /// Kerbin — its resources, sealed fuel, items at any depth — as <see cref="BlockingParts"/>, or null.</summary>
        public static string BlockingSnapshot(ConfigNode part, int quantity, int maxLines)
        {
            Settings.Load();
            return Text(Cargo.Of(part, quantity).Blocking(), maxLines);
        }

        private static string Text(Cargo blocking, int maxLines) => blocking.Any ? blocking.Describe(System.Math.Max(1, maxLines)) : null;
    }
}
