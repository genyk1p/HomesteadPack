using Homestead.UI;
using KSP.Localization;
using UnityEngine;

namespace Homestead
{
    public class Homestead_GuiConfirmationDialog : HsImguiWindow
    {
        private static string CONFIRM_CANCEL_ROUTE_MESSAGE = "#LOC_Homestead_TRANSPORTER_UI_CONFIRM_CANCEL_ROUTE_MESSAGE"; // "Are you sure you want to cancel this route?";
        private static string YES_BUTTON_TEXT = "#LOC_Homestead_TRANSPORTER_UI_YES_MESSAGE"; // "Yes";
        private static string NO_BUTTON_TEXT = "#LOC_Homestead_TRANSPORTER_UI_NO_MESSAGE"; // "No";

        private readonly Homestead_TransporterModule _transporterModule;

        public Homestead_GuiConfirmationDialog(Homestead_TransporterModule transporterModule)
            : base(KSP.Localization.Localizer.Format("#LOC_Homestead_TRASNPORTER_UI_CONFIRMATION_DIALOG_WINDOW_TITLE"), 300, 150, sizable: false)
        {
            Debug.Log("[Homestead] GuiConfirmationDialog created.");
            _transporterModule = transporterModule;
            Start();
        }

        protected override void Body()
        {
            GUILayout.BeginVertical();
            GUILayout.Label(CONFIRM_CANCEL_ROUTE_MESSAGE, UIHelper.labelStyle, GUILayout.Width(300));
            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(NO_BUTTON_TEXT, UIHelper.buttonStyle, GUILayout.Width(100)))
            {
                Hide();
            }
            if (GUILayout.Button(YES_BUTTON_TEXT, UIHelper.buttonStyle, GUILayout.Width(100)))
            {
                _transporterModule.ConfirmCancelRoute();
                Hide();
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.FlexibleSpace();
            GUILayout.EndVertical();
        }

        private void Start()
        {
            Debug.Log("[Homestead] GuiConfirmationDialog starting.");
            // Get localized messages
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_UI_CONFIRM_CANCEL_ROUTE_MESSAGE", out string confirmMessage))
            {
                CONFIRM_CANCEL_ROUTE_MESSAGE = confirmMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_UI_YES_MESSAGE", out string yesButtonText))
            {
                YES_BUTTON_TEXT = yesButtonText;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_UI_NO_MESSAGE", out string noButtonText))
            {
                NO_BUTTON_TEXT = noButtonText;
            }
            Debug.Log("[Homestead] GuiConfirmationDialog started.");
        }
    }
}
