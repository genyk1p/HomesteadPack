using System;
using KSP.Localization;
using MuMech;
using SurveyedLanding.Core;
using UnityEngine;

namespace SurveyedLanding
{
    /// <summary>
    /// «Landing site» window in MechJeb's window list (beside MechJeb's landing guidance; the same look as MechJeb's windows,
    /// IMGUI): SCANsat's survey of the current body, biomes with surveyed ground, up to five flat spots of the chosen biome
    /// and «Set» — the spot as MechJeb's landing target. Warns when MechJeb's current target is outside surveyed ground.
    /// </summary>
    public class SiteWindow : DisplayModule
    {
        private static GUIStyle _yellow, _wrap, _chosen;
        private Vector2 _scroll;
        private int _biome = -1;
        private float _nextSurveyCheck;

        public SiteWindow(MechJebCore core) : base(core)
        {
            ShowInFlight = true;
            ShowInEditor = false;
        }

        public override string GetName() => Localizer.Format("#LOC_SurveyedLanding_Title");

        public override string IconName() => "Surveyed Landing";

        protected override GUILayoutOption[] WindowOptions() => new[] { GUILayout.Width(470f), GUILayout.Height(200f) };

        protected override void WindowGUI(int windowID)
        {
            InitStyles();
            GUILayout.BeginVertical();
            Vessel vessel = Vessel;
            if (vessel != null)
            {
                try { Draw(vessel); }
                catch (Exception e)
                {
                    // An exception in the middle may leave a GUILayout group open: the window can come out empty, the log says why.
                    Log.ErrorOnce("window", $"window: {e}");
                    GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_Failed"), _yellow);
                }
            }
            GUILayout.EndVertical();
            base.WindowGUI(windowID);
        }

        private void Draw(Vessel vessel)
        {
            CelestialBody body = vessel.mainBody;
            GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_Body", body.displayName.LocalizeRemoveGender()));
            if (!Survey.Ready)
            {
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_NoScansat"), _yellow);
                return;
            }
            if (!body.hasSolidSurface)
            {
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_NoSurface"), _wrap);
                return;
            }

            BodySites sites = Sites.For(body);
            if (Time.realtimeSinceStartup > _nextSurveyCheck)
            {
                // SCANsat keeps scanning: count again when the coverage grew by half a percent, or changed at all and the
                // count is half a minute old (a new count is a few seconds of work spread over frames).
                _nextSurveyCheck = Time.realtimeSinceStartup + 5f;
                if (!sites.Home && (sites.Done || sites.Failed))
                {
                    double grew = Math.Max(Math.Abs(Survey.HiResPercent(body) - sites.HiResPercent), Math.Abs(Survey.BiomePercent(body) - sites.BiomePercent));
                    if (grew >= 0.5 || (grew > 1e-6 && Time.realtimeSinceStartup - sites.Started > 30f))
                    {
                        Sites.Recount();
                        sites = Sites.Current;
                    }
                }
            }

            if (sites.Home)
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_Home"), _wrap);
            else
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_Coverage", Fmt.Num(Survey.HiResPercent(body), 0),
                    Fmt.Num(Survey.BiomePercent(body), 0)), _wrap);
            if (!Settings.Enabled)
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_BanOff"), _yellow);
            else if (Patches.Missing.Count > 0)
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_PatchMissing", string.Join(", ", Patches.Missing)), _yellow);
            string problem = Survey.TargetProblem(Core, true, false);
            if (problem != null)
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_TargetWarn", problem), _yellow);

            if (sites.Failed)
            {
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_Failed"), _yellow);
                Recount();
                return;
            }
            if (!sites.SurveyDone)
            {
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_Counting"));
                return;
            }
            if (!sites.AnyHiRes)
            {
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_NoHiRes"), _wrap);
                Recount();
                return;
            }
            if (!sites.AnySurveyed)
            {
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_NoBiomeScan"), _wrap);
                Recount();
                return;
            }

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_ColBiome"), GUILayout.ExpandWidth(true));
            GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_ColShare"), GUILayout.Width(90f));
            GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_ColSpots"), GUILayout.Width(50f));
            GUILayout.EndHorizontal();
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(Math.Min(180f, 26f * sites.Biomes.Count + 6f)));
            BiomeSites chosen = null;
            foreach (BiomeSites b in sites.Biomes)
            {
                bool isChosen = b.Index == _biome;
                if (isChosen)
                    chosen = b;
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(b.Title, isChosen ? _chosen : GUI.skin.button, GUILayout.ExpandWidth(true)))
                    Choose(b.Index);
                GUILayout.Label(Fmt.Num(b.Share * 100.0, 0) + " %", GUILayout.Width(90f));
                GUILayout.Label(b.Sites == null ? "…" : b.Sites.Count.ToString(), GUILayout.Width(50f));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            Recount();
            if (chosen == null)
            {
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_ChooseBiome"), _wrap);
                return;
            }
            if (chosen.Sites == null)
            {
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_Searching", chosen.Title), _wrap);
                return;
            }
            if (chosen.Sites.Count == 0)
            {
                GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_NoSpots", chosen.Title), _wrap);
                return;
            }
            for (int i = 0; i < chosen.Sites.Count; i++)
                DrawSite(vessel, chosen, i);
        }

        private void DrawSite(Vessel vessel, BiomeSites biome, int i)
        {
            Site s = biome.Sites[i];
            CelestialBody body = vessel.mainBody;
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_Spot", i + 1, Fmt.LatLon(s.Lat, s.Lon), Fmt.Num(s.Height, 0)),
                GUILayout.ExpandWidth(true));
            if (GUILayout.Button(Localizer.Format("#LOC_SurveyedLanding_Set"), GUILayout.ExpandWidth(false)))
                SetTarget(biome, i);
            GUILayout.EndHorizontal();

            Vector3d pos = body.GetWorldSurfacePosition(s.Lat, s.Lon, s.Height);
            Vector3d up = (pos - body.position).normalized;
            CelestialBody sun = Planetarium.fetch.Sun;
            bool day = sun == null || Vector3d.Dot(up, (sun.position - pos).normalized) > 0.0;
            string light = Localizer.Format(day ? "#LOC_SurveyedLanding_Day" : "#LOC_SurveyedLanding_Night");
            string plane;
            if (vessel.LandedOrSplashed)
                plane = Localizer.Format("#LOC_SurveyedLanding_PlaneLanded");
            else
            {
                Vector3d normal = Vector3d.Cross(vessel.CoMD - body.position, vessel.obt_velocity).normalized;
                double angle = Math.Asin(Math.Min(1.0, Math.Abs(Vector3d.Dot(up, normal)))) / Geo.Rad;
                plane = Localizer.Format("#LOC_SurveyedLanding_Plane", Fmt.Num(angle, 1));
            }
            string edge = s.EdgeKm >= BodySites.EdgeLimitKm ? Fmt.Num(BodySites.EdgeLimitKm, 0) + "+" : Fmt.Num(s.EdgeKm, 1);
            GUILayout.Label(Localizer.Format("#LOC_SurveyedLanding_SpotInfo", Fmt.Num(s.Slope, 1), Fmt.Num(s.Rough, 1),
                edge, light, plane), _wrap);
        }

        /// <summary>«Count again» — the survey as SCANsat has it now (it also counts again by itself as the coverage grows).</summary>
        private static void Recount()
        {
            if (GUILayout.Button(Localizer.Format("#LOC_SurveyedLanding_Recount"), GUILayout.ExpandWidth(false)))
                Sites.Recount();
        }

        /// <summary>The biome whose spots to show; its search goes first.</summary>
        internal void Choose(int biome)
        {
            _biome = biome;
            if (Sites.Current != null)
                Sites.Current.Priority = biome;
        }

        /// <summary>The spot as MechJeb's landing target («Set»); the message after says the same.</summary>
        internal string SetTarget(BiomeSites biome, int i)
        {
            Site s = biome.Sites[i];
            CelestialBody body = Vessel.mainBody;
            Core.Target.SetPositionTarget(body, s.Lat, s.Lon);
            string text = Localizer.Format("#LOC_SurveyedLanding_TargetSet", biome.Title, Fmt.LatLon(s.Lat, s.Lon));
            ScreenMessages.PostScreenMessage(text, 6f, ScreenMessageStyle.UPPER_CENTER);
            Log.Info($"landing target: {body.bodyName} {biome.Title} {s.Lat:F4}, {s.Lon:F4}, slope {s.Slope:F1}°, rough {s.Rough:F1}°, " +
                     $"edge {s.EdgeKm:F1} km, height {s.Height:F0} m");
            return text;
        }

        private static void InitStyles()
        {
            if (_yellow != null)
                return;
            _yellow = new GUIStyle(GUI.skin.label) { wordWrap = true, normal = { textColor = new Color(1f, 0.85f, 0.3f) } };
            _wrap = new GUIStyle(GUI.skin.label) { wordWrap = true };
            _chosen = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.85f, 0.3f) } };
        }
    }
}
