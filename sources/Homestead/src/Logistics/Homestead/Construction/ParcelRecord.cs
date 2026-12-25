using System.Collections.Generic;
using System.Globalization;
using Homestead.Roads.Core;

namespace Homestead.Construction
{
    /// <summary>
    /// A parcel on its way (todo/pieces-tz.md П6; rules_pieces.txt ПК8, ПК11–ПК13): a place of a warehouse that left by a cargo
    /// route — the whole place, its K taken when it left, its rate f and its arrival fixed then (an arrival or a recall of another
    /// parcel does not hasten it). In the save, a node of ConstructionScenario:
    ///   PARCEL { id; from_body; from_biome; to_body; to_biome; k; piece_of; m; f; depart; arrive; [road; pieces; km;] PLACE { the place as it was } }
    /// The place keeps its id (the warehouse's ids stay taken while it travels). A PARCEL that does not read is kept as it is.
    /// </summary>
    internal sealed class ParcelRecord
    {
        public const string NodeName = "PARCEL";

        public int Id;
        public string FromBody, FromBiome, ToBody, ToBiome;
        /// <summary>K, t, and whose it is (the part's name, dots) — as counted when it left (ПК11).</summary>
        public double K;
        public string PieceOf;
        /// <summary>The whole place's mass, t; its rate, t a day (of the home world).</summary>
        public double M, F;
        public double DepartUT, ArriveUT;
        /// <summary>It goes over the roads (todo/roads-tz.md, ДО-5), by these pieces: no ship's capacity is taken, a route closed does not send it back. Not in the save — by ship.</summary>
        public bool Road;
        public List<NetStep> Way = new List<NetStep>();
        public double Km;
        /// <summary>The place itself (its Body and Biome — the warehouse it left).</summary>
        public Place Place;

        public string From => $"{FromBody}:{FromBiome}";
        public string To => $"{ToBody}:{ToBiome}";

        static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("id", Id);
            n.AddValue("from_body", FromBody ?? "");
            n.AddValue("from_biome", FromBiome ?? "");
            n.AddValue("to_body", ToBody ?? "");
            n.AddValue("to_biome", ToBiome ?? "");
            n.AddValue("k", R(K));
            n.AddValue("piece_of", PieceOf ?? "");
            n.AddValue("m", R(M));
            n.AddValue("f", R(F));
            n.AddValue("depart", R(DepartUT));
            n.AddValue("arrive", R(ArriveUT));
            if (Road)
            {
                n.AddValue("road", true);
                n.AddValue("pieces", NetStep.Write(Way));
                n.AddValue("km", R(Km));
            }
            ConstructionScenario.WritePlace(n, Place);
        }

        static bool Number(ConfigNode n, string key, out double v) =>
            double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>A PARCEL node; null with <paramref name="error"/>.</summary>
        public static ParcelRecord Load(ConfigNode n, out string error)
        {
            error = null;
            var r = new ParcelRecord
            {
                FromBody = n.GetValue("from_body"), FromBiome = n.GetValue("from_biome"),
                ToBody = n.GetValue("to_body"), ToBiome = n.GetValue("to_biome"), PieceOf = n.GetValue("piece_of") ?? "",
            };
            n.TryGetValue("road", ref r.Road);
            if (r.Road) r.Way = NetStep.Read(n.GetValue("pieces"));
            var pn = n.GetNode("PLACE");
            if (!n.TryGetValue("id", ref r.Id) || r.Id <= 0) error = "no id";
            else if (string.IsNullOrEmpty(r.FromBody) || string.IsNullOrEmpty(r.FromBiome) || string.IsNullOrEmpty(r.ToBody) || string.IsNullOrEmpty(r.ToBiome))
                error = "no route";
            else if (!Number(n, "k", out r.K) || r.K < 0) error = $"k «{n.GetValue("k")}»";
            else if (!Number(n, "m", out r.M) || r.M < 0) error = $"m «{n.GetValue("m")}»";
            else if (!Number(n, "f", out r.F) || !(r.F > 0)) error = $"f «{n.GetValue("f")}»";
            else if (!Number(n, "depart", out r.DepartUT)) error = $"depart «{n.GetValue("depart")}»";
            else if (!Number(n, "arrive", out r.ArriveUT) || r.ArriveUT < r.DepartUT) error = $"arrive «{n.GetValue("arrive")}»";
            else if (r.Road && (r.Way == null || r.FromBody != r.ToBody)) error = $"pieces «{n.GetValue("pieces")}»";
            else if (r.Road && (!Number(n, "km", out r.Km) || !(r.Km > 0))) error = $"km «{n.GetValue("km")}»";
            else if (pn == null) error = "no PLACE";
            else
            {
                r.Place = ConstructionScenario.ReadPlace(pn, r.FromBody, r.FromBiome, out string placeError);
                if (r.Place == null) error = "its place: " + placeError;
            }
            return error == null ? r : null;
        }
    }
}
