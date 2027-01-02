using System;
using System.Collections.Generic;
using UnityEngine;

namespace RehabTrainer.AI
{
    /// <summary>
    /// Normalized 2D rotated square Region-of-Interest (ROI) in Top-Left square image coordinates [0, 1].
    /// </summary>
    public struct PoseRoi
    {
        public Vector2 center;
        public float size;
        public float rotationRad;
        public float score;
        public bool isValid;
    }

    /// <summary>
    /// Generates the exact 2254 SSD anchors for MediaPipe BlazePose pose_detection.onnx (224x224)
    /// and decodes raw detection tensors (Identity [1,2254,12] &amp; Identity_1 [1,2254,1]) into a PoseRoi.
    /// </summary>
    public static class BlazePoseAnchors
    {
        public const int DetectorInputSize = 224;
        public const int AnchorCount = 2254;

        // MediaPipe BlazePose 224x224 SSD anchor layers:
        // Stride 8  -> 28x28 x 2 = 1568
        // Stride 16 -> 14x14 x 2 = 392
        // Stride 32 ->  7x7  x 6 = 294 (3 feature levels at stride 32, 2 anchors each)
        // Total = 2254 anchors
        private static readonly int[] Strides = { 8, 16, 32 };
        private static readonly int[] AnchorsPerCell = { 2, 2, 6 };

        private static Vector2[] _cachedAnchors;

        private struct DetectionCandidate
        {
            public float score;
            public float xMin;
            public float yMin;
            public float xMax;
            public float yMax;
            public Vector2 midHip;
            public Vector2 scalePoint;
        }

        private static readonly List<DetectionCandidate> CandidateBuffer = new List<DetectionCandidate>(64);

        /// <summary>
        /// Returns the cached 2254 normalized (cx, cy) SSD anchor centers in Top-Left [0, 1] space.
        /// </summary>
        public static Vector2[] GetAnchors()
        {
            if (_cachedAnchors != null)
                return _cachedAnchors;

            _cachedAnchors = new Vector2[AnchorCount];
            int idx = 0;

            for (int layer = 0; layer < Strides.Length; layer++)
            {
                int stride = Strides[layer];
                int grid = DetectorInputSize / stride;
                int perCell = AnchorsPerCell[layer];

                for (int y = 0; y < grid; y++)
                {
                    float cy = (y + 0.5f) / grid;
                    for (int x = 0; x < grid; x++)
                    {
                        float cx = (x + 0.5f) / grid;
                        for (int a = 0; a < perCell; a++)
                        {
                            _cachedAnchors[idx++] = new Vector2(cx, cy);
                        }
                    }
                }
            }

            return _cachedAnchors;
        }

        /// <summary>
        /// Decodes the highest-confidence full-body person ROI from pose_detection.onnx raw outputs
        /// using score filtering and weighted Non-Maximum Suppression.
        /// </summary>
        public static PoseRoi DecodeBestRoi(
            float[] rawBoxes,
            float[] rawScores,
            float scoreThreshold = 0.5f,
            float nmsIouThreshold = 0.3f,
            float roiScaleFactor = 1.25f)
        {
            if (rawBoxes == null || rawScores == null)
                return new PoseRoi { isValid = false };

            return DecodeBestRoi(
                new ReadOnlySpan<float>(rawBoxes),
                new ReadOnlySpan<float>(rawScores),
                scoreThreshold,
                nmsIouThreshold,
                roiScaleFactor);
        }

        /// <summary>
        /// Zero-allocation overload decoding the highest-confidence full-body person ROI directly from CPU tensor spans.
        /// </summary>
        public static PoseRoi DecodeBestRoi(
            ReadOnlySpan<float> rawBoxes,
            ReadOnlySpan<float> rawScores,
            float scoreThreshold = 0.5f,
            float nmsIouThreshold = 0.3f,
            float roiScaleFactor = 1.25f)
        {
            if (rawBoxes.Length < AnchorCount * 12 || rawScores.Length < AnchorCount)
                return new PoseRoi { isValid = false };

            Vector2[] anchors = GetAnchors();
            CandidateBuffer.Clear();

            float invSize = 1f / DetectorInputSize;

            for (int i = 0; i < AnchorCount; i++)
            {
                float score = Sigmoid(rawScores[i]);
                if (score < scoreThreshold)
                    continue;

                int b = i * 12;
                Vector2 anchor = anchors[i];

                // reverse_output_order: true -> [cx, cy, w, h, kp0_x, kp0_y, kp1_x, kp1_y, ...]
                float cx = rawBoxes[b + 0] * invSize + anchor.x;
                float cy = rawBoxes[b + 1] * invSize + anchor.y;
                float w = rawBoxes[b + 2] * invSize;
                float h = rawBoxes[b + 3] * invSize;

                // Keypoint 0: full-body mid-hip center
                // Keypoint 1: full-body circle radius & alignment point
                Vector2 kp0 = new Vector2(
                    rawBoxes[b + 4] * invSize + anchor.x,
                    rawBoxes[b + 5] * invSize + anchor.y);

                Vector2 kp1 = new Vector2(
                    rawBoxes[b + 6] * invSize + anchor.x,
                    rawBoxes[b + 7] * invSize + anchor.y);

                CandidateBuffer.Add(new DetectionCandidate
                {
                    score = score,
                    xMin = cx - w * 0.5f,
                    yMin = cy - h * 0.5f,
                    xMax = cx + w * 0.5f,
                    yMax = cy + h * 0.5f,
                    midHip = kp0,
                    scalePoint = kp1
                });
            }

            if (CandidateBuffer.Count == 0)
                return new PoseRoi { isValid = false };

            int bestIdx = 0;
            float bestScore = CandidateBuffer[0].score;
            for (int i = 1; i < CandidateBuffer.Count; i++)
            {
                if (CandidateBuffer[i].score > bestScore)
                {
                    bestScore = CandidateBuffer[i].score;
                    bestIdx = i;
                }
            }

            DetectionCandidate best = CandidateBuffer[bestIdx];

            // Weighted NMS average across overlapping candidates for smooth ROI center/scale
            float totalWeight = 0f;
            Vector2 weightedMidHip = Vector2.zero;
            Vector2 weightedScalePt = Vector2.zero;

            for (int i = 0; i < CandidateBuffer.Count; i++)
            {
                DetectionCandidate c = CandidateBuffer[i];
                if (i == bestIdx || ComputeIoU(best, c) >= nmsIouThreshold)
                {
                    float w = c.score;
                    weightedMidHip += c.midHip * w;
                    weightedScalePt += c.scalePoint * w;
                    totalWeight += w;
                }
            }

            Vector2 center = weightedMidHip / totalWeight;
            Vector2 scalePt = weightedScalePt / totalWeight;

            return BuildRoiFromKeypoints(center, scalePt, bestScore, roiScaleFactor);
        }

        /// <summary>
        /// Builds a rotated square ROI from mid-hip center and full-body scale point.
        /// Used for Stage 1 detections (kp0, kp1) and Stage 2 ROI tracking landmarks (33, 34).
        /// </summary>
        public static PoseRoi BuildRoiFromKeypoints(
            Vector2 midHip,
            Vector2 scalePoint,
            float score,
            float roiScaleFactor = 1.25f)
        {
            Vector2 delta = scalePoint - midHip;
            float radius = delta.magnitude;
            float size = Mathf.Clamp(radius * 2f * roiScaleFactor, 0.15f, 2.0f);

            // Rotation angle (radians) that aligns (midHip -> scalePoint) vertically upward (0 rad when upright)
            float rotation = Mathf.Atan2(-(scalePoint.y - midHip.y), scalePoint.x - midHip.x);
            rotation = NormalizeAngleRad(Mathf.PI * 0.5f - rotation);

            return new PoseRoi
            {
                center = midHip,
                size = size,
                rotationRad = rotation,
                score = score,
                isValid = radius > 0.01f
            };
        }

        public static float Sigmoid(float x)
        {
            float clamped = Mathf.Clamp(x, -80f, 80f);
            return 1f / (1f + Mathf.Exp(-clamped));
        }

        public static float NormalizeAngleRad(float angle)
        {
            return angle - 2f * Mathf.PI * Mathf.Floor((angle + Mathf.PI) / (2f * Mathf.PI));
        }

        private static float ComputeIoU(DetectionCandidate a, DetectionCandidate b)
        {
            float ixMin = Mathf.Max(a.xMin, b.xMin);
            float iyMin = Mathf.Max(a.yMin, b.yMin);
            float ixMax = Mathf.Min(a.xMax, b.xMax);
            float iyMax = Mathf.Min(a.yMax, b.yMax);

            float interW = Mathf.Max(0f, ixMax - ixMin);
            float interH = Mathf.Max(0f, iyMax - iyMin);
            float interArea = interW * interH;
            if (interArea <= 0f)
                return 0f;

            float areaA = Mathf.Max(0f, a.xMax - a.xMin) * Mathf.Max(0f, a.yMax - a.yMin);
            float areaB = Mathf.Max(0f, b.xMax - b.xMin) * Mathf.Max(0f, b.yMax - b.yMin);
            float union = areaA + areaB - interArea;
            return union > 1e-6f ? interArea / union : 0f;
        }
    }
}
