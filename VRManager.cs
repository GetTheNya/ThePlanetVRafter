using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using BepInEx.Logging;

namespace ThePlanetVRafter
{
    public static class VRManager
    {
        public static void CheckXRStatus(ManualLogSource log)
        {
            log.LogInfo("--- Checking Unity XR Status ---");

            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            log.LogInfo($"Discovered XR Display Subsystems: {displays.Count}");
            foreach (var display in displays)
            {
                log.LogInfo($" - Display Subsystem: {display.subsystemDescriptor?.id ?? "unknown"} (running: {display.running})");
            }

            var inputs = new List<XRInputSubsystem>();
            SubsystemManager.GetSubsystems(inputs);
            log.LogInfo($"Discovered XR Input Subsystems: {inputs.Count}");
            foreach (var input in inputs)
            {
                log.LogInfo($" - Input Subsystem: {input.subsystemDescriptor?.id ?? "unknown"} (running: {input.running})");
            }
            log.LogInfo("--------------------------------");
        }
    }
}
