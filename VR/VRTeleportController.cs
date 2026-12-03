using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using UnityEngine.SceneManagement;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Parabolic VR teleportation controller with distance/height limits, slope checks,
    /// capsule clearance validation, fall-velocity reset, and AssetBundle reticles (Teleport_Valid / Teleport_Blocking).
    /// </summary>
    [DefaultExecutionOrder(5)]
    public class VRTeleportController : MonoBehaviour
    {
        private const float MaxTeleportDistance = 10f;
        private const float MaxTeleportHeightDelta = 2.5f;

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRTeleportController? _instance;

        public static bool IsAiming => _instance != null && _instance._isAiming;

        private bool _isAiming;
        private bool _hasValidTarget;
        private bool _prevHasValidTarget;
        private Vector3 _validLandingPoint;

        private LineRenderer? _arcLine;
        private static Material? s_ArcMaterial;

        private GameObject? _validReticle;
        private GameObject? _blockingReticle;

        // If the teardrop nose on Teleport_Valid points sideways or backwards in the prefab,
        // adjust this offset (e.g. 90f, -90f, or 180f).
        private const float ValidReticleYawOffset = 0f;

        private const int ArcMaxSteps = 32;
        private const float ArcStepTime = 0.05f;
        private const float ArcLaunchSpeed = 10.5f;
        private const float ArcGravity = -12.5f;
        private const float MaxDownwardDrop = 18f;
        private const float ReticleSurfaceOffset = 0.025f;

        private static readonly Vector3[] s_ArcPoints = new Vector3[ArcMaxSteps + 1];
        private static readonly RaycastHit[] s_RaycastHits = new RaycastHit[16];
        private static readonly Collider[] s_OverlapColliders = new Collider[16];
        private static readonly FieldInfo? s_MovableFallField = AccessTools.Field(typeof(PlayerMovable), "_fall");

        private static readonly Color ValidArcStart = new Color(0.2f, 0.9f, 1f, 0.95f);
        private static readonly Color ValidArcEnd = new Color(0.2f, 0.9f, 1f, 0.45f);
        private static readonly Color InvalidArcStart = new Color(1f, 0.2f, 0.2f, 0.95f);
        private static readonly Color InvalidArcEnd = new Color(1f, 0.2f, 0.2f, 0.35f);

        private int _raycastMask;
        private int _cachedPlayerLayer = -1;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (s_MovableFallField == null)
            {
                _log.LogWarning("[VRTeleportController] Field 'PlayerMovable._fall' not found; fall-velocity reset on teleport will rely on PlayerFallDamage only.");
            }

            if (_go == null)
            {
                _go = new GameObject("VRTeleportController");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRTeleportController>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRTeleportController] Initialized VR Teleport Controller.");
        }

        public static void Shutdown()
        {
            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }

            if (s_ArcMaterial != null)
            {
                Destroy(s_ArcMaterial);
                s_ArcMaterial = null;
            }
        }

        public static void BeginAim()
        {
            if (_instance == null || _instance._isAiming)
                return;

            _instance._isAiming = true;
            _instance._hasValidTarget = false;
            _instance._prevHasValidTarget = false;
            _instance.EnsureReticlesSpawned();
        }

        public static void CancelAim()
        {
            if (_instance == null || !_instance._isAiming)
                return;

            _instance._isAiming = false;
            _instance._hasValidTarget = false;
            _instance._prevHasValidTarget = false;
            _instance.HideVisuals();
        }

        public static void ExecuteAndEndAim()
        {
            if (_instance == null || !_instance._isAiming)
                return;

            bool shouldTeleport = _instance._hasValidTarget;
            Vector3 targetPoint = _instance._validLandingPoint;

            _instance._isAiming = false;
            _instance._hasValidTarget = false;
            _instance._prevHasValidTarget = false;
            _instance.HideVisuals();

            if (shouldTeleport)
            {
                if (VRConfig.TeleportBlink != null && VRConfig.TeleportBlink.Value &&
                    VRComfortOverlay.TryRequestTeleportBlink(targetPoint))
                {
                    return;
                }
                _instance.TeleportPlayerTo(targetPoint);
            }
        }

        internal static void CommitTeleportTo(Vector3 groundPoint)
        {
            _instance?.TeleportPlayerTo(groundPoint);
        }

        private void InitInternal()
        {
            SetupArcRenderer();
            EnsureReticlesSpawned();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (_validReticle != null) Destroy(_validReticle);
            if (_blockingReticle != null) Destroy(_blockingReticle);
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            CancelAim();
        }

        private void SetupArcRenderer()
        {
            _arcLine = gameObject.GetComponent<LineRenderer>() ?? gameObject.AddComponent<LineRenderer>();
            _arcLine.useWorldSpace = true;
            _arcLine.positionCount = 0;
            _arcLine.startWidth = 0.014f;
            _arcLine.endWidth = 0.007f;
            _arcLine.numCapVertices = 4;
            _arcLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _arcLine.receiveShadows = false;
            _arcLine.enabled = false;

            if (s_ArcMaterial == null)
            {
                Shader? shader = VRShaderFixup.FindShader(
                    "Sprites/Default",
                    "UI/Default",
                    "Universal Render Pipeline/Unlit");

                if (shader != null)
                {
                    s_ArcMaterial = new Material(shader)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        renderQueue = 3100
                    };
                }
            }

            if (s_ArcMaterial != null)
            {
                _arcLine.sharedMaterial = s_ArcMaterial;
            }
        }

        private void EnsureReticlesSpawned()
        {
            int ignoreLayer = LayerMask.NameToLayer("Ignore Raycast");
            if (ignoreLayer < 0) ignoreLayer = 2;

            if (_validReticle == null)
            {
                _validReticle = SpawnReticle("Teleport_Valid", new Color(0.95f, 0.98f, 1f, 1f), ignoreLayer);
            }

            if (_blockingReticle == null)
            {
                _blockingReticle = SpawnReticle("Teleport_Blocking", new Color(1f, 0.15f, 0.15f, 1f), ignoreLayer);
            }
        }

        private GameObject SpawnReticle(string prefabName, Color fallbackColor, int layer)
        {
            GameObject? prefab = VRAssetBundles.LoadPrefab(VRAssetBundles.ControllersBundle, prefabName, unloadObjectsOnShutdown: true);
            GameObject instance;

            if (prefab != null)
            {
                instance = Instantiate(prefab);
                instance.name = prefabName;
                _log?.LogInfo($"[VRTeleportController] Instantiated '{prefabName}' from AssetBundle.");
            }
            else
            {
                instance = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                instance.name = prefabName + "_Fallback";
                instance.transform.localScale = new Vector3(0.55f, 0.015f, 0.55f);
                _log?.LogWarning($"[VRTeleportController] Prefab '{prefabName}' not found in AssetBundle; using cylinder fallback.");
            }

            DontDestroyOnLoad(instance);
            VRGameContext.StripColliders(instance);
            VRGameContext.SetLayerRecursively(instance, layer);
            VRShaderFixup.RebindInvalidMaterials(instance, fallbackColor);

            instance.SetActive(false);
            return instance;
        }

        private void HideVisuals()
        {
            if (_arcLine != null) _arcLine.enabled = false;
            if (_validReticle != null && _validReticle.activeSelf) _validReticle.SetActive(false);
            if (_blockingReticle != null && _blockingReticle.activeSelf) _blockingReticle.SetActive(false);
        }

        private void LateUpdate()
        {
            if (!_isAiming)
                return;

            if (VRManager.IsShuttingDown || VRManager.IsQuitting || VRInputManager.IsUiMode)
            {
                CancelAim();
                return;
            }

            var player = VRGameContext.GetActivePlayer();
            if (player == null || !player.TryGetComponent<CharacterController>(out var cc) || !cc.enabled)
            {
                _hasValidTarget = false;
                HideVisuals();
                return;
            }

            Transform? origin = VRControllerManager.OffhandPointerOriginTransform;
            if (origin == null || !origin.gameObject.activeInHierarchy)
            {
                origin = VRControllerManager.OffhandControllerTransform;
            }
            if (origin == null)
            {
                _hasValidTarget = false;
                HideVisuals();
                return;
            }

            UpdateParabolicArc(origin, player, cc);
        }

        private void EnsureRaycastMaskForPlayer(int playerLayer)
        {
            if (_cachedPlayerLayer == playerLayer)
                return;

            _cachedPlayerLayer = playerLayer;
            int ignoreLayer = LayerMask.NameToLayer("Ignore Raycast");
            int uiLayer = LayerMask.NameToLayer("UI");
            int mapLayer = LayerMask.NameToLayer("OnlyOnMap");

            int mask = 0;
            for (int layer = 0; layer < 32; layer++)
            {
                if (layer == ignoreLayer || layer == uiLayer || layer == mapLayer)
                    continue;

                if (!Physics.GetIgnoreLayerCollision(playerLayer, layer))
                {
                    mask |= (1 << layer);
                }
            }

            _raycastMask = mask;
        }

        private void UpdateParabolicArc(Transform origin, PlayerMainController player, CharacterController cc)
        {
            EnsureRaycastMaskForPlayer(player.gameObject.layer);

            Vector3 startPos = origin.position;
            Vector3 forward = origin.forward;
            Transform? offhandTransform = VRControllerManager.OffhandControllerTransform;
            UnityEngine.XR.XRNode offNode = VRControllerManager.IsLeftHanded
                ? UnityEngine.XR.XRNode.RightHand
                : UnityEngine.XR.XRNode.LeftHand;
            if (VRHandGloves.TryGetPointerRay(offhandTransform, offNode, out Vector3 gloveOrig, out Vector3 gloveDir))
            {
                startPos = gloveOrig;
                forward = gloveDir;
            }

            // Block teleport if player leaned their head or reached controller through a wall/glass
            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam != null)
            {
                Vector3 capsuleCenter = player.transform.TransformPoint(cc.center);
                Vector3 headPos = cam.transform.position;

                if (TryCheckBlockedSegment(capsuleCenter, headPos, player.transform, out RaycastHit headBlockHit))
                {
                    ShowBlockingOnly(headBlockHit.point, headBlockHit.normal);
                    return;
                }

                if (TryCheckBlockedSegment(headPos, startPos, player.transform, out RaycastHit handBlockHit))
                {
                    ShowBlockingOnly(handBlockHit.point, handBlockHit.normal);
                    return;
                }
            }

            Vector3 velocity = forward * ArcLaunchSpeed;
            Vector3 gravityVec = new Vector3(0f, ArcGravity, 0f);

            s_ArcPoints[0] = startPos;
            int pointCount = 1;

            bool hasHit = false;
            RaycastHit hitInfo = default;

            Vector3 prevPos = startPos;
            for (int step = 1; step <= ArcMaxSteps; step++)
            {
                float t = step * ArcStepTime;
                Vector3 nextPos = startPos + velocity * t + gravityVec * (0.5f * t * t);

                Vector3 seg = nextPos - prevPos;
                float segLen = seg.magnitude;

                if (segLen > 0.0001f && TrySegmentRaycast(prevPos, seg / segLen, segLen, player.transform, out RaycastHit segHit))
                {
                    hasHit = true;
                    hitInfo = segHit;
                    s_ArcPoints[pointCount++] = segHit.point;
                    break;
                }

                s_ArcPoints[pointCount++] = nextPos;
                prevPos = nextPos;
            }

            bool isValid = false;
            if (hasHit)
            {
                isValid = ValidateLandingPoint(hitInfo, player, cc);
            }

            _hasValidTarget = isValid;
            if (isValid && !_prevHasValidTarget)
            {
                VRHaptics.PulseTeleportLock();
            }
            _prevHasValidTarget = isValid;
            if (isValid)
            {
                _validLandingPoint = hitInfo.point;
            }

            if (_arcLine != null)
            {
                _arcLine.enabled = true;
                _arcLine.positionCount = pointCount;
                _arcLine.SetPositions(s_ArcPoints);
                _arcLine.startColor = isValid ? ValidArcStart : InvalidArcStart;
                _arcLine.endColor = isValid ? ValidArcEnd : InvalidArcEnd;
            }

            if (hasHit)
            {
                if (isValid)
                {
                    if (_blockingReticle != null && _blockingReticle.activeSelf) _blockingReticle.SetActive(false);
                    if (_validReticle != null)
                    {
                        _validReticle.transform.position = hitInfo.point + hitInfo.normal * ReticleSurfaceOffset;
                        _validReticle.transform.rotation = ComputeValidReticleRotation(hitInfo.normal);
                        if (!_validReticle.activeSelf) _validReticle.SetActive(true);
                    }
                }
                else
                {
                    if (_validReticle != null && _validReticle.activeSelf) _validReticle.SetActive(false);
                    PlaceBlockingReticle(hitInfo.point, hitInfo.normal);
                }
            }
            else
            {
                if (_validReticle != null && _validReticle.activeSelf) _validReticle.SetActive(false);
                if (_blockingReticle != null && _blockingReticle.activeSelf) _blockingReticle.SetActive(false);
            }
        }

        private bool TryCheckBlockedSegment(Vector3 from, Vector3 to, Transform playerRoot, out RaycastHit blockHit)
        {
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist > 0.05f && TrySegmentRaycast(from, delta / dist, dist, playerRoot, out blockHit))
                return true;

            blockHit = default;
            return false;
        }

        private void ShowBlockingOnly(Vector3 point, Vector3 normal)
        {
            _hasValidTarget = false;
            if (_arcLine != null && _arcLine.enabled) _arcLine.enabled = false;
            if (_validReticle != null && _validReticle.activeSelf) _validReticle.SetActive(false);
            PlaceBlockingReticle(point, normal);
        }

        private void PlaceBlockingReticle(Vector3 point, Vector3 normal)
        {
            if (_blockingReticle == null)
                return;

            _blockingReticle.transform.position = point + normal * ReticleSurfaceOffset;
            _blockingReticle.transform.rotation = ComputeBlockingReticleRotation(normal);
            if (!_blockingReticle.activeSelf) _blockingReticle.SetActive(true);
        }

        private bool TrySegmentRaycast(Vector3 origin, Vector3 dir, float dist, Transform playerRoot, out RaycastHit bestHit)
        {
            return VRGameContext.TryRaycastClosestIgnoring(origin, dir, dist, _raycastMask, playerRoot, s_RaycastHits, out bestHit);
        }

        private bool ValidateLandingPoint(RaycastHit hit, PlayerMainController player, CharacterController cc)
        {
            // 1. Horizontal distance cap
            Vector3 playerPos = player.transform.position;
            float dx = hit.point.x - playerPos.x;
            float dz = hit.point.z - playerPos.z;
            if (dx * dx + dz * dz > MaxTeleportDistance * MaxTeleportDistance)
                return false;

            // 2. Vertical step-up / drop-down caps
            float capsuleBottomOffset = cc.center.y - (cc.height * 0.5f);
            float playerFeetY = playerPos.y + capsuleBottomOffset;
            float heightDelta = hit.point.y - playerFeetY;

            if (heightDelta > MaxTeleportHeightDelta)
                return false;
            if (heightDelta < -MaxDownwardDrop)
                return false;

            // 3. Walkable slope check
            float maxSlope = Mathf.Min(cc.slopeLimit, 45f);
            if (Vector3.Angle(hit.normal, Vector3.up) > maxSlope)
                return false;

            // 4. Capsule clearance check (no clipping into walls, props, or low ceilings)
            return HasCapsuleClearance(hit.point, cc, player.transform);
        }

        private bool HasCapsuleClearance(Vector3 groundPoint, CharacterController cc, Transform playerRoot)
        {
            float radius = Mathf.Max(0.15f, cc.radius * 0.85f);
            float height = Mathf.Max(radius * 2f + 0.1f, cc.height);

            // Lift bottom sphere slightly so floor seam unevenness doesn't cause false positives
            Vector3 pBottom = groundPoint + Vector3.up * (radius + 0.15f);
            Vector3 pTop = groundPoint + Vector3.up * (height - radius);
            if (pTop.y < pBottom.y) pTop = pBottom;

            int count = Physics.OverlapCapsuleNonAlloc(pBottom, pTop, radius, s_OverlapColliders, _raycastMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var col = s_OverlapColliders[i];
                if (col == null || col.transform.IsChildOf(playerRoot))
                    continue;

                return false;
            }

            return true;
        }

        private void TeleportPlayerTo(Vector3 groundPoint)
        {
            var player = VRGameContext.GetActivePlayer();
            if (player == null || !player.TryGetComponent<CharacterController>(out var cc) || !cc.enabled)
                return;

            float capsuleBottomOffset = cc.center.y - (cc.height * 0.5f);
            float targetRootY = groundPoint.y - capsuleBottomOffset + 0.03f;

            // Preserve room-scale HMD offset if landing with head centered at groundPoint is also clear;
            // otherwise land the CharacterController capsule directly at groundPoint to guarantee zero clipping.
            Vector3 finalRootPos = new Vector3(groundPoint.x, targetRootY, groundPoint.z);

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam != null)
            {
                Vector3 hmdOffset = cam.transform.position - player.transform.position;
                hmdOffset.y = 0f;
                if (hmdOffset.sqrMagnitude > 0.0025f)
                {
                    Vector3 compensatedGround = new Vector3(groundPoint.x - hmdOffset.x, groundPoint.y, groundPoint.z - hmdOffset.z);
                    bool wallBetween = TryCheckBlockedSegment(
                        groundPoint + Vector3.up * 0.45f,
                        compensatedGround + Vector3.up * 0.45f,
                        player.transform,
                        out _);
                    if (!wallBetween &&
                        TrySegmentRaycast(compensatedGround + Vector3.up * 0.25f, Vector3.down, 0.55f, player.transform, out RaycastHit floorHit) &&
                        Vector3.Angle(floorHit.normal, Vector3.up) <= Mathf.Min(cc.slopeLimit, 45f) &&
                        HasCapsuleClearance(floorHit.point, cc, player.transform))
                    {
                        finalRootPos = new Vector3(compensatedGround.x, floorHit.point.y - capsuleBottomOffset + 0.03f, compensatedGround.z);
                    }
                }
            }

            cc.enabled = false;
            player.transform.position = finalRootPos;
            cc.enabled = true;
            Physics.SyncTransforms();

            if (player.TryGetComponent<PlayerMovable>(out var movable))
            {
                s_MovableFallField?.SetValue(movable, 0f);
            }

            if (player.TryGetComponent<PlayerFallDamage>(out var fallDamage))
            {
                fallDamage.ResetLastGroundPlace();
            }

            VRHaptics.PulseTeleportExecute();
            VRComfortOverlay.NotifyTeleported();
        }

        private static Quaternion ComputeValidReticleRotation(Vector3 hitNormal)
        {
            Camera? cam = VRGameContext.GetActiveCamera();
            Vector3 desiredForward = cam != null ? cam.transform.forward : Vector3.forward;
            desiredForward = Vector3.ProjectOnPlane(desiredForward, hitNormal);
            if (desiredForward.sqrMagnitude < 0.001f)
            {
                desiredForward = Vector3.ProjectOnPlane(Vector3.forward, hitNormal);
                if (desiredForward.sqrMagnitude < 0.001f)
                    desiredForward = Vector3.right;
            }

            Quaternion rot = Quaternion.LookRotation(desiredForward.normalized, hitNormal);
            if (Mathf.Abs(ValidReticleYawOffset) > 0.01f)
            {
                rot *= Quaternion.Euler(0f, ValidReticleYawOffset, 0f);
            }
            return rot;
        }

        private static Quaternion ComputeBlockingReticleRotation(Vector3 hitNormal)
        {
            Vector3 refFwd = Vector3.ProjectOnPlane(Vector3.forward, hitNormal);
            if (refFwd.sqrMagnitude < 0.001f)
                refFwd = Vector3.ProjectOnPlane(Vector3.right, hitNormal);

            return Quaternion.LookRotation(refFwd.normalized, hitNormal);
        }
    }
}
