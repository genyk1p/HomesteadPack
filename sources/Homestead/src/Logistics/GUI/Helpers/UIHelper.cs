using UnityEngine;

namespace Homestead
{
    public static class UIHelper
    {
        public static GUIStyle windowStyle, labelStyle, redLabelStyle, yellowLabelStyle, whiteLabelStyle,
            centerAlignLabelStyle, redCenterAlignLabelStyle, yellowCenterAlignLabelStyle, whiteCenterAlignLabelStyle,
            rightAlignLabelStyle, redRightAlignLabelStyle, yellowRightAlignLabelStyle, whiteRightAlignLabelStyle,
            textFieldStyle, buttonStyle, frontBarStyle, backgroundLabelStyle, barTextStyle, scrollStyle;

        public static GUIContent upArrowSymbol, downArrowSymbol, leftArrowSymbol, rightArrowSymbol, deleteSymbol;

        /// <summary>
        /// A width that fits <paramref name="text"/> in <paramref name="style"/>, not less than <paramref name="min"/> (the old
        /// English width): Russian labels are longer, a fixed width wrapped or cut them. Only inside OnGUI.
        /// </summary>
        public static GUILayoutOption Fit(GUIStyle style, string text, float min)
        {
            float w = style != null && text != null ? style.CalcSize(new GUIContent(text)).x : 0f;
            return GUILayout.Width(Mathf.Max(min, Mathf.Ceil(w) + 2f));
        }

        static UIHelper()
        {
            Color red = new Color(1, 0.4f, 0.4f);

            windowStyle = new GUIStyle(HighLogic.Skin.window);
            windowStyle.stretchWidth = false;
            windowStyle.stretchHeight = false;

            labelStyle = new GUIStyle(HighLogic.Skin.label);
            labelStyle.stretchWidth = false;
            labelStyle.stretchHeight = false;

            centerAlignLabelStyle = new GUIStyle(HighLogic.Skin.label);
            centerAlignLabelStyle.stretchWidth = false;
            centerAlignLabelStyle.stretchHeight = false;
            centerAlignLabelStyle.alignment = TextAnchor.MiddleCenter;

            rightAlignLabelStyle = new GUIStyle(HighLogic.Skin.label);
            rightAlignLabelStyle.stretchWidth = false;
            rightAlignLabelStyle.stretchHeight = false;
            rightAlignLabelStyle.alignment = TextAnchor.MiddleRight;

            redLabelStyle = new GUIStyle(HighLogic.Skin.label);
            redLabelStyle.stretchWidth = false;
            redLabelStyle.stretchHeight = false;
            redLabelStyle.normal.textColor = red;

            yellowLabelStyle = new GUIStyle(HighLogic.Skin.label);
            yellowLabelStyle.stretchWidth = false;
            yellowLabelStyle.stretchHeight = false;
            yellowLabelStyle.normal.textColor = Color.yellow;

            whiteLabelStyle = new GUIStyle(HighLogic.Skin.label);
            whiteLabelStyle.stretchWidth = false;
            whiteLabelStyle.stretchHeight = false;
            whiteLabelStyle.normal.textColor = Color.white;

            redCenterAlignLabelStyle = new GUIStyle(HighLogic.Skin.label);
            redCenterAlignLabelStyle.stretchWidth = false;
            redCenterAlignLabelStyle.stretchHeight = false;
            redCenterAlignLabelStyle.normal.textColor = red;
            redCenterAlignLabelStyle.alignment = TextAnchor.MiddleCenter;

            yellowCenterAlignLabelStyle = new GUIStyle(HighLogic.Skin.label);
            yellowCenterAlignLabelStyle.stretchWidth = false;
            yellowCenterAlignLabelStyle.stretchHeight = false;
            yellowCenterAlignLabelStyle.normal.textColor = Color.yellow;
            yellowCenterAlignLabelStyle.alignment = TextAnchor.MiddleCenter;

            whiteCenterAlignLabelStyle = new GUIStyle(HighLogic.Skin.label);
            whiteCenterAlignLabelStyle.stretchWidth = false;
            whiteCenterAlignLabelStyle.stretchHeight = false;
            whiteCenterAlignLabelStyle.normal.textColor = Color.white;
            whiteCenterAlignLabelStyle.alignment = TextAnchor.MiddleCenter;

            redRightAlignLabelStyle = new GUIStyle(HighLogic.Skin.label);
            redRightAlignLabelStyle.stretchWidth = false;
            redRightAlignLabelStyle.stretchHeight = false;
            redRightAlignLabelStyle.normal.textColor = red;
            redRightAlignLabelStyle.alignment = TextAnchor.MiddleRight;

            yellowRightAlignLabelStyle = new GUIStyle(HighLogic.Skin.label);
            yellowRightAlignLabelStyle.stretchWidth = false;
            yellowRightAlignLabelStyle.stretchHeight = false;
            yellowRightAlignLabelStyle.normal.textColor = Color.yellow;
            yellowRightAlignLabelStyle.alignment = TextAnchor.MiddleRight;

            whiteRightAlignLabelStyle = new GUIStyle(HighLogic.Skin.label);
            whiteRightAlignLabelStyle.stretchWidth = false;
            whiteRightAlignLabelStyle.stretchHeight = false;
            whiteRightAlignLabelStyle.normal.textColor = Color.white;
            whiteRightAlignLabelStyle.alignment = TextAnchor.MiddleRight;

            textFieldStyle = new GUIStyle(HighLogic.Skin.textField);
            textFieldStyle.stretchWidth = false;
            textFieldStyle.stretchHeight = false;

            buttonStyle = new GUIStyle(HighLogic.Skin.button);
            buttonStyle.stretchHeight = false;
            buttonStyle.stretchWidth = false;

            backgroundLabelStyle = new GUIStyle(HighLogic.Skin.box)
            {
                border = new RectOffset(2, 2, 2, 2),
                normal = { textColor = Color.white },
                fixedHeight = 15,
                alignment = TextAnchor.UpperCenter,
                wordWrap = false,
                margin = new RectOffset(2, 2, 2, 2)
            };

            var labelTexture = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            labelTexture.SetPixel(0, 0, new Color(0.173f, 0.243f, 0.067f));
            labelTexture.Apply();

            var frontTexture = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            frontTexture.SetPixel(0, 0, new Color(0.42f, 0.58f, 0.2f));
            frontTexture.Apply();

            backgroundLabelStyle.normal.background = labelTexture;
            frontBarStyle = new GUIStyle(backgroundLabelStyle) { normal = { background = frontTexture } };

            barTextStyle = new GUIStyle(HighLogic.Skin.label);
            barTextStyle.fontSize = 12;
            barTextStyle.wordWrap = false;
            barTextStyle.alignment = TextAnchor.MiddleCenter;
            barTextStyle.normal.textColor = new Color(255, 255, 255, 0.8f);

            scrollStyle = new GUIStyle(HighLogic.Skin.scrollView);

            upArrowSymbol = new GUIContent('\u25B2'.ToString());
            downArrowSymbol = new GUIContent('\u25BC'.ToString());
            leftArrowSymbol = new GUIContent('\u25C4'.ToString());
            rightArrowSymbol = new GUIContent('\u25BA'.ToString());
            deleteSymbol = new GUIContent('\u00D7'.ToString());
        }
    }
}
