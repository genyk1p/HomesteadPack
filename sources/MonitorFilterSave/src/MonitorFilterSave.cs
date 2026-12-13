using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using KERBALISM;
using UnityEngine;

namespace MonitorFilterSave
{
    /// <summary>
    /// Kerbalism's vessel list (Monitor) keeps the vessel type filters at the bottom (probes, rovers, debris...) only in
    /// memory and starts every game session with "debris hidden". This addon lives for the whole session: once a second
    /// it reads the filter list (KERBALISM.UI.launcher.monitor.filter_types, private), writes it to
    /// PluginData/filters.cfg when it changes, and puts the saved list back once the monitor exists after a start.
    /// Kerbalism itself is not patched; if its fields are renamed, the addon logs a warning and does nothing.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class MonitorFilterSave : MonoBehaviour
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        private static string FilePath => Path.Combine(
            Path.GetDirectoryName(typeof(MonitorFilterSave).Assembly.Location) ?? ".", "..", "PluginData", "filters.cfg");

        private FieldInfo _launcherField, _monitorField, _typesField;
        /// <summary>The monitor the saved filters were put into (a new one would start from the default again).</summary>
        private object _restoredInto;
        private string _lastSaved;
        private float _nextCheck;

        public void Awake()
        {
            DontDestroyOnLoad(this);
            _launcherField = typeof(UI).GetField("launcher", BindingFlags.NonPublic | BindingFlags.Static);
            _monitorField = typeof(Launcher).GetField("monitor", Private);
            _typesField = typeof(Monitor).GetField("filter_types", Private);
            if (_launcherField == null || _monitorField == null || _typesField == null)
            {
                Log.Warning("Kerbalism fields not found (UI.launcher / Launcher.monitor / Monitor.filter_types), filters will not be saved");
                enabled = false;
            }
        }

        public void Update()
        {
            if (Time.realtimeSinceStartup < _nextCheck)
                return;
            _nextCheck = Time.realtimeSinceStartup + 1f;
            try
            {
                object monitor = Monitor();
                List<VesselType> types = monitor != null ? _typesField.GetValue(monitor) as List<VesselType> : null;
                if (types == null)
                    return;   // Kerbalism's UI not created yet
                if (monitor != _restoredInto)
                {
                    _restoredInto = monitor;
                    Restore(types);
                    _lastSaved = Serialize(types);
                    return;
                }
                string now = Serialize(types);
                if (now != _lastSaved)
                {
                    Save(now);
                    _lastSaved = now;
                }
            }
            catch (Exception e)
            {
                Log.Error($"failed, filters will not be saved: {e}");
                enabled = false;
            }
        }

        private object Monitor()
        {
            object launcher = _launcherField.GetValue(null);
            return launcher != null ? _monitorField.GetValue(launcher) : null;
        }

        private static string Serialize(List<VesselType> types)
        {
            var names = new List<string>();
            foreach (VesselType t in types)
                names.Add(t.ToString());
            names.Sort(StringComparer.Ordinal);
            return string.Join(",", names.ToArray());
        }

        private static void Restore(List<VesselType> types)
        {
            string path = FilePath;
            if (!System.IO.File.Exists(path))
            {
                Log.Info($"no saved filters yet, keeping Kerbalism's default: {Serialize(types)}");
                return;
            }
            ConfigNode root = ConfigNode.Load(path);
            ConfigNode node = root?.GetNode("MONITOR_FILTERS");
            if (node == null)
                return;
            string value = node.GetValue("hidden") ?? string.Empty;
            types.Clear();
            foreach (string name in value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try { types.Add((VesselType)Enum.Parse(typeof(VesselType), name.Trim())); }
                catch (ArgumentException) { Log.Warning($"unknown vessel type '{name}' in {path}, skipped"); }
            }
            Log.Info($"filters restored: hidden = {Serialize(types)}");
        }

        private static void Save(string hidden)
        {
            string path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var root = new ConfigNode();
            ConfigNode node = root.AddNode("MONITOR_FILTERS");
            node.AddValue("hidden", hidden);
            root.Save(path);
            Log.Info($"filters saved: hidden = {hidden}");
        }
    }
}
