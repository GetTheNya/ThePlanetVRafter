using System;
using System.Reflection;
using System.Text;
using BepInEx.Logging;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

namespace ThePlanetVRafter.Diagnostics
{
    public static class OpenXRDiagnostics
    {
        public static void DumpOpenXR(ManualLogSource log)
        {
            log.LogInfo("========== [OpenXRDiagnostics] Dumping OpenXR Types & Features ==========");

            var asm = typeof(OpenXRSettings).Assembly;
            log.LogInfo($"Assembly: {asm.FullName}");

            foreach (var type in asm.GetTypes())
            {
                if (type.IsAbstract && !type.IsSealed) // abstract classes
                {
                    log.LogInfo($"  [Abstract] {type.FullName}");
                }
                else
                {
                    log.LogInfo($"  [Type] {type.FullName}");
                }

                if (typeof(OpenXRFeature).IsAssignableFrom(type) || type.Name.Contains("Action") || type.Name.Contains("Config") || type.Name.Contains("Profile"))
                {
                    foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        log.LogInfo($"     -> {member.MemberType} {member.Name}");
                    }
                }
            }

            if (OpenXRSettings.Instance != null)
            {
                var features = OpenXRSettings.Instance.GetFeatures();
                log.LogInfo($"OpenXRSettings.Instance.GetFeatures() Count: {features?.Length ?? 0}");
                if (features != null)
                {
                    foreach (var f in features)
                    {
                        if (f == null) continue;
                        log.LogInfo($"  Feature instance: '{f.name}' | Type: {f.GetType().FullName} | Enabled: {f.enabled}");
                    }
                }
            }
        }
    }
}
