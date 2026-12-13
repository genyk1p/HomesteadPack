using Homestead.UI;
using KSP.Localization;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Homestead
{
    public class Homestead_GuiFilters
    {
        private static string HEADER_LABEL = "#LOC_Homestead_GUI_FILTERS_HEADER_LABEL";
        private static string ORIGIN_LABEL = "#LOC_Homestead_GUI_FILTERS_ORIGIN_LABEL";
        private static string DESTINATION_LABEL = "#LOC_Homestead_GUI_FILTERS_DESTINATION_LABEL";
        private static string RESOURCES_LABEL = "#LOC_Homestead_GUI_FILTERS_RESOURCES_LABEL";
        private static string RAW_LABEL = "#LOC_Homestead_GUI_FILTERS_RAW_LABEL";
        private static string REFINED_LABEL = "#LOC_Homestead_GUI_FILTERS_REFINED_LABEL";
        private static string ASSEMBLED_LABEL = "#LOC_Homestead_GUI_FILTERS_ASSEMBLED_LABEL";
        private static string LIFE_SUPPORT_LABEL = "#LOC_Homestead_GUI_FILTERS_LIFE_SUPPORT_LABEL";
        private static string CREW_LABEL = "#LOC_Homestead_GUI_FILTERS_CREW_LABEL";
        private static string RESET_BUTTON_LABEL = "#LOC_Homestead_GUI_FILTERS_RESET_BUTTON_LABEL";

        private readonly HsImguiDropdown _originBodyDropdown, _originBiomeDropdown, _destinationBodyDropdown, _destinationBiomeDropdown;
        private int _selectedOriginBodyIndex;
        private int _selectedOriginBiomeIndex;
        private int _selectedDestinationBodyIndex;
        private int _selectedDestinationBiomeIndex;
        private readonly IDepotRegistry _depotRegistry;
        private List<IDepot> _depots;
        private List<string> _depotBodies;
        private GUIContent[] _depotBodyNames;
        private List<string> _originDepotBiomes;
        private GUIContent[] _originBiomeNames;
        private List<string> _destinationDepotBiomes;
        private GUIContent[] _destinationBiomeNames;
        private GUIStyle _labelStyle;

        public string SelectedOriginDepotBody
        {
            get
            {
                if (_selectedOriginBodyIndex == 0)
                {
                    return null;
                }
                else
                {
                    return _depotBodies[_selectedOriginBodyIndex];
                }
            }
        }

        public string SelectedOriginDepotBiome
        {
            get
            {
                if (_selectedOriginBodyIndex == 0 || _selectedOriginBiomeIndex == 0)
                {
                    return null;
                }
                else
                {
                    return _originDepotBiomes[_selectedOriginBiomeIndex];
                }
            }
        }

        public string SelectedDestinationDepotBody
        {
            get
            {
                if (_selectedDestinationBodyIndex == 0)
                {
                    return null;
                }
                else
                {
                    return _depotBodies[_selectedDestinationBodyIndex];
                }
            }
        }

        public string SelectedDestinationDepotBiome
        {
            get
            {
                if (_selectedDestinationBodyIndex == 0 || _selectedDestinationBiomeIndex == 0)
                {
                    return null;
                }
                else
                {
                    return _destinationDepotBiomes[_selectedDestinationBiomeIndex];
                }
            }
        }

        public bool ShowRawMaterials { get; private set; } = true;
        public bool ShowRefinedMaterials { get; private set; } = true;
        public bool ShowAssembledMaterials { get; private set; } = true;
        public bool ShowLifeSupportMaterials { get; private set; } = true;
        public bool ShowCrew { get; set; } = true;

        public Homestead_GuiFilters(IRegistryCollection depotRegistry)
        {
            _depotRegistry = depotRegistry;

            InitStyles();
            CreateCache();
            _originBodyDropdown = new HsImguiDropdown(() => _depotBodyNames, () => _selectedOriginBodyIndex, SelectOriginBody);
            _originBiomeDropdown = new HsImguiDropdown(() => _originBiomeNames, () => _selectedOriginBiomeIndex, i => _selectedOriginBiomeIndex = i);
            _destinationBodyDropdown = new HsImguiDropdown(() => _depotBodyNames, () => _selectedDestinationBodyIndex, SelectDestinationBody);
            _destinationBiomeDropdown = new HsImguiDropdown(() => _destinationBiomeNames, () => _selectedDestinationBiomeIndex, i => _selectedDestinationBiomeIndex = i);

            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_HEADER_LABEL", out string headerLabel))
            {
                HEADER_LABEL = headerLabel;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_ORIGIN_LABEL", out string originLabel))
            {
                ORIGIN_LABEL = originLabel;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_DESTINATION_LABEL", out string destinationLabel))
            {
                DESTINATION_LABEL = destinationLabel;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_RESOURCES_LABEL", out string resourcesLabel))
            {
                RESOURCES_LABEL = resourcesLabel;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_RAW_LABEL", out string rawLabel))
            {
                RAW_LABEL = rawLabel;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_REFINED_LABEL", out string refinedLabel))
            {
                REFINED_LABEL = refinedLabel;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_ASSEMBLED_LABEL", out string assembledLabel))
            {
                ASSEMBLED_LABEL = assembledLabel;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_LIFE_SUPPORT_LABEL", out string lifeSupportLabel))
            {
                LIFE_SUPPORT_LABEL = lifeSupportLabel;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_CREW_LABEL", out string crewLabel))
            {
                CREW_LABEL = crewLabel;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_GUI_FILTERS_RESET_BUTTON_LABEL", out string resetButtonLabel))
            {
                RESET_BUTTON_LABEL = resetButtonLabel;
            }
        }

        private void InitStyles()
        {
            _labelStyle = new GUIStyle(HighLogic.Skin.label);
        }

        public void CreateCache()
        {
            // Cache depots
            _depots = _depotRegistry
                .GetDepots()
                .OrderBy(d => d.Body)
                    .ThenBy(d => d.Biome)
                .ToList();

            // Retain previously selected bodies
            var selectedOriginBody = string.Empty;
            var selectedDestinationBody = string.Empty;
            if (_selectedOriginBodyIndex > 0)
            {
                selectedOriginBody = _depotBodies[_selectedOriginBodyIndex];
            }
            if (_selectedDestinationBodyIndex > 0)
            {
                selectedDestinationBody = _depotBodies[_selectedDestinationBodyIndex];
            }

            // Cache bodies with depots
            var depotBodies = _depots
                .Select(d => d.Body)
                .Distinct();

            _depotBodies = new List<string> { "---" };
            _depotBodies.AddRange(depotBodies);
            _depotBodyNames = _depotBodies
                .Select(b => new GUIContent(b))
                .ToArray();

            // Reindex previously selected bodies
            if (!string.IsNullOrEmpty(selectedOriginBody))
            {
                _selectedOriginBodyIndex = _depotBodies.FindIndex(b => b == selectedOriginBody);
            }
            if (!string.IsNullOrEmpty(selectedDestinationBody))
            {
                _selectedDestinationBodyIndex = _depotBodies.FindIndex(b => b == selectedDestinationBody);
            }

            // Cache biomes
            CacheOriginBiomes();
            CacheDestinationBiomes();
        }

        private void CacheOriginBiomes(bool isBodyChange = false)
        {
            // Retain previously selected biome
            var selectedOriginBiome = string.Empty;
            if (!isBodyChange && _selectedOriginBiomeIndex > 0)
            {
                selectedOriginBiome = _originDepotBiomes[_selectedOriginBiomeIndex];
            }

            // Cache depot biomes
            _originDepotBiomes = new List<string> { "---" };
            if (_selectedOriginBodyIndex > 0)
            {
                var selectedOriginBody = _depotBodies[_selectedOriginBodyIndex];
                var originDepotBiomes = _depots
                    .Where(d => d.Body == selectedOriginBody)
                    .Select(d => d.Biome);

                _originDepotBiomes.AddRange(originDepotBiomes);
            }
            _originBiomeNames = _originDepotBiomes
                .Select(b => new GUIContent(b))
                .ToArray();

            // Reindex previously selected biome
            if (isBodyChange)
            {
                _selectedOriginBiomeIndex = 0;
            }
            else if (!string.IsNullOrEmpty(selectedOriginBiome))
            {
                _selectedOriginBiomeIndex = _originDepotBiomes.FindIndex(b => b == selectedOriginBiome);
            }

        }

        private void CacheDestinationBiomes(bool isBodyChange = false)
        {
            // Retain previously selected biome
            var selectedDestinationBiome = string.Empty;
            if (!isBodyChange && _selectedDestinationBiomeIndex > 0)
            {
                selectedDestinationBiome = _destinationDepotBiomes[_selectedDestinationBiomeIndex];
            }

            // Cache depot biomes
            _destinationDepotBiomes = new List<string> { "---" };
            if (_selectedDestinationBodyIndex > 0)
            {
                var selectedDestinationBody = _depotBodies[_selectedDestinationBodyIndex];
                var destinationDepotBiomes = _depots
                    .Where(d => d.Body == selectedDestinationBody)
                    .Select(d => d.Biome);

                _destinationDepotBiomes.AddRange(destinationDepotBiomes);
            }
            _destinationBiomeNames = _destinationDepotBiomes
                .Select(b => new GUIContent(b))
                .ToArray();

            // Reindex previously selected biomes
            if (isBodyChange)
            {
                _selectedDestinationBiomeIndex = 0;
            }
            else if (!string.IsNullOrEmpty(selectedDestinationBiome))
            {
                _selectedDestinationBiomeIndex = _destinationDepotBiomes.FindIndex(b => b == selectedDestinationBiome);
            }
        }

        public void Draw(bool showDestinationDepot = false)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{HEADER_LABEL}", _labelStyle, UIHelper.Fit(_labelStyle, HEADER_LABEL, 50));

            // Show origin depot dropdowns
            GUILayout.Label($"<color=#FFD900>{ORIGIN_LABEL}</color>", _labelStyle, UIHelper.Fit(_labelStyle, ORIGIN_LABEL, 65));
            _originBodyDropdown.Button();
            _originBiomeDropdown.Button();

            // Show destination depot dropdowns
            if (showDestinationDepot)
            {
                GUILayout.Label($"<color=#FFD900>{DESTINATION_LABEL}</color>", _labelStyle, UIHelper.Fit(_labelStyle, DESTINATION_LABEL, 65));
                _destinationBodyDropdown.Button();
                _destinationBiomeDropdown.Button();
            }

            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();

            // Show resources
            GUILayout.Label($"<color=#FFD900>{RESOURCES_LABEL}</color>", _labelStyle, UIHelper.Fit(_labelStyle, RESOURCES_LABEL, 70));
            ShowRawMaterials = GUILayout.Toggle(ShowRawMaterials, RAW_LABEL, UIHelper.buttonStyle, UIHelper.Fit(UIHelper.buttonStyle, RAW_LABEL, 80), GUILayout.Height(20));
            ShowRefinedMaterials = GUILayout.Toggle(ShowRefinedMaterials, REFINED_LABEL, UIHelper.buttonStyle, UIHelper.Fit(UIHelper.buttonStyle, REFINED_LABEL, 80), GUILayout.Height(20));
            ShowAssembledMaterials = GUILayout.Toggle(ShowAssembledMaterials, ASSEMBLED_LABEL, UIHelper.buttonStyle, UIHelper.Fit(UIHelper.buttonStyle, ASSEMBLED_LABEL, 80), GUILayout.Height(20));
            ShowLifeSupportMaterials = GUILayout.Toggle(ShowLifeSupportMaterials, LIFE_SUPPORT_LABEL, UIHelper.buttonStyle, UIHelper.Fit(UIHelper.buttonStyle, LIFE_SUPPORT_LABEL, 80), GUILayout.Height(20));
            ShowCrew = GUILayout.Toggle(ShowCrew, CREW_LABEL, UIHelper.buttonStyle, UIHelper.Fit(UIHelper.buttonStyle, CREW_LABEL, 80), GUILayout.Height(20));

            // Show reset button (no header label before it any more — with the Russian words of the row the label and the button
            // went past the window's edge; the button alone, «Сбросить», fits)
            if (GUILayout.Button(RESET_BUTTON_LABEL, UIHelper.buttonStyle, UIHelper.Fit(UIHelper.buttonStyle, RESET_BUTTON_LABEL, 60), GUILayout.Height(20)))
            {
                ResetFilters();
            }

            GUILayout.EndHorizontal();
        }

        /// <summary>The route goes between the places picked («---» — any).</summary>
        public bool Shows(IRoute route)
        {
            bool Fits(string picked, string own) => string.IsNullOrEmpty(picked) || picked == own;
            return Fits(SelectedOriginDepotBody, route.OriginBody) && Fits(SelectedOriginDepotBiome, route.OriginBiome)
                && Fits(SelectedDestinationDepotBody, route.DestinationBody) && Fits(SelectedDestinationDepotBiome, route.DestinationBiome);
        }

        /// <summary>The open list, over the window's contents (its size — <paramref name="window"/>).</summary>
        public void DrawLists(Vector2 window)
        {
            _originBodyDropdown.List(window);
            _originBiomeDropdown.List(window);
            _destinationBodyDropdown.List(window);
            _destinationBiomeDropdown.List(window);
        }

        private void ResetFilters()
        {
            SelectOriginBody(0);
            SelectDestinationBody(0);
            ShowAssembledMaterials = true;
            ShowCrew = true;
            ShowLifeSupportMaterials = true;
            ShowRawMaterials = true;
            ShowRefinedMaterials = true;
        }

        private void SelectOriginBody(int bodyIndex)
        {
            _selectedOriginBodyIndex = bodyIndex;
            CacheOriginBiomes(true);
        }

        private void SelectDestinationBody(int bodyIndex)
        {
            _selectedDestinationBodyIndex = bodyIndex;
            CacheDestinationBiomes(true);
        }
    }
}