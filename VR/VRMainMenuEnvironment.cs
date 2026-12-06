using System;
using System.Collections.Generic;
using BepInEx.Logging;
using SpaceCraft;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Procedural 360-degree atmospheric dome, starfield, horizon dust haze, distant
    /// Sentinel orbital station + crescent moon, sci-fi deck platform under foot height,
    /// and stand-synced holographic console pedestal for the VR Main Menu.
    /// Renders cleanly behind vanilla SpacePlanetView (queue <= 2870) and below VR UI (queue <= 3125).
    /// </summary>
    [DefaultExecutionOrder(15)]
    public class VRMainMenuEnvironment : MonoBehaviour
    {
        private const int QueueOpaqueMoon = 2050;
        private const int QueueOpaqueStation = 2060;
        private const int QueueOpaqueDeck = 2100;
        private const int QueueOpaqueConsole = 2110;
        private const int QueueSkyDome = 2800;
        private const int QueueStarfield = 2820;
        private const int QueueComets = 2845;
        private const int QueueCometHeads = 2846;
        private const int QueueStationGlow = 2870;
        private const int QueueHorizonHaze = 3040;
        private const int QueueDustParticles = 3080;
        private const int QueueDeckAccents = 3115;
        private const int QueueDeckRim = 3120;
        private const int QueueHoloBeam = 3125;

        private const float DeckRadius = 4.25f;
        private const float FallbackEyeToFloor = 1.62f;

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private struct CometOrbit
        {
            public Transform Root;
            public GameObject RootGo;
            public Vector3 AxisX;
            public Vector3 AxisY;
            public float Radius;
            public float Phase;
            public float SpeedRadPerSec;
            public float BaseScale;
            public bool IsVisible;
        }

        private static readonly List<GameObject> s_RootObjects = new List<GameObject>(32);

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRMainMenuEnvironment? _instance;

        private readonly List<Mesh> _ownedMeshes = new List<Mesh>(32);
        private readonly List<Texture2D> _ownedTextures = new List<Texture2D>(12);
        private readonly List<Material> _ownedMaterials = new List<Material>(24);
        private readonly List<CometOrbit> _comets = new List<CometOrbit>(12);

        private GameObject? _envRoot;
        private Transform? _skyGroup;
        private Transform? _landmarksGroup;
        private Transform? _deckGroup;
        private Transform? _consoleGroup;
        private Transform? _dustLayerA;
        private Transform? _dustLayerB;
        private Material? _stationBeaconMat;

        private bool _builtForCurrentIntro;
        private bool _floorDirty = true;
        private bool _consoleDirty = true;
        private float _suppressRecheckTimer;
        private float _deckBaseX;
        private float _deckBaseZ;
        private float _floorY;
        private float _lastConsoleMenuDist = -1f;
        private float _beaconPhase;
        private float _dustPhase;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRMainMenuEnvironment");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRMainMenuEnvironment>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRMainMenuEnvironment] Initialized procedural 360 Main Menu environment.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.DestroyEnvironment();
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        public static void RefreshFloorHeight()
        {
            if (_instance != null)
            {
                _instance._floorDirty = true;
                _instance._consoleDirty = true;
            }
        }

        private void InitInternal()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            VRMenuAnchorManager.OnStandAnchorChanged += HandleStandAnchorChanged;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            VRMenuAnchorManager.OnStandAnchorChanged -= HandleStandAnchorChanged;
            DestroyEnvironment();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                DestroyEnvironment();
            }
        }

        private void HandleStandAnchorChanged()
        {
            _floorDirty = true;
            _consoleDirty = true;
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            if (!VRUIManager.IsIntroScene)
            {
                if (_builtForCurrentIntro)
                {
                    DestroyEnvironment();
                }
                return;
            }

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam == null)
                return;

            if (!_builtForCurrentIntro)
            {
                BuildEnvironment(cam);
            }

            if (_envRoot == null)
                return;

            if (_suppressRecheckTimer > 0f)
            {
                _suppressRecheckTimer -= Time.unscaledDeltaTime;
                if (_suppressRecheckTimer <= 0f)
                {
                    SuppressVanillaIntroObjects();
                }
            }

            bool hideForVideo = VRCanvasHandler.IsVideoPlaying;
            if (_envRoot.activeSelf == hideForVideo)
            {
                _envRoot.SetActive(!hideForVideo);
            }
            if (hideForVideo)
                return;

            if (_skyGroup != null)
            {
                _skyGroup.position = cam.transform.position;
            }

            UpdateComets(Time.unscaledDeltaTime);

            if (_floorDirty)
            {
                UpdateFloorHeight(cam);
            }

            float menuDist = VRConfig.MenuDistance != null ? VRConfig.MenuDistance.Value : 1.85f;
            if (_consoleDirty || !Mathf.Approximately(menuDist, _lastConsoleMenuDist))
            {
                _lastConsoleMenuDist = menuDist;
                UpdateConsolePose(cam, menuDist);
            }

            if (_stationBeaconMat != null)
            {
                _beaconPhase += Time.unscaledDeltaTime * 2.1f;
                float pulse = 0.45f + 0.55f * (0.5f + 0.5f * Mathf.Sin(_beaconPhase));
                Color beaconCol = new Color(0.28f, 0.90f, 1.0f, pulse);
                if (_stationBeaconMat.HasProperty(ColorId)) _stationBeaconMat.SetColor(ColorId, beaconCol);
                if (_stationBeaconMat.HasProperty(BaseColorId)) _stationBeaconMat.SetColor(BaseColorId, beaconCol);
            }

            if (_dustLayerA != null && _dustLayerB != null)
            {
                _dustPhase += Time.unscaledDeltaTime * 0.22f;
                _dustLayerA.localPosition = new Vector3(
                    Mathf.Sin(_dustPhase * 0.7f) * 0.35f,
                    1.65f + Mathf.Sin(_dustPhase * 1.1f) * 0.16f,
                    Mathf.Cos(_dustPhase * 0.5f) * 0.35f);
                _dustLayerA.localRotation = Quaternion.Euler(0f, _dustPhase * 2.6f, 0f);

                _dustLayerB.localPosition = new Vector3(
                    Mathf.Cos(_dustPhase * 0.6f) * 0.42f,
                    1.85f + Mathf.Cos(_dustPhase * 0.9f) * 0.18f,
                    Mathf.Sin(_dustPhase * 0.8f) * 0.42f);
                _dustLayerB.localRotation = Quaternion.Euler(0f, -_dustPhase * 1.9f, 0f);
            }
        }

        // =====================================================================
        // BUILD & TEARDOWN
        // =====================================================================

        private void BuildEnvironment(Camera cam)
        {
            DestroyEnvironment();

            _builtForCurrentIntro = true;
            _floorDirty = true;
            _consoleDirty = true;
            _suppressRecheckTimer = 1.0f;

            SuppressVanillaIntroObjects();

            if (cam.farClipPlane < 650f)
            {
                cam.farClipPlane = 650f;
            }

            // Detect vanilla planet direction & distance so distant landmarks sit cleanly to the sides
            Vector3 planetDir = cam.transform.forward;
            float planetDist = 80f;
            var planetView = FindFirstObjectByType<SpacePlanetView>();
            if (planetView != null && planetView.planetContainer != null)
            {
                Vector3 toPlanet = planetView.planetContainer.transform.position - cam.transform.position;
                if (toPlanet.sqrMagnitude > 4f)
                {
                    planetDist = toPlanet.magnitude;
                    Vector3 flat = new Vector3(toPlanet.x, 0f, toPlanet.z);
                    if (flat.sqrMagnitude > 0.01f)
                    {
                        planetDir = flat.normalized;
                    }
                }
            }
            else
            {
                planetDir = new Vector3(planetDir.x, 0f, planetDir.z);
                planetDir = planetDir.sqrMagnitude > 0.01f ? planetDir.normalized : Vector3.forward;
            }

            float skyRadius = Mathf.Clamp(Mathf.Max(planetDist * 1.8f, 340f), 340f, cam.farClipPlane * 0.82f);
            Vector3 sunAzimuthDir = (Quaternion.Euler(0f, -46f, 0f) * planetDir).normalized;

            Transform? rig = VRCameraController.ActiveRig;
            Vector3 deckCenterBase = rig != null ? rig.position : cam.transform.position;
            _deckBaseX = deckCenterBase.x;
            _deckBaseZ = deckCenterBase.z;

            _envRoot = new GameObject("VRMainMenuEnvironment_Root");
            _envRoot.layer = 0; // Default layer: hidden automatically during Cinema Mode video playback

            Shader? unlitOpaqueShader = VRShaderFixup.FindShader(
                "Universal Render Pipeline/Unlit",
                "Universal Render Pipeline/Simple Lit",
                "Unlit/Texture",
                "Sprites/Default");
            Shader? transparentShader = VRShaderFixup.FindShader(
                "Sprites/Default",
                "UI/Default",
                "Universal Render Pipeline/Unlit");

            if (transparentShader == null || unlitOpaqueShader == null)
            {
                _log?.LogWarning("[VRMainMenuEnvironment] Required shaders unavailable; skipping 360 menu environment.");
                return;
            }

            // 1. Sky Dome + Starfield + 360 Comets (centered on camera every frame)
            _skyGroup = new GameObject("SkyGroup").transform;
            _skyGroup.SetParent(_envRoot.transform, false);
            _skyGroup.position = cam.transform.position;
            BuildSkyDome(_skyGroup, transparentShader, skyRadius, sunAzimuthDir);
            BuildStarfield(_skyGroup, transparentShader, skyRadius * 0.94f);
            Build360Comets(_skyGroup, transparentShader, skyRadius);

            // 2. Distant Horizon Landmarks + Radial Dust Skirt (anchored around player base)
            _landmarksGroup = new GameObject("LandmarksGroup").transform;
            _landmarksGroup.SetParent(_envRoot.transform, false);
            _landmarksGroup.position = new Vector3(_deckBaseX, cam.transform.position.y, _deckBaseZ);
            BuildDistantMoon(_landmarksGroup, unlitOpaqueShader, planetDir);
            BuildOrbitalStation(_landmarksGroup, unlitOpaqueShader, transparentShader, planetDir);
            BuildHorizonHaze(_landmarksGroup, transparentShader);

            // 3. Sci-Fi Floor Deck + Ambient Dust Particles
            _deckGroup = new GameObject("DeckGroup").transform;
            _deckGroup.SetParent(_envRoot.transform, false);
            BuildDeckPlatform(_deckGroup, unlitOpaqueShader, transparentShader);
            BuildAmbientDust(_deckGroup, transparentShader);

            // 4. Holographic Console Pedestal synced to Main Menu Stand Anchor
            _consoleGroup = new GameObject("ConsolePedestal").transform;
            _consoleGroup.SetParent(_envRoot.transform, false);
            BuildConsolePedestal(_consoleGroup, unlitOpaqueShader, transparentShader);

            UpdateFloorHeight(cam);
            UpdateConsolePose(cam, VRConfig.MenuDistance != null ? VRConfig.MenuDistance.Value : 1.85f);

            _log?.LogInfo($"[VRMainMenuEnvironment] Built 360 menu environment (skyRadius={skyRadius:F0}m, floorY={_floorY:F2}m).");
        }

        private void DestroyEnvironment()
        {
            _builtForCurrentIntro = false;
            _floorDirty = true;
            _consoleDirty = true;
            _suppressRecheckTimer = 0f;
            _lastConsoleMenuDist = -1f;
            _comets.Clear();

            if (_envRoot != null)
            {
                Destroy(_envRoot);
                _envRoot = null;
            }
            _skyGroup = null;
            _landmarksGroup = null;
            _deckGroup = null;
            _consoleGroup = null;
            _dustLayerA = null;
            _dustLayerB = null;
            _stationBeaconMat = null;

            for (int i = 0; i < _ownedMeshes.Count; i++)
            {
                if (_ownedMeshes[i] != null) Destroy(_ownedMeshes[i]);
            }
            _ownedMeshes.Clear();

            for (int i = 0; i < _ownedMaterials.Count; i++)
            {
                if (_ownedMaterials[i] != null) Destroy(_ownedMaterials[i]);
            }
            _ownedMaterials.Clear();

            for (int i = 0; i < _ownedTextures.Count; i++)
            {
                if (_ownedTextures[i] != null) Destroy(_ownedTextures[i]);
            }
            _ownedTextures.Clear();
        }

        // =====================================================================
        // FLOOR & CONSOLE SYNC
        // =====================================================================

        private void UpdateFloorHeight(Camera cam)
        {
            _floorDirty = false;
            float fallbackOffset = VRConfig.PlayerHeight != null
                ? Mathf.Clamp(VRConfig.PlayerHeight.Value - 0.12f, 0.90f, 2.05f)
                : FallbackEyeToFloor;

            Transform? rig = VRCameraController.ActiveRig;
            if (VRManager.IsFloorOriginActive &&
                rig != null &&
                VRHeadTracker.IsAnyPoseStable &&
                Mathf.Abs(cam.transform.localPosition.y) >= 0.25f)
            {
                _floorY = rig.position.y;
            }
            else
            {
                float eyeY = VRMenuAnchorManager.TryGetStandAnchor(out Vector3 standOrig, out _, out _)
                    ? standOrig.y
                    : cam.transform.position.y;
                _floorY = eyeY - fallbackOffset;
            }

            if (_deckGroup != null)
            {
                _deckGroup.position = new Vector3(_deckBaseX, _floorY, _deckBaseZ);
            }
        }

        private void UpdateConsolePose(Camera cam, float menuDistance)
        {
            if (_consoleGroup == null)
                return;

            _consoleDirty = false;

            Vector3 origin;
            Vector3 forward;
            if (VRMenuAnchorManager.TryGetStandAnchor(out origin, out forward, out _))
            {
                // Aligned to locked Main Menu stand
            }
            else
            {
                origin = cam.transform.position;
                forward = VRMenuAnchorManager.ComputeHorizonForward(cam);
            }

            float consoleDist = Mathf.Clamp(menuDistance * 0.68f, 0.90f, 1.50f);
            Vector3 consolePos = new Vector3(
                origin.x + forward.x * consoleDist,
                _floorY,
                origin.z + forward.z * consoleDist);

            // Clamp slightly within deck rim
            Vector2 rel = new Vector2(consolePos.x - _deckBaseX, consolePos.z - _deckBaseZ);
            float maxR = DeckRadius - 0.55f;
            if (rel.sqrMagnitude > maxR * maxR)
            {
                rel = rel.normalized * maxR;
                consolePos.x = _deckBaseX + rel.x;
                consolePos.z = _deckBaseZ + rel.y;
            }

            float standHeight = Mathf.Max(0.95f, origin.y - _floorY);
            float pedestalHeightScale = Mathf.Clamp((standHeight * 0.54f) / 0.86f, 0.72f, 1.15f);

            _consoleGroup.position = consolePos;
            _consoleGroup.rotation = Quaternion.LookRotation(forward, Vector3.up);
            _consoleGroup.localScale = new Vector3(1f, pedestalHeightScale, 1f);
        }

        // =====================================================================
        // PROCEDURAL ELEMENTS
        // =====================================================================

        private void BuildSkyDome(Transform parent, Shader transparentShader, float radius, Vector3 sunDir)
        {
            const int lonSegments = 40;
            const int latSegments = 22;

            var mesh = new Mesh
            {
                name = "VRMenu_SkyDome",
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            int vertCount = (latSegments + 1) * (lonSegments + 1);
            var verts = new Vector3[vertCount];
            var colors = new Color[vertCount];
            var tris = new int[latSegments * lonSegments * 6];

            Color colZenith = new Color(0.010f, 0.016f, 0.036f, 1f);
            Color colMidSky = new Color(0.068f, 0.044f, 0.072f, 1f);
            Color colHorizon = new Color(0.245f, 0.098f, 0.056f, 1f);
            Color colNadir = new Color(0.014f, 0.014f, 0.024f, 1f);
            Color colSolarBoost = new Color(0.18f, 0.08f, 0.02f, 0f);

            int idx = 0;
            for (int lat = 0; lat <= latSegments; lat++)
            {
                float v = (float)lat / latSegments; // 0 bottom -> 1 top
                float phi = (v - 0.5f) * Mathf.PI;
                float cosPhi = Mathf.Cos(phi);
                float sinPhi = Mathf.Sin(phi);

                for (int lon = 0; lon <= lonSegments; lon++)
                {
                    float u = (float)lon / lonSegments;
                    float theta = u * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(cosPhi * Mathf.Sin(theta), sinPhi, cosPhi * Mathf.Cos(theta));
                    verts[idx] = dir * radius;

                    Color baseCol;
                    if (sinPhi >= 0f)
                    {
                        if (sinPhi < 0.16f)
                        {
                            float t = Mathf.SmoothStep(0f, 1f, sinPhi / 0.16f);
                            baseCol = Color.Lerp(colHorizon, colMidSky, t);
                        }
                        else
                        {
                            float t = Mathf.SmoothStep(0f, 1f, (sinPhi - 0.16f) / 0.84f);
                            baseCol = Color.Lerp(colMidSky, colZenith, t);
                        }
                    }
                    else
                    {
                        float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(-sinPhi / 0.24f));
                        baseCol = Color.Lerp(colHorizon, colNadir, t);
                    }

                    // Warm Martian solar horizon glow on one side
                    Vector3 horizDir = new Vector3(dir.x, 0f, dir.z);
                    float sunAlign = horizDir.sqrMagnitude > 0.001f
                        ? Mathf.Max(0f, Vector3.Dot(horizDir.normalized, sunDir))
                        : 0f;
                    float bandWeight = Mathf.Exp(-Mathf.Abs(sinPhi - 0.02f) * 9.5f);
                    float glow = Mathf.Pow(sunAlign, 3f) * bandWeight;

                    colors[idx] = baseCol + colSolarBoost * glow;
                    colors[idx].a = 1f;
                    idx++;
                }
            }

            int ti = 0;
            int stride = lonSegments + 1;
            for (int lat = 0; lat < latSegments; lat++)
            {
                for (int lon = 0; lon < lonSegments; lon++)
                {
                    int i0 = lat * stride + lon;
                    int i1 = i0 + 1;
                    int i2 = i0 + stride;
                    int i3 = i2 + 1;

                    // Inward-facing winding (viewed from inside sky dome)
                    tris[ti++] = i0; tris[ti++] = i2; tris[ti++] = i1;
                    tris[ti++] = i1; tris[ti++] = i2; tris[ti++] = i3;
                }
            }

            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            var mat = CreateColorMat(transparentShader, Color.white, QueueSkyDome);
            CreateMeshObject("SkyDome", parent, mesh, mat);
        }

        private void BuildStarfield(Transform parent, Shader transparentShader, float radius)
        {
            const int starCount = 720;
            var mesh = new Mesh
            {
                name = "VRMenu_Starfield",
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            var verts = new Vector3[starCount * 4];
            var colors = new Color[starCount * 4];
            var tris = new int[starCount * 6];

            var rng = new System.Random(2049);
            int placed = 0;
            for (int attempt = 0; attempt < starCount * 4 && placed < starCount; attempt++)
            {
                // Bias mostly above horizon (-0.18..1.0) so zenith looks rich
                float y = -0.18f + 1.18f * Mathf.Pow((float)rng.NextDouble(), 0.72f);
                if (Mathf.Abs(y) < 0.055f)
                    continue; // Avoid harsh cutoff right inside horizon dust band

                float rHoriz = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
                float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
                Vector3 dir = new Vector3(rHoriz * Mathf.Cos(angle), y, rHoriz * Mathf.Sin(angle)).normalized;

                float horizonFade = Mathf.SmoothStep(0.055f, 0.24f, Mathf.Abs(dir.y));
                if (dir.y < 0f) horizonFade *= 0.45f;

                Vector3 right = Vector3.Cross(dir, Vector3.up);
                if (right.sqrMagnitude < 0.001f) right = Vector3.right;
                right.Normalize();
                Vector3 up = Vector3.Cross(right, dir).normalized;

                float size = radius * (0.0018f + 0.0028f * Mathf.Pow((float)rng.NextDouble(), 2.2f));
                Vector3 center = dir * radius;

                Color tint;
                double hueRoll = rng.NextDouble();
                if (hueRoll < 0.25) tint = new Color(0.68f, 0.86f, 1.0f, 1f);
                else if (hueRoll < 0.42) tint = new Color(1.0f, 0.85f, 0.68f, 1f);
                else tint = new Color(0.95f, 0.97f, 1.0f, 1f);

                tint.a = (0.45f + 0.55f * (float)rng.NextDouble()) * horizonFade;

                int vBase = placed * 4;
                verts[vBase + 0] = center - right * size - up * size;
                verts[vBase + 1] = center + right * size - up * size;
                verts[vBase + 2] = center + right * size + up * size;
                verts[vBase + 3] = center - right * size + up * size;

                colors[vBase + 0] = tint;
                colors[vBase + 1] = tint;
                colors[vBase + 2] = tint;
                colors[vBase + 3] = tint;

                int tBase = placed * 6;
                tris[tBase + 0] = vBase + 0; tris[tBase + 1] = vBase + 1; tris[tBase + 2] = vBase + 2;
                tris[tBase + 3] = vBase + 0; tris[tBase + 4] = vBase + 2; tris[tBase + 5] = vBase + 3;
                placed++;
            }

            Array.Resize(ref verts, placed * 4);
            Array.Resize(ref colors, placed * 4);
            Array.Resize(ref tris, placed * 6);

            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            var mat = CreateColorMat(transparentShader, Color.white, QueueStarfield);
            CreateMeshObject("Starfield", parent, mesh, mat);
        }

        private void BuildDistantMoon(Transform parent, Shader opaqueShader, Vector3 planetDir)
        {
            Vector3 moonDir = (Quaternion.Euler(-21f, -132f, 0f) * planetDir).normalized;

            var tex = new Texture2D(128, 64, TextureFormat.RGBA32, true)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            _ownedTextures.Add(tex);

            var rng = new System.Random(773);
            var noise = new float[128 * 64];
            for (int i = 0; i < noise.Length; i++)
            {
                noise[i] = 0.82f + 0.36f * (float)rng.NextDouble();
            }

            var pixels = new Color[128 * 64];
            for (int y = 0; y < 64; y++)
            {
                float lat = (y / 63f - 0.5f) * Mathf.PI;
                for (int x = 0; x < 128; x++)
                {
                    float lon = (x / 128f) * Mathf.PI * 2f;
                    Vector3 n = new Vector3(
                        Mathf.Cos(lat) * Mathf.Sin(lon),
                        Mathf.Sin(lat),
                        Mathf.Cos(lat) * Mathf.Cos(lon));

                    // Warm Martian crescent lighting from front-left solar azimuth
                    float ndl = Mathf.Clamp01(Vector3.Dot(n, new Vector3(-0.62f, 0.34f, 0.70f).normalized) * 1.15f);
                    float grain = noise[y * 128 + x];
                    Color night = new Color(0.045f, 0.040f, 0.068f, 1f);
                    Color lit = new Color(0.82f, 0.58f, 0.44f, 1f) * grain;
                    pixels[y * 128 + x] = Color.Lerp(night, lit, Mathf.Pow(ndl, 0.85f));
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(true, true);

            Mesh sphereMesh = BuildUvSphereMesh("VRMenu_DistantMoon", radius: 11.5f, lonSegments: 24, latSegments: 14);
            var mat = CreateTexturedOpaqueMat(opaqueShader, tex, Color.white, QueueOpaqueMoon);
            var moonGo = CreateMeshObject("DistantMoon", parent, sphereMesh, mat);
            moonGo.transform.localPosition = moonDir * 165f;
        }

        private void BuildOrbitalStation(Transform parent, Shader opaqueShader, Shader transparentShader, Vector3 planetDir)
        {
            Vector3 stationDir = (Quaternion.Euler(-15f, 108f, 0f) * planetDir).normalized;

            var stationRoot = new GameObject("SentinelOrbitalStation");
            stationRoot.transform.SetParent(parent, false);
            stationRoot.transform.localPosition = stationDir * 118f;
            stationRoot.transform.localRotation = Quaternion.LookRotation(-stationDir, Vector3.up) * Quaternion.Euler(14f, -22f, -11f);

            var hullMat = CreateTexturedOpaqueMat(opaqueShader, Texture2D.whiteTexture, new Color(0.14f, 0.19f, 0.26f, 1f), QueueOpaqueStation);
            var wingTex = BuildSolarWingTexture();
            var wingMat = CreateTexturedOpaqueMat(opaqueShader, wingTex, new Color(0.85f, 0.92f, 1.0f, 1f), QueueOpaqueStation + 1);
            var glowMat = CreateColorMat(transparentShader, new Color(0.28f, 0.88f, 1.0f, 0.92f), QueueStationGlow);
            _stationBeaconMat = CreateColorMat(transparentShader, new Color(0.28f, 0.90f, 1.0f, 1f), QueueStationGlow + 1);

            Mesh boxMesh = BuildBoxMesh("VRMenu_StationBox");
            Mesh cylMesh = BuildCylinderMesh("VRMenu_StationCyl", radiusTop: 1f, radiusBot: 1f, height: 1f, segments: 12);

            // Central spine
            var spine = CreateMeshObject("Spine", stationRoot.transform, cylMesh, hullMat);
            spine.transform.localScale = new Vector3(0.75f, 5.2f, 0.75f);

            // Habitat torus/rings approximated as sleek flat cylinders
            var ringUpper = CreateMeshObject("RingUpper", stationRoot.transform, cylMesh, hullMat);
            ringUpper.transform.localPosition = new Vector3(0f, 1.15f, 0f);
            ringUpper.transform.localScale = new Vector3(2.4f, 0.48f, 2.4f);

            var ringLower = CreateMeshObject("RingLower", stationRoot.transform, cylMesh, hullMat);
            ringLower.transform.localPosition = new Vector3(0f, -1.25f, 0f);
            ringLower.transform.localScale = new Vector3(1.85f, 0.55f, 1.85f);

            // 4 symmetrical solar arrays
            CreateSolarWingPair(stationRoot.transform, boxMesh, wingMat, yOffset: 1.15f, spanX: 7.4f, chordZ: 1.25f);
            CreateSolarWingPair(stationRoot.transform, boxMesh, wingMat, yOffset: -1.25f, spanX: 6.0f, chordZ: 1.05f);

            // Glowing docking strip + top beacon orb
            var dockBand = CreateMeshObject("DockGlow", stationRoot.transform, cylMesh, glowMat);
            dockBand.transform.localPosition = new Vector3(0f, 1.15f, 0f);
            dockBand.transform.localScale = new Vector3(2.44f, 0.14f, 2.44f);

            Mesh orbMesh = BuildUvSphereMesh("VRMenu_BeaconOrb", radius: 0.28f, lonSegments: 10, latSegments: 8);
            var beacon = CreateMeshObject("NavBeacon", stationRoot.transform, orbMesh, _stationBeaconMat);
            beacon.transform.localPosition = new Vector3(0f, 2.85f, 0f);
        }

        private static void CreateSolarWingPair(
            Transform parent, Mesh boxMesh, Material wingMat, float yOffset, float spanX, float chordZ)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var wing = CreateMeshObject(side < 0 ? "WingL" : "WingR", parent, boxMesh, wingMat);
                wing.transform.localPosition = new Vector3(side * (spanX * 0.5f + 1.4f), yOffset, 0f);
                wing.transform.localScale = new Vector3(spanX, 0.08f, chordZ);
            }
        }

        private void BuildHorizonHaze(Transform parent, Shader transparentShader)
        {
            const int segments = 48;
            const float radius = 36f;
            const float halfH = 8.5f;

            var mesh = new Mesh
            {
                name = "VRMenu_HorizonHaze",
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            // 3 vertical bands (bottom=0, middle=peak, top=0)
            var verts = new Vector3[(segments + 1) * 3];
            var colors = new Color[(segments + 1) * 3];
            var tris = new int[segments * 12];

            Color edgeCol = new Color(0.32f, 0.14f, 0.08f, 0f);
            Color midCol = new Color(0.32f, 0.135f, 0.075f, 0.20f);

            for (int i = 0; i <= segments; i++)
            {
                float a = (float)i / segments * Mathf.PI * 2f;
                float x = Mathf.Cos(a) * radius;
                float z = Mathf.Sin(a) * radius;

                int b = i * 3;
                verts[b + 0] = new Vector3(x, -halfH, z);
                verts[b + 1] = new Vector3(x, -0.4f, z);
                verts[b + 2] = new Vector3(x, halfH, z);

                colors[b + 0] = edgeCol;
                colors[b + 1] = midCol;
                colors[b + 2] = edgeCol;
            }

            int ti = 0;
            for (int i = 0; i < segments; i++)
            {
                int b0 = i * 3;
                int b1 = (i + 1) * 3;

                // Lower band (inward facing)
                tris[ti++] = b0 + 0; tris[ti++] = b1 + 0; tris[ti++] = b0 + 1;
                tris[ti++] = b1 + 0; tris[ti++] = b1 + 1; tris[ti++] = b0 + 1;

                // Upper band (inward facing)
                tris[ti++] = b0 + 1; tris[ti++] = b1 + 1; tris[ti++] = b0 + 2;
                tris[ti++] = b1 + 1; tris[ti++] = b1 + 2; tris[ti++] = b0 + 2;
            }

            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            var mat = CreateColorMat(transparentShader, Color.white, QueueHorizonHaze);
            CreateMeshObject("HorizonHazeSkirt", parent, mesh, mat);
        }

        private void BuildDeckPlatform(Transform parent, Shader opaqueShader, Shader transparentShader)
        {
            Texture2D deckTex = BuildDeckPanelTexture();
            var deckMat = CreateTexturedOpaqueMat(opaqueShader, deckTex, Color.white, QueueOpaqueDeck);

            // Top surface sits cleanly at y = 0 in local DeckGroup space (= _floorY in world space)
            Mesh discMesh = BuildCylinderMesh("VRMenu_DeckTop", radiusTop: DeckRadius, radiusBot: DeckRadius + 0.14f, height: 0.12f, segments: 32);
            var discGo = CreateMeshObject("DeckDisc", parent, discMesh, deckMat);
            discGo.transform.localPosition = new Vector3(0f, -0.06f, 0f);

            // Under-chassis bevel column fading into space below deck
            var subChassisMat = CreateTexturedOpaqueMat(opaqueShader, Texture2D.whiteTexture, new Color(0.055f, 0.072f, 0.098f, 1f), QueueOpaqueDeck + 1);
            Mesh subMesh = BuildCylinderMesh("VRMenu_DeckSub", radiusTop: DeckRadius * 0.72f, radiusBot: DeckRadius * 0.35f, height: 0.45f, segments: 24);
            var subGo = CreateMeshObject("DeckSubChassis", parent, subMesh, subChassisMat);
            subGo.transform.localPosition = new Vector3(0f, -0.34f, 0f);

            // Inner cyan ring accent & bright perimeter deck rim ring
            var accentMat = CreateColorMat(transparentShader, new Color(0.18f, 0.68f, 0.88f, 0.36f), QueueDeckAccents);
            Mesh innerRingMesh = BuildRingMesh("VRMenu_InnerRing", radius: 1.65f, halfWidth: 0.028f, segments: 48);
            var innerRingGo = CreateMeshObject("DeckInnerAccent", parent, innerRingMesh, accentMat);
            innerRingGo.transform.localPosition = new Vector3(0f, 0.002f, 0f);

            var rimMat = CreateColorMat(transparentShader, new Color(0.28f, 0.88f, 1.0f, 0.62f), QueueDeckRim);
            Mesh rimMesh = BuildRingMesh("VRMenu_RimRing", radius: DeckRadius - 0.11f, halfWidth: 0.032f, segments: 64);
            var rimGo = CreateMeshObject("DeckRimGlow", parent, rimMesh, rimMat);
            rimGo.transform.localPosition = new Vector3(0f, 0.003f, 0f);
        }

        private void BuildAmbientDust(Transform parent, Shader transparentShader)
        {
            Texture2D dotTex = BuildSoftDotTexture();
            var dustMat = CreateTexturedTransparentMat(transparentShader, dotTex, Color.white, QueueDustParticles);

            Mesh meshA = BuildDustCloudMesh("VRMenu_DustCloudA", moteCount: 44, seed: 3101);
            var goA = CreateMeshObject("AmbientDustA", parent, meshA, dustMat);
            goA.transform.localPosition = new Vector3(0f, 1.65f, 0f);
            _dustLayerA = goA.transform;

            Mesh meshB = BuildDustCloudMesh("VRMenu_DustCloudB", moteCount: 38, seed: 4209);
            var goB = CreateMeshObject("AmbientDustB", parent, meshB, dustMat);
            goB.transform.localPosition = new Vector3(0f, 1.85f, 0f);
            _dustLayerB = goB.transform;
        }

        private Mesh BuildDustCloudMesh(string meshName, int moteCount, int seed)
        {
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            // Two crossed vertical quads per mote (visible cleanly from all 360 angles without head-roll spin)
            var verts = new Vector3[moteCount * 8];
            var uvs = new Vector2[moteCount * 8];
            var colors = new Color[moteCount * 8];
            var tris = new int[moteCount * 12];

            var rng = new System.Random(seed);
            for (int i = 0; i < moteCount; i++)
            {
                float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
                float r = 1.15f + 4.35f * Mathf.Sqrt((float)rng.NextDouble());
                float y = -1.25f + 2.85f * (float)rng.NextDouble();
                Vector3 center = new Vector3(Mathf.Cos(angle) * r, y, Mathf.Sin(angle) * r);
                float hs = 0.012f + 0.016f * (float)rng.NextDouble();

                bool warm = rng.NextDouble() < 0.62;
                Color tint = warm
                    ? new Color(0.95f, 0.66f, 0.48f, 0.22f + 0.16f * (float)rng.NextDouble())
                    : new Color(0.55f, 0.88f, 1.00f, 0.18f + 0.14f * (float)rng.NextDouble());

                int vb = i * 8;
                // Plane 1 (XY)
                verts[vb + 0] = center + new Vector3(-hs, -hs, 0f);
                verts[vb + 1] = center + new Vector3( hs, -hs, 0f);
                verts[vb + 2] = center + new Vector3( hs,  hs, 0f);
                verts[vb + 3] = center + new Vector3(-hs,  hs, 0f);
                // Plane 2 (ZY)
                verts[vb + 4] = center + new Vector3(0f, -hs, -hs);
                verts[vb + 5] = center + new Vector3(0f, -hs,  hs);
                verts[vb + 6] = center + new Vector3(0f,  hs,  hs);
                verts[vb + 7] = center + new Vector3(0f,  hs, -hs);

                for (int k = 0; k < 2; k++)
                {
                    int o = vb + k * 4;
                    uvs[o + 0] = new Vector2(0f, 0f);
                    uvs[o + 1] = new Vector2(1f, 0f);
                    uvs[o + 2] = new Vector2(1f, 1f);
                    uvs[o + 3] = new Vector2(0f, 1f);
                    colors[o + 0] = tint;
                    colors[o + 1] = tint;
                    colors[o + 2] = tint;
                    colors[o + 3] = tint;

                    int tb = i * 12 + k * 6;
                    tris[tb + 0] = o + 0; tris[tb + 1] = o + 1; tris[tb + 2] = o + 2;
                    tris[tb + 3] = o + 0; tris[tb + 4] = o + 2; tris[tb + 5] = o + 3;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private void BuildConsolePedestal(Transform parent, Shader opaqueShader, Shader transparentShader)
        {
            Mesh boxMesh = BuildBoxMesh("VRMenu_ConsoleBox");
            var bodyMat = CreateTexturedOpaqueMat(opaqueShader, Texture2D.whiteTexture, new Color(0.11f, 0.145f, 0.20f, 1f), QueueOpaqueConsole);
            var darkTrimMat = CreateTexturedOpaqueMat(opaqueShader, Texture2D.whiteTexture, new Color(0.055f, 0.075f, 0.11f, 1f), QueueOpaqueConsole + 1);
            var emitterMat = CreateTexturedOpaqueMat(opaqueShader, Texture2D.whiteTexture, new Color(0.22f, 0.84f, 0.98f, 1f), QueueOpaqueConsole + 2);
            var beamMat = CreateColorMat(transparentShader, Color.white, QueueHoloBeam);

            // Base plinth resting cleanly on y = 0
            var basePlinth = CreateMeshObject("BasePlinth", parent, boxMesh, darkTrimMat);
            basePlinth.transform.localPosition = new Vector3(0f, 0.04f, 0f);
            basePlinth.transform.localScale = new Vector3(0.76f, 0.08f, 0.46f);

            // Sleek angled pedestal column
            var column = CreateMeshObject("Column", parent, boxMesh, bodyMat);
            column.transform.localPosition = new Vector3(0f, 0.45f, 0.03f);
            column.transform.localRotation = Quaternion.Euler(10f, 0f, 0f);
            column.transform.localScale = new Vector3(0.38f, 0.78f, 0.20f);

            // Top console desk head tilted gently toward user
            var head = CreateMeshObject("ConsoleHead", parent, boxMesh, bodyMat);
            head.transform.localPosition = new Vector3(0f, 0.83f, 0f);
            head.transform.localRotation = Quaternion.Euler(-26f, 0f, 0f);
            head.transform.localScale = new Vector3(0.86f, 0.075f, 0.42f);

            // Illuminated cyan emitter surface lifted clearly above console top to prevent any Z-fighting
            var emitter = CreateMeshObject("HoloEmitterPad", head.transform, boxMesh, emitterMat);
            emitter.transform.localPosition = new Vector3(0f, 0.62f, 0f);
            emitter.transform.localScale = new Vector3(0.82f, 0.12f, 0.68f);

            // Horizontal faint translucent holo light fan rising above emitter (vertical perpendicular slice removed)
            Mesh beamMesh = BuildBeamQuadMesh("VRMenu_HoloBeam", bottomWidth: 0.64f, topWidth: 1.08f, height: 0.28f);
            var beamA = CreateMeshObject("HoloBeamA", parent, beamMesh, beamMat);
            beamA.transform.localPosition = new Vector3(0f, 0.885f, 0f);
        }

        // =====================================================================
        // TEXTURES, MATERIALS & PRIMITIVE MESHES
        // =====================================================================

        private Texture2D BuildDeckPanelTexture()
        {
            const int size = 512;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                wrapMode = TextureWrapMode.Clamp
            };
            _ownedTextures.Add(tex);

            var pixels = new Color[size * size];
            Color colInner = new Color(0.11f, 0.135f, 0.175f, 1f);
            Color colMid = new Color(0.082f, 0.102f, 0.138f, 1f);
            Color colOuter = new Color(0.052f, 0.068f, 0.095f, 1f);
            Color colSeam = new Color(0.032f, 0.042f, 0.060f, 1f);
            Color colAccent = new Color(0.16f, 0.44f, 0.58f, 1f);

            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);

                    Color c = r < 0.40f
                        ? Color.Lerp(colInner, colMid, r / 0.40f)
                        : Color.Lerp(colMid, colOuter, Mathf.Clamp01((r - 0.40f) / 0.60f));

                    // Subtle 8-sector radial joints & concentric ring seams
                    float sectorPhase = Mathf.Abs(Mathf.Sin(ang * 4f));
                    bool radialSeam = r > 0.18f && sectorPhase < 0.025f / Mathf.Max(0.2f, r);
                    bool ringSeam = Mathf.Abs(r - 0.40f) < 0.008f || Mathf.Abs(r - 0.72f) < 0.008f;

                    if (radialSeam || ringSeam)
                    {
                        c = colSeam;
                    }
                    else if (Mathf.Abs(r - 0.70f) < 0.004f && sectorPhase > 0.25f)
                    {
                        c = Color.Lerp(c, colAccent, 0.35f);
                    }

                    // Faint architectural square micro-grid on deck plates
                    if (x % 32 == 0 || y % 32 == 0)
                    {
                        c *= 0.90f;
                    }

                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private Texture2D BuildSolarWingTexture()
        {
            const int w = 64;
            const int h = 32;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            _ownedTextures.Add(tex);

            Color cell = new Color(0.10f, 0.22f, 0.38f, 1f);
            Color grid = new Color(0.24f, 0.48f, 0.66f, 1f);
            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool line = x % 8 == 0 || y % 8 == 0;
                    pixels[y * w + x] = line ? grid : cell;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(true, true);
            return tex;
        }

        private Texture2D BuildSoftDotTexture()
        {
            const int sz = 32;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            _ownedTextures.Add(tex);

            float half = (sz - 1) * 0.5f;
            var pixels = new Color[sz * sz];
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                    float a = Mathf.Pow(1f - d, 2.2f);
                    pixels[y * sz + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private Material CreateColorMat(Shader shader, Color color, int queue)
        {
            var mat = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = queue,
                mainTexture = Texture2D.whiteTexture
            };
            if (mat.HasProperty(BaseMapId)) mat.SetTexture(BaseMapId, Texture2D.whiteTexture);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, color);
            if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, color);
            _ownedMaterials.Add(mat);
            return mat;
        }

        private Material CreateTexturedOpaqueMat(Shader shader, Texture2D tex, Color color, int queue)
        {
            var mat = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = queue,
                mainTexture = tex
            };
            if (mat.HasProperty(BaseMapId)) mat.SetTexture(BaseMapId, tex);
            if (mat.HasProperty(MainTexId)) mat.SetTexture(MainTexId, tex);
            if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, color);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, color);
            _ownedMaterials.Add(mat);
            return mat;
        }

        private Material CreateTexturedTransparentMat(Shader shader, Texture2D tex, Color color, int queue)
        {
            var mat = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = queue,
                mainTexture = tex
            };
            if (mat.HasProperty(BaseMapId)) mat.SetTexture(BaseMapId, tex);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, color);
            if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, color);
            _ownedMaterials.Add(mat);
            return mat;
        }

        private static GameObject CreateMeshObject(string name, Transform parent, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private Mesh BuildUvSphereMesh(string meshName, float radius, int lonSegments, int latSegments)
        {
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            int vertCount = (latSegments + 1) * (lonSegments + 1);
            var verts = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var tris = new int[latSegments * lonSegments * 6];

            int idx = 0;
            for (int lat = 0; lat <= latSegments; lat++)
            {
                float v = (float)lat / latSegments;
                float phi = (v - 0.5f) * Mathf.PI;
                float cosPhi = Mathf.Cos(phi);
                float sinPhi = Mathf.Sin(phi);

                for (int lon = 0; lon <= lonSegments; lon++)
                {
                    float u = (float)lon / lonSegments;
                    float theta = u * Mathf.PI * 2f;
                    verts[idx] = new Vector3(
                        cosPhi * Mathf.Sin(theta) * radius,
                        sinPhi * radius,
                        cosPhi * Mathf.Cos(theta) * radius);
                    uvs[idx] = new Vector2(u, v);
                    idx++;
                }
            }

            int ti = 0;
            int stride = lonSegments + 1;
            for (int lat = 0; lat < latSegments; lat++)
            {
                for (int lon = 0; lon < lonSegments; lon++)
                {
                    int i0 = lat * stride + lon;
                    int i1 = i0 + 1;
                    int i2 = i0 + stride;
                    int i3 = i2 + 1;

                    // Outward-facing winding
                    tris[ti++] = i0; tris[ti++] = i1; tris[ti++] = i2;
                    tris[ti++] = i1; tris[ti++] = i3; tris[ti++] = i2;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private Mesh BuildCylinderMesh(string meshName, float radiusTop, float radiusBot, float height, int segments)
        {
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            float halfH = height * 0.5f;
            var verts = new List<Vector3>((segments + 1) * 4 + 2);
            var uvs = new List<Vector2>((segments + 1) * 4 + 2);
            var tris = new List<int>(segments * 12);

            // Top cap center
            int topCenterIdx = 0;
            verts.Add(new Vector3(0f, halfH, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));

            // Top cap ring
            int topRingStart = verts.Count;
            for (int i = 0; i <= segments; i++)
            {
                float a = (float)i / segments * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts.Add(new Vector3(c * radiusTop, halfH, s * radiusTop));
                uvs.Add(new Vector2(0.5f + c * 0.49f, 0.5f + s * 0.49f));
            }

            for (int i = 0; i < segments; i++)
            {
                tris.Add(topCenterIdx);
                tris.Add(topRingStart + i + 1);
                tris.Add(topRingStart + i);
            }

            // Side wall
            int sideStart = verts.Count;
            for (int i = 0; i <= segments; i++)
            {
                float a = (float)i / segments * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts.Add(new Vector3(c * radiusTop, halfH, s * radiusTop));
                uvs.Add(new Vector2(0f, 0f));
                verts.Add(new Vector3(c * radiusBot, -halfH, s * radiusBot));
                uvs.Add(new Vector2(0f, 0f));
            }

            for (int i = 0; i < segments; i++)
            {
                int i0 = sideStart + i * 2;
                int i1 = i0 + 1;
                int i2 = i0 + 2;
                int i3 = i0 + 3;
                tris.Add(i0); tris.Add(i2); tris.Add(i1);
                tris.Add(i1); tris.Add(i2); tris.Add(i3);
            }

            // Bottom cap
            int botCenterIdx = verts.Count;
            verts.Add(new Vector3(0f, -halfH, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));

            int botRingStart = verts.Count;
            for (int i = 0; i <= segments; i++)
            {
                float a = (float)i / segments * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts.Add(new Vector3(c * radiusBot, -halfH, s * radiusBot));
                uvs.Add(new Vector2(0.5f, 0.5f));
            }

            for (int i = 0; i < segments; i++)
            {
                tris.Add(botCenterIdx);
                tris.Add(botRingStart + i);
                tris.Add(botRingStart + i + 1);
            }

            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private Mesh BuildRingMesh(string meshName, float radius, float halfWidth, int segments)
        {
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            var verts = new Vector3[(segments + 1) * 2];
            var tris = new int[segments * 6];
            float rIn = radius - halfWidth;
            float rOut = radius + halfWidth;

            for (int i = 0; i <= segments; i++)
            {
                float a = (float)i / segments * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts[i * 2] = new Vector3(c * rIn, 0f, s * rIn);
                verts[i * 2 + 1] = new Vector3(c * rOut, 0f, s * rOut);
            }

            int t = 0;
            for (int i = 0; i < segments; i++)
            {
                int i0 = i * 2;
                int i1 = i0 + 1;
                int i2 = i0 + 2;
                int i3 = i0 + 3;
                tris[t++] = i0; tris[t++] = i2; tris[t++] = i1;
                tris[t++] = i1; tris[t++] = i2; tris[t++] = i3;
            }

            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private Mesh BuildBoxMesh(string meshName)
        {
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            Vector3[] verts =
            {
                // Front (+Z)
                new Vector3(-0.5f, -0.5f,  0.5f), new Vector3( 0.5f, -0.5f,  0.5f),
                new Vector3( 0.5f,  0.5f,  0.5f), new Vector3(-0.5f,  0.5f,  0.5f),
                // Back (-Z)
                new Vector3( 0.5f, -0.5f, -0.5f), new Vector3(-0.5f, -0.5f, -0.5f),
                new Vector3(-0.5f,  0.5f, -0.5f), new Vector3( 0.5f,  0.5f, -0.5f),
                // Top (+Y)
                new Vector3(-0.5f,  0.5f,  0.5f), new Vector3( 0.5f,  0.5f,  0.5f),
                new Vector3( 0.5f,  0.5f, -0.5f), new Vector3(-0.5f,  0.5f, -0.5f),
                // Bottom (-Y)
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3( 0.5f, -0.5f, -0.5f),
                new Vector3( 0.5f, -0.5f,  0.5f), new Vector3(-0.5f, -0.5f,  0.5f),
                // Right (+X)
                new Vector3( 0.5f, -0.5f,  0.5f), new Vector3( 0.5f, -0.5f, -0.5f),
                new Vector3( 0.5f,  0.5f, -0.5f), new Vector3( 0.5f,  0.5f,  0.5f),
                // Left (-X)
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(-0.5f, -0.5f,  0.5f),
                new Vector3(-0.5f,  0.5f,  0.5f), new Vector3(-0.5f,  0.5f, -0.5f)
            };

            var uvs = new Vector2[verts.Length];
            var tris = new int[36];
            for (int f = 0; f < 6; f++)
            {
                int v = f * 4;
                uvs[v + 0] = new Vector2(0f, 0f);
                uvs[v + 1] = new Vector2(1f, 0f);
                uvs[v + 2] = new Vector2(1f, 1f);
                uvs[v + 3] = new Vector2(0f, 1f);

                int t = f * 6;
                tris[t + 0] = v + 0; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v + 0; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private Mesh BuildBeamQuadMesh(string meshName, float bottomWidth, float topWidth, float height)
        {
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            float hb = bottomWidth * 0.5f;
            float ht = topWidth * 0.5f;
            mesh.vertices = new[]
            {
                new Vector3(-hb, 0f, 0f),
                new Vector3( hb, 0f, 0f),
                new Vector3( ht, height, 0f),
                new Vector3(-ht, height, 0f)
            };

            Color cBot = new Color(0.22f, 0.85f, 1.0f, 0.055f);
            Color cTop = new Color(0.22f, 0.85f, 1.0f, 0.00f);
            mesh.colors = new[] { cBot, cBot, cTop, cTop };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }

        // =====================================================================
        // VANILLA INTRO SUPPRESSION & PROCEDURAL 360 COMETS
        // =====================================================================

        private void SuppressVanillaIntroObjects()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
                return;

            s_RootObjects.Clear();
            scene.GetRootGameObjects(s_RootObjects);

            for (int i = 0; i < s_RootObjects.Count; i++)
            {
                GameObject root = s_RootObjects[i];
                if (root == null) continue;

                if (root.name.Equals("Intro", StringComparison.OrdinalIgnoreCase))
                {
                    DeactivateChildPath(root.transform, "SpaceDisplay/Starlights");
                    DeactivateChildPath(root.transform, "SpaceDisplay/Comets");
                    DeactivateChildPath(root.transform, "Canvases/CanvasBlackBackground");
                }
                else if (root.name.Equals("SpaceDisplay", StringComparison.OrdinalIgnoreCase))
                {
                    DeactivateChildPath(root.transform, "Starlights");
                    DeactivateChildPath(root.transform, "Comets");
                }
                else if (root.name.Equals("Canvases", StringComparison.OrdinalIgnoreCase))
                {
                    DeactivateChildPath(root.transform, "CanvasBlackBackground");
                }
                else if (root.name.Equals("CanvasBlackBackground", StringComparison.OrdinalIgnoreCase))
                {
                    if (root.activeSelf)
                    {
                        root.SetActive(false);
                        _log?.LogInfo("[VRMainMenuEnvironment] Disabled vanilla 'CanvasBlackBackground'.");
                    }
                }
            }

            s_RootObjects.Clear();
        }

        private void DeactivateChildPath(Transform root, string relativePath)
        {
            Transform? target = root.Find(relativePath);
            if (target != null && target.gameObject.activeSelf)
            {
                target.gameObject.SetActive(false);
                _log?.LogInfo($"[VRMainMenuEnvironment] Disabled vanilla Intro object: '{root.name}/{relativePath}'.");
            }
        }

        private void Build360Comets(Transform parent, Shader transparentShader, float skyRadius)
        {
            _comets.Clear();

            Texture2D headTex = BuildCometHeadTexture();
            Texture2D tailTex = BuildCometTailTexture();

            var headMat = CreateTexturedTransparentMat(transparentShader, headTex, Color.white, QueueCometHeads);
            var tailMat = CreateTexturedTransparentMat(transparentShader, tailTex, Color.white, QueueComets);

            // 10 sweeping 3D comets spread uniformly across all 360 degrees and elevations
            const int cometCount = 10;
            float minRadius = Mathf.Clamp(skyRadius * 0.44f, 135f, 185f);
            float maxRadius = Mathf.Clamp(skyRadius * 0.68f, 185f, 245f);

            var rng = new System.Random(9053);
            for (int i = 0; i < cometCount; i++)
            {
                bool warmPalette = (i % 3) == 1;
                bool tealPalette = (i % 5) == 4;

                Color headCol;
                Color tailMidCol;
                Color tailTipCol;
                if (warmPalette)
                {
                    headCol = new Color(1.00f, 0.94f, 0.80f, 1.00f);
                    tailMidCol = new Color(1.00f, 0.62f, 0.24f, 0.72f);
                    tailTipCol = new Color(0.72f, 0.22f, 0.08f, 0.00f);
                }
                else if (tealPalette)
                {
                    headCol = new Color(0.90f, 1.00f, 0.96f, 1.00f);
                    tailMidCol = new Color(0.30f, 0.98f, 0.76f, 0.68f);
                    tailTipCol = new Color(0.08f, 0.44f, 0.42f, 0.00f);
                }
                else
                {
                    headCol = new Color(0.92f, 0.99f, 1.00f, 1.00f);
                    tailMidCol = new Color(0.24f, 0.84f, 1.00f, 0.74f);
                    tailTipCol = new Color(0.10f, 0.34f, 0.72f, 0.00f);
                }

                float radius = Mathf.Lerp(minRadius, maxRadius, (float)rng.NextDouble());
                bool isFastMeteor = i >= 7;

                float tailLength = isFastMeteor
                    ? 36f + 14f * (float)rng.NextDouble()
                    : 26f + 16f * (float)rng.NextDouble();
                float tailWidth = isFastMeteor
                    ? 2.2f + 1.1f * (float)rng.NextDouble()
                    : 3.0f + 1.5f * (float)rng.NextDouble();
                float headRadius = isFastMeteor
                    ? 2.8f + 1.0f * (float)rng.NextDouble()
                    : 3.6f + 1.4f * (float)rng.NextDouble();

                var cometRootGo = new GameObject($"Comet360_{i}");
                cometRootGo.transform.SetParent(parent, false);

                Mesh headMesh = BuildCometHeadMesh($"VRMenu_CometHead_{i}", headRadius, headCol);
                CreateMeshObject("Head", cometRootGo.transform, headMesh, headMat);

                Mesh tailMesh = BuildCometTailMesh($"VRMenu_CometTail_{i}", tailWidth, tailLength, headCol, tailMidCol, tailTipCol);
                CreateMeshObject("Tail", cometRootGo.transform, tailMesh, tailMat);

                float azimuthDeg = i * (360f / cometCount) + (float)(rng.NextDouble() * 24.0 - 12.0);
                float tiltDeg = 18f + 50f * (float)rng.NextDouble();
                Quaternion orbitRot = Quaternion.Euler(0f, azimuthDeg, 0f) * Quaternion.Euler(tiltDeg, 0f, 0f);
                Vector3 axisX = (orbitRot * Vector3.right).normalized;
                Vector3 axisY = (orbitRot * Vector3.up).normalized;

                float speed = isFastMeteor
                    ? 0.14f + 0.08f * (float)rng.NextDouble()
                    : 0.055f + 0.045f * (float)rng.NextDouble();
                if ((i & 1) == 1)
                {
                    speed = -speed;
                }

                // Stagger initial phases so ~5 comets start distributed smoothly across the upper sky
                float startPhase = ((i % 5) * 0.56f + 0.22f) + ((i / 5) * Mathf.PI);

                _comets.Add(new CometOrbit
                {
                    Root = cometRootGo.transform,
                    RootGo = cometRootGo,
                    AxisX = axisX,
                    AxisY = axisY,
                    Radius = radius,
                    Phase = startPhase,
                    SpeedRadPerSec = speed,
                    BaseScale = 1f,
                    IsVisible = true
                });
            }

            UpdateComets(0f);
        }

        private void UpdateComets(float dt)
        {
            for (int i = 0; i < _comets.Count; i++)
            {
                CometOrbit c = _comets[i];
                if (c.Root == null || c.RootGo == null)
                    continue;

                c.Phase += c.SpeedRadPerSec * dt;
                float cos = Mathf.Cos(c.Phase);
                float sin = Mathf.Sin(c.Phase);

                Vector3 pos = (c.AxisX * cos + c.AxisY * sin) * c.Radius;
                float elev = pos.y / c.Radius;

                // Fade gently into the Martian horizon mist and hide while passing below ground level
                bool visible = elev > -0.04f;
                if (c.IsVisible != visible)
                {
                    c.IsVisible = visible;
                    c.RootGo.SetActive(visible);
                }

                if (visible)
                {
                    Vector3 tangent = (-c.AxisX * sin + c.AxisY * cos) * Mathf.Sign(c.SpeedRadPerSec);
                    if (tangent.sqrMagnitude < 0.0001f) tangent = Vector3.forward;

                    float horizonFade = Mathf.Clamp01((elev + 0.04f) / 0.14f);
                    c.Root.localPosition = pos;
                    c.Root.localRotation = Quaternion.LookRotation(-tangent.normalized, pos.normalized);
                    c.Root.localScale = Vector3.one * (c.BaseScale * (0.25f + 0.75f * horizonFade));
                }

                _comets[i] = c;
            }
        }

        private Texture2D BuildCometHeadTexture()
        {
            const int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            _ownedTextures.Add(tex);

            float half = (sz - 1) * 0.5f;
            var pixels = new Color[sz * sz];
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float halo = r < 1f ? Mathf.Pow(1f - r, 2.6f) : 0f;
                    float core = Mathf.Exp(-r * r * 14f);
                    float crossFlare = (Mathf.Exp(-Mathf.Abs(dx) * 9f) * Mathf.Exp(-Mathf.Abs(dy) * 3.2f)
                                     + Mathf.Exp(-Mathf.Abs(dy) * 9f) * Mathf.Exp(-Mathf.Abs(dx) * 3.2f)) * 0.35f * Mathf.Clamp01(1f - r);

                    float a = Mathf.Clamp01(core * 1.0f + halo * 0.65f + crossFlare);
                    pixels[y * sz + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private Texture2D BuildCometTailTexture()
        {
            const int w = 128;
            const int h = 32;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            _ownedTextures.Add(tex);

            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float dTrans = Mathf.Abs((y / (float)(h - 1)) * 2f - 1f);
                float coreSpine = Mathf.Exp(-dTrans * dTrans * 15f);
                float outerSheath = Mathf.Pow(Mathf.Clamp01(1f - dTrans), 2.1f);

                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1); // 0 = head, 1 = tail tip
                    float headRamp = Mathf.Clamp01(u / 0.04f);
                    float lengthFade = Mathf.Pow(1f - u, 2.0f);
                    float alpha = Mathf.Clamp01((coreSpine * 0.90f + outerSheath * 0.45f) * headRamp * lengthFade);

                    // White-hot inner core tint transitioning outward cleanly
                    float tint = Mathf.Clamp01(coreSpine * 0.7f + (1f - u) * 0.25f);
                    pixels[y * w + x] = new Color(Mathf.Lerp(0.85f, 1f, tint), Mathf.Lerp(0.92f, 1f, tint), 1f, alpha);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private Mesh BuildCometHeadMesh(string meshName, float radius, Color headCol)
        {
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            // 3 orthogonal crossed quads so head glows vividly from any 360 degree viewing angle
            var verts = new[]
            {
                // XY plane
                new Vector3(-radius, -radius, 0f), new Vector3( radius, -radius, 0f),
                new Vector3( radius,  radius, 0f), new Vector3(-radius,  radius, 0f),
                // ZY plane
                new Vector3(0f, -radius, -radius), new Vector3(0f, -radius,  radius),
                new Vector3(0f,  radius,  radius), new Vector3(0f,  radius, -radius),
                // XZ plane
                new Vector3(-radius, 0f, -radius), new Vector3( radius, 0f, -radius),
                new Vector3( radius, 0f,  radius), new Vector3(-radius, 0f,  radius)
            };

            var uvs = new Vector2[12];
            var colors = new Color[12];
            var tris = new int[18];
            for (int p = 0; p < 3; p++)
            {
                int v = p * 4;
                uvs[v + 0] = new Vector2(0f, 0f);
                uvs[v + 1] = new Vector2(1f, 0f);
                uvs[v + 2] = new Vector2(1f, 1f);
                uvs[v + 3] = new Vector2(0f, 1f);

                colors[v + 0] = headCol;
                colors[v + 1] = headCol;
                colors[v + 2] = headCol;
                colors[v + 3] = headCol;

                int t = p * 6;
                tris[t + 0] = v + 0; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v + 0; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private Mesh BuildCometTailMesh(
            string meshName,
            float width,
            float length,
            Color headCol,
            Color midCol,
            Color tipCol)
        {
            const int segments = 6;
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };
            _ownedMeshes.Add(mesh);

            int vertsPerPlane = (segments + 1) * 2;
            var verts = new Vector3[vertsPerPlane * 2];
            var uvs = new Vector2[vertsPerPlane * 2];
            var colors = new Color[vertsPerPlane * 2];
            var tris = new int[segments * 12];

            float halfW = width * 0.5f;
            for (int i = 0; i <= segments; i++)
            {
                float u = (float)i / segments;
                float z = u * length;
                // Blossom subtly behind coma, then taper smoothly to tail tip
                float flare = 0.60f + 0.65f * Mathf.Sin(Mathf.Min(1f, u * 1.15f) * Mathf.PI * 0.65f);
                float hw = halfW * flare;
                float hv = hw * 0.72f;

                Color c = u < 0.25f
                    ? Color.Lerp(headCol, midCol, u / 0.25f)
                    : Color.Lerp(midCol, tipCol, (u - 0.25f) / 0.75f);

                // Plane 0: Horizontal fan along X (maximum face-on visibility from inside dome)
                int p0 = i * 2;
                verts[p0 + 0] = new Vector3(-hw, 0f, z);
                verts[p0 + 1] = new Vector3( hw, 0f, z);
                uvs[p0 + 0] = new Vector2(u, 0f);
                uvs[p0 + 1] = new Vector2(u, 1f);
                colors[p0 + 0] = c;
                colors[p0 + 1] = c;

                // Plane 1: Radial fan along Y for 3D stereo depth
                int p1 = vertsPerPlane + i * 2;
                verts[p1 + 0] = new Vector3(0f, -hv, z);
                verts[p1 + 1] = new Vector3(0f,  hv, z);
                uvs[p1 + 0] = new Vector2(u, 0f);
                uvs[p1 + 1] = new Vector2(u, 1f);
                colors[p1 + 0] = c;
                colors[p1 + 1] = c;
            }

            int ti = 0;
            for (int p = 0; p < 2; p++)
            {
                int baseV = p * vertsPerPlane;
                for (int i = 0; i < segments; i++)
                {
                    int i0 = baseV + i * 2;
                    int i1 = i0 + 1;
                    int i2 = i0 + 2;
                    int i3 = i0 + 3;
                    tris[ti++] = i0; tris[ti++] = i1; tris[ti++] = i2;
                    tris[ti++] = i1; tris[ti++] = i3; tris[ti++] = i2;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
