using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Video;
using BepInEx.Logging;
using SpaceCraft;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.Diagnostics
{
#if DEBUG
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

            // 5. Canvases
            var canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            log.LogInfo($"[SceneDiagnostics] Canvases count: {canvases.Length}");
            foreach (var c in canvases)
            {
                if (c == null) continue;

                string layerName = LayerMask.LayerToName(c.gameObject.layer);
                string layerStr = string.IsNullOrEmpty(layerName) ? c.gameObject.layer.ToString() : $"{layerName} ({c.gameObject.layer})";

                var handler = c.GetComponent<VRCanvasHandler>();
                bool isHud = handler != null ? handler.IsHud : VRCanvasHandler.CheckIsHud(c);

                int activeChildren = 0;
                Transform ct = c.transform;
                for (int i = 0; i < ct.childCount; i++)
                {
                    if (ct.GetChild(i).gameObject.activeSelf)
                        activeChildren++;
                }

                log.LogInfo($"  Canvas: '{c.name}' | Layer: {layerStr} | Enabled: {c.enabled} | RenderMode: {c.renderMode} | SortingOrder: {c.sortingOrder} | IsHud: {isHud} | ActiveChildren: {activeChildren} | Pos: {c.transform.position}");
            }

            // 6. VideoPlayers
            var videoPlayers = Object.FindObjectsByType<VideoPlayer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            log.LogInfo($"[SceneDiagnostics] VideoPlayers count: {videoPlayers.Length}");
            foreach (var vp in videoPlayers)
            {
                if (vp == null) continue;

                string layerName = LayerMask.LayerToName(vp.gameObject.layer);
                string layerStr = string.IsNullOrEmpty(layerName) ? vp.gameObject.layer.ToString() : $"{layerName} ({vp.gameObject.layer})";
                string clipName = vp.clip != null ? vp.clip.name : (string.IsNullOrEmpty(vp.url) ? "none" : vp.url);
                string target = vp.renderMode switch
                {
                    VideoRenderMode.CameraFarPlane or VideoRenderMode.CameraNearPlane => $"targetCamera={(vp.targetCamera != null ? vp.targetCamera.name : "null")}",
                    VideoRenderMode.RenderTexture => $"targetTexture={(vp.targetTexture != null ? vp.targetTexture.name : "null")}",
                    VideoRenderMode.MaterialOverride => $"targetRenderer={(vp.targetMaterialRenderer != null ? vp.targetMaterialRenderer.name : "null")}",
                    _ => ""
                };
                string targetStr = string.IsNullOrEmpty(target) ? "" : $" | {target}";

                log.LogInfo($"  VideoPlayer: '{vp.name}' | Layer: {layerStr} | Enabled: {vp.enabled} | IsPlaying: {vp.isPlaying} | RenderMode: {vp.renderMode}{targetStr} | Clip: '{clipName}' | Pos: {vp.transform.position}");
            }

            // 7. Generic_R Controller Diagnostics
            var ctrl = GameObject.Find("Generic_R");
            if (ctrl != null)
            {
                foreach (var r in ctrl.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        log.LogInfo($"[CtrlDiag] '{r.name}' | Layer={r.gameObject.layer} | SortOrder={r.sortingOrder} | Mat='{m.name}' | Shader='{m.shader.name}' | Queue={m.renderQueue} | RenderType='{m.GetTag("RenderType", false)}' | Surf={(m.HasProperty("_Surface") ? m.GetFloat("_Surface") : -1)} | Src={(m.HasProperty("_SrcBlend") ? m.GetInt("_SrcBlend") : -1)} | Dst={(m.HasProperty("_DstBlend") ? m.GetInt("_DstBlend") : -1)} | ZWrite={(m.HasProperty("_ZWrite") ? m.GetInt("_ZWrite") : -1)} | BaseColor={(m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").ToString() : "none")}");
                    }
                }
            }

            log.LogInfo("===================================================================");
        }
    }
#endif
}
