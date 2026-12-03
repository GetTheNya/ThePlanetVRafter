#if DEBUG
using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.XR;

namespace ThePlanetVRafter.Diagnostics
{
    public static class VRDeviceDiagnostics
    {
        private static bool s_HasLoggedDevices;

        public static IEnumerator LogAfterDelay(ManualLogSource? log, float delaySeconds = 2.0f)
        {
            yield return new WaitForSeconds(delaySeconds);
            LogAllDevices(log);
        }

        public static void LogAllDevices(ManualLogSource? log)
        {
            if (s_HasLoggedDevices || log == null)
                return;

            s_HasLoggedDevices = true;

            var devices = new List<InputDevice>();
            InputDevices.GetDevices(devices);
            log.LogDebug($"[VRDeviceDiagnostics] Discovered {devices.Count} InputDevices via UnityEngine.XR.InputDevices:");
            for (int i = 0; i < devices.Count; i++)
            {
                var d = devices[i];
                log.LogDebug($"  [{i}] '{d.name}' | Role: {d.characteristics} | Valid: {d.isValid} | Manufacturer: '{d.manufacturer}' | Serial: '{d.serialNumber}'");
            }

            var nodeStates = new List<XRNodeState>();
            InputTracking.GetNodeStates(nodeStates);
            log.LogDebug($"[VRDeviceDiagnostics] Discovered {nodeStates.Count} XRNodeStates via InputTracking:");
            for (int i = 0; i < nodeStates.Count; i++)
            {
                var ns = nodeStates[i];
                log.LogDebug($"  [{i}] Node: {ns.nodeType} | Tracked: {ns.tracked}");
            }

            try
            {
                var isDevices = UnityEngine.InputSystem.InputSystem.devices;
                log.LogDebug($"[VRDeviceDiagnostics] Discovered {isDevices.Count} InputSystem devices:");
                for (int i = 0; i < isDevices.Count; i++)
                {
                    var d = isDevices[i];
                    log.LogDebug($"  [{i}] Device: '{d.name}' | Layout: '{d.layout}' | Id: {d.deviceId} | Enabled: {d.enabled}");
                }
            }
            catch (Exception ex)
            {
                log.LogDebug($"[VRDeviceDiagnostics] Could not enumerate InputSystem devices: {ex.Message}");
            }
        }
    }
}
#endif
