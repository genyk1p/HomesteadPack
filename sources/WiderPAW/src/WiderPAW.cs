using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace WiderPAW
{
    /// <summary>
    /// The part action window (PAW) has a fixed width baked into its prefab, and one-line captions
    /// (event buttons, toggles, field names) are cut off with an ellipsis when they do not fit.
    ///
    /// 1. Width: UIPartActionWindow.UpdateCacheVariables reads the window width from windowTransform.sizeDelta.x
    ///    and keeps it; the items content follows the scroll view port. So the width is multiplied once per
    ///    window instance right before that read (a marker component guards against doing it twice).
    /// 2. Captions: the item rows stretch, but captions in the item prefabs have a fixed width, so the
    ///    left-anchored fixed-width rects from a caption up to its item get the same extra width.
    /// 3. Text: every one-line TextMeshPro caption of an item added to the window gets auto sizing from its
    ///    own font size down to MinFontScale of it. Wrapping captions are left alone: UIPartActionLabel
    ///    already grows them line by line.
    /// The first item of each type is dumped to the log (rect layout) to check the prefabs.
    /// Settings: GameData/WiderPAW/Settings.cfg (WIDERPAW node).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class Loader : MonoBehaviour
    {
        private const string HarmonyId = "WiderPAW";

        private static readonly AccessTools.FieldRef<UIPartActionWindow, RectTransform> WindowTransform =
            AccessTools.FieldRefAccess<UIPartActionWindow, RectTransform>("windowTransform");

        private static float widthMultiplier = 1.4f;
        private static bool shrinkText = true;
        private static float minFontScale = 0.75f;
        private static bool sizeLogged;

        // Extra width given to every window (all windows come from one prefab).
        private static float widthDelta;
        private static readonly HashSet<string> dumpedItemTypes = new HashSet<string>();

        private void Start()
        {
            DontDestroyOnLoad(this);
            LoadSettings();

            try
            {
                var harmony = new Harmony(HarmonyId);
                harmony.Patch(AccessTools.Method(typeof(UIPartActionWindow), "UpdateCacheVariables"),
                    prefix: new HarmonyMethod(typeof(Loader), nameof(UpdateCacheVariablesPrefix)));
                harmony.Patch(AccessTools.Method(typeof(UIPartActionWindow), "AddItem"),
                    postfix: new HarmonyMethod(typeof(Loader), nameof(AddItemPostfix)));
                Log.Info($"patched UIPartActionWindow: width x{widthMultiplier}, shrink text {shrinkText} (min {minFontScale})");
            }
            catch (Exception e)
            {
                Log.Error($"patching failed, part windows stay stock: {e}");
            }
        }

        private static void LoadSettings()
        {
            string path = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "WiderPAW", "Settings.cfg");
            try
            {
                ConfigNode node = ConfigNode.Load(path)?.GetNode("WIDERPAW");
                if (node == null)
                {
                    Log.Warning($"no WIDERPAW node in {path}, using defaults");
                    return;
                }
                node.TryGetValue("WidthMultiplier", ref widthMultiplier);
                node.TryGetValue("ShrinkText", ref shrinkText);
                node.TryGetValue("MinFontScale", ref minFontScale);
                widthMultiplier = Mathf.Clamp(widthMultiplier, 1f, 3f);
                minFontScale = Mathf.Clamp(minFontScale, 0.3f, 1f);
            }
            catch (Exception e)
            {
                Log.Warning($"cannot read {path}, using defaults: {e.Message}");
            }
        }

        private static void UpdateCacheVariablesPrefix(UIPartActionWindow __instance) => WidenWindow(__instance);

        // Setup adds the items before it caches the window size, so the first items may come first.
        private static void WidenWindow(UIPartActionWindow __instance)
        {
            RectTransform window = WindowTransform(__instance);
            if (window == null || window.GetComponent<Widened>() != null)
            {
                return;
            }
            window.gameObject.AddComponent<Widened>();

            Vector2 size = window.sizeDelta;
            float oldWidth = size.x;
            size.x = oldWidth * widthMultiplier;
            window.sizeDelta = size;
            widthDelta = size.x - oldWidth;

            if (!sizeLogged)
            {
                sizeLogged = true;
                var root = (RectTransform)__instance.transform;
                Log.Info($"window width {oldWidth} -> {size.x}; root is window: {root == window}, root size {root.sizeDelta}, window pivot {window.pivot}");
            }
        }

        private static void AddItemPostfix(UIPartActionWindow __instance, UIPartActionItem item)
        {
            WidenWindow(__instance);
            if (item == null || item.GetComponent<Shrunk>() != null)
            {
                return;
            }
            item.gameObject.AddComponent<Shrunk>();

            string type = item.GetType().Name;
            if (dumpedItemTypes.Add(type))
            {
                Dump(item.transform, type);
            }

            var itemRoot = (RectTransform)item.transform;
            if (widthDelta > 0f)
            {
                // Rows stretched by the window layout ignore their own width, but rows in collapsible groups
                // sit in the group content, which keeps its fixed prefab width: widen the item root and
                // everything above it up to the window's layout group.
                Transform stop = __instance.layoutGroup != null ? __instance.layoutGroup.transform : __instance.transform;
                for (RectTransform r = itemRoot; r != null && r != stop; r = r.parent as RectTransform)
                {
                    if (r.GetComponent<UIPartActionGroup>() != null && dumpedItemTypes.Add(nameof(UIPartActionGroup)))
                    {
                        Dump(r, nameof(UIPartActionGroup));
                    }
                    Widen(r);
                }
            }

            foreach (TextMeshProUGUI text in item.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                // Typed-in text belongs to the input field.
                if (text.GetComponentInParent<TMP_InputField>() != null)
                {
                    continue;
                }
                if (widthDelta > 0f)
                {
                    // Captions in the item prefabs have their own fixed width too.
                    for (RectTransform r = text.rectTransform; r != null && r != itemRoot; r = r.parent as RectTransform)
                    {
                        Widen(r);
                    }
                }
                // Wrapping captions grow in height instead.
                if (shrinkText && !text.enableWordWrapping && !text.enableAutoSizing)
                {
                    float size = text.fontSize;
                    text.fontSizeMax = size;
                    text.fontSizeMin = size * minFontScale;
                    text.enableAutoSizing = true;
                }
            }
        }

        /// <summary>
        /// A fixed-width rect hanging on the left side of its parent gets the extra window width once
        /// (left edge kept in place). Stretched rects follow their parent anyway; right-anchored rects
        /// (values like "Enabled") keep their size and move right together with the row.
        /// </summary>
        private static void Widen(RectTransform r)
        {
            if (!Mathf.Approximately(r.anchorMin.x, r.anchorMax.x) || r.anchorMin.x >= 0.5f || r.GetComponent<RectWidened>() != null)
            {
                return;
            }
            r.gameObject.AddComponent<RectWidened>();
            var layout = r.GetComponent<UnityEngine.UI.LayoutElement>();
            if (layout != null && layout.preferredWidth > 0f)
            {
                layout.preferredWidth += widthDelta;
            }
            Vector2 size = r.sizeDelta;
            size.x += widthDelta;
            r.sizeDelta = size;
            Vector2 pos = r.anchoredPosition;
            pos.x += widthDelta * r.pivot.x;
            r.anchoredPosition = pos;
        }

        /// <summary>One log line per rect of the first item of each type (and the first group): how the prefab lays out its captions.</summary>
        private static void Dump(Transform root, string type)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("item ").Append(type).Append(" layout:");
            foreach (RectTransform r in root.GetComponentsInChildren<RectTransform>(true))
            {
                sb.Append("\n    ").Append(RectPath(r, root))
                    .Append(" aMin ").Append(r.anchorMin).Append(" aMax ").Append(r.anchorMax)
                    .Append(" pivot ").Append(r.pivot).Append(" size ").Append(r.sizeDelta).Append(" pos ").Append(r.anchoredPosition);
                var layout = r.GetComponent<UnityEngine.UI.LayoutElement>();
                if (layout != null)
                {
                    sb.Append(" LE pref ").Append(layout.preferredWidth).Append(" min ").Append(layout.minWidth).Append(" flex ").Append(layout.flexibleWidth);
                }
                var group = r.GetComponent<UnityEngine.UI.HorizontalOrVerticalLayoutGroup>();
                if (group != null)
                {
                    sb.Append(' ').Append(group.GetType().Name).Append(" ctrlW ").Append(group.childControlWidth).Append(" expW ").Append(group.childForceExpandWidth);
                }
                var text = r.GetComponent<TextMeshProUGUI>();
                if (text != null)
                {
                    sb.Append(" TMP wrap ").Append(text.enableWordWrapping).Append(" overflow ").Append(text.overflowMode).Append(" font ").Append(text.fontSize);
                }
            }
            Log.Info(sb.ToString());
        }

        private static string RectPath(Transform t, Transform root)
        {
            if (t == root)
            {
                return ".";
            }
            string path = t.name;
            for (Transform p = t.parent; p != null && p != root; p = p.parent)
            {
                path = p.name + "/" + path;
            }
            return path;
        }

        /// <summary>Marks a window whose width is already multiplied.</summary>
        private class Widened : MonoBehaviour
        {
        }

        /// <summary>Marks an item already adjusted.</summary>
        private class Shrunk : MonoBehaviour
        {
        }

        /// <summary>Marks a rect whose width already got the extra window width.</summary>
        private class RectWidened : MonoBehaviour
        {
        }
    }
}
