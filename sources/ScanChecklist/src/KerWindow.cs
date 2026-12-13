using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ScanChecklist
{
    /// <summary>
    /// Kerbal Engineer Redux's editor window, to put the checklist under it until the player moves it (the task: «по
    /// умолчанию ниже окна Kerbal Engineer Redux, рядом с ним»). By name at run time: KerbalEngineer.Editor.BuildAdvanced
    /// (1.1.9.x) — static property Instance, property Visible, private field «position», a Rect of its IMGUI window in screen
    /// pixels from the top left (it draws without a GUI matrix). Not there, another version or hidden — null: the checklist
    /// stays where it is. A failed read — one warning a session.
    /// </summary>
    public static class KerWindow
    {
        static bool looked, failLogged;
        static PropertyInfo instance, visible;
        static FieldInfo position;

        /// <summary>The window's rect in screen pixels (top left origin), or null.</summary>
        public static Rect? Rect()
        {
            if (!looked)
            {
                looked = true;
                try
                {
                    var type = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "KerbalEngineer")?.assembly
                        ?.GetType("KerbalEngineer.Editor.BuildAdvanced");
                    instance = type?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                    visible = type?.GetProperty("Visible", BindingFlags.Public | BindingFlags.Instance);
                    position = type?.GetField("position", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (type != null && (instance == null || visible?.PropertyType != typeof(bool) || position?.FieldType != typeof(Rect)))
                    {
                        Log.Warning("Kerbal Engineer of another version — the checklist window does not follow its window");
                        instance = null;
                    }
                }
                catch (Exception e)
                {
                    instance = null;
                    Log.Warning($"Kerbal Engineer not readable — the checklist window does not follow its window: {e}");
                }
            }
            if (instance == null) return null;
            try
            {
                var ker = instance.GetValue(null) as UnityEngine.Object;
                if (ker == null || !(bool)visible.GetValue(ker)) return null;
                var r = (Rect)position.GetValue(ker);
                return r.width > 0 && r.height > 0 ? r : (Rect?)null;   // not drawn yet: GUILayout gives it its size
            }
            catch (Exception e)
            {
                if (!failLogged)
                {
                    failLogged = true;
                    Log.Warning($"Kerbal Engineer's window not readable: {e}");
                }
                return null;
            }
        }
    }
}
