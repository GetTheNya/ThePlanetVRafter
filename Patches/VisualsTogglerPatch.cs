using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using SpaceCraft;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Patches VisualsToggler.Start to safely resolve the first-person body/hand GameObjects
    /// under the VR camera hierarchy without throwing NullReferenceException.
    /// In vanilla, VisualsToggler hardcoded 'transform.Find("Camera/Body")', which broke
    /// and crashed world loading once Camera was wrapped under VRCameraRig.
    /// </summary>
    [HarmonyPatch(typeof(VisualsToggler), "Start")]
    public static class VisualsTogglerPatch
    {
        private static readonly FieldInfo? s_HandObjectsField = typeof(VisualsToggler).GetField("_handObjectsToHide", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo? s_NameVisField = typeof(VisualsToggler).GetField("_nameVisibility", BindingFlags.NonPublic | BindingFlags.Instance);
        private static bool s_LoggedReflectionWarning;

        public static bool Prefix(VisualsToggler __instance)
        {
            if (!s_LoggedReflectionWarning && (s_HandObjectsField == null || s_NameVisField == null))
            {
                s_LoggedReflectionWarning = true;
                Plugin.Logger.LogWarning($"[VisualsTogglerPatch] Reflection field not found: _handObjectsToHide={s_HandObjectsField != null}, _nameVisibility={s_NameVisField != null}");
            }

            var playersManager = Managers.GetManager<PlayersManager>();
            if (playersManager == null)
                return true;

            playersManager.RegisterToLocalPlayerStarted(delegate
            {
                if (__instance == null) return;

                try
                {
                    var activePlayer = playersManager.GetActivePlayerController();
                    if (activePlayer == null)
                        return;

                    // 1. Try standard path
                    Transform? bodyTransform = activePlayer.transform.Find("Camera/Body");

                    // 2. Try under VRCameraRig
                    if (bodyTransform == null)
                    {
                        bodyTransform = activePlayer.transform.Find("VRCameraRig/Camera/Body");
                    }

                    // 3. Fallback: Search all children under player for "Body"
                    if (bodyTransform == null)
                    {
                        foreach (var t in activePlayer.GetComponentsInChildren<Transform>(true))
                        {
                            if (t.name == "Body")
                            {
                                bodyTransform = t;
                                break;
                            }
                        }
                    }

                    if (bodyTransform != null)
                    {
                        s_HandObjectsField?.SetValue(__instance, bodyTransform.gameObject);
                        Plugin.Logger.LogInfo($"[VisualsTogglerPatch] Successfully bound _handObjectsToHide to '{bodyTransform.name}'");
                    }
                    else
                    {
                        Plugin.Logger.LogWarning("[VisualsTogglerPatch] 'Body' transform not found under active player; skipping hand toggle binding safely.");
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Logger.LogError($"[VisualsTogglerPatch] Error resolving hand objects: {ex.Message}");
                }
            });

            playersManager.RegisterToPlayerStarted(delegate (PlayerMainController player)
            {
                if (__instance == null) return;

                try
                {
                    bool nameVis = s_NameVisField != null ? (bool)s_NameVisField.GetValue(__instance) : true;
                    player.SetNameVisibility(nameVis);
                }
                catch {}
            });

            MachineBeaconUpdater.HideBeacons = false;
            TextWorldDisplayer.HideText = false;

            return false; // Skip original method
        }
    }
}
