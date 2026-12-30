using System;
using BepInEx.Logging;
using SpaceCraft;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;

namespace ThePlanetVRafter.VR
{
    public enum HapticHand
    {
        Left,
        Right,
        Dominant,
        Offhand,
        Both
    }

    /// <summary>
    /// Stage 6A: Zero-GC procedural OpenXR haptic synthesizer & per-hand mixer tuned for
    /// fast voice-coil actuators (Meta Quest 3 Touch Plus TruTouch).
    /// Blends crisp micro-pulses, multi-stage envelopes, textured continuous layers
    /// (mining, deconstruction, jetpack, rover suspension/road, seismic impacts),
    /// and a physiological lub-dub low-oxygen heartbeat, using StopHaptics() for instant braking.
    /// </summary>
    [DefaultExecutionOrder(250)]
    public class VRHaptics : MonoBehaviour
    {
        private enum EnvelopeShape : byte
        {
            Constant,
            LinearDecay,
            EaseOut,
            TwoStageLock,
            PulseTrain
        }

        private struct HapticSlot
        {
            public bool Active;
            public float StartTime;
            public float Duration;
            public float StartAmp;
            public float EndAmp;
            public float ModFreqHz;
            public EnvelopeShape Shape;
            public bool IsUi;
        }

        private const int SlotsPerHand = 8;
        private const float MinOutputThreshold = 0.006f;
        private const float UiHoverCooldown = 0.045f;
        private const float UiSliderTickCooldown = 0.035f;

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRHaptics? _instance;

        private readonly HapticSlot[] _leftSlots = new HapticSlot[SlotsPerHand];
        private readonly HapticSlot[] _rightSlots = new HapticSlot[SlotsPerHand];

        // Cached haptic capabilities per InputDevice
        private InputDevice _leftCapDevice;
        private InputDevice _rightCapDevice;
        private bool _leftSupportsImpulse;
        private bool _rightSupportsImpulse;

        private bool _leftWasVibrating;
        private bool _rightWasVibrating;

        // UI anti-buzz cooldowns
        private float _lastLeftUiHoverTime;
        private float _lastRightUiHoverTime;
        private float _lastLeftSliderTickTime;
        private float _lastRightSliderTickTime;

        // Continuous gameplay layers
        private bool _jetpackActive;
        private bool _deconstructActive;
        private float _deconstructEndTime;

        private float _shakeAmp;
        private float _shakeDecreaseRate;

        private float _vehicleSpeedNorm;
        private bool _vehicleGrounded;

        // Cached player mining & O2 references (Zero-GC)
        private PlayerMainController? _cachedPlayer;
        private MultiToolMine? _cachedMine;
        private float _nextVitalsPollTime;
        private float _criticalSeverity;
        private float _heartbeatPhase;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRHaptics");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRHaptics>();
                SceneManager.sceneLoaded += _instance.OnSceneLoaded;
            }
            _log.LogInfo("[VRHaptics] Initialized OpenXR Haptic Synthesizer.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                SceneManager.sceneLoaded -= _instance.OnSceneLoaded;
                _instance.StopAllImmediate();
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        private void OnDisable()
        {
            StopAllImmediate();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _cachedPlayer = null;
                _cachedMine = null;
                _criticalSeverity = 0f;
                StopAllImmediate();
            }
        }

        // =====================================================================
        // PUBLIC API: UI HAPTICS
        // =====================================================================

        public static void PulseUiHover(XRNode node)
        {
            var inst = _instance;
            if (inst == null || !CanPlayUiHaptics())
                return;

            float now = Time.unscaledTime;
            if (node == XRNode.LeftHand)
            {
                if (now - inst._lastLeftUiHoverTime < UiHoverCooldown) return;
                inst._lastLeftUiHoverTime = now;
                inst.EnqueueSlot(inst._leftSlots, 0.015f, 0.075f, 0.03f, 0f, EnvelopeShape.EaseOut, isUi: true);
            }
            else
            {
                if (now - inst._lastRightUiHoverTime < UiHoverCooldown) return;
                inst._lastRightUiHoverTime = now;
                inst.EnqueueSlot(inst._rightSlots, 0.015f, 0.075f, 0.03f, 0f, EnvelopeShape.EaseOut, isUi: true);
            }
        }

        public static void PulseUiClick(XRNode node)
        {
            if (!CanPlayUiHaptics()) return;
            _instance?.Enqueue(NodeToHand(node), 0.022f, 0.24f, 0.05f, 0f, EnvelopeShape.EaseOut, isUi: true);
        }

        public static void PulseUiRightClick(XRNode node)
        {
            if (!CanPlayUiHaptics()) return;
            _instance?.Enqueue(NodeToHand(node), 0.030f, 0.28f, 0.06f, 0f, EnvelopeShape.TwoStageLock, isUi: true);
        }

        public static void PulseUiSliderTick(XRNode node)
        {
            var inst = _instance;
            if (inst == null || !CanPlayUiHaptics())
                return;

            float now = Time.unscaledTime;
            if (node == XRNode.LeftHand)
            {
                if (now - inst._lastLeftSliderTickTime < UiSliderTickCooldown) return;
                inst._lastLeftSliderTickTime = now;
                inst.EnqueueSlot(inst._leftSlots, 0.012f, 0.11f, 0.04f, 0f, EnvelopeShape.Constant, isUi: true);
            }
            else
            {
                if (now - inst._lastRightSliderTickTime < UiSliderTickCooldown) return;
                inst._lastRightSliderTickTime = now;
                inst.EnqueueSlot(inst._rightSlots, 0.012f, 0.11f, 0.04f, 0f, EnvelopeShape.Constant, isUi: true);
            }
        }

        public static void PulseUiHandOff(XRNode node)
        {
            if (!CanPlayUiHaptics()) return;
            _instance?.Enqueue(NodeToHand(node), 0.026f, 0.19f, 0.04f, 0f, EnvelopeShape.EaseOut, isUi: true);
        }

        public static void PulseKeyboardKey(XRNode node)
        {
            if (!CanPlayUiHaptics()) return;
            _instance?.Enqueue(NodeToHand(node), 0.016f, 0.20f, 0.04f, 0f, EnvelopeShape.EaseOut, isUi: true);
        }

        public static void PulseTestDemo()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Both, 0.14f, 0.58f, 0.12f, 0f, EnvelopeShape.TwoStageLock, isUi: true);
        }

        // =====================================================================
        // PUBLIC API: WRIST WATCH & TELEPORT
        // =====================================================================

        public static void PulseWatchWake()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Offhand, 0.025f, 0.11f, 0.02f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseWatchTap()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Dominant, 0.020f, 0.21f, 0.05f, 0f, EnvelopeShape.EaseOut, isUi: false);
            _instance?.Enqueue(HapticHand.Offhand, 0.018f, 0.09f, 0.02f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulsePauseHoldConfirm()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Right, 0.032f, 0.28f, 0.06f, 0f, EnvelopeShape.TwoStageLock, isUi: false);
        }

        public static void PulseTeleportLock()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Offhand, 0.016f, 0.14f, 0.04f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseTeleportExecute()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Both, 0.055f, 0.26f, 0.03f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        // =====================================================================
        // PUBLIC API: GAMEPLAY, MULTITOOL, BUILDING, IMPACTS & VEHICLES
        // =====================================================================

        public static void PulseGrab()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Dominant, 0.028f, 0.28f, 0.05f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseCreateGhost()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Dominant, 0.022f, 0.14f, 0.03f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseBuildGhost()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Dominant, 0.070f, 0.48f, 0.12f, 0f, EnvelopeShape.TwoStageLock, isUi: false);
            _instance?.Enqueue(HapticHand.Offhand, 0.038f, 0.16f, 0.03f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseToolSwitch()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Dominant, 0.018f, 0.22f, 0.05f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseMineComplete()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Dominant, 0.048f, 0.38f, 0.05f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void StartDeconstruct()
        {
            var inst = _instance;
            if (inst == null || !CanPlayHaptics()) return;

            inst._deconstructActive = true;
            inst._deconstructEndTime = Time.unscaledTime + 1.4f;
            inst.Enqueue(HapticHand.Dominant, 0.045f, 0.34f, 0.16f, 28f, EnvelopeShape.PulseTrain, isUi: false);
        }

        public static void StopDeconstruct()
        {
            var inst = _instance;
            if (inst == null) return;

            if (inst._deconstructActive)
            {
                inst._deconstructActive = false;
                if (CanPlayHaptics())
                {
                    inst.Enqueue(HapticHand.Dominant, 0.035f, 0.28f, 0.04f, 0f, EnvelopeShape.EaseOut, isUi: false);
                }
            }
        }

        public static void SetJetpackActive(bool active)
        {
            if (_instance != null)
            {
                _instance._jetpackActive = active;
            }
        }

        public static void NotifyCameraShake(float shakeValue, float decreaseValue)
        {
            var inst = _instance;
            if (inst == null || !CanPlayHaptics() || shakeValue <= 0.001f)
                return;

            // Map vanilla shakeValue (0.06 rocket, 0.15 explosion, 0.30 close meteor) into [0.18..0.95]
            float mapped = Mathf.Clamp(Mathf.Pow(shakeValue / 0.30f, 0.72f) * 0.95f, 0.16f, 0.95f);
            if (mapped > inst._shakeAmp)
            {
                inst._shakeAmp = mapped;
                // Preserve original shake duration ratio when converting decreaseValue
                inst._shakeDecreaseRate = decreaseValue > 0f
                    ? (mapped * (decreaseValue / Mathf.Max(0.001f, shakeValue)))
                    : 0f;
            }
        }

        public static void StopCameraShake()
        {
            if (_instance != null)
            {
                _instance._shakeAmp = 0f;
                _instance._shakeDecreaseRate = 0f;
            }
        }

        public static void PulseDamage(float decreaseSpeed = 1f)
        {
            if (!CanPlayHaptics()) return;
            float amp = Mathf.Clamp(0.55f + decreaseSpeed * 0.12f, 0.55f, 0.92f);
            _instance?.Enqueue(HapticHand.Both, 0.16f, amp, 0.08f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseFallImpact()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Both, 0.13f, 0.68f, 0.05f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseDeath()
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Both, 0.28f, 0.85f, 0.05f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseVehicleAction(float amp = 0.22f, float duration = 0.035f)
        {
            if (!CanPlayHaptics()) return;
            _instance?.Enqueue(HapticHand.Both, duration, amp, 0.04f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseVehicleLanding(float intensity)
        {
            if (!CanPlayHaptics()) return;
            float amp = Mathf.Clamp(0.22f + intensity * 0.48f, 0.22f, 0.72f);
            _instance?.Enqueue(HapticHand.Both, 0.10f, amp, 0.04f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void PulseVehicleImpact(float intensity)
        {
            if (!CanPlayHaptics()) return;
            float clamped = Mathf.Clamp01(intensity);
            float amp = Mathf.Lerp(0.24f, 0.85f, clamped);
            float dur = Mathf.Lerp(0.065f, 0.14f, clamped);
            _instance?.Enqueue(HapticHand.Both, dur, amp, 0.04f, 0f, EnvelopeShape.EaseOut, isUi: false);
        }

        public static void SetVehicleRumble(float speedNormalized, bool grounded)
        {
            if (_instance == null) return;
            _instance._vehicleSpeedNorm = Mathf.Clamp01(speedNormalized);
            _instance._vehicleGrounded = grounded;
        }

        // =====================================================================
        // FRAME SYNTHESIS & MIXER
        // =====================================================================

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
            {
                StopAllImmediate();
                return;
            }

            if (!CanPlayHaptics())
            {
                if (_leftWasVibrating || _rightWasVibrating)
                {
                    StopAllImmediate();
                }
                return;
            }

            float now = Time.unscaledTime;
            float dt = Time.unscaledDeltaTime;
            bool uiMode = VRInputManager.IsUiMode;
            bool gameplayActive = !uiMode && !UI.VRUIManager.IsIntroScene;

            // 1. Evaluate one-shot / envelope slots per hand
            float leftAmp = EvaluateSlots(_leftSlots, now, uiOnly: uiMode);
            float rightAmp = EvaluateSlots(_rightSlots, now, uiOnly: uiMode);

            // 2. Blend continuous gameplay layers (muted while paused / in UI menus)
            if (gameplayActive)
            {
                float domContinuous = 0f;
                float offContinuous = 0f;
                float bothContinuous = 0f;

                // 2a. Mining laser textured rumble on dominant hand
                if (IsLocalPlayerMining())
                {
                    float grit = 0.21f + 0.075f * Mathf.Sin(now * 37f) + 0.035f * Mathf.Sin(now * 63f);
                    domContinuous = Mathf.Max(domContinuous, grit);
                }

                // 2b. Deconstruction pulsed disassembler texture on dominant hand
                if (_deconstructActive)
                {
                    if (now >= _deconstructEndTime)
                    {
                        _deconstructActive = false;
                    }
                    else
                    {
                        float pulse = 0.5f + 0.5f * Mathf.Sin(now * 28f * Mathf.PI * 2f);
                        float deconAmp = 0.10f + 0.20f * (pulse * pulse);
                        domContinuous = Mathf.Max(domContinuous, deconAmp);
                    }
                }

                // 2c. Jetpack thruster hum (both hands)
                if (_jetpackActive || VRVehicleController.VrJetpackHeld)
                {
                    float flutter = 0.13f + 0.03f * Mathf.Sin(now * 29f);
                    bothContinuous = Mathf.Max(bothContinuous, flutter);
                }

                // 2d. Rover road/engine micro-rumble (both hands, subtle to avoid hand fatigue)
                if (VRVehicleController.IsDriving && _vehicleGrounded && _vehicleSpeedNorm > 0.06f)
                {
                    float road = Mathf.Lerp(0.025f, 0.095f, _vehicleSpeedNorm) * (0.82f + 0.18f * Mathf.Sin(now * 33f));
                    bothContinuous = Mathf.Max(bothContinuous, road);
                }

                // 2e. Seismic shake (meteors, rockets, explosions)
                if (_shakeAmp > 0.005f)
                {
                    float rumble = _shakeAmp * (0.78f + 0.22f * Mathf.Sin(now * 22f));
                    bothContinuous = Mathf.Max(bothContinuous, rumble);

                    if (_shakeDecreaseRate > 0f)
                    {
                        _shakeAmp = Mathf.Max(0f, _shakeAmp - _shakeDecreaseRate * Time.deltaTime);
                    }
                }

                // 2f. Critical vitals (O2 / Thirst / Health) physiological "lub-dub" heartbeat
                float hb = EvaluateCriticalHeartbeat(now, dt);
                if (hb > 0.001f)
                {
                    offContinuous = Mathf.Max(offContinuous, hb);
                    domContinuous = Mathf.Max(domContinuous, hb * 0.78f);
                }

                bool leftHanded = VRControllerManager.IsLeftHanded;
                float leftCont = Mathf.Max(bothContinuous, leftHanded ? domContinuous : offContinuous);
                float rightCont = Mathf.Max(bothContinuous, leftHanded ? offContinuous : domContinuous);

                leftAmp = Mathf.Max(leftAmp, leftCont);
                rightAmp = Mathf.Max(rightAmp, rightCont);
            }
            else if (_shakeAmp > 0f && _shakeDecreaseRate > 0f && Time.timeScale > 0f)
            {
                _shakeAmp = Mathf.Max(0f, _shakeAmp - _shakeDecreaseRate * Time.deltaTime);
            }

            float scale = VRConfig.HapticsIntensity != null ? VRConfig.HapticsIntensity.Value : 1f;
            float sendDuration = Mathf.Clamp(dt * 1.8f, 0.020f, 0.055f);

            ApplyToDevice(
                VRControllerManager.LeftDevice,
                ref _leftCapDevice,
                ref _leftSupportsImpulse,
                ref _leftWasVibrating,
                Mathf.Clamp01(leftAmp * scale),
                sendDuration);

            ApplyToDevice(
                VRControllerManager.RightDevice,
                ref _rightCapDevice,
                ref _rightSupportsImpulse,
                ref _rightWasVibrating,
                Mathf.Clamp01(rightAmp * scale),
                sendDuration);
        }

        private bool IsLocalPlayerMining()
        {
            var player = VRGameContext.GetActivePlayer();
            if (player == null)
            {
                _cachedPlayer = null;
                _cachedMine = null;
                return false;
            }

            if (player != _cachedPlayer || _cachedMine == null)
            {
                _cachedPlayer = player;
                _cachedMine = player.GetMultitool()?.GetMultiToolMine();
            }

            return _cachedMine != null && _cachedMine.enabled;
        }

        private float EvaluateCriticalHeartbeat(float now, float dt)
        {
            if (now >= _nextVitalsPollTime)
            {
                _nextVitalsPollTime = now + 0.25f;

                var health = PlayerGaugeHealth.Instance;
                float healthRatio = ReadGaugeRatio(health != null ? health.gaugeSlider : null, health != null ? health.infitinityContainer : null, out bool healthInf);

                // Stop heartbeat once the player is actually dead
                if (!healthInf && healthRatio <= 0.001f)
                {
                    _criticalSeverity = 0f;
                }
                else
                {
                    var o2 = PlayerGaugeOxygen.Instance;
                    float o2Ratio = ReadGaugeRatio(o2 != null ? o2.gaugeSlider : null, o2 != null ? o2.infitinityContainer : null, out bool o2Inf);

                    var thirst = PlayerGaugeThirst.Instance;
                    float thirstRatio = ReadGaugeRatio(thirst != null ? thirst.gaugeSlider : null, thirst != null ? thirst.infitinityContainer : null, out bool thirstInf);

                    float o2Sev = (!o2Inf && o2Ratio < 0.18f) ? Mathf.Clamp01(1f - o2Ratio / 0.18f) : 0f;
                    float thirstSev = (!thirstInf && thirstRatio < 0.12f) ? Mathf.Clamp01(1f - thirstRatio / 0.12f) * 0.85f : 0f;
                    float healthSev = (!healthInf && healthRatio < 0.30f) ? Mathf.Clamp01(1f - healthRatio / 0.30f) : 0f;

                    _criticalSeverity = Mathf.Max(o2Sev, Mathf.Max(thirstSev, healthSev));
                }
            }

            if (_criticalSeverity <= 0.001f)
            {
                _heartbeatPhase = 0f;
                return 0f;
            }

            float period = Mathf.Lerp(1.10f, 0.55f, _criticalSeverity);
            _heartbeatPhase += dt;
            if (_heartbeatPhase >= period)
            {
                _heartbeatPhase -= period;
            }

            float peak = Mathf.Lerp(0.20f, 0.48f, _criticalSeverity);

            // First beat ("lub"): 0.00s .. 0.085s
            if (_heartbeatPhase < 0.085f)
            {
                float u = _heartbeatPhase / 0.085f;
                return peak * Mathf.Sin(u * Mathf.PI);
            }

            // Second beat ("dub"): 0.155s .. 0.230s
            if (_heartbeatPhase >= 0.155f && _heartbeatPhase < 0.230f)
            {
                float u = (_heartbeatPhase - 0.155f) / 0.075f;
                return peak * 0.72f * Mathf.Sin(u * Mathf.PI);
            }

            return 0f;
        }

        private static float ReadGaugeRatio(UnityEngine.UI.Slider? slider, GameObject? infContainer, out bool isInfinite)
        {
            if (slider == null || slider.maxValue <= 0.001f)
            {
                isInfinite = true;
                return 1f;
            }

            isInfinite = infContainer != null && infContainer.activeSelf;
            return isInfinite ? 1f : Mathf.Clamp01(slider.value / slider.maxValue);
        }

        private static float EvaluateSlots(HapticSlot[] slots, float now, bool uiOnly)
        {
            float maxAmp = 0f;

            for (int i = 0; i < slots.Length; i++)
            {
                if (!slots[i].Active)
                    continue;

                float elapsed = now - slots[i].StartTime;
                float dur = slots[i].Duration;
                if (elapsed >= dur || dur <= 0.0001f)
                {
                    slots[i].Active = false;
                    continue;
                }

                if (uiOnly && !slots[i].IsUi)
                    continue;

                float t = Mathf.Clamp01(elapsed / dur);
                float amp;

                switch (slots[i].Shape)
                {
                    case EnvelopeShape.Constant:
                        amp = slots[i].StartAmp;
                        break;

                    case EnvelopeShape.LinearDecay:
                        amp = Mathf.Lerp(slots[i].StartAmp, slots[i].EndAmp, t);
                        break;

                    case EnvelopeShape.EaseOut:
                    {
                        float inv = 1f - t;
                        amp = Mathf.Lerp(slots[i].EndAmp, slots[i].StartAmp, inv * inv);
                        break;
                    }

                    case EnvelopeShape.TwoStageLock:
                        amp = t < 0.35f
                            ? slots[i].StartAmp
                            : Mathf.Lerp(slots[i].StartAmp * 0.55f, slots[i].EndAmp, (t - 0.35f) / 0.65f);
                        break;

                    case EnvelopeShape.PulseTrain:
                    {
                        float baseAmp = Mathf.Lerp(slots[i].StartAmp, slots[i].EndAmp, t);
                        float wave = 0.5f + 0.5f * Mathf.Sin(elapsed * slots[i].ModFreqHz * Mathf.PI * 2f);
                        amp = baseAmp * (0.35f + 0.65f * wave);
                        break;
                    }

                    default:
                        amp = slots[i].StartAmp;
                        break;
                }

                if (amp > maxAmp)
                    maxAmp = amp;
            }

            return maxAmp;
        }

        private void ApplyToDevice(
            InputDevice device,
            ref InputDevice capDevice,
            ref bool supportsImpulse,
            ref bool wasVibrating,
            float amplitude,
            float duration)
        {
            if (!device.isValid)
            {
                wasVibrating = false;
                return;
            }

            if (device != capDevice)
            {
                capDevice = device;
                supportsImpulse = device.TryGetHapticCapabilities(out HapticCapabilities caps) && caps.supportsImpulse;
            }

            if (!supportsImpulse)
            {
                wasVibrating = false;
                return;
            }

            if (amplitude >= MinOutputThreshold)
            {
                device.SendHapticImpulse(0u, amplitude, duration);
                wasVibrating = true;
            }
            else if (wasVibrating)
            {
                device.StopHaptics();
                wasVibrating = false;
            }
        }

        private void Enqueue(
            HapticHand hand,
            float duration,
            float startAmp,
            float endAmp,
            float modFreqHz,
            EnvelopeShape shape,
            bool isUi)
        {
            switch (hand)
            {
                case HapticHand.Left:
                    EnqueueSlot(_leftSlots, duration, startAmp, endAmp, modFreqHz, shape, isUi);
                    break;
                case HapticHand.Right:
                    EnqueueSlot(_rightSlots, duration, startAmp, endAmp, modFreqHz, shape, isUi);
                    break;
                case HapticHand.Dominant:
                    EnqueueSlot(VRControllerManager.IsLeftHanded ? _leftSlots : _rightSlots, duration, startAmp, endAmp, modFreqHz, shape, isUi);
                    break;
                case HapticHand.Offhand:
                    EnqueueSlot(VRControllerManager.IsLeftHanded ? _rightSlots : _leftSlots, duration, startAmp, endAmp, modFreqHz, shape, isUi);
                    break;
                case HapticHand.Both:
                    EnqueueSlot(_leftSlots, duration, startAmp, endAmp, modFreqHz, shape, isUi);
                    EnqueueSlot(_rightSlots, duration, startAmp, endAmp, modFreqHz, shape, isUi);
                    break;
            }
        }

        private void EnqueueSlot(
            HapticSlot[] slots,
            float duration,
            float startAmp,
            float endAmp,
            float modFreqHz,
            EnvelopeShape shape,
            bool isUi)
        {
            int targetIdx = -1;
            float weakestScore = float.MaxValue;

            for (int i = 0; i < slots.Length; i++)
            {
                if (!slots[i].Active)
                {
                    targetIdx = i;
                    break;
                }

                if (slots[i].StartAmp < weakestScore)
                {
                    weakestScore = slots[i].StartAmp;
                    targetIdx = i;
                }
            }

            if (targetIdx < 0)
                return;

            slots[targetIdx] = new HapticSlot
            {
                Active = true,
                StartTime = Time.unscaledTime,
                Duration = duration,
                StartAmp = startAmp,
                EndAmp = endAmp,
                ModFreqHz = modFreqHz,
                Shape = shape,
                IsUi = isUi
            };
        }

        private void StopAllImmediate()
        {
            Array.Clear(_leftSlots, 0, _leftSlots.Length);
            Array.Clear(_rightSlots, 0, _rightSlots.Length);
            _jetpackActive = false;
            _deconstructActive = false;
            _shakeAmp = 0f;
            _shakeDecreaseRate = 0f;
            _vehicleSpeedNorm = 0f;
            _vehicleGrounded = false;
            _heartbeatPhase = 0f;

            var left = VRControllerManager.LeftDevice;
            if (left.isValid && _leftWasVibrating)
            {
                left.StopHaptics();
            }
            _leftWasVibrating = false;

            var right = VRControllerManager.RightDevice;
            if (right.isValid && _rightWasVibrating)
            {
                right.StopHaptics();
            }
            _rightWasVibrating = false;
        }

        private static bool CanPlayHaptics()
        {
            return Plugin.IsVrEnabled &&
                   VRManager.IsInitialized &&
                   !VRManager.IsShuttingDown &&
                   VRConfig.EnableHaptics != null &&
                   VRConfig.EnableHaptics.Value;
        }

        private static bool CanPlayUiHaptics()
        {
            return CanPlayHaptics() &&
                   VRConfig.EnableUiHaptics != null &&
                   VRConfig.EnableUiHaptics.Value;
        }

        private static HapticHand NodeToHand(XRNode node) =>
            node == XRNode.LeftHand ? HapticHand.Left : HapticHand.Right;
    }
}
