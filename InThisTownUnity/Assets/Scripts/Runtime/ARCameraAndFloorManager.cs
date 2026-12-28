using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using InThisTown.Core;

#if AR_FOUNDATION_PRESENT
using Unity.XR.CoreUtils;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
#endif

#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace InThisTown.Runtime
{
    /// <summary>
    /// Manages live camera feed (ARCore/ARKit on mobile, WebCamTexture/Simulator on desktop),
    /// throttled floor plane tracking, automatic low-light headlamp & night-time AR tracking-loss
    /// gyroscope fallback, and hardware camera torch control.
    /// </summary>
    public sealed class ARCameraAndFloorManager : MonoBehaviour
    {
        public const int SampleWidth = 128;
        public const int SampleHeight = 96;

        public Camera MainCamera { get; private set; }
        public bool IsUsingLiveCamera { get; private set; }
        public bool IsFloorTracked { get; private set; } = true;
        public float FloorHeightY { get; private set; } = -1.25f;
        public bool IsLowLight { get; private set; }
        public bool IsGyroFallbackActive { get; private set; }
        public bool SupportsTorch { get; private set; }
        public bool IsTorchOn { get; private set; }
        public float AverageBrightness { get; private set; } = 0.65f;

        private RawImage _webcamBackdrop;
        private WebCamTexture _webCam;
        private Color32[] _webCamPixels;
        private readonly RgbPixel[] _downsampledFrame = new RgbPixel[SampleWidth * SampleHeight];
        private GameObject _simArenaRoot;
        private SensorAimController _sensorAim;
        private Light _headlampLight;
        private Light _weaponFillLight;
        private float _nextBrightnessSampleAt;
        private float _lowLightHoldSeconds;

#if AR_FOUNDATION_PRESENT
        private ARSession _arSession;
        private ARCameraManager _arCameraManager;
        private ARPlaneManager _arPlaneManager;
        private ARRaycastManager _arRaycastManager;
        private TrackedPoseDriver _trackedPoseDriver;
        private readonly List<ARRaycastHit> _rayHits = new List<ARRaycastHit>(4);
        private bool _cameraConfigApplied;
        private float _nextFloorUpdateAt;
        private float _lostTrackingSeconds;
        private float _stableTrackingSeconds;
#endif

        public void Initialize(Camera targetCamera, RawImage webcamBackdrop)
        {
            MainCamera = targetCamera;
            _webcamBackdrop = webcamBackdrop;

#if UNITY_ANDROID
            if (!Application.isEditor && !Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                Permission.RequestUserPermission(Permission.Camera);
            }
#endif

            _sensorAim = MainCamera.GetComponent<SensorAimController>();
            if (_sensorAim == null) _sensorAim = MainCamera.gameObject.AddComponent<SensorAimController>();

            SetupTacticalHeadlamp();

#if AR_FOUNDATION_PRESENT
            if (!Application.isEditor && Application.isMobilePlatform)
            {
                SetupArFoundation(_sensorAim);
                return;
            }
#endif
            TryStartWebCamOrSimulator();
        }

        private void SetupTacticalHeadlamp()
        {
            if (MainCamera == null) return;
            var lightGo = new GameObject("TacticalHeadlampLight");
            lightGo.transform.SetParent(MainCamera.transform, false);
            lightGo.transform.localPosition = new Vector3(0.05f, 0.08f, 0.1f);
            _headlampLight = lightGo.AddComponent<Light>();
            _headlampLight.type = LightType.Point;
            _headlampLight.color = new Color(0.82f, 0.90f, 1.0f);
            _headlampLight.intensity = 0.85f;
            _headlampLight.range = 12f;

            // Dedicated cool rim/key fill near camera top-left so brushed gunmetal & bevels gleam realistically
            var fillGo = new GameObject("WeaponRimLight");
            fillGo.transform.SetParent(MainCamera.transform, false);
            fillGo.transform.localPosition = new Vector3(-0.28f, 0.34f, 0.28f);
            _weaponFillLight = fillGo.AddComponent<Light>();
            _weaponFillLight.type = LightType.Point;
            _weaponFillLight.color = new Color(0.95f, 0.97f, 1.0f);
            _weaponFillLight.intensity = 0.92f;
            _weaponFillLight.range = 2.0f;

            // Ensure 3D weapons & drones remain cleanly shaded even when world ambient is dark
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.40f, 0.44f, 0.52f, 1f);
        }

        public bool ToggleTorch()
        {
#if AR_FOUNDATION_PRESENT
            if (_arCameraManager != null)
            {
                try
                {
                    SupportsTorch = _arCameraManager.DoesCurrentCameraSupportTorch();
                    if (SupportsTorch)
                    {
                        bool next = !IsTorchOn;
                        _arCameraManager.requestedCameraTorchMode = next ? XRCameraTorchMode.On : XRCameraTorchMode.Off;
                        IsTorchOn = next;
                        UpdateNightLighting();
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[InThisTown] Torch toggle unavailable: {ex.Message}");
                }
            }
#endif
            // Desktop / Non-AR fallback boosts virtual headlamp illumination
            IsTorchOn = !IsTorchOn;
            UpdateNightLighting();
            return true;
        }

        public void SetTorchEnabled(bool enable)
        {
            if (IsTorchOn == enable) return;
            ToggleTorch();
        }

        public void NotifyFrameLuminance(float meanLuma)
        {
            AverageBrightness = Mathf.Lerp(AverageBrightness, Mathf.Clamp01(meanLuma), 0.25f);
            UpdateNightLighting();
        }

        private void UpdateNightLighting()
        {
            // Hysteresis prevents brief dark objects (pillows, books) from flickering LOW LIGHT BOOST
            if (AverageBrightness < 0.20f)
            {
                _lowLightHoldSeconds = Mathf.Min(3f, _lowLightHoldSeconds + 0.35f);
                if (_lowLightHoldSeconds >= 1.2f) IsLowLight = true;
            }
            else if (AverageBrightness > 0.25f)
            {
                _lowLightHoldSeconds = 0f;
                IsLowLight = false;
            }

            if (_headlampLight != null)
            {
                float targetIntensity = IsTorchOn ? 2.1f : (IsLowLight ? 1.55f : 0.90f);
                _headlampLight.intensity = Mathf.Lerp(_headlampLight.intensity, targetIntensity, 0.25f);
            }

            Color dayAmb = new Color(0.40f, 0.44f, 0.52f, 1f);
            Color nightAmb = new Color(0.54f, 0.62f, 0.74f, 1f);
            RenderSettings.ambientLight = (IsLowLight || IsTorchOn) ? nightAmb : dayAmb;
        }

#if AR_FOUNDATION_PRESENT
        private void SetupArFoundation(SensorAimController aim)
        {
            var sessionGo = new GameObject("AR Session");
            sessionGo.transform.SetParent(transform, false);
            _arSession = sessionGo.AddComponent<ARSession>();
            sessionGo.AddComponent<ARInputManager>();

            var originGo = new GameObject("XR Origin");
            originGo.transform.SetParent(transform, false);
            var xrOrigin = originGo.AddComponent<XROrigin>();

            var offsetGo = new GameObject("Camera Offset");
            offsetGo.transform.SetParent(originGo.transform, false);
            xrOrigin.CameraFloorOffsetObject = offsetGo;

            MainCamera.transform.SetParent(offsetGo.transform, false);
            MainCamera.transform.localPosition = Vector3.zero;
            MainCamera.transform.localRotation = Quaternion.identity;
            MainCamera.clearFlags = CameraClearFlags.SolidColor;
            MainCamera.backgroundColor = Color.black;
            xrOrigin.Camera = MainCamera;

            _arCameraManager = MainCamera.gameObject.AddComponent<ARCameraManager>();
            _arCameraManager.autoFocusRequested = true;
            _arCameraManager.requestedLightEstimation = LightEstimation.AmbientIntensity;
            _arCameraManager.frameReceived += OnArCameraFrameReceived;
            MainCamera.gameObject.AddComponent<ARCameraBackground>();

            _trackedPoseDriver = MainCamera.gameObject.AddComponent<TrackedPoseDriver>();
            var posAction = new InputAction("Position", binding: "<XRHMD>/centerEyePosition", expectedControlType: "Vector3");
            posAction.AddBinding("<HandheldARInputDevice>/devicePosition");
            var rotAction = new InputAction("Rotation", binding: "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion");
            rotAction.AddBinding("<HandheldARInputDevice>/deviceRotation");
            _trackedPoseDriver.positionInput = new InputActionProperty(posAction);
            _trackedPoseDriver.rotationInput = new InputActionProperty(rotAction);

            _arPlaneManager = originGo.AddComponent<ARPlaneManager>();
            _arPlaneManager.requestedDetectionMode = PlaneDetectionMode.Horizontal;
            _arRaycastManager = originGo.AddComponent<ARRaycastManager>();

            if (_webcamBackdrop != null) _webcamBackdrop.gameObject.SetActive(false);
            aim.ArPoseActive = true;
            IsUsingLiveCamera = true;
            IsFloorTracked = false;
            IsGyroFallbackActive = false;
        }

        private void OnArCameraFrameReceived(ARCameraFrameEventArgs args)
        {
            if (_arCameraManager == null) return;

            if (args.lightEstimation.averageBrightness.HasValue)
            {
                NotifyFrameLuminance(args.lightEstimation.averageBrightness.Value);
            }

            if (!_cameraConfigApplied)
            {
                try
                {
                    SupportsTorch = _arCameraManager.DoesCurrentCameraSupportTorch();
                }
                catch
                {
                    SupportsTorch = false;
                }

                using (var configs = _arCameraManager.GetConfigurations(Allocator.Temp))
                {
                    if (!configs.IsCreated || configs.Length == 0) return;
                    _cameraConfigApplied = true;

                    XRCameraConfiguration best = configs[0];
                    int bestScore = int.MinValue;
                    for (int i = 0; i < configs.Length; i++)
                    {
                        XRCameraConfiguration c = configs[i];
                        int fps = c.framerate ?? 30;
                        int score = fps * 1000 - Mathf.Abs(c.width - 1280);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = c;
                        }
                    }
                    try
                    {
                        _arCameraManager.currentConfiguration = best;
                    }
                    catch
                    {
                        // Ignore unsupported config switches on specific OEM camera drivers
                    }
                }
            }
        }
#endif

        private void TryStartWebCamOrSimulator()
        {
            WebCamDevice[] devices = WebCamTexture.devices;
            if (devices != null && devices.Length > 0 && !Application.isBatchMode)
            {
                string chosen = devices[0].name;
                for (int i = 0; i < devices.Length; i++)
                {
                    if (!devices[i].isFrontFacing)
                    {
                        chosen = devices[i].name;
                        break;
                    }
                }

                _webCam = new WebCamTexture(chosen, 640, 480, 30);
                _webCam.Play();
                if (_webcamBackdrop != null)
                {
                    _webcamBackdrop.texture = _webCam;
                    _webcamBackdrop.color = Color.white;
                    _webcamBackdrop.gameObject.SetActive(true);
                }
                MainCamera.clearFlags = CameraClearFlags.Depth;
                IsUsingLiveCamera = true;
                IsFloorTracked = true;
                return;
            }

            if (_webcamBackdrop != null) _webcamBackdrop.gameObject.SetActive(false);
            MainCamera.clearFlags = CameraClearFlags.SolidColor;
            MainCamera.backgroundColor = new Color(0.56f, 0.72f, 0.88f, 1f);
            BuildPracticeArenaEnvironment();
            IsUsingLiveCamera = false;
            IsFloorTracked = true;
        }

        private void BuildPracticeArenaEnvironment()
        {
            if (_simArenaRoot != null) return;
            _simArenaRoot = new GameObject("ARPracticeEnvironment");
            _simArenaRoot.transform.SetParent(transform, false);

            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "PracticeGround";
            floor.transform.SetParent(_simArenaRoot.transform, false);
            floor.transform.position = new Vector3(0f, FloorHeightY, 0f);
            floor.transform.localScale = new Vector3(6f, 1f, 6f);
            floor.GetComponent<Renderer>().sharedMaterial = MaterialFactory.Create(new Color(0.28f, 0.34f, 0.42f, 1f), 0.75f);

            Color[] buildingColors =
            {
                new Color(0.18f, 0.24f, 0.34f),
                new Color(0.22f, 0.29f, 0.40f),
                new Color(0.15f, 0.20f, 0.28f)
            };
            for (int i = 0; i < 12; i++)
            {
                float angle = (Mathf.PI * 2f * i) / 12f;
                float dist = 16f + (i % 3) * 3f;
                float h = 2.8f + (i % 4) * 1.4f;
                var pillar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pillar.name = $"TownBlock_{i}";
                pillar.transform.SetParent(_simArenaRoot.transform, false);
                pillar.transform.position = new Vector3(Mathf.Cos(angle) * dist, FloorHeightY + h * 0.5f, Mathf.Sin(angle) * dist);
                pillar.transform.localScale = new Vector3(2.2f, h, 2.2f);
                pillar.GetComponent<Renderer>().sharedMaterial = MaterialFactory.Create(buildingColors[i % buildingColors.Length], 0.2f);
            }
        }

        public void SetSimulatorEnvironmentVisible(bool visible)
        {
            if (_simArenaRoot != null) _simArenaRoot.SetActive(visible);
        }

        public bool TryGetLatestVisionFrame(out RgbPixel[] frameOut, out int width, out int height)
        {
            width = SampleWidth;
            height = SampleHeight;

#if AR_FOUNDATION_PRESENT
            if (_arCameraManager != null && _arCameraManager.TryAcquireLatestCpuImage(out XRCpuImage image))
            {
                using (image)
                {
                    var convParams = new XRCpuImage.ConversionParams
                    {
                        inputRect = new RectInt(0, 0, image.width, image.height),
                        outputDimensions = new Vector2Int(Mathf.Min(SampleWidth, image.width), Mathf.Min(SampleHeight, image.height)),
                        outputFormat = TextureFormat.RGB24,
                        transformation = XRCpuImage.Transformation.MirrorX
                    };
                    width = convParams.outputDimensions.x;
                    height = convParams.outputDimensions.y;
                    int byteCount = width * height * 3;
                    using (var nativeBuf = new NativeArray<byte>(byteCount, Allocator.Temp))
                    {
                        image.Convert(convParams, nativeBuf);
                        float lumaSum = 0f;
                        int total = width * height;
                        for (int i = 0, p = 0; i < total; i++, p += 3)
                        {
                            var px = new RgbPixel(nativeBuf[p], nativeBuf[p + 1], nativeBuf[p + 2]);
                            _downsampledFrame[i] = px;
                            lumaSum += px.Luminance;
                        }
                        if (total > 0) NotifyFrameLuminance(lumaSum / total);
                    }
                    frameOut = _downsampledFrame;
                    return true;
                }
            }
#endif

            if (_webCam != null && _webCam.isPlaying && _webCam.width > 16 && _webCam.height > 16)
            {
                int srcW = _webCam.width;
                int srcH = _webCam.height;
                if (_webCamPixels == null || _webCamPixels.Length != srcW * srcH)
                {
                    _webCamPixels = new Color32[srcW * srcH];
                }
                _webCam.GetPixels32(_webCamPixels);

                float lumaSum = 0f;
                for (int y = 0; y < SampleHeight; y++)
                {
                    int sy = (y * srcH) / SampleHeight;
                    int dstRow = y * SampleWidth;
                    int srcRow = sy * srcW;
                    for (int x = 0; x < SampleWidth; x++)
                    {
                        int sx = (x * srcW) / SampleWidth;
                        Color32 c = _webCamPixels[srcRow + sx];
                        var px = new RgbPixel(c.r, c.g, c.b);
                        _downsampledFrame[dstRow + x] = px;
                        lumaSum += px.Luminance;
                    }
                }
                NotifyFrameLuminance(lumaSum / (SampleWidth * SampleHeight));
                frameOut = _downsampledFrame;
                return true;
            }

            frameOut = null;
            return false;
        }

        /// <summary>
        /// Copies an aspect-cropped live camera frame into a square Texture2D/RenderTexture
        /// suitable for Unity Sentis YOLOv8n inference (right-side up in Unity UV space).
        /// Also updates room luminance so night-time lighting boost stays active.
        /// </summary>
        public bool TryAcquireAiCameraTexture(Texture2D cpuTargetTex, RenderTexture rtTarget, out Texture readyTexture)
        {
            readyTexture = null;

#if AR_FOUNDATION_PRESENT
            if (_arCameraManager != null && cpuTargetTex != null && _arCameraManager.TryAcquireLatestCpuImage(out XRCpuImage image))
            {
                using (image)
                {
                    int targetW = cpuTargetTex.width;
                    int targetH = cpuTargetTex.height;

                    // Aspect-crop sensor image to match screen aspect so AI bounding boxes align 1:1 on 20:9 / 16:9 phones
                    float screenAspect = Screen.height > 0 ? Screen.width / (float)Screen.height : (16f / 9f);
                    float imgAspect = image.height > 0 ? image.width / (float)image.height : screenAspect;
                    RectInt cropRect;
                    if (imgAspect > screenAspect)
                    {
                        int cropW = Mathf.Clamp(Mathf.RoundToInt(image.height * screenAspect), 64, image.width);
                        int startX = (image.width - cropW) / 2;
                        cropRect = new RectInt(startX, 0, cropW, image.height);
                    }
                    else
                    {
                        int cropH = Mathf.Clamp(Mathf.RoundToInt(image.width / Mathf.Max(0.25f, screenAspect)), 64, image.height);
                        int startY = (image.height - cropH) / 2;
                        cropRect = new RectInt(0, startY, image.width, cropH);
                    }

                    var convParams = new XRCpuImage.ConversionParams
                    {
                        inputRect = cropRect,
                        outputDimensions = new Vector2Int(targetW, targetH),
                        outputFormat = TextureFormat.RGB24,
                        transformation = XRCpuImage.Transformation.MirrorX
                    };

                    int byteCount = targetW * targetH * 3;
                    using (var nativeBuf = new NativeArray<byte>(byteCount, Allocator.Temp))
                    {
                        image.Convert(convParams, nativeBuf);

                        // Fast strided luminance sample (zero overhead)
                        float lumaSum = 0f;
                        int samples = 0;
                        int stride = Math.Max(3, (byteCount / 384) * 3);
                        for (int p = 0; p + 2 < byteCount; p += stride)
                        {
                            lumaSum += (0.299f * nativeBuf[p] + 0.587f * nativeBuf[p + 1] + 0.114f * nativeBuf[p + 2]) * (1f / 255f);
                            samples++;
                        }
                        if (samples > 0) NotifyFrameLuminance(lumaSum / samples);

                        cpuTargetTex.LoadRawTextureData(nativeBuf);
                        cpuTargetTex.Apply(false, false);
                    }

                    readyTexture = cpuTargetTex;
                    return true;
                }
            }
#endif

            if (_webCam != null && _webCam.isPlaying && _webCam.width > 16 && _webCam.height > 16 && rtTarget != null)
            {
                Graphics.Blit(_webCam, rtTarget);
                readyTexture = rtTarget;
                return true;
            }

            return false;
        }

        public bool UpdateFloorDetection()
        {
            float dt = Time.deltaTime;
            float camY = MainCamera != null ? MainCamera.transform.position.y : 0f;

#if AR_FOUNDATION_PRESENT
            // Automatic night-time / dark-room AR tracking loss detection + zero-snap Gyroscope fallback
            if (_arSession != null && _trackedPoseDriver != null && _sensorAim != null)
            {
                bool arTracking = ARSession.state == ARSessionState.SessionTracking;
                if (arTracking)
                {
                    _lostTrackingSeconds = 0f;
                    _stableTrackingSeconds += dt;
                    if (IsGyroFallbackActive && _stableTrackingSeconds >= 0.45f)
                    {
                        IsGyroFallbackActive = false;
                        _trackedPoseDriver.enabled = true;
                        _sensorAim.ArPoseActive = true;
                    }
                }
                else
                {
                    _stableTrackingSeconds = 0f;
                    _lostTrackingSeconds += dt;
                    // Longer hysteresis (2.2s) prevents slight head turns past blank walls from snapping ARCore -> gyro!
                    if (!IsGyroFallbackActive && _lostTrackingSeconds >= 2.2f)
                    {
                        IsGyroFallbackActive = true;
                        _trackedPoseDriver.enabled = false;
                        _sensorAim.ActivateFromCurrentPose(MainCamera.transform.localRotation);
                        _sensorAim.ArPoseActive = false;
                    }
                }
            }

            // Periodically sample AR CPU frame brightness in SOLO mode too so Low-Light detection activates automatically
            if (!IsUsingLiveCamera || Time.unscaledTime >= _nextBrightnessSampleAt)
            {
                _nextBrightnessSampleAt = Time.unscaledTime + 0.65f;
                if (_arCameraManager != null && _arCameraManager.TryAcquireLatestCpuImage(out XRCpuImage img))
                {
                    using (img)
                    {
                        var conv = new XRCpuImage.ConversionParams
                        {
                            inputRect = new RectInt(0, 0, img.width, img.height),
                            outputDimensions = new Vector2Int(32, 24),
                            outputFormat = TextureFormat.RGB24,
                            transformation = XRCpuImage.Transformation.None
                        };
                        int bytes = 32 * 24 * 3;
                        using (var buf = new NativeArray<byte>(bytes, Allocator.Temp))
                        {
                            img.Convert(conv, buf);
                            float sum = 0f;
                            for (int i = 0, p = 0; i < 32 * 24; i++, p += 3)
                            {
                                sum += (0.299f * buf[p] + 0.587f * buf[p + 1] + 0.114f * buf[p + 2]) * (1f / 255f);
                            }
                            NotifyFrameLuminance(sum / (32 * 24));
                        }
                    }
                }
            }

            if (_arPlaneManager != null)
            {
                if (_arPlaneManager.trackables.count > 0)
                {
                    IsFloorTracked = true;
                    if (Time.unscaledTime >= _nextFloorUpdateAt && _arRaycastManager != null)
                    {
                        _nextFloorUpdateAt = Time.unscaledTime + 0.25f;
                        if (_arRaycastManager.Raycast(new Vector2(Screen.width * 0.5f, Screen.height * 0.36f), _rayHits, TrackableType.PlaneWithinPolygon) &&
                            _rayHits.Count > 0)
                        {
                            float hitY = _rayHits[0].pose.position.y;
                            if (hitY < camY - 0.35f && camY - hitY < 2.6f)
                            {
                                FloorHeightY = Mathf.Lerp(FloorHeightY, hitY, 0.5f);
                            }
                        }
                    }
                    return true;
                }

                // In dark/night rooms ARCore finds no planes — maintain clean estimated waist-to-floor height
                FloorHeightY = Mathf.Lerp(FloorHeightY, camY - 1.32f, dt * 1.5f);
                IsFloorTracked = false;
                return false;
            }
#else
            if (Time.unscaledTime >= _nextBrightnessSampleAt && _webCam != null && _webCam.isPlaying)
            {
                _nextBrightnessSampleAt = Time.unscaledTime + 0.65f;
                TryGetLatestVisionFrame(out _, out _, out _);
            }
#endif
            IsFloorTracked = true;
            return true;
        }

        public Vector3 GetFloorPositionRelative(float xOffset, float zOffset)
        {
            Vector3 camPos = MainCamera != null ? MainCamera.transform.position : Vector3.zero;
            return new Vector3(camPos.x + xOffset, FloorHeightY, camPos.z + zOffset);
        }

        private void OnDestroy()
        {
#if AR_FOUNDATION_PRESENT
            if (_arCameraManager != null)
            {
                _arCameraManager.frameReceived -= OnArCameraFrameReceived;
            }
#endif
            if (_webCam != null && _webCam.isPlaying)
            {
                _webCam.Stop();
            }
        }
    }
}
