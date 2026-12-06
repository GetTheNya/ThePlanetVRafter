using BepInEx.Logging;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Stage 6B: Zero-GC VR Comfort Overlay providing:
    /// - Dynamic FOV comfort vignette (smooth multi-ring aperture during sprinting, smooth turn, jetpack, rover)
    /// - Optional micro-fade Blink during teleportation
    /// - Geometry Occlusion Guard (fades to black + "STEP BACK" warning if physical head clips walls/terrain)
    /// </summary>
    [DefaultExecutionOrder(260)]
    public class VRComfortOverlay : MonoBehaviour
    {
        private const int VignetteSegments = 36;
        private const int VignetteRings = 4;
        private const float VignetteDepth = 1.6f;
        private const float VignetteOuterSkirtRadius = 6.5f;

        private const int BackdropQueue = 4100;
        private const float BlinkFadeInTime = 0.055f;
        private const float BlinkFadeOutTime = 0.11f;
        private const float HeadProbeRadius = 0.065f;

        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");
        private static readonly int ColorID = Shader.PropertyToID("_Color");

        private static readonly Collider[] s_OverlapBuffer = new Collider[16];
        private static readonly RaycastHit[] s_RayBuffer = new RaycastHit[8];

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRComfortOverlay? _instance;

        private Transform? _overlayRoot;

        // Comfort vignette mesh (queue 3920, below Visor Alerts 3950 and WorldSpace UI 4000)
        private GameObject? _vignetteGo;
        private Mesh? _vignetteMesh;
        private Material? _vignetteMat;
        private readonly float[] _cosTable = new float[VignetteSegments];
        private readonly float[] _sinTable = new float[VignetteSegments];
        private readonly Vector3[] _vigVerts = new Vector3[VignetteSegments * VignetteRings];
        private readonly Color32[] _vigColors = new Color32[VignetteSegments * VignetteRings];
        private float _currentVignette;
        private float _lastAppliedVignette = -1f;
        private float _lastAppliedIntensity = -1f;

        // 360-degree blackout sphere for Blink, Anti-Clipping & Dying (queue 4300, above controllers 4250)
        private GameObject? _blackoutGo;
        private Mesh? _sphereMesh;
        private Material? _blackoutMat;

        // 360-degree scene backdrop sphere (queue 4100, below loading/video/ending UI at 4150)
        private GameObject? _backdropGo;
        private MeshRenderer? _backdropRenderer;
        private Material? _backdropMat;
        private Color _externalBackdropColor = Color.clear;
        private Color _externalTopFadeColor = Color.clear;

        // "STEP BACK" warning text (queue 4320, above blackout)
        private GameObject? _warningGo;
        private Canvas? _warningCanvas;
        private TMP_Text? _warningText;
        private TMP_FontAsset? _warningFont;
        private Material? _warningFontMat;

        // Teleport blink state machine
        private enum BlinkPhase : byte
        {
            Idle,
            FadingIn,
            FadingOut
        }

        private BlinkPhase _blinkPhase = BlinkPhase.Idle;
        private float _blinkTimer;
        private float _blinkAlpha;
        private bool _hasPendingTeleport;
        private Vector3 _pendingTeleportPoint;

        // Occlusion guard state
        private int _occlusionMask;
        private float _occlusionAlpha;
        private float _ignoreOcclusionUntil;

        // Cached player references & motion tracking
        private PlayerMainController? _cachedPlayer;
        private CharacterController? _cachedCc;
        private PlayerMovable? _cachedMovable;
        private bool _jetpackActive;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRComfortOverlay");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRComfortOverlay>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRComfortOverlay] Initialized Comfort Vignette, Teleport Blink & Anti-Clipping Guard.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.Cleanup();
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        public static void SetJetpackActive(bool active)
        {
            if (_instance != null)
            {
                _instance._jetpackActive = active;
            }
        }

        public static bool IsBackdropOpaque => _instance != null && _instance._externalBackdropColor.a >= 0.95f;

        /// <summary>
        /// Drives the 360-degree scene backdrop sphere (renderQueue 4100, below loading/video/ending UI at 4150).
        /// </summary>
        public static void SetBackdropFade(Color color)
        {
            if (_instance != null)
            {
                _instance._externalBackdropColor = color;
            }
        }

        /// <summary>
        /// Drives the top-most 360-degree fade sphere (renderQueue 4300, above everything — used for Dying overlay).
        /// </summary>
        public static void SetTopFade(Color color)
        {
            if (_instance != null)
            {
                _instance._externalTopFadeColor = color;
            }
        }

        public static void NotifyTeleported()
        {
            if (_instance != null)
            {
                _instance._ignoreOcclusionUntil = Time.unscaledTime + 0.25f;
            }
        }

        public static bool TryRequestTeleportBlink(Vector3 targetPoint)
        {
            var inst = _instance;
            if (inst == null || inst._blackoutGo == null)
                return false;

            inst._pendingTeleportPoint = targetPoint;
            inst._hasPendingTeleport = true;
            inst._blinkPhase = BlinkPhase.FadingIn;
            inst._blinkTimer = 0f;
            return true;
        }

        private void InitInternal()
        {
            int exclude = 0;
            ExcludeLayer(ref exclude, "Ignore Raycast");
            ExcludeLayer(ref exclude, "UI");
            ExcludeLayer(ref exclude, "OnlyOnMap");
            ExcludeLayer(ref exclude, "PlayerAndRover");
            ExcludeLayer(ref exclude, "Water");
            _occlusionMask = ~exclude;

            for (int i = 0; i < VignetteSegments; i++)
            {
                float angle = (i / (float)VignetteSegments) * Mathf.PI * 2f;
                _cosTable[i] = Mathf.Cos(angle);
                _sinTable[i] = Mathf.Sin(angle);
            }

            BuildVisuals();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Cleanup();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _cachedPlayer = null;
                _cachedCc = null;
                _cachedMovable = null;
                _jetpackActive = false;
                _currentVignette = 0f;
                _occlusionAlpha = 0f;
                _blinkAlpha = 0f;
                _blinkPhase = BlinkPhase.Idle;
                _hasPendingTeleport = false;
                _externalTopFadeColor = Color.clear;
                _ignoreOcclusionUntil = Time.unscaledTime + 0.5f;
                _warningFont = null;
                if (_warningFontMat != null)
                {
                    Destroy(_warningFontMat);
                    _warningFontMat = null;
                }
                HideAll();
            }
        }

        private void Cleanup()
        {
            if (_overlayRoot != null)
            {
                Destroy(_overlayRoot.gameObject);
                _overlayRoot = null;
            }
            if (_vignetteMesh != null) { Destroy(_vignetteMesh); _vignetteMesh = null; }
            if (_sphereMesh != null) { Destroy(_sphereMesh); _sphereMesh = null; }
            if (_vignetteMat != null) { Destroy(_vignetteMat); _vignetteMat = null; }
            if (_blackoutMat != null) { Destroy(_blackoutMat); _blackoutMat = null; }
            if (_backdropMat != null) { Destroy(_backdropMat); _backdropMat = null; }
            if (_warningFontMat != null) { Destroy(_warningFontMat); _warningFontMat = null; }
        }

        private static void ExcludeLayer(ref int mask, string layerName)
        {
            int idx = LayerMask.NameToLayer(layerName);
            if (idx >= 0) mask |= (1 << idx);
        }

        // =====================================================================
        // FRAME UPDATE
        // =====================================================================

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
            {
                HideAll();
                return;
            }

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam == null)
            {
                HideAll();
                return;
            }

            if (_overlayRoot == null)
            {
                BuildVisuals();
                if (_overlayRoot == null)
                    return;
            }

            if (_overlayRoot.parent != cam.transform)
            {
                _overlayRoot.SetParent(cam.transform, false);
                _overlayRoot.localPosition = Vector3.zero;
                _overlayRoot.localRotation = Quaternion.identity;
                _overlayRoot.localScale = Vector3.one;
            }

            if (_warningCanvas != null && _warningCanvas.worldCamera != cam)
            {
                _warningCanvas.worldCamera = cam;
            }

            bool uiOpen = VRGameContext.IsAnyWindowOrMenuOpen();
            bool gameplayActive = !VRUIManager.IsIntroScene && !uiOpen;
            float dt = Time.unscaledDeltaTime;

            UpdateBlink(gameplayActive, dt);
            UpdateVignette(gameplayActive, dt);
            UpdateOcclusionGuard(cam, gameplayActive, dt);
            ApplyOverlayVisuals();
        }

        private void UpdateBlink(bool gameplayActive, float dt)
        {
            if (_blinkPhase == BlinkPhase.Idle)
            {
                _blinkAlpha = 0f;
                return;
            }

            if (!gameplayActive && _hasPendingTeleport)
            {
                _hasPendingTeleport = false;
                _blinkPhase = BlinkPhase.FadingOut;
                _blinkTimer = 0f;
            }

            if (_blinkPhase == BlinkPhase.FadingIn)
            {
                _blinkTimer += dt;
                _blinkAlpha = Mathf.Clamp01(_blinkTimer / BlinkFadeInTime);
                if (_blinkAlpha >= 1f)
                {
                    if (_hasPendingTeleport)
                    {
                        _hasPendingTeleport = false;
                        VRTeleportController.CommitTeleportTo(_pendingTeleportPoint);
                    }
                    _blinkPhase = BlinkPhase.FadingOut;
                    _blinkTimer = 0f;
                }
            }
            else if (_blinkPhase == BlinkPhase.FadingOut)
            {
                _blinkTimer += dt;
                _blinkAlpha = 1f - Mathf.Clamp01(_blinkTimer / BlinkFadeOutTime);
                if (_blinkAlpha <= 0f)
                {
                    _blinkAlpha = 0f;
                    _blinkPhase = BlinkPhase.Idle;
                }
            }
        }

        private void UpdateVignette(bool gameplayActive, float dt)
        {
            float intensity = VRConfig.ComfortVignetteIntensity != null ? VRConfig.ComfortVignetteIntensity.Value : 0f;
            float target = (gameplayActive && intensity > 0.005f) ? ComputeMotionFactor() : 0f;

            float speed = target > _currentVignette ? 8.5f : 4.5f;
            _currentVignette = Mathf.MoveTowards(_currentVignette, target, speed * dt);
            if (_currentVignette < 0.002f && target <= 0f)
            {
                _currentVignette = 0f;
            }
        }

        private float ComputeMotionFactor()
        {
            float factor = Mathf.Clamp01(VRInputManager.ActiveSmoothTurnRatio * 1.25f);

            if (VRVehicleController.IsDriving)
            {
                float speedFactor = Mathf.InverseLerp(1.0f, 8.0f, VRVehicleController.CurrentSpeed);
                float steerFactor = Mathf.Abs(VRVehicleController.VrSteer) * Mathf.Clamp01(VRVehicleController.CurrentSpeed / 3.0f) * 0.85f;
                factor = Mathf.Max(factor, Mathf.Max(speedFactor, steerFactor));
                if (VRVehicleController.VrJetpackHeld)
                {
                    factor = 1f;
                }
                return Mathf.Clamp01(factor);
            }

            if (_jetpackActive)
            {
                return 1f;
            }

            var player = VRGameContext.GetActivePlayer();
            if (player != null)
            {
                if (player != _cachedPlayer)
                {
                    _cachedPlayer = player;
                    _cachedCc = player.GetComponent<CharacterController>();
                    _cachedMovable = player.GetComponent<PlayerMovable>();
                }

                if (_cachedCc != null && _cachedCc.enabled)
                {
                    float horizSpeed = Patches.PlayerMovableDirectionPatch.LastArtificialHorizSpeed;

                    float walkSpeed = (_cachedMovable != null && _cachedMovable.MoveSpeed > 0.5f)
                        ? _cachedMovable.MoveSpeed
                        : 5.0f;
                    float runSpeed = (_cachedMovable != null && _cachedMovable.RunSpeed > walkSpeed + 0.5f)
                        ? _cachedMovable.RunSpeed
                        : walkSpeed * 1.6f;

                    float speedFactor;
                    if (horizSpeed <= 0.4f)
                    {
                        speedFactor = 0f;
                    }
                    else if (horizSpeed <= walkSpeed)
                    {
                        speedFactor = Mathf.InverseLerp(0.4f, walkSpeed, horizSpeed) * 0.60f;
                    }
                    else
                    {
                        speedFactor = Mathf.Lerp(0.60f, 1.0f, Mathf.InverseLerp(walkSpeed, runSpeed, horizSpeed));
                    }

                    factor = Mathf.Max(factor, speedFactor);
                }
            }

            return Mathf.Clamp01(factor);
        }

        private void UpdateOcclusionGuard(Camera cam, bool gameplayActive, float dt)
        {
            bool enabled = gameplayActive &&
                           !VREmoteController.IsActive &&
                           Time.unscaledTime >= _ignoreOcclusionUntil;

            bool occluded = false;

            if (enabled)
            {
                var player = VRGameContext.GetActivePlayer();
                if (player != null)
                {
                    if (player != _cachedPlayer)
                    {
                        _cachedPlayer = player;
                        _cachedCc = player.GetComponent<CharacterController>();
                    }

                    Vector3 headPos = cam.transform.position;
                    bool isDriving = VRVehicleController.IsDriving;
                    Transform? vehicleRoot = isDriving ? VRVehicleController.ActiveVehicleRoot : null;

                    // 1. Direct sphere check around physical HMD center
                    int count = Physics.OverlapSphereNonAlloc(
                        headPos,
                        HeadProbeRadius,
                        s_OverlapBuffer,
                        _occlusionMask,
                        QueryTriggerInteraction.Ignore);

                    for (int i = 0; i < count; i++)
                    {
                        Collider col = s_OverlapBuffer[i];
                        if (col == null)
                            continue;
                        if (col.transform.IsChildOf(player.transform))
                            continue;
                        if (vehicleRoot != null && col.transform.IsChildOf(vehicleRoot))
                            continue;

                        occluded = true;
                        break;
                    }

                    // 2. Thin-wall penetration check from valid CharacterController torso to physical HMD
                    if (!occluded && !isDriving && _cachedCc != null && _cachedCc.enabled)
                    {
                        var tpv = player.GetPlayerThirdPersonView();
                        bool inThirdPersonAnim = tpv != null && tpv.GetIsActive();

                        if (!inThirdPersonAnim)
                        {
                            Vector3 torsoLocal = new Vector3(
                                _cachedCc.center.x,
                                _cachedCc.center.y + _cachedCc.height * 0.2f,
                                _cachedCc.center.z);
                            Vector3 torsoWorld = player.transform.TransformPoint(torsoLocal);
                            Vector3 delta = headPos - torsoWorld;
                            float dist = delta.magnitude;

                            if (dist > 0.08f)
                            {
                                occluded = VRGameContext.TryRaycastClosestIgnoring(
                                    torsoWorld,
                                    delta / dist,
                                    dist,
                                    _occlusionMask,
                                    player.transform,
                                    s_RayBuffer,
                                    out _);
                            }
                        }
                    }
                }
            }

            float target = occluded ? 1f : 0f;
            float rate = occluded ? 11.0f : 7.5f;
            _occlusionAlpha = Mathf.MoveTowards(_occlusionAlpha, target, rate * dt);
        }

        private void ApplyOverlayVisuals()
        {
            // 1. Vignette
            if (_vignetteGo != null)
            {
                float intensity = VRConfig.ComfortVignetteIntensity != null ? VRConfig.ComfortVignetteIntensity.Value : 0f;
                bool showVig = _currentVignette > 0.002f &&
                               intensity > 0.005f &&
                               _blinkAlpha < 0.98f &&
                               _occlusionAlpha < 0.98f &&
                               _externalTopFadeColor.a < 0.98f &&
                               _externalBackdropColor.a < 0.98f;
                if (_vignetteGo.activeSelf != showVig)
                {
                    _vignetteGo.SetActive(showVig);
                }

                if (showVig &&
                    (Mathf.Abs(_currentVignette - _lastAppliedVignette) > 0.001f ||
                     Mathf.Abs(intensity - _lastAppliedIntensity) > 0.001f))
                {
                    UpdateVignetteGeometry(_currentVignette, intensity);
                    _lastAppliedVignette = _currentVignette;
                    _lastAppliedIntensity = intensity;
                }
            }

            // 2. Scene backdrop 360-degree sphere (CanvasLoading / BlackScreen / IntroVideo)
            if (_backdropGo != null && _backdropMat != null)
            {
                float backA = Mathf.Clamp01(_externalBackdropColor.a);
                bool showBack = backA > 0.002f;
                if (_backdropGo.activeSelf != showBack)
                {
                    _backdropGo.SetActive(showBack);
                }

                if (showBack)
                {
                    Color c = _externalBackdropColor;
                    c.a = backA;
                    _backdropMat.SetColor(ColorID, c);
                }
            }

            // 3. Top-most 360-degree blackout/tint sphere (Teleport Blink, Anti-Clipping & Dying overlay)
            float blackoutAlpha = Mathf.Max(_blinkAlpha, _occlusionAlpha);
            float topA = Mathf.Clamp01(_externalTopFadeColor.a);
            float combinedAlpha = Mathf.Max(blackoutAlpha, topA);
            if (_blackoutGo != null && _blackoutMat != null)
            {
                bool showBlackout = combinedAlpha > 0.002f;
                if (_blackoutGo.activeSelf != showBlackout)
                {
                    _blackoutGo.SetActive(showBlackout);
                }

                if (showBlackout)
                {
                    Color finalCol = topA > 0.002f
                        ? Color.Lerp(_externalTopFadeColor, Color.black, blackoutAlpha)
                        : Color.black;
                    finalCol.a = combinedAlpha;
                    _blackoutMat.SetColor(ColorID, finalCol);
                }
            }

            // 3. Anti-clipping "STEP BACK" text warning (never shown during teleport blink)
            if (_warningGo != null && _warningText != null)
            {
                bool showWarning = _occlusionAlpha > 0.35f;
                if (_warningGo.activeSelf != showWarning)
                {
                    _warningGo.SetActive(showWarning);
                }

                if (showWarning)
                {
                    EnsureWarningFont();
                    float textAlpha = Mathf.InverseLerp(0.35f, 0.85f, _occlusionAlpha);
                    _warningText.color = new Color(0.95f, 0.72f, 0.25f, textAlpha);
                }
            }
        }

        private void HideAll()
        {
            if (_vignetteGo != null && _vignetteGo.activeSelf) _vignetteGo.SetActive(false);
            if (_backdropGo != null && _backdropGo.activeSelf) _backdropGo.SetActive(false);
            if (_blackoutGo != null && _blackoutGo.activeSelf) _blackoutGo.SetActive(false);
            if (_warningGo != null && _warningGo.activeSelf) _warningGo.SetActive(false);
        }

        // =====================================================================
        // PROCEDURAL MESH & OVERLAY CONSTRUCTION
        // =====================================================================

        private void BuildVisuals()
        {
            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer < 0) uiLayer = 5;

            var rootGo = new GameObject("VRComfortOverlay_Root");
            DontDestroyOnLoad(rootGo);
            rootGo.layer = uiLayer;
            _overlayRoot = rootGo.transform;

            Shader? uiShader = VRShaderFixup.FindShader("UI/Default", "Sprites/Default");

            // 1. Comfort Vignette Mesh
            _vignetteGo = new GameObject("VRComfortVignette", typeof(MeshFilter), typeof(MeshRenderer));
            _vignetteGo.transform.SetParent(_overlayRoot, false);
            _vignetteGo.layer = uiLayer;

            _vignetteMesh = BuildVignetteMesh();
            _vignetteGo.GetComponent<MeshFilter>().sharedMesh = _vignetteMesh;

            var vigRenderer = _vignetteGo.GetComponent<MeshRenderer>();
            vigRenderer.shadowCastingMode = ShadowCastingMode.Off;
            vigRenderer.receiveShadows = false;
            vigRenderer.sortingLayerID = 0;
            vigRenderer.sortingOrder = 900;

            if (uiShader != null)
            {
                _vignetteMat = new Material(uiShader)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    renderQueue = 3920,
                    mainTexture = Texture2D.whiteTexture
                };
                _vignetteMat.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                _vignetteMat.SetColor(ColorID, Color.white);
                vigRenderer.sharedMaterial = _vignetteMat;
            }
            _vignetteGo.SetActive(false);

            _sphereMesh = BuildInvertedSphereMesh(radius: 0.36f, lonSegments: 24, latSegments: 16);

            // 2. Top-most 360-degree Blackout Sphere (Teleport Blink, Occlusion Guard & Dying Overlay)
            _blackoutGo = new GameObject("VRComfortBlackout", typeof(MeshFilter), typeof(MeshRenderer));
            _blackoutGo.transform.SetParent(_overlayRoot, false);
            _blackoutGo.layer = uiLayer;

            _blackoutGo.GetComponent<MeshFilter>().sharedMesh = _sphereMesh;

            var blkRenderer = _blackoutGo.GetComponent<MeshRenderer>();
            blkRenderer.shadowCastingMode = ShadowCastingMode.Off;
            blkRenderer.receiveShadows = false;
            blkRenderer.sortingLayerID = 0;
            blkRenderer.sortingOrder = 32400;

            if (uiShader != null)
            {
                _blackoutMat = new Material(uiShader)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    renderQueue = 4300,
                    mainTexture = Texture2D.whiteTexture
                };
                _blackoutMat.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                _blackoutMat.SetColor(ColorID, Color.clear);
                blkRenderer.sharedMaterial = _blackoutMat;
            }
            _blackoutGo.SetActive(false);

            // 3. Scene Backdrop 360-degree Sphere (below Loading / BlackScreen logos / IntroVideo at 4150)
            _backdropGo = new GameObject("VRComfortBackdrop360");
            _backdropGo.transform.SetParent(_overlayRoot, false);
            _backdropGo.transform.localPosition = Vector3.zero;
            _backdropGo.transform.localRotation = Quaternion.identity;
            _backdropGo.transform.localScale = Vector3.one * 1.12f; // radius ~0.40m, outside top blackout sphere
            _backdropGo.layer = uiLayer;

            var backdropMf = _backdropGo.AddComponent<MeshFilter>();
            backdropMf.sharedMesh = _sphereMesh;
            _backdropRenderer = _backdropGo.AddComponent<MeshRenderer>();
            _backdropRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _backdropRenderer.receiveShadows = false;
            _backdropRenderer.sortingLayerID = 0;
            _backdropRenderer.sortingOrder = 32100;

            if (uiShader != null)
            {
                _backdropMat = new Material(uiShader)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    renderQueue = BackdropQueue,
                    mainTexture = Texture2D.whiteTexture
                };
                _backdropMat.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                _backdropMat.SetColor(ColorID, Color.clear);
                _backdropRenderer.sharedMaterial = _backdropMat;
            }
            _backdropGo.SetActive(false);

            // 3. Anti-Clipping Warning Canvas
            _warningGo = new GameObject("VRPushBackWarning", typeof(RectTransform), typeof(Canvas));
            _warningGo.transform.SetParent(_overlayRoot, false);
            _warningGo.transform.localPosition = new Vector3(0f, 0f, 0.85f);
            _warningGo.transform.localRotation = Quaternion.identity;
            _warningGo.layer = uiLayer;

            _warningCanvas = _warningGo.GetComponent<Canvas>();
            _warningCanvas.renderMode = RenderMode.WorldSpace;
            _warningCanvas.overrideSorting = true;
            _warningCanvas.sortingLayerID = 0;
            _warningCanvas.sortingOrder = 32500;

            var warnRt = _warningGo.GetComponent<RectTransform>();
            warnRt.sizeDelta = new Vector2(720f, 160f);
            warnRt.localScale = Vector3.one * 0.00065f;

            var textGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            textGo.transform.SetParent(_warningGo.transform, false);
            textGo.layer = uiLayer;

            _warningText = textGo.GetComponent<TextMeshProUGUI>();
            _warningText.text = "STEP BACK";
            _warningText.fontSize = 54f;
            _warningText.alignment = TextAlignmentOptions.Center;
            _warningText.color = new Color(0.95f, 0.72f, 0.25f, 0f);
            _warningText.raycastTarget = false;
            _warningText.richText = false;

            var textRt = _warningText.rectTransform;
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = Vector2.zero;
            textRt.offsetMax = Vector2.zero;

            _warningGo.SetActive(false);
        }

        private Mesh BuildVignetteMesh()
        {
            var mesh = new Mesh
            {
                name = "VRComfortVignetteMesh",
                hideFlags = HideFlags.HideAndDontSave
            };
            mesh.MarkDynamic();

            int[] tris = new int[(VignetteRings - 1) * VignetteSegments * 6];
            int ti = 0;
            for (int r = 0; r < VignetteRings - 1; r++)
            {
                int rowA = r * VignetteSegments;
                int rowB = (r + 1) * VignetteSegments;
                for (int s = 0; s < VignetteSegments; s++)
                {
                    int next = (s + 1) % VignetteSegments;
                    int a0 = rowA + s;
                    int a1 = rowA + next;
                    int b0 = rowB + s;
                    int b1 = rowB + next;

                    tris[ti++] = a0;
                    tris[ti++] = b0;
                    tris[ti++] = a1;

                    tris[ti++] = a1;
                    tris[ti++] = b0;
                    tris[ti++] = b1;
                }
            }

            UpdateVignetteBuffers(0f, 0f);
            mesh.SetVertices(_vigVerts);
            mesh.SetColors(_vigColors);
            mesh.SetTriangles(tris, 0, calculateBounds: false);
            mesh.bounds = new Bounds(new Vector3(0f, 0f, VignetteDepth), new Vector3(20f, 20f, 2f));
            return mesh;
        }

        private void UpdateVignetteGeometry(float motion, float intensity)
        {
            if (_vignetteMesh == null)
                return;

            UpdateVignetteBuffers(motion, intensity);
            _vignetteMesh.SetVertices(_vigVerts);
            _vignetteMesh.SetColors(_vigColors);
        }

        private void UpdateVignetteBuffers(float motion, float intensity)
        {
            float m = Mathf.Clamp01(motion);
            float s = Mathf.Clamp01(intensity);
            float mEase = m * m * (3f - 2f * m);

            float outerAlpha = Mathf.Clamp01(mEase * Mathf.Lerp(0.75f, 1.0f, s));
            byte midA = (byte)Mathf.RoundToInt(outerAlpha * 0.42f * 255f);
            byte fullA = (byte)Mathf.RoundToInt(outerAlpha * 255f);

            // At depth 1.6m (Quest 3 half-FOV ~48° V / ~54° H):
            // 30% -> clear ~68° FOV, dark rim ~89° FOV
            // 100% -> clear ~27° FOV, full black ~51° FOV
            float targetR0 = Mathf.Lerp(1.38f, 0.38f, s);
            float targetR2 = Mathf.Lerp(1.92f, 0.76f, s);

            float r0 = Mathf.Lerp(1.85f, targetR0, mEase);
            float r2 = Mathf.Lerp(2.40f, targetR2, mEase);
            float r1 = Mathf.Lerp(r0, r2, 0.45f);

            Color32 c0 = new Color32(0, 0, 0, 0);
            Color32 c1 = new Color32(0, 0, 0, midA);
            Color32 c2 = new Color32(0, 0, 0, fullA);

            for (int sIdx = 0; sIdx < VignetteSegments; sIdx++)
            {
                float cx = _cosTable[sIdx];
                float sy = _sinTable[sIdx];

                int i0 = sIdx;
                int i1 = VignetteSegments + sIdx;
                int i2 = VignetteSegments * 2 + sIdx;
                int i3 = VignetteSegments * 3 + sIdx;

                _vigVerts[i0] = new Vector3(cx * r0, sy * r0, VignetteDepth);
                _vigVerts[i1] = new Vector3(cx * r1, sy * r1, VignetteDepth);
                _vigVerts[i2] = new Vector3(cx * r2, sy * r2, VignetteDepth);
                _vigVerts[i3] = new Vector3(cx * VignetteOuterSkirtRadius, sy * VignetteOuterSkirtRadius, VignetteDepth);

                _vigColors[i0] = c0;
                _vigColors[i1] = c1;
                _vigColors[i2] = c2;
                _vigColors[i3] = c2;
            }
        }

        private static Mesh BuildInvertedSphereMesh(float radius, int lonSegments, int latSegments)
        {
            var mesh = new Mesh
            {
                name = "VRInvertedSphere360",
                hideFlags = HideFlags.HideAndDontSave
            };

            int vertCount = (latSegments + 1) * (lonSegments + 1);
            var verts = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var tris = new int[latSegments * lonSegments * 6];

            int v = 0;
            for (int lat = 0; lat <= latSegments; lat++)
            {
                float theta = Mathf.PI * lat / latSegments;
                float sinT = Mathf.Sin(theta);
                float cosT = Mathf.Cos(theta);

                for (int lon = 0; lon <= lonSegments; lon++)
                {
                    float phi = 2f * Mathf.PI * lon / lonSegments;
                    verts[v] = new Vector3(
                        radius * sinT * Mathf.Cos(phi),
                        radius * cosT,
                        radius * sinT * Mathf.Sin(phi));
                    uvs[v] = new Vector2((float)lon / lonSegments, 1f - (float)lat / latSegments);
                    v++;
                }
            }

            int t = 0;
            int stride = lonSegments + 1;
            for (int lat = 0; lat < latSegments; lat++)
            {
                for (int lon = 0; lon < lonSegments; lon++)
                {
                    int p00 = lat * stride + lon;
                    int p10 = (lat + 1) * stride + lon;
                    int p01 = p00 + 1;
                    int p11 = p10 + 1;

                    // Clockwise when viewed from inside the sphere
                    tris[t++] = p00;
                    tris[t++] = p10;
                    tris[t++] = p01;

                    tris[t++] = p10;
                    tris[t++] = p11;
                    tris[t++] = p01;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (radius * 2.5f));
            return mesh;
        }

        private void EnsureWarningFont()
        {
            if (_warningText == null || _warningFont != null)
                return;

            var hud = Managers.GetManager<BaseHudHandler>();
            TMP_FontAsset? targetFont = hud != null && hud.textPositionDecoration != null
                ? hud.textPositionDecoration.font
                : TMP_Settings.defaultFontAsset;

            if (targetFont == null)
                return;

            _warningFont = targetFont;
            _warningText.font = targetFont;

            if (targetFont.material != null)
            {
                if (_warningFontMat != null) Destroy(_warningFontMat);
                _warningFontMat = new Material(targetFont.material) { hideFlags = HideFlags.HideAndDontSave };
                _warningFontMat.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                _warningFontMat.renderQueue = 4320;
                _warningText.fontSharedMaterial = _warningFontMat;
            }
        }
    }
}
