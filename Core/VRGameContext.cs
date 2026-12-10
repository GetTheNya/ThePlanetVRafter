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

        private static PlayersManager? s_CachedPlayersManager;
        private static WindowsHandler? s_CachedWindowsHandler;
        private static PlayerMainController? s_CachedDispatcherPlayer;
        private static PlayerInputDispatcher? s_CachedDispatcher;

        public static Camera? ActiveCamera { get; private set; }

        public static Camera? GetActiveCamera()
        {
            if (ActiveCamera != null && ActiveCamera.isActiveAndEnabled)
                return ActiveCamera;

            return UpdateActiveCamera();
        }

        public static Camera? UpdateActiveCamera()
        {
            Camera? mainCam = Camera.main;
            if (mainCam != null && mainCam.isActiveAndEnabled)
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
                   cam.isActiveAndEnabled &&
                   cam.targetTexture == null &&
                   cam.name.IndexOf("UI", StringComparison.OrdinalIgnoreCase) < 0 &&
                   cam.name.IndexOf("Preview", StringComparison.OrdinalIgnoreCase) < 0;
        }

        public static void ClearCachedCamera()
        {
            ActiveCamera = null;
            Array.Clear(s_CameraBuffer, 0, s_CameraBuffer.Length);
            s_CachedPlayersManager = null;
            s_CachedWindowsHandler = null;
            s_CachedDispatcherPlayer = null;
            s_CachedDispatcher = null;
        }

        public static PlayerMainController? GetActivePlayer()
        {
            if (s_CachedPlayersManager == null)
            {
                s_CachedPlayersManager = Managers.GetManager<PlayersManager>();
            }
            return s_CachedPlayersManager != null ? s_CachedPlayersManager.GetActivePlayerController() : null;
        }

        public static PlayerInputDispatcher? GetActiveDispatcher()
        {
            var player = GetActivePlayer();
            if (player == null)
            {
                s_CachedDispatcherPlayer = null;
                s_CachedDispatcher = null;
                return null;
            }

            if (player != s_CachedDispatcherPlayer || s_CachedDispatcher == null)
            {
                s_CachedDispatcherPlayer = player;
                s_CachedDispatcher = player.GetComponent<PlayerInputDispatcher>();
            }

            return s_CachedDispatcher;
        }

        public static bool IsAnyWindowOrMenuOpen()
        {
            if (VRGameVersionWarning.IsOpen)
                return true;

            if (VRUpdateChangelogPopup.IsOpen)
                return true;

            if (VRSetupWizard.IsOpen)
                return true;

            if (VRUIManager.IsIntroScene)
                return true;

            if (s_CachedWindowsHandler == null)
            {
                s_CachedWindowsHandler = Managers.GetManager<WindowsHandler>();
            }

            if (s_CachedWindowsHandler != null && s_CachedWindowsHandler.GetHasUiOpen())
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

        public static bool TryRaycastClosestIgnoring(
            Vector3 origin,
            Vector3 direction,
            float maxDistance,
            int layerMask,
            Transform? ignoreRoot,
            RaycastHit[] hitBuffer,
            out RaycastHit bestHit,
            QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Ignore)
        {
            bestHit = default;
            int count = Physics.RaycastNonAlloc(origin, direction, hitBuffer, maxDistance, layerMask, triggerInteraction);
            if (count <= 0)
                return false;

            float minDist = float.MaxValue;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                var h = hitBuffer[i];
                if (h.collider == null)
                    continue;
                if (ignoreRoot != null && h.collider.transform.IsChildOf(ignoreRoot))
                    continue;

                if (h.distance < minDist)
                {
                    minDist = h.distance;
                    bestHit = h;
                    found = true;
                }
            }

            return found;
        }

        public static void ApplyMirroredLocalOffset(Transform target, Vector3 posOffset, Vector3 rotEulerOffset, float mirrorSign)
        {
            target.localPosition = new Vector3(mirrorSign * posOffset.x, posOffset.y, posOffset.z);
            target.localRotation = Quaternion.Euler(rotEulerOffset.x, mirrorSign * rotEulerOffset.y, mirrorSign * rotEulerOffset.z);
        }
    }
}
