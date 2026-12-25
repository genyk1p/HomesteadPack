using System;

// The warehouse of a node (ECONOMY_draft.txt 24.4, Р28–Р32, Р37; 24.10 Н6; stage 7, portion 7-1б): no KSP or Unity types,
// compiled into Homestead.Tests too. The game's side — Construction/ConstructionScenario.cs (the places of the save), PlaceReader.cs (a
// slot's snapshot read into PlaceFacts), Unloading.cs (the inventory goes to the warehouse before a vessel vanishes into a node).
namespace Homestead.Construction.Core
{
    /// <summary>
    /// A place as the warehouse checks it (Р28): what a slot of an inventory holds — a part's snapshot with its resources and
    /// its own items — or a part taken whole.
    /// </summary>
    public sealed class PlaceFacts
    {
        /// <summary>What the player sees: the part's title.</summary>
        public string Title;
        /// <summary>One piece's full mass, t (Р32: by the snapshot, not the prefab — TweakScale and B9 change it): the snapshot's
        /// dry mass with its modules' and stored items', and its resources; a module of a colony — its recipe's mass (А2); a
        /// frame — its tare and load (FrameRules.WeightT).</summary>
        public double PieceT;
        /// <summary>Pieces of a stack in one slot (StoredPart.quantity): each is lifted on its own.</summary>
        public int Quantity = 1;
        /// <summary>Science data inside, at any depth (Р30).</summary>
        public bool Science;
        /// <summary>Kerbals aboard: a crewed part taken whole (Р31 а).</summary>
        public int Crew;
        /// <summary>A resource with an amount that boils off, decays or needs power to be kept (Р31 б); null — none.</summary>
        public string Decaying;
        /// <summary>A module of a colony inside (itself or among its items) of no camp type — an «advanced» one, which comes from
        /// orbit only with a landing pad at the base (Р37); null — none.</summary>
        public string Advanced;
        /// <summary>The advanced module is the place itself, not an item inside it (the refusal says «it is», not «it holds»).</summary>
        public bool AdvancedIsPlace;
        /// <summary>A module of a colony inside (itself or among its items), any type: refused by its weight, the place hears that a
        /// module attached to a vessel is packed by its piece (П8, ПК15).</summary>
        public bool HasModule;

        public double TotalT => PieceT * Math.Max(1, Quantity);
    }

    /// <summary>The warehouse a place goes to, as the check needs it.</summary>
    public sealed class WarehouseSite
    {
        /// <summary>A place's weight does not matter: an orbit (weight 0, Р32) or Kerbin's ground (the space center's staff and
        /// cranes, Р38 — as Р9 for the camp: every depot on Kerbin's ground).</summary>
        public bool NoWeightLimit;
        /// <summary>The body's surface gravity, m/s².</summary>
        public double G;
        /// <summary>The heaviest weight a piece may have to be lifted, kN (Р32): the largest of the vessel's kerbals × a kerbal's,
        /// a brigade connected to the node and a crane with its effect.</summary>
        public double LiftKN;
        /// <summary>The lift of a brigade connected to the node (Р26), kN, and its vessel's name (the refusals say who lifts);
        /// 0 and null — none there.</summary>
        public double BrigadeKN;
        public string Brigade;
        /// <summary>The lift of the strongest crane with its effect at the node (Р49, Р52 а: its vessel there, an operator aboard), kN,
        /// and its vessel's name; 0 and null — none lifting there now. Cranes do not add up (Р52): one lifts a place.</summary>
        public double CraneKN;
        public string Crane;
        /// <summary>«Advanced» modules need a landing pad at the base (Р37): a surface warehouse off Kerbin.</summary>
        public bool PadLock;
        public bool HasPad;
        /// <summary>Why it has none ready, for the player.</summary>
        public string NoPad;
    }

    public enum PlaceVerdict
    {
        Ok,
        /// <summary>Kerbals aboard the part (Р31 а).</summary>
        Crew,
        /// <summary>Science inside (Р30): «сначала выгрузите науку».</summary>
        Science,
        /// <summary>A resource that would not boil off, decay or need power in a snapshot (Р31 б): «слейте бак».</summary>
        Decaying,
        /// <summary>An advanced module and no landing pad at the base (Р37).</summary>
        PadLock,
        /// <summary>A piece heavier than what lifts it here (Р32).</summary>
        Weight,
    }

    public static class WarehouseRules
    {
        /// <summary>kN a weight may exceed the lift by: masses come as floats.</summary>
        public const double Tolerance = 1e-6;

        /// <summary>What lifts a piece, kN (Р32): the largest of the kerbals aboard × a kerbal's limit (the stock constructionWeightLimit,
        /// 0,588 kN), a connected brigade's 25 kN (Р26) and a crane with its effect (Р52 а).</summary>
        public static double LiftKN(int kerbals, double kerbalKN, double brigadeKN, double craneKN) =>
            Math.Max(Math.Max(Math.Max(0, kerbals) * Math.Max(0, kerbalKN), brigadeKN), craneKN);

        /// <summary>A piece's weight on the ground, kN: t × m/s².</summary>
        public static double WeightKN(double pieceT, double g) => Math.Max(0, pieceT) * Math.Max(0, g);

        /// <summary>
        /// Whether the warehouse takes the place. The reasons a crane or a brigade cannot help come first (crew, science, a
        /// decaying resource, the pad), the weight last — its refusal says «a crane or a brigade».
        /// </summary>
        public static PlaceVerdict Check(PlaceFacts place, WarehouseSite site)
        {
            if (place == null || site == null) return PlaceVerdict.Ok;
            if (place.Crew > 0) return PlaceVerdict.Crew;
            if (place.Science) return PlaceVerdict.Science;
            if (!string.IsNullOrEmpty(place.Decaying)) return PlaceVerdict.Decaying;
            if (site.PadLock && !site.HasPad && !string.IsNullOrEmpty(place.Advanced)) return PlaceVerdict.PadLock;
            if (!site.NoWeightLimit && WeightKN(place.PieceT, site.G) > site.LiftKN + Tolerance) return PlaceVerdict.Weight;
            return PlaceVerdict.Ok;
        }
    }
}
