using System;
using System.Linq;
using KSP.UI;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.UI;

// Ported from the colony plugin of the original pack (KolonyTools.AC, (c) 2016 Robert Palmer, GPL v3).
// Replaces the stock applicant list of the Astronaut Complex with the hiring window, where the player
// picks the profession. Stock applicants get a random trait out of all of them, Homestead's ten colony
// professions included, and cannot be chosen.
namespace Homestead.Hiring
{
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    class EditACPrefabsSpaceCentre : MonoBehaviour
    {
        private void Awake()
        {
            gameObject.AddComponent<EditACPrefab>();
        }
    }

    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    class EditACPrefabsEditor : EditACPrefabsSpaceCentre
    {
    }

    class EditACPrefab : MonoBehaviour
    {
        private void Awake()
        {
            try
            {
                var prefab = GetAstronautComplexScreenPrefab();

                // There isn't any specific component to look for, so a long transform path it is.
                var testVL = prefab.transform.Find("RootCanvas/AstronautComplex anchor/GameObject/bg and aspectFitter/CrewAssignmentDialog/VL");
                if (testVL == null)
                    throw new Exception("Couldn't find testVL Transform");

                // It can't be deleted or set inactive (AstronautComplex would throw), but its UI bits can.
                var panel = testVL.transform.Find("ListAndScrollbar");
                panel.SetParent(null);

                panel.GetComponentsInChildren<ScrollRect>(true).ToList().ForEach(Destroy);
                panel.GetComponentsInChildren<Image>(true).ToList().ForEach(Destroy);
                panel.GetComponentsInChildren<CanvasRenderer>(true).ToList().ForEach(Destroy);
                panel.GetComponentsInChildren<Mask>(true).ToList().ForEach(Destroy);
                panel.GetComponentsInChildren<VerticalLayoutGroup>(true).ToList().ForEach(Destroy);
                panel.GetComponentsInChildren<ContentSizeFitter>(true).ToList().ForEach(Destroy);

                foreach (Transform ch in testVL.transform)
                    ch.gameObject.SetActive(false);

                // AstronautComplex needs something in here, but it won't render anything now.
                panel.SetParent(testVL);

                // The hiring panel is built inside the dialog when the complex's UI spawns (HiringWindow, uGUI).
                testVL.gameObject.AddComponent<HiringWindowSpawner>();
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] Failed to edit Astronaut Complex: " + e);
            }

            Destroy(gameObject);
        }

        private static UICanvasPrefab GetAstronautComplexScreenPrefab()
        {
            var spawner = FindObjectOfType<ACSceneSpawner>();
            if (spawner == null)
                throw new Exception("Did not find AC spawner");
            if (spawner.ACScreenPrefab == null)
                throw new Exception("AC spawner prefab is null");

            // Unity crashes if the prefab itself is edited, so work on a copy and use it as the prefab.
            var prefab = Instantiate(spawner.ACScreenPrefab);
            prefab.gameObject.SetActive(false);
            spawner.ACScreenPrefab = prefab;
            return prefab;
        }
    }

    /// <summary>On the complex's list area of each spawned dialog: puts the hiring panel there (it builds its rows inside it).</summary>
    class HiringWindowSpawner : MonoBehaviour
    {
        private void Start()
        {
            gameObject.AddComponent<HiringWindow>();
            Destroy(this);
        }
    }
}
