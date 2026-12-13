using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using KSP.Localization;

namespace PortWeld
{
    /// <summary>The text of the confirmation: what goes with the two ports (resources, science data, equipment, cargo).</summary>
    internal static class Losses
    {
        private const string Indent = "  ";

        public static string Text(WeldPlan w)
        {
            // Groups as in the other windows of the build: a bold header on its line, the items under it indented, a blank line
            // between groups. Built here, not in one localized string: Localizer.Format with arguments collapses double spaces.
            var sb = new StringBuilder();
            sb.Append(Localizer.Format("#LOC_PortWeld_ConfirmIntro"));
            Group(sb, "#LOC_PortWeld_GroupPorts", WeldPlan.Title(w.PortA), WeldPlan.Title(w.PortB));
            Group(sb, "#LOC_PortWeld_GroupJoined", WeldPlan.Title(w.LinkA), WeldPlan.Title(w.LinkB));
            sb.Append("\n\n<b>").Append(Localizer.Format("#LOC_PortWeld_LostHeader")).Append("</b>");

            var lines = new List<string>();
            Resources(w, lines);
            string data = Data(w, out bool unread);
            if (data.Length > 0)
                lines.Add(Localizer.Format("#LOC_PortWeld_LostData", data));
            if (unread)
                lines.Add(Localizer.Format("#LOC_PortWeld_LostDataUnread"));
            string equipment = Equipment(w);
            if (equipment.Length > 0)
                lines.Add(Localizer.Format("#LOC_PortWeld_LostEquipment", equipment));
            int cargo = Cargo(w.PortA) + Cargo(w.PortB);
            if (cargo > 0)
                lines.Add(Localizer.Format("#LOC_PortWeld_LostCargo", cargo.ToString(CultureInfo.InvariantCulture)));
            if (lines.Count == 0)
                lines.Add(Localizer.Format("#LOC_PortWeld_LostNothing"));
            for (int i = 0; i < lines.Count; i++)
                sb.Append('\n').Append(Indent).Append(lines[i]);
            return sb.ToString();
        }

        private static void Group(StringBuilder sb, string header, params string[] items)
        {
            sb.Append("\n\n<b>").Append(Localizer.Format(header)).Append("</b>");
            for (int i = 0; i < items.Length; i++)
                sb.Append('\n').Append(Indent).Append(items[i]);
        }

        /// <summary>Resources of both ports, summed by name, in the order they are found; hidden ones are left out.</summary>
        private static void Resources(WeldPlan w, List<string> lines)
        {
            var order = new List<string>();
            var amounts = new Dictionary<string, double>();
            foreach (Part p in new[] { w.PortA, w.PortB })
                for (int i = 0; i < p.Resources.Count; i++)
                {
                    PartResource r = p.Resources[i];
                    if (r.amount <= 1e-9 || !r.info.isVisible || r.resourceName.StartsWith("_", StringComparison.Ordinal))
                        continue;
                    if (!amounts.ContainsKey(r.resourceName))
                    {
                        order.Add(r.resourceName);
                        amounts[r.resourceName] = 0;
                    }
                    amounts[r.resourceName] += r.amount;
                }
            for (int i = 0; i < order.Count; i++)
            {
                PartResourceDefinition def = PartResourceLibrary.Instance.GetDefinition(order[i]);
                // displayName is a #LOC key or a text with the grammar tag of the Russian translation («Электроэнергия^N»)
                string name = def != null && !string.IsNullOrEmpty(def.displayName)
                    ? Localizer.Format(def.displayName).LocalizeRemoveGender() : order[i];
                lines.Add(name + ": " + Number(amounts[order[i]]));
            }
        }

        /// <summary>
        /// Titles of the science data kept in the ports (stock containers and Kerbalism drives both answer GetData);
        /// <paramref name="unread"/> — a container did not answer: the window says data may be lost rather than nothing.
        /// </summary>
        private static string Data(WeldPlan w, out bool unread)
        {
            unread = false;
            var titles = new List<string>();
            foreach (Part p in new[] { w.PortA, w.PortB })
            {
                List<IScienceDataContainer> boxes = p.FindModulesImplementing<IScienceDataContainer>();
                for (int i = 0; i < boxes.Count; i++)
                {
                    ScienceData[] data;
                    try
                    {
                        data = boxes[i].GetData();
                    }
                    catch (Exception e)
                    {
                        unread = true;
                        Log.Warning($"science data of \"{p.name}\" not read, the confirmation says it may be lost: {e}");
                        continue;
                    }
                    if (data == null)
                        continue;
                    for (int j = 0; j < data.Length; j++)
                        if (data[j] != null)
                            titles.Add(data[j].title);
                }
            }
            return string.Join(", ", titles);
        }

        /// <summary>The kinds of equipment in the ports, each once: control, reaction wheel, antenna, light, instrument...</summary>
        private static string Equipment(WeldPlan w)
        {
            var kinds = new List<string>();
            foreach (Part p in new[] { w.PortA, w.PortB })
                for (int i = 0; i < p.Modules.Count; i++)
                {
                    string key = Kind(p.Modules[i]);
                    if (key == null)
                        continue;
                    string word = Localizer.Format(key);
                    if (!kinds.Contains(word))
                        kinds.Add(word);
                }
            return string.Join(", ", kinds);
        }

        private static string Kind(PartModule m)
        {
            if (m is ModuleCommand)
                return "#LOC_PortWeld_KindCommand";
            if (m is ModuleReactionWheel)
                return "#LOC_PortWeld_KindWheel";
            if (m is ModuleDataTransmitter)
                return "#LOC_PortWeld_KindAntenna";
            if (m is ModuleLight)
                return "#LOC_PortWeld_KindLight";
            if (m is ModuleScienceExperiment || m.GetType().Name == "Experiment")
                return "#LOC_PortWeld_KindInstrument";
            if (m is ModuleRCS)
                return "#LOC_PortWeld_KindRcs";
            if (m is ModuleEngines)
                return "#LOC_PortWeld_KindEngine";
            if (m is ModuleDeployableSolarPanel)
                return "#LOC_PortWeld_KindSolar";
            if (m is ModuleGenerator)
                return "#LOC_PortWeld_KindGenerator";
            if (m is ModuleDecouple || m is ModuleAnchoredDecoupler)
                return "#LOC_PortWeld_KindDecoupler";
            return null;
        }

        /// <summary>Stored parts in the ports' inventories.</summary>
        private static int Cargo(Part p)
        {
            int n = 0;
            List<ModuleInventoryPart> inventories = p.FindModulesImplementing<ModuleInventoryPart>();
            for (int i = 0; i < inventories.Count; i++)
                if (inventories[i].storedParts != null)
                    n += inventories[i].storedParts.Count;
            return n;
        }

        /// <summary>An amount as the game shows it: digits grouped by a no-break space, a decimal comma in Russian.</summary>
        internal static string Number(double x)
        {
            string format = x >= 100 ? "#,0" : x >= 1 ? "#,0.#" : "0.##";
            var nfi = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
            nfi.NumberGroupSeparator = " ";
            bool ru = (Localizer.CurrentLanguage ?? "").StartsWith("ru", StringComparison.OrdinalIgnoreCase);
            nfi.NumberDecimalSeparator = ru ? "," : ".";
            string s = x.ToString(format, nfi);
            return s == "0" ? x.ToString("0.###", nfi) : s;
        }
    }
}
