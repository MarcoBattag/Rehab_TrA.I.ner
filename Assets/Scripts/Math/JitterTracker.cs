using UnityEngine;
using RehabTrainer.Core;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Measures 3D high-frequency spatial jitter (tracking stability noise in millimeters) over a rolling window.
    /// Uses the normalized discrete second difference ||p_t - 2*p_{t-1} + p_{t-2}|| / sqrt(6):
    /// - Unbiased estimator of 3D standard deviation (sigma) when holding a static pose.
    /// - Automatically cancels locally linear voluntary movement during dynamic exercises (Squat, Swing, Push-Up).
    /// Implemented with pre-allocated flat ring buffers (zero Dictionary/Queue lookups and zero per-frame allocations).
    /// </summary>
    public class JitterTracker
    {
        private const float InvSqrt6 = 0.40824829f; // 1 / sqrt(1^2 + (-2)^2 + 1^2)

        private readonly int windowSize;
        private readonly PoseLandmark[] trackedJoints;
        private readonly Vector3[] prev1;
        private readonly Vector3[] prev2;
        private readonly int[] consecutiveValid;
        private readonly float[,] sqSecondDiffRing;
        private readonly int[] ringHead;
        private readonly int[] ringCount;

        public float CurrentJitterMm { get; private set; }

        public JitterTracker(int windowSize = 30, PoseLandmark[] trackedJoints = null)
        {
            this.windowSize = Mathf.Max(5, windowSize);
            this.trackedJoints = (trackedJoints != null && trackedJoints.Length > 0)
                ? trackedJoints
                : PoseMathUtils.DefaultTrackedJoints;

            int jointCount = this.trackedJoints.Length;
            prev1 = new Vector3[jointCount];
            prev2 = new Vector3[jointCount];
            consecutiveValid = new int[jointCount];
            sqSecondDiffRing = new float[jointCount, this.windowSize];
            ringHead = new int[jointCount];
            ringCount = new int[jointCount];
        }

        public void Reset()
        {
            int jointCount = trackedJoints.Length;
            for (int i = 0; i < jointCount; i++)
            {
                consecutiveValid[i] = 0;
                ringHead[i] = 0;
                ringCount[i] = 0;
            }
            CurrentJitterMm = 0f;
        }

        /// <summary>
        /// Pushes the latest <see cref="PoseFrame"/> and returns the updated high-frequency spatial jitter in millimeters.
        /// </summary>
        public float Update(in PoseFrame frame, float minVisibility = 0.5f)
        {
            if (!frame.IsValid)
            {
                Reset();
                return 0f;
            }

            float totalStdDevMm = 0f;
            int validJointCount = 0;

            for (int i = 0; i < trackedJoints.Length; i++)
            {
                PoseLandmark joint = trackedJoints[i];

                if (frame.GetVisibility(joint) < minVisibility)
                {
                    consecutiveValid[i] = 0;
                    ringHead[i] = 0;
                    ringCount[i] = 0;
                    continue;
                }

                Vector3 curr = frame.GetLandmark(joint);
                if (consecutiveValid[i] == 0)
                {
                    prev1[i] = curr;
                    consecutiveValid[i] = 1;
                    continue;
                }

                if (consecutiveValid[i] == 1)
                {
                    prev2[i] = prev1[i];
                    prev1[i] = curr;
                    consecutiveValid[i] = 2;
                    continue;
                }

                Vector3 secondDiff = curr - (2f * prev1[i]) + prev2[i];
                prev2[i] = prev1[i];
                prev1[i] = curr;

                int head = ringHead[i];
                sqSecondDiffRing[i, head] = secondDiff.sqrMagnitude;
                ringHead[i] = (head + 1) % windowSize;
                if (ringCount[i] < windowSize)
                {
                    ringCount[i]++;
                }

                int count = ringCount[i];
                float sumSq = 0f;
                for (int k = 0; k < count; k++)
                {
                    sumSq += sqSecondDiffRing[i, k];
                }

                float sigmaMeters = Mathf.Sqrt(sumSq / count) * InvSqrt6;
                totalStdDevMm += sigmaMeters * 1000f;
                validJointCount++;
            }

            CurrentJitterMm = validJointCount > 0 ? totalStdDevMm / validJointCount : 0f;
            return CurrentJitterMm;
        }
    }
}
