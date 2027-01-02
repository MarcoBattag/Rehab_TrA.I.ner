using System;
using RehabTrainer.Core;
using Unity.InferenceEngine;
using UnityEngine;
using UnityEngine.Events;

namespace RehabTrainer.AI
{
    /// <summary>
    /// Role A — Main AI Pose Estimation Pipeline Controller (Modules 1 + 2).
    /// Orchestrates CameraFrameProvider -> BlazePoseEstimator -> OneEuroPoseFilter
    /// and emits a shared PoseFrame (33 3D keypoints in meters, visibility, latency, GPU flag) each frame
    /// for Role B (3D Math &amp; State Machine) and Role C (AR Ghost Overlay &amp; SkeletonVisualizer).
    /// </summary>
    [RequireComponent(typeof(CameraFrameProvider))]
    public class PosePipelineController : MonoBehaviour
    {
        [Header("ONNX Models (Assets/ONNX)")]
        [SerializeField] private ModelAsset poseDetectionModel;
        [SerializeField] private ModelAsset poseLandmarksModel;
        [SerializeField] private Shader preprocessShader;

        [Header("Inference Settings")]
        [Tooltip("Prefer GPUCompute backend (falls back automatically to CPU if unsupported).")]
        [SerializeField] private bool preferGpu = true;
        [Tooltip("Track person ROI across frames to avoid running Stage 1 detector every single frame.")]
        [SerializeField] private bool useRoiTracking = true;
        [Tooltip("Safety interval (frames) to refresh Stage 1 detector even while tracking (0 = only redetect when pose is lost).")]
        [SerializeField, Range(0, 300)] private int redetectIntervalFrames = 0;
        [Tooltip("Use non-blocking GPU ReadbackRequest() so camera & UI stay smooth at 60 FPS on mobile devices.")]
        [SerializeField] private bool useAsyncGpuReadback = true;
        [Tooltip("Maximum AI inference rate (Hz) on Android/iOS builds so GPU stays cool and UI stays responsive (0 = unlimited).")]
        [SerializeField, Range(0f, 60f)] private float mobileMaxAiFps = 22f;
        [SerializeField, Range(0.1f, 0.95f)] private float detectionThreshold = 0.50f;
        [SerializeField, Range(0.1f, 0.95f)] private float posePresenceThreshold = 0.50f;

        [Header("Anti-Jitter Smoothing (One-Euro Filter)")]
        [SerializeField] private bool enableSmoothing = true;
        [Tooltip("Minimum cutoff (Hz) when stationary. Lower = smoother when holding static poses.")]
        [SerializeField, Range(0.1f, 10f)] private float filterMinCutoff = 1.2f;
        [Tooltip("Speed adaptation factor. Higher = less lag during rapid motion.")]
        [SerializeField, Range(0.0f, 1.0f)] private float filterBeta = 0.06f;
        [SerializeField, Range(0.1f, 10f)] private float filterDerivativeCutoff = 1.0f;

        [Header("3D World Space Mapping (Role B & Role C Alignment)")]
        [Tooltip("Optional anchor transform (e.g. Ghost Avatar root / AR Anchor). If null, Default World Origin is used.")]
        [SerializeField] private Transform skeletonOrigin;
        [Tooltip("World floor position used when Skeleton Origin is null (matches AR_UI default (0, 0, 2.5)).")]
        [SerializeField] private Vector3 defaultWorldOrigin = new Vector3(0f, 0f, 2.5f);
        [Tooltip("Automatically rests the lowest visible foot/joint on the floor plane (skeletonOrigin.y). Works for both Squat and Plank/Push-Up.")]
        [SerializeField] private bool autoGroundToFloor = true;
        [Tooltip("Fallback hip height (meters) above floor when feet are out of frame or autoGroundToFloor is off.")]
        [SerializeField, Range(0f, 1.5f)] private float defaultHipHeightMeters = 0.92f;
        [SerializeField, Range(0.5f, 1.5f)] private float bodyScaleMultiplier = 1.0f;

        [Header("UnityEvent Hook (Optional Inspector Wiring)")]
        public UnityEvent<PoseFrame> onPoseFrameUnityEvent;

        /// <summary>Primary C# event raised whenever a new PoseFrame is produced.</summary>
        public event Action<PoseFrame> OnPoseFrameReady;

        /// <summary>Alias matching MockFeedbackProvider convention for seamless drop-in with AR_UI.</summary>
        public event Action<PoseFrame> OnPoseFrameGenerated;

        private CameraFrameProvider _cameraProvider;
        private BlazePoseEstimator _estimator;
        private OneEuroPoseFilter _filter;

        // Pre-allocated landmark buffers (zero per-frame heap allocations)
        private readonly Vector3[] _rawHipLandmarks = new Vector3[PoseFrame.LandmarkCount];
        private readonly Vector3[] _smoothedHipLandmarks = new Vector3[PoseFrame.LandmarkCount];
        private readonly Vector3[] _worldLandmarks = new Vector3[PoseFrame.LandmarkCount];
        private readonly Vector3[] _prevHipLandmarks = new Vector3[PoseFrame.LandmarkCount];
        private readonly Vector3[] _prev2HipLandmarks = new Vector3[PoseFrame.LandmarkCount];
        private readonly float[] _visibilityBuffer = new float[PoseFrame.LandmarkCount];

        private readonly Vector2[] _smoothedSquare2D = new Vector2[PoseFrame.LandmarkCount];
        private readonly Vector2[] _cameraNormalized2D = new Vector2[PoseFrame.LandmarkCount];

        private int _poseHistoryCount;
        private float _smoothedGroundOffset;
        private bool _groundOffsetInitialized;

        // Live telemetry
        private float _smoothedFps = 30f;
        private float _smoothedInferenceMs;
        private float _spatialJitterMm;
        private float _lastAiScheduleTime;

        /// <summary>When true (e.g. inside menus or '?' guide modal), pauses ONNX inference to keep UI at 60 FPS and save battery.</summary>
        public bool IsInferencePaused { get; set; }

        /// <summary>Latest PoseFrame emitted by the AI pipeline.</summary>
        public PoseFrame LatestPoseFrame { get; private set; }

        /// <summary>Reference to the underlying Module 1 CameraFrameProvider.</summary>
        public CameraFrameProvider CameraProvider => _cameraProvider != null ? _cameraProvider : (_cameraProvider = GetComponent<CameraFrameProvider>());

        /// <summary>33 hip-centered 3D landmarks in meters (Unity Y-up, prior to world origin translation).</summary>
        public Vector3[] HipCenteredLandmarks => enableSmoothing ? _smoothedHipLandmarks : _rawHipLandmarks;

        /// <summary>33 normalized 2D keypoints [0, 1] (Top-Left origin) inside the square letterboxed texture.</summary>
        public Vector2[] SquareImageLandmarks2D => _smoothedSquare2D;

        /// <summary>33 normalized 2D keypoints [0, 1] (Top-Left origin) mapped back to the un-padded camera frame.</summary>
        public Vector2[] CameraNormalizedLandmarks2D => _cameraNormalized2D;

        /// <summary>256x256 rotated ROI crop texture currently fed to Stage 2 landmark network.</summary>
        public RenderTexture CurrentRoiCropTexture => _estimator != null ? _estimator.LandmarkCropTexture : null;

        /// <summary>Latest rotated ROI in square normalized [0, 1] space.</summary>
        public PoseRoi CurrentRoi => _estimator != null ? _estimator.CurrentRoi : default;

        public float LatestPoseScore => _estimator != null ? _estimator.LastPoseScore : 0f;
        public bool LastFrameRanDetector => _estimator != null && _estimator.LastFrameRanDetector;
        public float SmoothedFps => _smoothedFps;
        public float SmoothedInferenceMs => _smoothedInferenceMs;
        public float SpatialJitterMm => _spatialJitterMm;

        public bool EnableSmoothing
        {
            get => enableSmoothing;
            set
            {
                if (enableSmoothing != value)
                {
                    enableSmoothing = value;
                    _filter?.Reset();
                    _poseHistoryCount = 0;
                }
            }
        }

        public bool UseRoiTracking
        {
            get => useRoiTracking;
            set
            {
                useRoiTracking = value;
                if (!value)
                    _estimator?.ResetTracking();
            }
        }

        public bool PreferGpu => preferGpu;
        public bool ActiveBackendIsGpu => _estimator != null && _estimator.UsedGpu;
        public bool IsEstimatorInitialized => _estimator != null && _estimator.IsInitialized;

        private void Awake()
        {
            _cameraProvider = GetComponent<CameraFrameProvider>();
            _filter = new OneEuroPoseFilter(filterMinCutoff, filterBeta, filterDerivativeCutoff);
            LatestPoseFrame = new PoseFrame
            {
                isDetected = false,
                landmarks = _worldLandmarks,
                visibility = _visibilityBuffer,
                timestamp = 0f,
                inferenceTimeMs = 0f,
                usedGpu = preferGpu
            };
        }

        private void Start()
        {
            InitializeEstimator();
        }

        private void OnDestroy()
        {
            _estimator?.Dispose();
            _estimator = null;
        }

        private void Update()
        {
            if (Time.unscaledDeltaTime > 0.0001f)
            {
                float instantFps = 1f / Time.unscaledDeltaTime;
                _smoothedFps = Mathf.Lerp(_smoothedFps, instantFps, 0.1f);
            }

            if (IsInferencePaused || _estimator == null || !_estimator.IsInitialized || _cameraProvider == null)
                return;

            // Keep filter hyperparameters live-tunable from Inspector
            _filter.MinCutoff = filterMinCutoff;
            _filter.Beta = filterBeta;
            _filter.DerivativeCutoff = filterDerivativeCutoff;

            bool detected;
            float inferenceMs;

            if (useAsyncGpuReadback)
            {
                RenderTexture freshFrame = null;
                if (!_estimator.IsAsyncBusy)
                {
                    bool allowScheduleNow = true;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                    if (mobileMaxAiFps > 0.1f && (Time.unscaledTime - _lastAiScheduleTime) < (1f / mobileMaxAiFps))
                    {
                        allowScheduleNow = false;
                    }
#endif
                    if (allowScheduleNow && _cameraProvider.TryConsumeNewFrame(out RenderTexture sq))
                    {
                        freshFrame = sq;
                        _lastAiScheduleTime = Time.unscaledTime;
                    }
                }

                bool hasResult;
                try
                {
                    int effectiveRedetect = redetectIntervalFrames;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                    effectiveRedetect = 0; // On mobile, avoid periodic Stage-1 stalls while ROI tracking is healthy
#endif
                    hasResult = _estimator.TryStepAsync(
                        freshFrame,
                        out detected,
                        out inferenceMs,
                        _rawHipLandmarks,
                        _visibilityBuffer,
                        detectionThreshold,
                        posePresenceThreshold,
                        useRoiTracking,
                        effectiveRedetect,
                        compensateRoiRotation: true);
                }
                catch (Exception ex)
                {
                    if (_estimator != null && _estimator.UsedGpu)
                    {
                        Debug.LogWarning($"[PosePipelineController] Runtime GPU inference failed on device ({ex.Message}); switching automatically to CPU backend.");
                        SetPreferGpu(false);
                    }
                    else
                    {
                        Debug.LogError($"[PosePipelineController] Pose estimation error: {ex.Message}");
                    }
                    return;
                }

                if (!hasResult)
                    return;
            }
            else
            {
                if (!_cameraProvider.TryConsumeNewFrame(out RenderTexture squareFrame))
                    return;

                try
                {
                    detected = _estimator.Estimate(
                        squareFrame,
                        out inferenceMs,
                        _rawHipLandmarks,
                        _visibilityBuffer,
                        detectionThreshold,
                        posePresenceThreshold,
                        useRoiTracking,
                        redetectIntervalFrames,
                        compensateRoiRotation: true);
                }
                catch (Exception ex)
                {
                    if (_estimator != null && _estimator.UsedGpu)
                    {
                        Debug.LogWarning($"[PosePipelineController] Runtime GPU inference failed on device ({ex.Message}); switching automatically to CPU backend.");
                        SetPreferGpu(false);
                    }
                    else
                    {
                        Debug.LogError($"[PosePipelineController] Pose estimation error: {ex.Message}");
                    }
                    return;
                }
            }

            _smoothedInferenceMs = _smoothedInferenceMs <= 0.01f
                ? inferenceMs
                : Mathf.Lerp(_smoothedInferenceMs, inferenceMs, 0.15f);

            float now = Time.time;

            if (detected)
            {
                if (enableSmoothing)
                {
                    _filter.FilterLandmarks(
                        _rawHipLandmarks,
                        _smoothedHipLandmarks,
                        _visibilityBuffer,
                        now,
                        _estimator.LatestSquareImageLandmarks,
                        _smoothedSquare2D);
                }
                else
                {
                    Array.Copy(_rawHipLandmarks, _smoothedHipLandmarks, PoseFrame.LandmarkCount);
                    Array.Copy(_estimator.LatestSquareImageLandmarks, _smoothedSquare2D, PoseFrame.LandmarkCount);
                }

                for (int i = 0; i < PoseFrame.LandmarkCount; i++)
                {
                    _cameraNormalized2D[i] = _cameraProvider.SquareToCameraNormalized(_smoothedSquare2D[i]);
                }

                UpdateSpatialJitterMetric(_smoothedHipLandmarks);
                TransformToWorldSpace(_smoothedHipLandmarks, _worldLandmarks);
            }
            else
            {
                _poseHistoryCount = 0;
                _groundOffsetInitialized = false;
                Array.Clear(_visibilityBuffer, 0, PoseFrame.LandmarkCount);
            }

            var frame = new PoseFrame
            {
                isDetected = detected,
                landmarks = _worldLandmarks,
                visibility = _visibilityBuffer,
                timestamp = now,
                inferenceTimeMs = inferenceMs,
                usedGpu = _estimator.UsedGpu
            };

            LatestPoseFrame = frame;
            OnPoseFrameReady?.Invoke(frame);
            OnPoseFrameGenerated?.Invoke(frame);
            onPoseFrameUnityEvent?.Invoke(frame);
        }

        /// <summary>
        /// Switches between GPUCompute and CPU backends at runtime (useful for benchmark comparisons).
        /// </summary>
        public void SetPreferGpu(bool useGpu)
        {
            if (preferGpu == useGpu && _estimator != null && _estimator.IsInitialized)
                return;

            preferGpu = useGpu;
            InitializeEstimator();
        }

        /// <summary>
        /// Assigns a new world anchor transform for 3D landmarks (e.g. AR raycast anchor / Ghost avatar root).
        /// </summary>
        public void SetSkeletonOrigin(Transform originTransform)
        {
            skeletonOrigin = originTransform;
            _groundOffsetInitialized = false;
        }

        private void InitializeEstimator()
        {
            _estimator?.Dispose();
            _estimator = new BlazePoseEstimator();
            _estimator.Initialize(poseDetectionModel, poseLandmarksModel, preprocessShader, preferGpu);
            _filter.Reset();
            _poseHistoryCount = 0;
            _groundOffsetInitialized = false;
        }

        private void TransformToWorldSpace(Vector3[] hipLandmarks, Vector3[] outWorld)
        {
            float verticalOffset = defaultHipHeightMeters;

            if (autoGroundToFloor)
            {
                float minY = float.MaxValue;
                int validCount = 0;

                // Find lowest confident body keypoint (excluding noisy low-confidence points)
                for (int i = (int)PoseLandmark.LeftShoulder; i < PoseFrame.LandmarkCount; i++)
                {
                    if (_visibilityBuffer[i] >= 0.45f)
                    {
                        float y = hipLandmarks[i].y * bodyScaleMultiplier;
                        if (y < minY)
                            minY = y;
                        validCount++;
                    }
                }

                if (validCount >= 4 && minY < float.MaxValue)
                {
                    float targetOffset = -minY;
                    if (!_groundOffsetInitialized)
                    {
                        _smoothedGroundOffset = targetOffset;
                        _groundOffsetInitialized = true;
                    }
                    else
                    {
                        _smoothedGroundOffset = Mathf.Lerp(_smoothedGroundOffset, targetOffset, 0.12f);
                    }

                    verticalOffset = _smoothedGroundOffset;
                }
            }

            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                Vector3 local = hipLandmarks[i] * bodyScaleMultiplier;
                local.y += verticalOffset;

                if (skeletonOrigin != null)
                {
                    // Use only skeletonOrigin.position (not rotation) because BlazePose landmarks
                    // are already in camera-aligned Unity space (+X right, +Y up, +Z away).
                    // Applying GhostAvatar's 180° Y rotation would mirror left/right and front/back.
                    outWorld[i] = skeletonOrigin.position + local;
                }
                else
                {
                    outWorld[i] = defaultWorldOrigin + local;
                }
            }
        }

        private void UpdateSpatialJitterMetric(Vector3[] currentHipLandmarks)
        {
            const float invSqrt6 = 0.40824829f;

            if (_poseHistoryCount == 0)
            {
                Array.Copy(currentHipLandmarks, _prevHipLandmarks, PoseFrame.LandmarkCount);
                _poseHistoryCount = 1;
                return;
            }

            if (_poseHistoryCount == 1)
            {
                Array.Copy(_prevHipLandmarks, _prev2HipLandmarks, PoseFrame.LandmarkCount);
                Array.Copy(currentHipLandmarks, _prevHipLandmarks, PoseFrame.LandmarkCount);
                _poseHistoryCount = 2;
                return;
            }

            float sumSqMeters = 0f;
            int count = 0;

            for (int i = (int)PoseLandmark.LeftShoulder; i <= (int)PoseLandmark.RightAnkle; i++)
            {
                if (_visibilityBuffer[i] >= 0.5f)
                {
                    Vector3 secondDiff = currentHipLandmarks[i] - (2f * _prevHipLandmarks[i]) + _prev2HipLandmarks[i];
                    sumSqMeters += secondDiff.sqrMagnitude;
                    count++;
                }
            }

            Array.Copy(_prevHipLandmarks, _prev2HipLandmarks, PoseFrame.LandmarkCount);
            Array.Copy(currentHipLandmarks, _prevHipLandmarks, PoseFrame.LandmarkCount);

            if (count > 0)
            {
                float rmsMm = Mathf.Sqrt(sumSqMeters / count) * invSqrt6 * 1000f;
                _spatialJitterMm = Mathf.Lerp(_spatialJitterMm, rmsMm, 0.15f);
            }
        }
    }
}
