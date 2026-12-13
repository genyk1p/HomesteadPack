using KSP.UI.Screens;
using System;
using System.IO;
using Homestead.Passengers;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// Passenger flights window at the space center (ECONOMY.md Б19: rewritten for the passenger routes, П31, П34; порция 5-5а):
    /// the Space Center's node drawn by <see cref="Passengers.NodeView"/> (порция 5-5б, the same as in the «Пассажиры» tab of the
    /// Homestead window) — its terminal (F, Q, in flight), the passenger routes with an end at the Space Center (whether a flight
    /// can leave now; picked — the free crew kerbals of the Astronaut Complex with ticks and «Пуск») and the flights on the way to
    /// and from it. Arrivals need nothing: a flight to the Space Center lands its kerbals home in the Astronaut Complex by itself.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class SpaceCenterFlightsWindow : MonoBehaviour
    {
        private const string LOCK_ID = "HomesteadSpaceCenterFlightsWindow";
        private const string ICON_PATH = "GameData/Homestead/Icons/crew-transfers.png";

        private readonly int _windowId = "HomesteadSpaceCenterFlightsWindow".GetHashCode();
        private ApplicationLauncherButton _button;
        private bool _isLocked;
        private Vector2 _scroll;
        private bool _visible;
        private Rect _windowRect = new Rect(240f, 120f, 640f, 560f);
        private readonly NodeView _view = new NodeView();
        // logged once a kind, each its own: Update works the view out, OnGUI draws it
        private string _tickFailed, _drawFailed;
        /// <summary>The last working out failed: the window says so above what it showed before.</summary>
        private bool _tickBroken;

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
            _button = ApplicationLauncher.Instance.AddModApplication(
                () => _visible = true,
                () => _visible = false,
                null, null, null, null,
                ApplicationLauncher.AppScenes.SPACECENTER,
                texture);
        }

        private void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            if (_button != null)
            {
                ApplicationLauncher.Instance.RemoveModApplication(_button);
                _button = null;
            }
            Unlock();
        }

        private void Update()
        {
            if (_visible)
            {
                // the view and a «Пуск» pressed are worked out here, out of the drawing (OnGUI runs every frame and more, and its
                // layout and repaint must see the same controls)
                try
                {
                    _view.Show(FlightGlobals.GetHomeBodyName(), "KSC");
                    _view.Tick();
                    _tickBroken = false;
                    _tickFailed = null;
                }
                catch (Exception e)
                {
                    _tickBroken = true;
                    if (_tickFailed != e.Message)
                    {
                        Debug.LogError($"[Homestead] space center flights window: not worked out: {e}");
                        _tickFailed = e.Message;
                    }
                }
            }
            // Keep clicks on the window from reaching the buildings behind it
            var mouse = Input.mousePosition;
            var overWindow = _visible && _windowRect.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
            if (overWindow && !_isLocked)
            {
                InputLockManager.SetControlLock(ControlTypes.KSC_FACILITIES | ControlTypes.CAMERACONTROLS, LOCK_ID);
                _isLocked = true;
            }
            else if (!overWindow)
            {
                Unlock();
            }
        }

        private void Unlock()
        {
            if (_isLocked)
            {
                InputLockManager.RemoveControlLock(LOCK_ID);
                _isLocked = false;
            }
        }

        private void OnGUI()
        {
            if (!_visible)
            {
                return;
            }
            GUI.skin = HighLogic.Skin;
            _windowRect = GUILayout.Window(_windowId, _windowRect, DrawWindow, Loc.T("#LOC_Homestead_KscWindow_Title"));
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();
            // the scroll view is closed whatever happens inside: an open group would make Unity complain every frame
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(480f));
            try
            {
                if (_tickBroken)
                    GUILayout.Label(Loc.T("#LOC_Homestead_UI_ActionFailedPlain"));
                _view.Draw();
                _drawFailed = null;
            }
            catch (Exception e)
            {
                // logged once a kind: OnGUI runs every frame
                if (_drawFailed != e.Message)
                {
                    Debug.LogError($"[Homestead] space center flights window failed: {e}");
                    _drawFailed = e.Message;
                }
                GUILayout.Label(Loc.T("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            finally
            {
                GUI.enabled = true;
                GUILayout.EndScrollView();
            }

            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(Loc.T("#LOC_Homestead_Close"), GUILayout.Width(100f)))
            {
                _visible = false;
                _button?.SetFalse(false);
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            if (Homestead.UI.HsImguiClose.Draw(_windowRect.width))
            {
                _visible = false;
                _button?.SetFalse(false);
            }
            Homestead.UI.HsImguiHint.Draw(new Rect(0f, 0f, _windowRect.width, _windowRect.height));
            GUI.DragWindow();
        }
    }
}
