using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Construction;
using Homestead.Radiation.Core;
using Homestead.Valve.Core;
using Homestead.Waste.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// The berms of the nodes' buildings with people in the game (этап 8.5, И4, И5; rules_radiation.txt РД3–РД7, РД14, РД28; logic —
    /// Core/BermRules, the works — Construction/JobsBerm). A module that joins a node at a place with something to shield from (its
    /// class open or belt, counted once at the founding) gets its berm's state in its record, once: set by a brigade — «ждёт защиты»,
    /// its outputs held back till the berm is done; a camp's or «Подключить»'s — «не засыпано»: it works at once, but no guest's dose is
    /// reset at the node, and its berm is queued by itself when a brigade is at the node. Only with the switches «Радиация на базах»,
    /// «Базы с координатами» and «Стройка базы» on and Kerbalism's radiation there (И, «Зависимости»); one of the switches turned off
    /// — every building that waits is let go, once (РД28: no back force either way).
    /// </summary>
    internal static class BermSites
    {
        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Berm_" + key, args);

        static bool IsOrbit(string biome) => biome != null && biome.StartsWith("Orbit", StringComparison.Ordinal);

        /// <summary>The player's switches the berms need (И, «Зависимости»); Kerbalism apart: it missing for a session lets nobody go.</summary>
        public static bool Switches => BasesOptions.RadiationOn && BasesOptions.IsOn && ConstructionParameters.On;

        /// <summary>Berms, the gate and the reactors' zones are in force now.</summary>
        public static bool On => Switches && KerbalismRadiation.Available(out _);

        /// <summary>The level of a node kept since its founding: its base's, an orbital node's own; null — none.</summary>
        public static SiteRadiation LevelOf(string body, string biome) =>
            IsOrbit(biome) ? Valve.DebtValve.DepotOf(body, biome)?.Radiation : BasePlan.SiteOf(body, biome)?.Radiation;

        /// <summary>A building with people set at this node now needs a berm.</summary>
        public static bool Applies(string body, string biome) => On && BermRules.PlaceNeeds(LevelOf(body, biome));

        /// <summary>The berm of one building at the node, t.</summary>
        public static double Tons(string body, string biome, BermMaterial m, out double thicknessM) =>
            BermRules.Tons(LevelOf(body, biome), m, IsOrbit(biome), out thicknessM);

        // ------------------------------------------------------------------ a batch joins

        /// <summary>
        /// The modules <paramref name="records"/> have just joined the depot (their records are in it, Valve.DebtValve.Record): the
        /// berm of each is decided, once (РД28); set by a brigade — their outputs held back (РД6), taken off the streams here.
        /// </summary>
        public static void Joined(Depot depot, IList<ModuleRecord> records, WastePlan waste, bool brigade)
        {
            if (depot == null || records == null || records.Count == 0 || !Switches) return;
            var people = records.Where(r => r.HasPeople).ToList();
            if (people.Count == 0) return;
            if (Colonies.Places.IsHomeSurfaceDepot(depot.Body, depot.Biome)) return;   // under Kerbin's air, no level kept
            var level = LevelOf(depot.Body, depot.Biome);
            if (!On || level == null || !level.Ok)
            {
                // РД28: a place with no level kept asks no berm, for good — not the same as a quiet one: said
                Debug.LogWarning($"[Homestead] berm: {depot.Body}:{depot.Biome}: no berm asked of {Names(people.Select(r => r.Title))} — " +
                                 (!On ? "Kerbalism's radiation is not there" : "the node has no radiation level"));
                return;
            }
            if (!BermRules.PlaceNeeds(level)) return;
            foreach (var r in people) r.Berm = brigade ? Berm.Waiting : Berm.Unshielded;
            if (brigade)
            {
                var ways = waste?.Origin().ToList();
                BermRules.Withhold(records, ways?.SelectMany(f => f.In), ways?.SelectMany(f => f.Out));
                var off = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var kv in people.SelectMany(r => r.Held))
                    off[kv.Key] = (off.TryGetValue(kv.Key, out int v) ? v : 0) - kv.Value;
                if (off.Count > 0 && depot.NegotiateProvider(off) is BrokenNegotiationResult)
                {
                    // the sums of Withhold leave every stream at zero or more: a bug — the buildings give all at once, their berms are asked
                    Debug.LogError($"[Homestead] berm: {depot.Body}:{depot.Biome}: what the waiting buildings hold back [{Brigades.BookedText(off)}] could " +
                                   "not be taken off the streams — they give it now");
                    foreach (var r in people) r.Held.Clear();
                }
            }
            Debug.Log($"[Homestead] berm: {depot.Body}:{depot.Biome}: {string.Join("; ", people.Select(Describe).ToArray())}");
        }

        internal static string Describe(ModuleRecord r) =>
            $"#{r.Id} {r.Key} berm={BermRules.Key(r.Berm)}" + (r.Held.Count > 0 ? $" held back [{Brigades.BookedText(r.Held)}]" : "");

        /// <summary>What the player should know of a camp's buildings that joined without a berm; null — nothing.</summary>
        public static string CampNote(Depot depot, IEnumerable<ModuleRecord> records)
        {
            var bare = (records ?? Enumerable.Empty<ModuleRecord>()).Where(r => r.Berm == Berm.Unshielded).ToList();
            if (bare.Count == 0) return null;
            var of = Jobs.BermChoice(depot.Biome);
            double t = Tons(depot.Body, depot.Biome, of, out _);
            return L("CampNote", Names(bare.Select(r => r.Title)), L(of == BermMaterial.Water ? "AmountWater" : "AmountRegolith", Jobs.Tonnes(t * bare.Count)));
        }

        /// <summary>«Жилой модуль ×2, Мастерская».</summary>
        internal static string Names(IEnumerable<string> titles) =>
            string.Join(", ", titles.GroupBy(t => t).Select(g => WarehouseActions.Named(g.Key, g.Count())).ToArray());

        // ------------------------------------------------------------------ a building is let go

        /// <summary>
        /// The building's berm is done, or no longer asked (<paramref name="to"/>): what it held back comes into the node's streams, a
        /// terminal that waited is registered. False — it waited for nothing.
        /// </summary>
        public static bool Release(Depot depot, ModuleRecord r, Berm to)
        {
            if (depot == null || r == null || r.Berm != Berm.Waiting && r.Berm != Berm.Unshielded) return false;
            bool waited = r.Berm == Berm.Waiting;
            var held = new Dictionary<string, int>(r.Held, StringComparer.Ordinal);
            // the state first: a failure after it must not give its outputs twice
            r.Berm = to;
            r.Held.Clear();
            if (held.Count > 0) depot.NegotiateProvider(held);
            if (waited && r.Terminal)
                Passengers.Terminals.Register(null, depot.Body, depot.Biome, new List<(string, int, int)> { (r.Key, r.Seats, r.InFlight) });
            Debug.Log($"[Homestead] berm: {depot.Body}:{depot.Biome}: #{r.Id} {r.Key} «{r.Title}» {BermRules.Key(to)}: gives now [{Brigades.BookedText(held)}]" +
                      (waited && r.Terminal ? ", its terminal registered" : ""));
            return true;
        }

        /// <summary>РД28: a switch was turned off — every building that waits (or stands without its berm) is let go, its work goes
        /// (the water poured is gone, as at a cancel).</summary>
        static void ReleaseAll()
        {
            int works = Jobs.DropBerms();
            int waited = 0, bare = 0;
            foreach (var depot in Depots())
                foreach (var r in depot.Modules.ToList())
                {
                    if (r.Berm == Berm.Waiting) waited++;
                    else if (r.Berm == Berm.Unshielded) bare++;
                    Release(depot, r, Berm.Released);
                }
            Debug.Log($"[Homestead] berm: the switch is off (radiation {BasesOptions.RadiationOn}, bases {BasesOptions.IsOn}, construction {ConstructionParameters.On}): " +
                      $"{waited} waiting and {bare} unshielded buildings let go, {works} works dropped");
            if (waited + bare > 0) Messenger.DisplayMessage(L("SwitchedOff", waited + bare));
        }

        static List<Depot> Depots() => Routes.Fleets.Registry?.GetDepots().OfType<Depot>().ToList() ?? new List<Depot>();

        // ------------------------------------------------------------------ once a second

        const float Every = 1f;
        static float _next;
        static string _failed;
        /// <summary>Said once a load: buildings wait while Kerbalism's radiation is not there.</summary>
        static bool _saidNoKerbalism;
        /// <summary>The camps' buildings whose berms would not queue (a level or the rules missing): not tried again till the next load
        /// («Засыпать» in the tab does it).</summary>
        static readonly HashSet<ModuleRecord> NotQueued = new HashSet<ModuleRecord>();

        /// <summary>The scenario has (re)loaded.</summary>
        public static void Loaded()
        {
            _next = 0;
            _saidNoKerbalism = false;
            NotQueued.Clear();
        }

        /// <summary>The game's window of the difficulty settings is open: it writes each toggle into the game's own parameters at once, and
        /// «Отмена» puts the old ones back — a switch is read only once it is closed (its input lock, DifficultyOptionsMenu.Start).</summary>
        internal static bool SettingsOpen => InputLockManager.GetControlLock("difficultyOptionsMenu") != ControlTypes.None;

        /// <summary>Once a second, in every scene of ConstructionScenario, before the queues: the switch turned off since the last look
        /// (<see cref="ConstructionScenario.BermsWereOn"/>, kept in the save), the camps' berms queued where a brigade is, the
        /// guests' rest held at nodes not bermed.</summary>
        public static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            if (Routes.Fleets.Registry == null || !ConstructionScenario.IsLoaded) return;
            try
            {
                if (!SettingsOpen)
                {
                    bool on = Switches;
                    if (ConstructionScenario.BermsWereOn && !on) ReleaseAll();
                    ConstructionScenario.BermsWereOn = on;
                    if (On) QueueCamps();
                    else if (on && !_saidNoKerbalism && Depots().Any(d => d.Modules.Any(Asks)))
                    {
                        _saidNoKerbalism = true;
                        KerbalismRadiation.Available(out string why);
                        Debug.LogWarning($"[Homestead] berm: buildings wait for their berms while Kerbalism's radiation is not there ({why}) — the berms go on; " +
                                         "turning «Радиация на базах» off lets them go");
                        Messenger.DisplayMessage(L("NoKerbalism"));
                    }
                }
                Passengers.Guests.HoldRest(HoldsRest);
            }
            catch (Exception e)
            {
                if (_failed != e.Message)
                {
                    _failed = e.Message;
                    Debug.LogError($"[Homestead] berm: the buildings were not looked at (logged once a message): {e}");
                }
            }
        }

        /// <summary>РД7: the first brigade at a camp — the berms of its buildings go first in the queue, each once (the player may cancel
        /// them: <see cref="ModuleRecord.BermAsked"/>).</summary>
        static void QueueCamps()
        {
            foreach (var depot in Depots())
            {
                var bare = depot.Modules.Where(m => m.Berm == Berm.Unshielded && !m.BermAsked && !NotQueued.Contains(m)).ToList();
                if (bare.Count == 0 || !Jobs.BrigadeAt(depot.Body, depot.Biome)) continue;
                var lines = Jobs.QueueBerms(depot, bare, ConstructionScenario.JobsOf(depot.Body, depot.Biome).FirstOrDefault());
                foreach (var m in bare.Where(m => !m.BermAsked)) NotQueued.Add(m);
                foreach (var line in lines) Messenger.DisplayMessage(line);
            }
        }

        /// <summary>The building still asks a berm.</summary>
        static bool Asks(ModuleRecord m) => m.Berm == Berm.Waiting || m.Berm == Berm.Unshielded;

        /// <summary>РД14: a guest's 30 days do not count at the node — a building there stands without its berm. Without Kerbalism's
        /// radiation there is nothing to shield from: they count (И11а, «Зависимости»).</summary>
        public static bool HoldsRest(string body, string biome) => On && Unshielded(body, biome);

        /// <summary>A building of the node stands without its berm (a camp's, «Подключить»'s).</summary>
        static bool Unshielded(string body, string biome) =>
            Valve.DebtValve.DepotOf(body, biome)?.Modules.Any(m => m.Berm == Berm.Unshielded) == true;

        // ------------------------------------------------------------------ the windows

        /// <summary>The buildings of the node that need a berm and have no work for it.</summary>
        internal static List<ModuleRecord> Bare(string body, string biome)
        {
            var works = new HashSet<int>(ConstructionScenario.JobsOf(body, biome).Where(j => j.IsBerm).Select(j => j.ModuleId));
            return Valve.DebtValve.DepotOf(body, biome)?.Modules
                .Where(m => Asks(m) && !works.Contains(m.Id)).ToList() ?? new List<ModuleRecord>();
        }

        /// <summary>The nodes («body:biome») with buildings that need a berm.</summary>
        internal static IEnumerable<string> BareNodes() => Depots().Where(d => d.Modules.Any(Asks)).Select(d => $"{d.Body}:{d.Biome}").ToList();

        /// <summary>The VAB planner's line for a ship with buildings with people at a depot that asks a berm of them; null — none.</summary>
        internal static string PlannerLine(IEnumerable<JoiningModule> modules, string body, string biome)
        {
            if (!Applies(body, biome)) return null;
            int n = modules.Count(m => m?.Recipe != null && BermRules.HasPeople(m.Recipe.InputIngredients, m.Recipe.OutputIngredients));
            if (n == 0) return null;
            return L("Planner", n, Jobs.Tonnes(Tons(body, biome, BermMaterial.Regolith, out _) * n), Jobs.Tonnes(Tons(body, biome, BermMaterial.Water, out _) * n));
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP; the bridge's «wolf_radiation»): the node's level, its berm, each building's state and what it holds back;
        /// "" — every node with buildings with people.</summary>
        public static string McpList(string node)
        {
            var lines = new List<string> { $"switches {Switches}, on {On}, last {ConstructionScenario.BermsWereOn}" };
            foreach (var d in Depots().Where(d => $"{d.Body}:{d.Biome}".IndexOf(node ?? "", StringComparison.OrdinalIgnoreCase) >= 0 && d.Modules.Count > 0))
            {
                var level = LevelOf(d.Body, d.Biome);
                double reg = Tons(d.Body, d.Biome, BermMaterial.Regolith, out double tr), w = Tons(d.Body, d.Biome, BermMaterial.Water, out double tw);
                lines.Add($"{d.Body}:{d.Biome}: {level?.ToString() ?? "no level"}; applies {Applies(d.Body, d.Biome)}; a building {reg:0.###} t regolith " +
                          $"({tr:0.###} m) or {w:0.###} t water ({tw:0.###} m); unshielded {Unshielded(d.Body, d.Biome)}");
                foreach (var m in d.Modules)
                    lines.Add($"  {Describe(m)} «{m.Title}» people={m.HasPeople} asked={m.BermAsked} cell={m.CellId}");
            }
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): the switch «Радиация на базах» on or off.</summary>
        public static string McpSwitch(bool on)
        {
            var p = HighLogic.CurrentGame?.Parameters?.CustomParams<BasesOptions>();
            if (p == null) return "no game";
            p.Radiation = on;
            _next = 0;
            Tick();
            return McpList("");
        }
    }
}
