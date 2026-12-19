using System.Collections.Generic;
using UnityEngine;
using RehabTrainer.Core;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Measures 3D spatial jitter (stability noise in millimeters) over a rolling window of frames.
    /// Computes the mean 3D standard deviation (RMS distance from window centroid) across tracked joints.
    /// Designed for the "Show It with Numbers" benchmark when the user holds a static pose.
    /// </summary>
    public class JitterTracker
    {
        private readonly int windowSize;
        private readonly PoseLandmark[] trackedJoints;
        private readonly Dictionary<PoseLandmark, Queue<Vector3>> histories;

        public float CurrentJitterMm { get; private set; }

        public JitterTracker(int windowSize = 30, PoseLandmark[] trackedJoints = null)
        {
            this.windowSize = Mathf.Max(5, windowSize);
            this.trackedJoints = (trackedJoints != null && trackedJoints.Length > 0)
                ? trackedJoints
                : PoseMathUtils.DefaultTrackedJoints;

            histories = new Dictionary<PoseLandmark, Queue<Vector3>>(this.trackedJoints.Length);
            for (int i = 0; i < this.trackedJoints.Length; i++)
            {
                histories[this.trackedJoints[i]] = new Queue<Vector3>(this.windowSize);
            }
        }

        public void Reset()
        {
            foreach (var queue in histories.Values)
            {
                queue.Clear();
            }
            CurrentJitterMm = 0f;
        }

        /// <summary>
        /// Pushes the latest <see cref="PoseFrame"/> and returns the updated spatial jitter in millimeters.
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
                Queue<Vector3> queue = histories[joint];

                if (frame.GetVisibility(joint) < minVisibility)
                {
                    queue.Clear();
                    continue;
                }

                queue.Enqueue(frame.GetLandmark(joint));
                while (queue.Count > windowSize)
                {
                    queue.Dequeue();
                }

                if (queue.Count < 2)
                    continue;

                // 1. Compute centroid over the rolling window
                Vector3 mean = Vector3.zero;
                foreach (Vector3 pos in queue)
                {
                    mean += pos;
                }
                mean /= queue.Count;

                // 2. Compute 3D RMS deviation (standard deviation) in meters, convert to mm
                float sumSqDist = 0f;
                foreach (Vector3 pos in queue)
                {
                    sumSqDist += (pos - mean).sqrMagnitude;
                }

                float rmsMeters = Mathf.Sqrt(sumSqDist / queue.Count);
                totalStdDevMm += rmsMeters * 1000f;
                validJointCount++;
            }

            CurrentJitterMm = validJointCount > 0 ? totalStdDevMm / validJointCount : 0f;
            return CurrentJitterMm;
        }
    }
}

