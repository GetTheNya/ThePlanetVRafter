using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using BepInEx.Logging;
using SpaceCraft;

namespace ThePlanetVRafter.Diagnostics
{
    public static class SceneDiagnostics
    {
        public static void DumpScene(Scene scene, ManualLogSource log)
        {
            log.LogInfo($"========== [SceneDiagnostics] Dumping Scene: '{scene.name}' ==========");

            // 1. Cameras
            Camera[] allCameras = Camera.allCameras;
            log.LogInfo($"[SceneDiagnostics] Cameras count: {allCameras.Length}");
            foreach (var cam in allCameras)
            {
                if (cam == null) continue;
                log.LogInfo($"  Camera: '{cam.name}' | Tag: {cam.tag} | Enabled: {cam.enabled} | ClearFlags: {cam.clearFlags} | Depth: {cam.depth} | CullingMask: 0x{cam.cullingMask:X} | Near: {cam.nearClipPlane:F2} | Far: {cam.farClipPlane:F2} | Pos: {cam.transform.position} | Rot: {cam.transform.eulerAngles}");
            }

            // 2. Directional / Other Lights & RenderSettings
            log.LogInfo($"[SceneDiagnostics] RenderSettings: sun={(RenderSettings.sun != null ? RenderSettings.sun.name : "null")} | ambientMode={RenderSettings.ambientMode} | ambientLight={RenderSettings.ambientLight} | ambientSkyColor={RenderSettings.ambientSkyColor} | skybox={(RenderSettings.skybox != null ? RenderSettings.skybox.name : "null")}");

            Light[] lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            log.LogInfo($"[SceneDiagnostics] Lights count: {lights.Length}");
            foreach (var l in lights)
            {
                if (l == null) continue;
                log.LogInfo($"  Light: '{l.name}' | Type: {l.type} | Enabled: {l.enabled} | Intensity: {l.intensity} | Color: {l.color} | CullingMask: 0x{l.cullingMask:X} | Pos: {l.transform.position}");
            }

            // 3. SpacePlanetView & PlanetChanger
            var planetViews = Object.FindObjectsByType<SpacePlanetView>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            log.LogInfo($"[SceneDiagnostics] SpacePlanetView count: {planetViews.Length}");
            foreach (var pv in planetViews)
            {
                if (pv == null) continue;
                Camera? cam = Camera.main;
                float dist = cam != null ? Vector3.Distance(pv.transform.position, cam.transform.position) : -1f;
                log.LogInfo($"  SpacePlanetView: '{pv.name}' | Pos: {pv.transform.position} | LossyScale: {pv.transform.lossyScale} | DistToCam: {dist:F2}m");
            }

            var planetChangers = Object.FindObjectsByType<PlanetChanger>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            log.LogInfo($"[SceneDiagnostics] PlanetChanger count: {planetChangers.Length}");
            foreach (var pc in planetChangers)
            {
                if (pc == null) continue;
                Camera? cam = Camera.main;
                float dist = cam != null ? Vector3.Distance(pc.transform.position, cam.transform.position) : -1f;
                log.LogInfo($"  PlanetChanger: '{pc.name}' | Pos: {pc.transform.position} | LossyScale: {pc.transform.lossyScale} | DistToCam: {dist:F2}m");

                if (pc.planet != null)
                {
                    log.LogInfo($"    -> Planet MeshRenderer: '{pc.planet.name}' | Enabled: {pc.planet.enabled} | Bounds: {pc.planet.bounds}");
                    foreach (var mat in pc.planet.sharedMaterials)
                    {
                        if (mat != null)
                        {
                            log.LogInfo($"       Material: '{mat.name}' | Shader: '{mat.shader.name}' (isSupported: {mat.shader.isSupported}) | RenderQueue: {mat.renderQueue} | PassCount: {mat.passCount}");
                            log.LogInfo($"       Keywords: [{string.Join(", ", mat.shaderKeywords)}]");
                            
                            // Dump all shader properties
                            int propCount = mat.shader.GetPropertyCount();
                            for (int i = 0; i < propCount; i++)
                            {
                                string propName = mat.shader.GetPropertyName(i);
                                var propType = mat.shader.GetPropertyType(i);
                                string valStr = "";
                                try
                                {
                                    switch (propType)
                                    {
                                        case UnityEngine.Rendering.ShaderPropertyType.Color:
                                            valStr = mat.GetColor(propName).ToString();
                                            break;
                                        case UnityEngine.Rendering.ShaderPropertyType.Vector:
                                            valStr = mat.GetVector(propName).ToString();
                                            break;
                                        case UnityEngine.Rendering.ShaderPropertyType.Float:
                                        case UnityEngine.Rendering.ShaderPropertyType.Range:
                                            valStr = mat.GetFloat(propName).ToString("F3");
                                            break;
                                        case UnityEngine.Rendering.ShaderPropertyType.Texture:
                                            var tex = mat.GetTexture(propName);
                                            valStr = tex != null ? $"{tex.name} ({tex.width}x{tex.height})" : "null";
                                            break;
                                    }
                                }
                                catch { valStr = "<error reading>"; }
                                log.LogInfo($"          Prop: {propName} ({propType}) = {valStr}");
                            }
                        }
                    }
                }

                if (pc.atmosphere != null)
                {
                    log.LogInfo($"    -> Atmosphere MeshRenderer: '{pc.atmosphere.name}' | Enabled: {pc.atmosphere.enabled} | Bounds: {pc.atmosphere.bounds}");
                    foreach (var mat in pc.atmosphere.sharedMaterials)
                    {
                        if (mat != null)
                        {
                            log.LogInfo($"       Material: '{mat.name}' | Shader: '{mat.shader.name}' | RenderQueue: {mat.renderQueue}");
                        }
                    }
                }
            }

            // 4. SaveFilesSelector
            var selectors = Object.FindObjectsByType<SaveFilesSelector>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            log.LogInfo($"[SceneDiagnostics] SaveFilesSelector count: {selectors.Length}");
            foreach (var s in selectors)
            {
                if (s == null) continue;
                Camera? cam = Camera.main;
                float dist = cam != null ? Vector3.Distance(s.transform.position, cam.transform.position) : -1f;
                log.LogInfo($"  SaveFilesSelector: '{s.name}' | ActiveInHierarchy: {s.gameObject.activeInHierarchy} | Pos: {s.transform.position} | LocalPos: {s.transform.localPosition} | Scale: {s.transform.lossyScale} | DistToCam: {dist:F2}m");

                if (s.displayersContainer != null)
                {
                    log.LogInfo($"    -> displayersContainer: '{s.displayersContainer.name}' | ChildCount: {s.displayersContainer.transform.childCount} | Pos: {s.displayersContainer.transform.position} | LocalPos: {s.displayersContainer.transform.localPosition}");
                    for (int i = 0; i < s.displayersContainer.transform.childCount; i++)
                    {
                        var child = s.displayersContainer.transform.GetChild(i);
                        log.LogInfo($"       Child[{i}]: '{child.name}' | Active: {child.gameObject.activeSelf} | LocalPos: {child.localPosition} | LocalScale: {child.localScale}");
                    }
                }

                if (s.filesListContainer != null)
                {
                    log.LogInfo($"    -> filesListContainer: '{s.filesListContainer.name}' | Active: {s.filesListContainer.activeInHierarchy} | Pos: {s.filesListContainer.transform.position}");
                }
            }

            log.LogInfo("===================================================================");
        }
    }
}
