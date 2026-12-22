using KSP.UI.Screens;
using System;
using System.IO;
using Homestead.Passengers;
using Homestead.UI;
using TMPro;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// Passenger flights window at the space center (ECONOMY.md Б19: rewritten for the passenger routes, П31, П34; порция 5-5а):
    /// the Space Center's node drawn by <see cref="Passengers.NodeView"/> (порция 5-5б, the same as in the «Пассажиры» tab of the
    /// colonies window) — its terminal (F, Q, in flight), the passenger routes with an end at the Space Center (whether a flight
    /// can leave now; picked — the free crew kerbals of the Astronaut Complex with ticks and «Пуск») and the flights on the way to
    /// and from it. Arrivals need nothing: a flight to the Space Center lands its kerbals home in the Astronaut Complex by itself.
    /// On the new interface since Homestead 0.9.15 (roadmap item 36, step 7): a window of the Homestead kit (HsWindow), its own
    /// toolbar button; the view is worked out and its texts written twice a second while it is open; a failure of that is an
    /// Ember line over what it showed before, logged once a kind.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class SpaceCenterFlightsWindow : MonoBehaviour
    {
        private const string ICON_PATH = "GameData/Homestead/Icons/crew-transfers.png";
        private const float Width = 640;

        private ApplicationLauncherButton _button;
        private HsWindow _window;
        private TextMeshProUGUI _failedLine;
        private readonly NodeView _view = new NodeView();
        private float _refreshedAt = -100;
        /// <summary>The last refresh error (logged once a kind); the window failed to build (tried again at the next open).</summary>
        private string _tickFailed;

        private void Start()
        {
            if (ApplicationLauncher.Ready)
            {
                AddButton();
            }
            else
            {
                GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            }
        }

        private void AddButton()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            if (_button != null)
            {
                return;
            }
            var texture = new Texture2D(36, 36, TextureFormat.RGBA32, false);
            var iconFile = Path.Combine(KSPUtil.ApplicationRootPath, ICON_PATH);
            if (File.Exists(iconFile))
            {
                texture.LoadImage(File.ReadAllBytes(iconFile));
            }
            _button = ApplicationLauncher.Instance.AddModApplication(Open, Hide, null, null, null, null,
                ApplicationLauncher.AppScenes.SPACECENTER, texture);
        }

        private void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            if (_button != null)
            {
                ApplicationLauncher.Instance.RemoveModApplication(_button);
                _button = null;
            }
            // the window lives on the game's lasting UI canvas: destroy it with its keeper
            _window?.Destroy();
            _window = null;
        }

        private void Open()
        {
            if (_window == null && HsCanvas.Get() == null)
            {
                // a moment after a scene change: the next click tries again
                _button?.SetFalse(false);
                return;
            }
            try
            {
                if (_window == null) Build();
                _window.Visible = true;
                Refresh();
            }
            catch (Exception e)
            {
                // half built: made anew at the next open
                Debug.LogError($"[Homestead] space center flights window failed to open: {e}");
                ScreenMessages.PostScreenMessage(Loc.T("#LOC_Homestead_UI_ActionFailedPlain"), 8f, ScreenMessageStyle.UPPER_CENTER);
                _window?.Destroy();
                _window = null;
                _button?.SetFalse(false);
            }
        }

        private void Hide()
        {
            if (_window != null) _window.Visible = false;
        }

        private void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            _window = new HsWindow("ksc-flights", Loc.T("#LOC_Homestead_KscWindow_Title"), icon, Width, false);
            _window.Closed = () =>
            {
                HsDropdown.Close();
                _button?.SetFalse(false);
            };
            var root = HsUi.Vertical(_window.Body, "flights", 0);
            HsUi.Layout(root, -1, -1, 1);
            _failedLine = HsUi.Text(root.transform, Loc.T("#LOC_Homestead_UI_ActionFailedPlain"), HsStyle.SizeLabel, HsStyle.Ember);
            HsUi.Show(_failedLine, false);
            _view.BuildUi(root.transform);
        }

        private void Update()
        {
            if (_window == null || !_window.Visible) return;
            if (Time.realtimeSinceStartup - _refreshedAt >= HsStyle.RefreshSeconds) Refresh();
        }

        private void Refresh()
        {
            _refreshedAt = Time.realtimeSinceStartup;
            bool changed;
            try
            {
                _view.Show(FlightGlobals.GetHomeBodyName(), "KSC");
                _view.Tick();
                changed = _view.RefreshUi();
                if (_failedLine.gameObject.activeSelf)
                {
                    HsUi.Show(_failedLine, false);
                    changed = true;
                }
                _tickFailed = null;
            }
            catch (Exception e)
            {
                // the window keeps what it showed, under an Ember line; KSP.log once a kind
                if (_tickFailed != e.ToString())
                {
                    Debug.LogError($"[Homestead] space center flights window: not worked out: {e}");
                    _tickFailed = e.ToString();
                }
                changed = !_failedLine.gameObject.activeSelf;
                HsUi.Show(_failedLine, true);
            }
            if (changed) _window.FitHeight();
        }

        /// <summary>Test (MCP): open the window (as its toolbar button) and say what the view shows (NodeView.McpState); its
        /// buttons — NodeView.McpPress, as for the colonies window's «Пассажиры» tab.</summary>
        public static string McpShow()
        {
            var w = FindObjectOfType<SpaceCenterFlightsWindow>();
            if (w == null) return "no flights window in this scene";
            if (w._button != null) w._button.SetTrue(true);
            else w.Open();
            if (w._window == null || !w._window.Visible) return "not opened (see KSP.log)";
            w.Refresh();
            return NodeView.McpState();
        }
    }
}
