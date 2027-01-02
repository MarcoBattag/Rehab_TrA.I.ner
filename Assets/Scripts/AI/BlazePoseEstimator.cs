using System;
using System.Diagnostics;
using RehabTrainer.Core;
using Unity.InferenceEngine;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace RehabTrainer.AI
{
    /// <summary>
    /// Module 2 — Local On-Device BlazePose Two-Stage Inference Engine (Unity.InferenceEngine 2.6+):
    ///   - Stage 1: pose_detection.onnx (224x224 NHWC, normalized [-1, 1]) -> full-body rotated ROI
    ///   - Stage 2: pose_landmarks_detector_lite.onnx (256x256 NHWC, normalized [0, 1]) -> 33 3D keypoints (meters) + visibility
    /// Runs on BackendType.GPUCompute with automatic CPU fallback, inter-frame ROI tracking, and latency profiling.
    /// </summary>
    public sealed class BlazePoseEstimator : IDisposable
    {
        private const int DetectorSize = BlazePoseAnchors.DetectorInputSize; // 224
        private const int LandmarkSize = 256;
        private const int LandmarkTotalCount = 39; // 33 body keypoints + 6 auxiliary tracking keypoints

        private static readonly int RoiParamsId = Shader.PropertyToID("_RoiParams");

        private Model _detectorModel;
        private Model _landmarkModel;
        private Worker _detectorWorker;
        private Worker _landmarkWorker;

        private string _detectorBoxesOutputName;
        private string _detectorScoresOutputName;
        private string _landmark2DOutputName;
        private string _landmarkScoreOutputName;
        private string _landmarkWorldOutputName;

        private RenderTexture _detectorRT;
        private RenderTexture _landmarkCropRT;
        private Material _preprocessMaterial;

        private Tensor<float> _detectorInputTensor;
        private Tensor<float> _landmarkInputTensor;

        private readonly TextureTransform _detectorTransform;
        private readonly TextureTransform _landmarkTransform;

        private readonly Vector2[] _squareImageLandmarks = new Vector2[PoseFrame.LandmarkCount];
        private PoseRoi _trackedRoi;
        private int _framesSinceDetection;
        private readonly Stopwatch _stopwatch = new Stopwatch();

        // Non-blocking async GPU readback state machine (prevents CPU<->GPU pipeline stalls on mobile)
        private enum AsyncStage
        {
            Idle,
            WaitingDetector,
            WaitingLandmark
        }

        private AsyncStage _asyncStage = AsyncStage.Idle;
        private float _asyncStageStartTime;
        private PoseRoi _asyncActiveRoi;
        private bool _asyncCompensateRoiRotation = true;
        private float _asyncDetectionThreshold = 0.5f;
        private float _asyncPosePresenceThreshold = 0.5f;
        private RenderTexture _asyncPendingFrame;
        private Tensor<float> _pendingDetBoxes;
        private Tensor<float> _pendingDetScores;
        private Tensor<float> _pendingLmScore;
        private Tensor<float> _pendingLm2D;
        private Tensor<float> _pendingLmWorld;

        public bool IsInitialized { get; private set; }
        public bool UsedGpu { get; private set; }
        public bool LastFrameRanDetector { get; private set; }
        public PoseRoi CurrentRoi => _trackedRoi;
        public float LastPoseScore { get; private set; }
        public RenderTexture LandmarkCropTexture => _landmarkCropRT;

        /// <summary>Normalized Top-Left [0, 1] 2D coordinates of the 33 landmarks inside the square camera frame.</summary>
        public Vector2[] LatestSquareImageLandmarks => _squareImageLandmarks;

        public BlazePoseEstimator()
        {
            _detectorTransform = new TextureTransform()
                .SetDimensions(DetectorSize, DetectorSize, 3)
                .SetCoordOrigin(CoordOrigin.TopLeft)
                .SetTensorLayout(TensorLayout.NHWC);

            _landmarkTransform = new TextureTransform()
                .SetDimensions(LandmarkSize, LandmarkSize, 3)
                .SetCoordOrigin(CoordOrigin.TopLeft)
                .SetTensorLayout(TensorLayout.NHWC);
        }

        /// <summary>
        /// Compiles both ONNX models via FunctionalGraph and initializes GPUCompute (or CPU fallback) Workers.
        /// </summary>
        public bool Initialize(
            ModelAsset poseDetectionAsset,
            ModelAsset poseLandmarksAsset,
            Shader preprocessShader,
            bool preferGpu = true)
        {
            Dispose();

            if (poseDetectionAsset == null || poseLandmarksAsset == null)
            {
                Debug.LogError("[BlazePoseEstimator] Missing ONNX ModelAsset references (pose_detection / pose_landmarks_detector_lite).");
                return false;
            }

            if (preprocessShader == null)
            {
                preprocessShader = Shader.Find("Hidden/RehabTrainer/BlazePosePreprocess");
            }

            if (preprocessShader != null)
            {
                _preprocessMaterial = new Material(preprocessShader)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
            }

            // Stage 1: inject [0,1] -> [-1,1] scaling directly into the GPU FunctionalGraph
            Model rawDetector = ModelLoader.Load(poseDetectionAsset);
            var detGraph = new FunctionalGraph();
            FunctionalTensor[] detInputs = detGraph.AddInputs(rawDetector);
            FunctionalTensor scaledDetInput = detInputs[0] * 2f - 1f;
            FunctionalTensor[] detOutputs = Functional.Forward(rawDetector, scaledDetInput);
            _detectorModel = detGraph.Compile(detOutputs[0], detOutputs[1]);
            _detectorBoxesOutputName = _detectorModel.outputs[0].name;
            _detectorScoresOutputName = _detectorModel.outputs[1].name;

            // Stage 2: prune unused segmentation mask (Identity_2) and heatmaps (Identity_3),
            // keeping only Identity (0: 2D+visibility), Identity_1 (1: pose flag), Identity_4 (4: 3D world meters)
            Model rawLandmark = ModelLoader.Load(poseLandmarksAsset);
            var lmGraph = new FunctionalGraph();
            FunctionalTensor[] lmInputs = lmGraph.AddInputs(rawLandmark);
            FunctionalTensor[] lmOutputs = Functional.Forward(rawLandmark, lmInputs);
            _landmarkModel = lmGraph.Compile(lmOutputs[0], lmOutputs[1], lmOutputs[4]);
            _landmark2DOutputName = _landmarkModel.outputs[0].name;
            _landmarkScoreOutputName = _landmarkModel.outputs[1].name;
            _landmarkWorldOutputName = _landmarkModel.outputs[2].name;

            // Initialize workers with automatic GPU -> CPU fallback
            UsedGpu = false;
            if (preferGpu)
            {
                try
                {
                    _detectorWorker = new Worker(_detectorModel, BackendType.GPUCompute);
                    _landmarkWorker = new Worker(_landmarkModel, BackendType.GPUCompute);
                    UsedGpu = true;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[BlazePoseEstimator] GPUCompute unavailable, falling back to CPU: {ex.Message}");
                    _detectorWorker?.Dispose();
                    _landmarkWorker?.Dispose();
                    _detectorWorker = null;
                    _landmarkWorker = null;
                }
            }

            if (!UsedGpu)
            {
                _detectorWorker = new Worker(_detectorModel, BackendType.CPU);
                _landmarkWorker = new Worker(_landmarkModel, BackendType.CPU);
            }

            _detectorRT = CreateRenderTexture("BlazePose_Detector224", DetectorSize);
            _landmarkCropRT = CreateRenderTexture("BlazePose_LandmarkCrop256", LandmarkSize);

            _detectorInputTensor = new Tensor<float>(new TensorShape(1, DetectorSize, DetectorSize, 3));
            _landmarkInputTensor = new Tensor<float>(new TensorShape(1, LandmarkSize, LandmarkSize, 3));

            _trackedRoi = new PoseRoi { isValid = false };
            _framesSinceDetection = 0;
            IsInitialized = true;

            Debug.Log($"[BlazePoseEstimator] Ready on backend: {(UsedGpu ? "GPUCompute" : "CPU")}.");
            return true;
        }

        public void ResetTracking()
        {
            _trackedRoi = new PoseRoi { isValid = false };
            _framesSinceDetection = 0;
            ResetAsyncState();
        }

        public bool IsAsyncBusy => _asyncStage != AsyncStage.Idle;

        private void ResetAsyncState()
        {
            _asyncStage = AsyncStage.Idle;
            _asyncPendingFrame = null;
            _pendingDetBoxes = null;
            _pendingDetScores = null;
            _pendingLmScore = null;
            _pendingLm2D = null;
            _pendingLmWorld = null;
        }

        /// <summary>
        /// Non-blocking frame step using GPU ReadbackRequest() + IsReadbackRequestDone().
        /// Schedules inference without stalling the main thread; returns true ONLY on the frame
        /// a completed pose result (detected or not) is ready.
        /// </summary>
        public bool TryStepAsync(
            RenderTexture newSquareFrame,
            out bool hasPose,
            out float inferenceTimeMs,
            Vector3[] outWorldLandmarks,
            float[] outVisibility,
            float detectionThreshold = 0.5f,
            float posePresenceThreshold = 0.5f,
            bool useRoiTracking = true,
            int forceRedetectInterval = 0,
            bool compensateRoiRotation = true)
        {
            hasPose = false;
            inferenceTimeMs = 0f;

            if (!IsInitialized)
                return false;

            // Watchdog: recover cleanly if an async readback is interrupted (e.g. app backgrounded)
            if (_asyncStage != AsyncStage.Idle && (Time.unscaledTime - _asyncStageStartTime) > 0.6f)
            {
                ResetAsyncState();
            }

            if (_asyncStage == AsyncStage.Idle)
            {
                if (newSquareFrame == null)
                    return false;

                _asyncPendingFrame = newSquareFrame;
                _asyncDetectionThreshold = detectionThreshold;
                _asyncPosePresenceThreshold = posePresenceThreshold;
                _asyncCompensateRoiRotation = compensateRoiRotation;
                _stopwatch.Restart();
                LastFrameRanDetector = false;

                bool shouldRunDetector = !useRoiTracking
                    || !_trackedRoi.isValid
                    || (forceRedetectInterval > 0 && _framesSinceDetection >= forceRedetectInterval);

                if (shouldRunDetector)
                {
                    LastFrameRanDetector = true;
                    _framesSinceDetection = 0;
                    ScheduleDetectorAsync(newSquareFrame);
                }
                else
                {
                    ScheduleLandmarkAsync(newSquareFrame, _trackedRoi);
                }
                return false;
            }

            if (_asyncStage == AsyncStage.WaitingDetector)
            {
                if (_pendingDetBoxes == null || _pendingDetScores == null)
                {
                    ResetAsyncState();
                    return false;
                }

                if (!_pendingDetBoxes.IsReadbackRequestDone() || !_pendingDetScores.IsReadbackRequestDone())
                    return false;

                using Tensor<float> boxesCpu = _pendingDetBoxes.ReadbackAndClone();
                using Tensor<float> scoresCpu = _pendingDetScores.ReadbackAndClone();

                _trackedRoi = BlazePoseAnchors.DecodeBestRoi(
                    boxesCpu.AsReadOnlySpan(),
                    scoresCpu.AsReadOnlySpan(),
                    _asyncDetectionThreshold);
                _pendingDetBoxes = null;
                _pendingDetScores = null;

                if (_trackedRoi.isValid && _asyncPendingFrame != null)
                {
                    ScheduleLandmarkAsync(_asyncPendingFrame, _trackedRoi);
                    return false;
                }

                _stopwatch.Stop();
                inferenceTimeMs = (float)_stopwatch.Elapsed.TotalMilliseconds;
                LastPoseScore = 0f;
                ResetAsyncState();
                hasPose = false;
                return true;
            }

            if (_asyncStage == AsyncStage.WaitingLandmark)
            {
                if (_pendingLmScore == null || _pendingLm2D == null || _pendingLmWorld == null)
                {
                    ResetAsyncState();
                    return false;
                }

                if (!_pendingLmScore.IsReadbackRequestDone()
                    || !_pendingLm2D.IsReadbackRequestDone()
                    || !_pendingLmWorld.IsReadbackRequestDone())
                {
                    return false;
                }

                using Tensor<float> scoreCpu = _pendingLmScore.ReadbackAndClone();
                float poseScore = scoreCpu[0];
                LastPoseScore = poseScore;

                bool ok = false;
                if (poseScore >= _asyncPosePresenceThreshold)
                {
                    using Tensor<float> lm2DCpu = _pendingLm2D.ReadbackAndClone();
                    using Tensor<float> worldCpu = _pendingLmWorld.ReadbackAndClone();
                    DecodeLandmarks(
                        lm2DCpu.AsReadOnlySpan(),
                        worldCpu.AsReadOnlySpan(),
                        _asyncActiveRoi,
                        poseScore,
                        _asyncCompensateRoiRotation,
                        outWorldLandmarks,
                        outVisibility);
                    ok = true;
                }

                if (ok)
                {
                    _framesSinceDetection++;
                }
                else
                {
                    _trackedRoi.isValid = false;
                    _framesSinceDetection = 0;
                }

                _stopwatch.Stop();
                inferenceTimeMs = (float)_stopwatch.Elapsed.TotalMilliseconds;
                ResetAsyncState();
                hasPose = ok;
                return true;
            }

            return false;
        }

        private void ScheduleDetectorAsync(RenderTexture squareFrame)
        {
            Graphics.Blit(squareFrame, _detectorRT);
            TextureConverter.ToTensor(_detectorRT, _detectorInputTensor, _detectorTransform);
            _detectorWorker.Schedule(_detectorInputTensor);

            _pendingDetBoxes = _detectorWorker.PeekOutput(_detectorBoxesOutputName) as Tensor<float>;
            _pendingDetScores = _detectorWorker.PeekOutput(_detectorScoresOutputName) as Tensor<float>;
            if (_pendingDetBoxes == null || _pendingDetScores == null)
            {
                ResetAsyncState();
                return;
            }

            _pendingDetBoxes.ReadbackRequest();
            _pendingDetScores.ReadbackRequest();
            _asyncStage = AsyncStage.WaitingDetector;
            _asyncStageStartTime = Time.unscaledTime;
        }

        private void ScheduleLandmarkAsync(RenderTexture squareFrame, PoseRoi roi)
        {
            if (_preprocessMaterial != null)
            {
                _preprocessMaterial.SetVector(
                    RoiParamsId,
                    new Vector4(roi.center.x, roi.center.y, roi.size, roi.rotationRad));
                Graphics.Blit(squareFrame, _landmarkCropRT, _preprocessMaterial, 1);
            }
            else
            {
                Graphics.Blit(squareFrame, _landmarkCropRT);
            }

            TextureConverter.ToTensor(_landmarkCropRT, _landmarkInputTensor, _landmarkTransform);
            _landmarkWorker.Schedule(_landmarkInputTensor);

            _pendingLmScore = _landmarkWorker.PeekOutput(_landmarkScoreOutputName) as Tensor<float>;
            _pendingLm2D = _landmarkWorker.PeekOutput(_landmark2DOutputName) as Tensor<float>;
            _pendingLmWorld = _landmarkWorker.PeekOutput(_landmarkWorldOutputName) as Tensor<float>;
            if (_pendingLmScore == null || _pendingLm2D == null || _pendingLmWorld == null)
            {
                ResetAsyncState();
                return;
            }

            _pendingLmScore.ReadbackRequest();
            _pendingLm2D.ReadbackRequest();
            _pendingLmWorld.ReadbackRequest();
            _asyncActiveRoi = roi;
            _asyncStage = AsyncStage.WaitingLandmark;
            _asyncStageStartTime = Time.unscaledTime;
        }

        /// <summary>
        /// Runs BlazePose estimation on a square oriented camera frame.
        /// Populates outWorldLandmarks (33 hip-centered 3D points in meters, Unity Y-up) and outVisibility (33 scores in [0,1]).
        /// </summary>
        public bool Estimate(
            RenderTexture squareFrame,
            out float inferenceTimeMs,
            Vector3[] outWorldLandmarks,
            float[] outVisibility,
            float detectionThreshold = 0.5f,
            float posePresenceThreshold = 0.5f,
            bool useRoiTracking = true,
            int forceRedetectInterval = 90,
            bool compensateRoiRotation = true)
        {
            inferenceTimeMs = 0f;
            LastPoseScore = 0f;
            LastFrameRanDetector = false;

            if (!IsInitialized || squareFrame == null)
                return false;

            _stopwatch.Restart();

            bool shouldRunDetector = !useRoiTracking
                || !_trackedRoi.isValid
                || (forceRedetectInterval > 0 && _framesSinceDetection >= forceRedetectInterval);

            if (shouldRunDetector)
            {
                LastFrameRanDetector = true;
                _trackedRoi = RunDetectorStage(squareFrame, detectionThreshold);
                _framesSinceDetection = 0;

                if (!_trackedRoi.isValid)
                {
                    _stopwatch.Stop();
                    inferenceTimeMs = (float)_stopwatch.Elapsed.TotalMilliseconds;
                    return false;
                }
            }

            bool hasPose = RunLandmarkStage(
                squareFrame,
                _trackedRoi,
                posePresenceThreshold,
                compensateRoiRotation,
                outWorldLandmarks,
                outVisibility);

            // If tracked ROI failed to find the person, retry immediately with Stage 1 detector once
            if (!hasPose && !LastFrameRanDetector)
            {
                LastFrameRanDetector = true;
                _trackedRoi = RunDetectorStage(squareFrame, detectionThreshold);
                _framesSinceDetection = 0;

                if (_trackedRoi.isValid)
                {
                    hasPose = RunLandmarkStage(
                        squareFrame,
                        _trackedRoi,
                        posePresenceThreshold,
                        compensateRoiRotation,
                        outWorldLandmarks,
                        outVisibility);
                }
            }

            if (hasPose)
            {
                _framesSinceDetection++;
            }
            else
            {
                _trackedRoi.isValid = false;
                _framesSinceDetection = 0;
            }

            _stopwatch.Stop();
            inferenceTimeMs = (float)_stopwatch.Elapsed.TotalMilliseconds;
            return hasPose;
        }

        private PoseRoi RunDetectorStage(RenderTexture squareFrame, float scoreThreshold)
        {
            Graphics.Blit(squareFrame, _detectorRT);
            TextureConverter.ToTensor(_detectorRT, _detectorInputTensor, _detectorTransform);

            _detectorWorker.Schedule(_detectorInputTensor);

            Tensor<float> boxesGpu = _detectorWorker.PeekOutput(_detectorBoxesOutputName) as Tensor<float>;
            Tensor<float> scoresGpu = _detectorWorker.PeekOutput(_detectorScoresOutputName) as Tensor<float>;
            if (boxesGpu == null || scoresGpu == null)
                return new PoseRoi { isValid = false };

            using Tensor<float> boxesCpu = boxesGpu.ReadbackAndClone();
            using Tensor<float> scoresCpu = scoresGpu.ReadbackAndClone();

            return BlazePoseAnchors.DecodeBestRoi(
                boxesCpu.AsReadOnlySpan(),
                scoresCpu.AsReadOnlySpan(),
                scoreThreshold);
        }

        private bool RunLandmarkStage(
            RenderTexture squareFrame,
            PoseRoi roi,
            float posePresenceThreshold,
            bool compensateRoiRotation,
            Vector3[] outWorldLandmarks,
            float[] outVisibility)
        {
            if (_preprocessMaterial != null)
            {
                _preprocessMaterial.SetVector(
                    RoiParamsId,
                    new Vector4(roi.center.x, roi.center.y, roi.size, roi.rotationRad));
                Graphics.Blit(squareFrame, _landmarkCropRT, _preprocessMaterial, 1);
            }
            else
            {
                Graphics.Blit(squareFrame, _landmarkCropRT);
            }

            TextureConverter.ToTensor(_landmarkCropRT, _landmarkInputTensor, _landmarkTransform);
            _landmarkWorker.Schedule(_landmarkInputTensor);

            Tensor<float> scoreGpu = _landmarkWorker.PeekOutput(_landmarkScoreOutputName) as Tensor<float>;
            if (scoreGpu == null)
                return false;

            using Tensor<float> scoreCpu = scoreGpu.ReadbackAndClone();
            float poseScore = scoreCpu[0]; // Identity_1 already includes Sigmoid activation in ONNX
            LastPoseScore = poseScore;

            if (poseScore < posePresenceThreshold)
                return false;

            Tensor<float> lm2DGpu = _landmarkWorker.PeekOutput(_landmark2DOutputName) as Tensor<float>;
            Tensor<float> worldGpu = _landmarkWorker.PeekOutput(_landmarkWorldOutputName) as Tensor<float>;
            if (lm2DGpu == null || worldGpu == null)
                return false;

            using Tensor<float> lm2DCpu = lm2DGpu.ReadbackAndClone();
            using Tensor<float> worldCpu = worldGpu.ReadbackAndClone();

            DecodeLandmarks(
                lm2DCpu.AsReadOnlySpan(),
                worldCpu.AsReadOnlySpan(),
                roi,
                poseScore,
                compensateRoiRotation,
                outWorldLandmarks,
                outVisibility);
            return true;
        }

        private void DecodeLandmarks(
            ReadOnlySpan<float> lm2D,
            ReadOnlySpan<float> world3D,
            PoseRoi roi,
            float poseScore,
            bool compensateRoiRotation,
            Vector3[] outWorldLandmarks,
            float[] outVisibility)
        {
            if (lm2D.Length < PoseFrame.LandmarkCount * 5 || world3D.Length < PoseFrame.LandmarkCount * 3)
                return;
            float cosR = Mathf.Cos(roi.rotationRad);
            float sinR = Mathf.Sin(roi.rotationRad);
            float invCrop = 1f / LandmarkSize;

            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                int idx2D = i * 5;
                float nx = lm2D[idx2D + 0] * invCrop - 0.5f;
                float ny = lm2D[idx2D + 1] * invCrop - 0.5f;

                // Map crop coordinates back to square letterboxed Top-Left [0, 1] image space
                float sx = (nx * cosR - ny * sinR) * roi.size + roi.center.x;
                float sy = (nx * sinR + ny * cosR) * roi.size + roi.center.y;
                _squareImageLandmarks[i] = new Vector2(sx, sy);

                // Combine visibility and presence logits into a [0, 1] confidence score
                float vis = BlazePoseAnchors.Sigmoid(lm2D[idx2D + 3]);
                float pres = BlazePoseAnchors.Sigmoid(lm2D[idx2D + 4]);
                outVisibility[i] = Mathf.Min(vis, pres);

                // 3D World landmarks in meters (hip-centered, MediaPipe camera coords: +X right, +Y down, +Z away)
                int idxW = i * 3;
                float wx = world3D[idxW + 0];
                float wy = world3D[idxW + 1];
                float wz = world3D[idxW + 2];

                if (compensateRoiRotation)
                {
                    float rx = wx * cosR - wy * sinR;
                    float ry = wx * sinR + wy * cosR;
                    wx = rx;
                    wy = ry;
                }

                // Convert to Unity left-handed Y-up space (+X right, +Y up, +Z forward)
                outWorldLandmarks[i] = new Vector3(wx, -wy, wz);
            }

            // Update ROI for the next frame using auxiliary tracking keypoints 33 (mid-hip) and 34 (full-body scale)
            if (lm2D.Length >= LandmarkTotalCount * 5)
            {
                Vector2 auxMidHip = MapCropToSquare(lm2D[33 * 5] * invCrop, lm2D[33 * 5 + 1] * invCrop, roi, cosR, sinR);
                Vector2 auxScale = MapCropToSquare(lm2D[34 * 5] * invCrop, lm2D[34 * 5 + 1] * invCrop, roi, cosR, sinR);
                PoseRoi tracked = BlazePoseAnchors.BuildRoiFromKeypoints(auxMidHip, auxScale, poseScore, 1.25f);
                if (tracked.isValid)
                {
                    _trackedRoi = tracked;
                }
            }
        }

        private static Vector2 MapCropToSquare(float u, float v, PoseRoi roi, float cosR, float sinR)
        {
            float lx = (u - 0.5f) * roi.size;
            float ly = (v - 0.5f) * roi.size;
            return new Vector2(
                lx * cosR - ly * sinR + roi.center.x,
                lx * sinR + ly * cosR + roi.center.y);
        }

        private static RenderTexture CreateRenderTexture(string rtName, int size)
        {
            var rt = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32)
            {
                name = rtName,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false
            };
            rt.Create();
            return rt;
        }

        public void Dispose()
        {
            IsInitialized = false;
            ResetAsyncState();

            _detectorWorker?.Dispose();
            _detectorWorker = null;

            _landmarkWorker?.Dispose();
            _landmarkWorker = null;

            _detectorInputTensor?.Dispose();
            _detectorInputTensor = null;

            _landmarkInputTensor?.Dispose();
            _landmarkInputTensor = null;

            if (_detectorRT != null)
            {
                _detectorRT.Release();
                UnityEngine.Object.Destroy(_detectorRT);
                _detectorRT = null;
            }

            if (_landmarkCropRT != null)
            {
                _landmarkCropRT.Release();
                UnityEngine.Object.Destroy(_landmarkCropRT);
                _landmarkCropRT = null;
            }

            if (_preprocessMaterial != null)
            {
                UnityEngine.Object.Destroy(_preprocessMaterial);
                _preprocessMaterial = null;
            }

            _detectorModel = null;
            _landmarkModel = null;
        }
    }
}
