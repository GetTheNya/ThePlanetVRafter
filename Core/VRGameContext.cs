using System;
using System.Collections.Generic;
using SpaceCraft;
using ThePlanetVRafter.UI;
using UnityEngine;

namespace ThePlanetVRafter.Core
{
    /// <summary>
    /// Shared scene, camera, player, and GameObject hierarchy helpers used across VR and UI modules.
    /// Zero-GC in hot paths via cached camera array and collider list buffers.
    /// </summary>
    public static class VRGameContext
    {
        private static readonly Camera[] s_CameraBuffer = new Camera[16];
        private static readonly List<Collider> s_ColliderBuffer = new List<Collider>(8);

        public static Camera? ActiveCamera { get; private set; }

        public static Camera? GetActiveCamera()
        {
            if (ActiveCamera != null && ActiveCamera.enabled)
                return ActiveCamera;

            return UpdateActiveCamera();
        }

        public static Camera? UpdateActiveCamera()
        {
            Camera? mainCam = Camera.main;
            if (mainCam != null && mainCam.enabled)
            {
                ActiveCamera = mainCam;
                return ActiveCamera;
            }

            int count = Camera.GetAllCameras(s_CameraBuffer);
            for (int i = 0; i < count; i++)
            {
                var cam = s_CameraBuffer[i];
                if (IsValidSceneCamera(cam))
                {
                    ActiveCamera = cam;
                    return ActiveCamera;
                }
            }

            ActiveCamera = null;
            return null;
        }

        public static bool IsValidSceneCamera(Camera? cam)
        {
            return cam != null &&
                   cam.enabled &&
                   cam.targetTexture == null &&
                   cam.name.IndexOf("UI", StringComparison.OrdinalIgnoreCase) < 0 &&
                   cam.name.IndexOf("Preview", StringComparison.OrdinalIgnoreCase) < 0;
        }

        public static void ClearCachedCamera()
        {
            ActiveCamera = null;
            Array.Clear(s_CameraBuffer, 0, s_CameraBuffer.Length);
        }

        public static PlayerMainController? GetActivePlayer()
        {
            var pm = Managers.GetManager<PlayersManager>();
            return pm != null ? pm.GetActivePlayerController() : null;
        }

        public static PlayerInputDispatcher? GetActiveDispatcher()
        {
            var player = GetActivePlayer();
            return player != null ? player.GetComponent<PlayerInputDispatcher>() : null;
        }

        public static bool IsAnyWindowOrMenuOpen()
        {
            if (VRUIManager.IsIntroScene)
                return true;

            var windowsHandler = Managers.GetManager<WindowsHandler>();
            if (windowsHandler != null && windowsHandler.GetHasUiOpen())
                return true;

            if (Cursor.lockState != CursorLockMode.Locked || Cursor.visible)
                return true;

            return false;
        }

        public static void SetLayerRecursively(GameObject? obj, int layer)
        {
            if (obj == null)
                return;

            obj.layer = layer;
            Transform t = obj.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                var child = t.GetChild(i);
                if (child != null)
                {
                    SetLayerRecursively(child.gameObject, layer);
                }
            }
        }

        public static void StripColliders(GameObject? root)
        {
            if (root == null)
                return;

            s_ColliderBuffer.Clear();
            root.GetComponentsInChildren(true, s_ColliderBuffer);
            for (int i = 0; i < s_ColliderBuffer.Count; i++)
            {
                var col = s_ColliderBuffer[i];
                if (col != null)
                {
                    UnityEngine.Object.Destroy(col);
                }
            }
            s_ColliderBuffer.Clear();
        }
    }
}
