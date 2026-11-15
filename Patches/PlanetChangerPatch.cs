using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Patches SpaceCraft.PlanetChanger to ensure planet meshes use RenderQueue = 3000 (Transparent pass).
    /// In Unity VR stereo rendering, the skybox draws at queue 2500 and overwrites opaque geometry (queue 2000),
    /// causing the planet surface to render pitch black.
    /// Setting renderQueue = 3000 makes the planet draw after the skybox.
    /// Combined with VRCanvasHandler's sortingOrder = 1000 and renderQueue = 4000,
    /// the UI is guaranteed to render on top of the planet.
    /// </summary>
    [HarmonyPatch(typeof(PlanetChanger))]
    public static class PlanetChangerPatch
    {
        public static void Initialize()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        public static void Shutdown()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            FixAllInScene();
        }

        [HarmonyPatch("Init")]
        [HarmonyPostfix]
        public static void Init_Postfix(PlanetChanger __instance)
        {
            ApplyPlanetRenderQueue(__instance);
        }

        public static void FixAllInScene()
        {
            var changers = Object.FindObjectsByType<PlanetChanger>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < changers.Length; i++)
            {
                ApplyPlanetRenderQueue(changers[i]);
            }
        }

        public static void ApplyPlanetRenderQueue(PlanetChanger changer)
        {
            if (changer == null)
                return;

            if (changer.planet != null)
            {
                foreach (var mat in changer.planet.sharedMaterials)
                {
                    if (mat != null && mat.renderQueue < 3000)
                    {
                        mat.renderQueue = 3000;
                    }
                }
            }

            if (changer.atmosphere != null)
            {
                foreach (var mat in changer.atmosphere.sharedMaterials)
                {
                    if (mat != null && mat.renderQueue < 3000)
                    {
                        mat.renderQueue = 3000;
                    }
                }
            }
        }
    }
}
