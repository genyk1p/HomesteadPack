using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Discovery.Core;
using Homestead.UI.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// The telescope of the discovery (todo/discovery-tz.md ДС-4): «Наблюдение» on and off — for every telescope of the vessel at
    /// once, the strongest observes; the status and the data of the planet it writes. The observing itself — Discovery/ScopeWork,
    /// in Kerbalism's step of a loaded vessel and of an unloaded one. Patched onto the telescopes (Discovery/Parts.cfg).
    /// </summary>
    public class Homestead_DiscoveryTelescope : PartModule
    {
        [KSPField(isPersistant = true)] public bool observing;

        [KSPField(guiActive = true, guiName = "#LOC_Homestead_Discovery_Field")]
        public string status = "";
        [KSPField(guiActive = false, guiName = "#LOC_Homestead_Discovery_FieldData")]
        public string data = "";

        readonly BrigadeStep _step = new BrigadeStep();
        Discovery.ScopeHalt _halt = Discovery.ScopeHalt.Idle;
        float _nextUi;
        const float UiEvery = 0.5f;

        internal ScopeInstrument Instrument => Discovery.Discoveries.InstrumentOf(part?.partInfo?.name);

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Discovery_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static readonly HashSet<string> Said = new HashSet<string>();

        static void Once(string what, string vessel, Exception e)
        {
            if (Said.Count < 50 && Said.Add(what + vessel + e.GetType().Name + e.TargetSite))
                Debug.LogError(Discovery.Discoveries.Log + $"{what} of {vessel} failed (logged once a kind and vessel): {e}");
        }

        // ------------------------------------------------------------------ the button

        [KSPEvent(guiActive = true, guiName = "#LOC_Homestead_Discovery_Start")]
        public void Toggle()
        {
            bool on = !observing;
            foreach (var m in vessel.FindPartModulesImplementing<Homestead_DiscoveryTelescope>())
                m.observing = on;
            Debug.Log(Discovery.Discoveries.Log + $"«{vessel.vesselName}»: observing {(on ? "on" : "off")}");
            Refresh();
        }

        [KSPAction("#LOC_Homestead_Discovery_Start")]
        public void ToggleAction(KSPActionParam param) => Toggle();

        // ------------------------------------------------------------------ Kerbalism (as the biome survey: found by name; nothing may escape)

        static string Broker => L("Broker");

        public string ResourceUpdate(Dictionary<string, double> availableResources, List<KeyValuePair<string, double>> resourceChangeRequest)
        {
            try
            {
                if (part != null && vessel != null && HighLogic.LoadedSceneIsFlight && Instrument is ScopeInstrument i)
                    _halt = Discovery.ScopeWork.Step(vessel, part.flightID, i, observing, _step, availableResources, resourceChangeRequest, TimeWarp.fixedDeltaTime);
            }
            catch (Exception e)
            {
                Once("the loaded step", vessel?.vesselName, e);
            }
            return Broker;
        }

        // ReSharper disable once UnusedMember.Global - called by Kerbalism through reflection
        public static string BackgroundUpdate(Vessel v, ProtoPartSnapshot part_snapshot, ProtoPartModuleSnapshot module_snapshot,
            PartModule proto_part_module, Part proto_part, Dictionary<string, double> availableResources,
            List<KeyValuePair<string, double>> resourceChangeRequest, double elapsed_s)
        {
            try
            {
                if (v != null && part_snapshot != null && module_snapshot != null && Discovery.Discoveries.InstrumentOf(part_snapshot.partName) is ScopeInstrument i
                    && bool.TryParse(module_snapshot.moduleValues?.GetValue(nameof(observing)), out bool on) && on)
                    Discovery.ScopeWork.Step(v, part_snapshot.flightID, i, true, Discovery.ScopeWork.Background(part_snapshot.flightID),
                        availableResources, resourceChangeRequest, elapsed_s);
            }
            catch (Exception e)
            {
                Once("the background step", v?.vesselName, e);
            }
            return Broker;
        }

        public string PlannerUpdate(List<KeyValuePair<string, double>> resourceChangeRequest, CelestialBody body, Dictionary<string, double> environment)
        {
            try
            {
                if (Instrument is ScopeInstrument i) resourceChangeRequest.Add(new KeyValuePair<string, double>("ElectricCharge", -i.EcPerS));
            }
            catch (Exception e)
            {
                Once("the planner", "the editor's vessel", e);
            }
            return Broker;
        }

        /// <summary>Without Kerbalism (ДС-12): a loaded vessel's telescope takes its power the stock way each physics frame.</summary>
        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || part == null || vessel == null || Homestead.Construction.Brigades.KerbalismHere) return;
            try
            {
                if (!(Instrument is ScopeInstrument i)) return;
                double dt = TimeWarp.fixedDeltaTime, need = i.EcPerS * dt;
                double got = observing && need > 0 ? part.RequestResource("ElectricCharge", need) : 0;
                var none = new List<KeyValuePair<string, double>>();
                _halt = Discovery.ScopeWork.Step(vessel, part.flightID, i, observing, _step,
                    new Dictionary<string, double> { { "ElectricCharge", got >= need * 0.99 ? 1 : 0 } }, none, dt);
            }
            catch (Exception e)
            {
                Once("the stock step", vessel?.vesselName, e);
            }
        }

        // ------------------------------------------------------------------ the part's window

        public override string GetInfo()
        {
            var i = Instrument ?? Discovery.Discoveries.InstrumentOf(part?.name);
            return i == null ? "" : UI.HsText.Format("#LOC_Homestead_Discovery_PartInfo", NumberFormat.Number(i.EcPerS, 1, Ru), NumberFormat.Number(i.SciencePerMonth, 0, Ru));
        }

        public override string GetModuleDisplayName() => L("ModuleName");

        void Update()
        {
            if (!HighLogic.LoadedSceneIsFlight || Time.unscaledTime < _nextUi) return;
            _nextUi = Time.unscaledTime + UiEvery;
            Refresh();
        }

        void Refresh()
        {
            try
            {
                bool here = Discovery.Discoveries.Active && Instrument != null;
                Events[nameof(Toggle)].active = here;
                Events[nameof(Toggle)].guiName = L(observing ? "Stop" : "Start");
                Fields[nameof(status)].guiActive = here;
                Fields[nameof(data)].guiActive = false;
                if (!here) return;
                status = StatusText(out string written);
                data = written ?? "";
                Fields[nameof(data)].guiActive = written != null;
            }
            catch (Exception e)
            {
                status = "?";
                Once("the part's window", vessel?.vesselName, e);
            }
        }

        string StatusText(out string written)
        {
            written = null;
            var star = Discovery.Discoveries.TargetStar();
            if (star == null) return L("StNothingLeft");
            if (!observing) return L("StIdle");
            switch (_halt)
            {
                case Discovery.ScopeHalt.Orbit: return L("StOrbit");
                case Discovery.ScopeHalt.Optics: return L("StOptics");
                case Discovery.ScopeHalt.Attitude: return L("StAttitude");
                case Discovery.ScopeHalt.Other: return L("StOther");
                case Discovery.ScopeHalt.Beyond: return L("StBeyond");
            }
            var store = Discovery.DiscoveryScenario.Instance.Store;
            store.Scopes.TryGetValue(part.flightID, out var r);
            double days = (r?.WatchedS ?? 0) / Discovery.Discoveries.DaySeconds;
            var found = Discovery.Discoveries.FindDays(star, Instrument).Where(f => days >= f.Value).Select(f => f.Key).ToList();
            // all of it written — its data are shown till they come home
            string body = !string.IsNullOrEmpty(r?.Target) ? r.Target
                : found.FirstOrDefault(b => Discovery.DiscoveryScience.Ready && Discovery.DiscoveryScience.Read(b).WrittenShare > 0.001);
            if (body != null) written = DataText(body);
            string text = L("StWatching", Discovery.Discoveries.Title(star.Name), NumberFormat.Number(days, 0, Ru), found.Count);
            if (_step.Starved && _step.LackEc) return L("StNoPower", text);
            return !string.IsNullOrEmpty(r?.Target) && Discovery.DiscoveryScience.Ready && !Discovery.DiscoveryScience.Room(vessel) ? L("StFull", text) : text;
        }

        /// <summary>The planet written of now — unknown, so without its name —: written of it, come home.</summary>
        static string DataText(string body)
        {
            if (!Discovery.DiscoveryScience.Ready)
            {
                Discovery.DiscoveryScenario.Instance.Store.Progress.TryGetValue(body, out double p);
                return L("DataPlain", NumberFormat.Number(p * 100, 1, Ru));
            }
            var d = Discovery.DiscoveryScience.Read(body);
            return L("Data", NumberFormat.Number(d.WrittenShare * 100, 1, Ru), NumberFormat.Number(d.HomeShare * 100, 1, Ru));
        }
    }
}
