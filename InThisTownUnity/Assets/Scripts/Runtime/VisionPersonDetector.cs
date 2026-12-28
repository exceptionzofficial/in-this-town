using System;
using System.Collections.Generic;
using UnityEngine;
using InThisTown.Core;
#if SENTIS_PRESENT
using Unity.InferenceEngine;
#endif

namespace InThisTown.Runtime
{
    public sealed class IdentifiedPersonMarker
    {
        public DetectedPersonBox Box;
        public int MatchedPlayerId;
        public string MatchedCallsign;
        public bool IsLockedEnemy;
        public float MatchConfidence;
    }

    public struct PersonCrosshairHit
    {
        public bool Hit;
        public HitZone Zone;
        public DetectedPersonBox Box;
        public float Confidence;
    }

    /// <summary>
    /// Real-time on-device AI human detector powered by Unity Sentis (com.unity.ai.inference)
    /// running YOLOv8n (COCO class 0 = "person" ONLY) asynchronously on GPU/CPU so real people
    /// are detected accurately regardless of clothing color, seating posture, or cluttered rooms.
    /// Falls back cleanly to basic CPU silhouette detection if the ONNX ModelAsset is unavailable.
    /// </summary>
    public sealed class VisionPersonDetector : MonoBehaviour
    {
        private const int YoloSize = 640;
        private const float ScoreThreshold = 0.36f;
        private const float IouThreshold = 0.48f;

        public float DetectionIntervalSec = 0.11f;
        public bool VisionScanningEnabled { get; set; } = true;

        private ARCameraAndFloorManager _cameraManager;
        private readonly List<DetectedPersonBox> _detections = new List<DetectedPersonBox>(16);
        private readonly List<IdentifiedPersonMarker> _identified = new List<IdentifiedPersonMarker>(16);
        private readonly VisionScratchBuffers _scratch = new VisionScratchBuffers();
        private byte[] _prevLuma;
        private byte[] _nextLuma;
        private float _nextSampleTime;

#if SENTIS_PRESENT
        private Worker _worker;
        private Tensor<float> _inputTensor;
        private Tensor<float> _pendingCoords;
        private Tensor<float> _pendingScores;
        private Texture2D _aiInputTex;
        private RenderTexture _aiInputRT;
        private TextureTransform _tensorTransform;
        private bool _inferenceInFlight;
        private float _inferenceStartedAt;
#endif

        public IReadOnlyList<DetectedPersonBox> CurrentDetections => _detections;
        public IReadOnlyList<IdentifiedPersonMarker> IdentifiedMarkers => _identified;
        public bool HasTargetInView => _detections.Count > 0;
        public bool IsUsingAiModel { get; private set; }
        public string StatusLabel { get; private set; } = "SCANNING";

        public void Initialize(ARCameraAndFloorManager cameraManager)
        {
            _cameraManager = cameraManager;
            int total = ARCameraAndFloorManager.SampleWidth * ARCameraAndFloorManager.SampleHeight;
            _prevLuma = new byte[total];
            _nextLuma = new byte[total];

#if SENTIS_PRESENT
            TryInitializeSentisYolo();
#endif
            StatusLabel = IsUsingAiModel ? "AI ACTIVE" : "BASIC CV";
        }

#if SENTIS_PRESENT
        private void TryInitializeSentisYolo()
        {
            try
            {
                ModelAsset modelAsset = Resources.Load<ModelAsset>("AI/yolov8n");
                if (modelAsset == null)
                {
                    Debug.LogWarning("[InThisTown] Resources/AI/yolov8n.onnx not found — falling back to basic CV.");
                    return;
                }

                Model baseModel = ModelLoader.Load(modelAsset);
                var centersToCorners = new float[]
                {
                    1f,     0f,     1f,     0f,
                    0f,     1f,     0f,     1f,
                    -0.5f,  0f,     0.5f,   0f,
                    0f,     -0.5f,  0f,     0.5f
                };

                // Person-only NMS graph (COCO class index 0 == row index 4 of YOLOv8 [1, 84, 8400] output)
                var graph = new FunctionalGraph();
                var inputs = graph.AddInputs(baseModel);
                var modelOutput = Functional.Forward(baseModel, inputs)[0];
                var boxCoords = modelOutput[0, 0..4, ..].Transpose(0, 1);     // (8400, 4)
                var personScores = modelOutput[0, 4, ..];                      // (8400) — class 0 = person
                var boxCorners = Functional.MatMul(boxCoords, Functional.Constant(new TensorShape(4, 4), centersToCorners));
                var indices = Functional.NMS(boxCorners, personScores, IouThreshold, ScoreThreshold);
                var finalCoords = Functional.IndexSelect(boxCoords, 0, indices);
                var finalScores = Functional.IndexSelect(personScores, 0, indices);

                BackendType backend = (SystemInfo.supportsComputeShaders)
                    ? BackendType.GPUCompute
                    : BackendType.CPU;

                _worker = new Worker(graph.Compile(finalCoords, finalScores), backend);
                _inputTensor = new Tensor<float>(new TensorShape(1, 3, YoloSize, YoloSize));
                _aiInputTex = new Texture2D(YoloSize, YoloSize, TextureFormat.RGB24, false);
                _aiInputRT = new RenderTexture(YoloSize, YoloSize, 0, RenderTextureFormat.ARGB32);
                _tensorTransform = new TextureTransform().SetCoordOrigin(CoordOrigin.TopLeft);
                IsUsingAiModel = true;
                Debug.Log($"[InThisTown] YOLOv8n AI person detector initialized on {backend}.");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[InThisTown] Sentis YOLOv8n init failed ({ex.Message}) — using basic CV fallback.");
                DisposeSentisResources();
                IsUsingAiModel = false;
            }
        }
#endif

        private void Update()
        {
            if (!VisionScanningEnabled)
            {
                if (_detections.Count > 0) _detections.Clear();
                if (_identified.Count > 0) _identified.Clear();
                return;
            }

            if (_cameraManager == null) return;

#if SENTIS_PRESENT
            if (IsUsingAiModel)
            {
                UpdateSentisAi();
                return;
            }
#endif
            UpdateBasicCvFallback();
        }

#if SENTIS_PRESENT
        private void UpdateSentisAi()
        {
            if (_inferenceInFlight)
            {
                bool timedOut = (Time.unscaledTime - _inferenceStartedAt) > 1.5f;
                if (_pendingCoords != null && _pendingScores != null &&
                    (_pendingCoords.IsReadbackRequestDone() && _pendingScores.IsReadbackRequestDone()))
                {
                    ReadAiDetections();
                    _inferenceInFlight = false;
                }
                else if (timedOut)
                {
                    _inferenceInFlight = false;
                }
                else
                {
                    return;
                }
            }

            if (Time.unscaledTime < _nextSampleTime) return;
            _nextSampleTime = Time.unscaledTime + DetectionIntervalSec;

            if (_cameraManager.TryAcquireAiCameraTexture(_aiInputTex, _aiInputRT, out Texture readyTex) && readyTex != null)
            {
                try
                {
                    TextureConverter.ToTensor(readyTex, _inputTensor, _tensorTransform);
                    _worker.Schedule(_inputTensor);
                    _pendingCoords = _worker.PeekOutput(0) as Tensor<float>;
                    _pendingScores = _worker.PeekOutput(1) as Tensor<float>;
                    if (_pendingCoords != null && _pendingScores != null)
                    {
                        _pendingCoords.ReadbackRequest();
                        _pendingScores.ReadbackRequest();
                        _inferenceInFlight = true;
                        _inferenceStartedAt = Time.unscaledTime;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[InThisTown] AI frame error ({ex.Message}) — switching to basic CV.");
                    DisposeSentisResources();
                    IsUsingAiModel = false;
                    StatusLabel = "BASIC CV";
                }
            }
        }

        private void ReadAiDetections()
        {
            _detections.Clear();
            _identified.Clear();

            using (var coords = _pendingCoords.ReadbackAndClone() as Tensor<float>)
            using (var scores = _pendingScores.ReadbackAndClone() as Tensor<float>)
            {
                if (coords == null || scores == null || coords.shape.rank < 2) return;
                int count = Mathf.Min(coords.shape[0], 16);
                for (int i = 0; i < count; i++)
                {
                    float cx = coords[i, 0];
                    float cy = coords[i, 1];
                    float w = coords[i, 2];
                    float h = coords[i, 3];
                    float conf = scores[i];
                    if (w < 14f || h < 20f || conf < ScoreThreshold) continue;

                    float normX = Mathf.Clamp01(cx / YoloSize);
                    // Convert top-left YOLO coords into Unity bottom-up normalized coords
                    float normY = Mathf.Clamp01(1f - (cy / YoloSize));
                    float normW = Mathf.Clamp(w / YoloSize, 0.03f, 0.95f);
                    float normH = Mathf.Clamp(h / YoloSize, 0.06f, 0.98f);
                    float distMeters = Mathf.Clamp(1.65f / Mathf.Max(0.08f, normH), 0.9f, 25f);

                    var box = new DetectedPersonBox
                    {
                        NormX = normX,
                        NormY = normY,
                        NormWidth = normW,
                        NormHeight = normH,
                        Confidence = conf,
                        EstimatedDistanceMeters = distMeters
                    };
                    _detections.Add(box);
                    _identified.Add(new IdentifiedPersonMarker
                    {
                        Box = box,
                        MatchedPlayerId = 0,
                        MatchedCallsign = "ENEMY",
                        IsLockedEnemy = true,
                        MatchConfidence = conf
                    });
                }
            }

            _detections.Sort((a, b) => b.Confidence.CompareTo(a.Confidence));
            _identified.Sort((a, b) => b.MatchConfidence.CompareTo(a.MatchConfidence));
            StatusLabel = _detections.Count > 0 ? $"AI · {_detections.Count} TARGET" : "AI ACTIVE";
        }
#endif

        private void UpdateBasicCvFallback()
        {
            if (Time.unscaledTime < _nextSampleTime) return;
            _nextSampleTime = Time.unscaledTime + 0.085f;

            if (_cameraManager.TryGetLatestVisionFrame(out RgbPixel[] frame, out int w, out int h))
            {
                VisionDetectionMath.DetectPlayersInto(frame, w, h, _detections, _scratch, null, _prevLuma, _nextLuma);
                _identified.Clear();
                for (int i = 0; i < _detections.Count; i++)
                {
                    _identified.Add(new IdentifiedPersonMarker
                    {
                        Box = _detections[i],
                        MatchedPlayerId = 0,
                        MatchedCallsign = "TARGET",
                        IsLockedEnemy = true,
                        MatchConfidence = _detections[i].Confidence
                    });
                }
                var tmp = _prevLuma;
                _prevLuma = _nextLuma;
                _nextLuma = tmp;
                StatusLabel = _detections.Count > 0 ? $"CV · {_detections.Count} TARGET" : "BASIC CV";
            }
        }

        public void ClearDetections()
        {
            _detections.Clear();
            _identified.Clear();
        }

        /// <summary>
        /// Evaluates whether the crosshair sits on a detected real person (Light Wars AR flow — zero lock blocker!).
        /// </summary>
        public PersonCrosshairHit EvaluatePersonCrosshairHit(float forgiveness = 0.055f)
        {
            for (int i = 0; i < _detections.Count; i++)
            {
                DetectedPersonBox box = _detections[i];
                if (0.5f >= box.MinX - forgiveness && 0.5f <= box.MaxX + forgiveness &&
                    0.5f >= box.MinY - forgiveness && 0.5f <= box.MaxY + forgiveness)
                {
                    float relY = (0.5f - box.MinY) / Mathf.Max(0.001f, box.NormHeight);
                    HitZone zone = HitZone.Torso;
                    if (relY >= 0.78f) zone = HitZone.Head;
                    else if (relY <= 0.28f) zone = HitZone.Limb;

                    return new PersonCrosshairHit
                    {
                        Hit = true,
                        Zone = zone,
                        Box = box,
                        Confidence = box.Confidence
                    };
                }
            }
            return default;
        }

#if SENTIS_PRESENT
        private void DisposeSentisResources()
        {
            _inferenceInFlight = false;
            _pendingCoords = null;
            _pendingScores = null;
            _inputTensor?.Dispose();
            _inputTensor = null;
            _worker?.Dispose();
            _worker = null;
            if (_aiInputTex != null) { Destroy(_aiInputTex); _aiInputTex = null; }
            if (_aiInputRT != null) { _aiInputRT.Release(); Destroy(_aiInputRT); _aiInputRT = null; }
        }
#endif

        private void OnDestroy()
        {
#if SENTIS_PRESENT
            DisposeSentisResources();
#endif
        }
    }
}
