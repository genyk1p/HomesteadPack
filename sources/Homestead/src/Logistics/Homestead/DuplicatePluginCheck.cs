using System.Linq;
using KSP.Localization;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// Homestead carries its own copy of the logistics code. The original plugins define the same part modules and
    /// scenarios, so if they are installed as well the game runs two logistics registries. The colony plugin is listed
    /// too: Homestead is meant to run without it. (The crew transfer window and its WOLFUI assembly are gone since
    /// 0.8.67: an original WOLFUI.dll left in GameData is harmless alone.)
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class DuplicatePluginCheck : MonoBehaviour
    {
        private static readonly string[] ForeignAssemblies = { "KolonyTools", "USI_WOLF" };

        private void Start()
        {
            var found = AssemblyLoader.loadedAssemblies
                .Where(a => ForeignAssemblies.Contains(a.name))
                .Select(a => a.path)
                .ToList();
            if (found.Count == 0)
                return;

            var files = string.Join("\n", found);
            Debug.LogError($"[Homestead] conflicting plugins are installed, Homestead will not work correctly:\n{files}");
            PopupDialog.SpawnPopupDialog(
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                "HomesteadDuplicatePlugins",
                "Homestead",
                Localizer.Format("#LOC_Homestead_DuplicatePlugins_Head") + "\n\n" + files +
                "\n\n" + Localizer.Format("#LOC_Homestead_DuplicatePlugins_Tail"),
                "OK", false, HighLogic.UISkin);
        }
    }
}
