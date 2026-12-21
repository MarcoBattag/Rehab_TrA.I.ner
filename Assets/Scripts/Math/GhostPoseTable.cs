using UnityEngine;
using RehabTrainer.Core;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Stores hip-centered 3D reference poses of the Ghost Avatar indexed by normalized exercise phase [0..1]
    /// (0 = Start, 1 = Peak) across 21 buckets (every 5% depth).
    /// Enables O(1) phase-matched pose lookup with linear interpolation so user posture is evaluated
    /// accurately regardless of execution speed or timing offset relative to the Ghost loop.
    /// </summary>
    public sealed class GhostPoseTable
    {
        public const int SlotCount = 21; // 0.00, 0.05, 0.10, ..., 1.00

        private sealed class Slot
        {
            public bool populated;
            public readonly Vector3[] relLandmarks = new Vector3[PoseFrame.LandmarkCount];
            public readonly float[] visibility = new float[PoseFrame.LandmarkCount];
        }

        private readonly Slot[] slots = new Slot[SlotCount];

        public int PopulatedSlotCount { get; private set; }
        public float Coverage => (float)PopulatedSlotCount / SlotCount;
        public bool HasEnoughData => PopulatedSlotCount >= 2;

        public GhostPoseTable()
        {
            for (int i = 0; i < SlotCount; i++)
            {
                slots[i] = new Slot();
            }
        }

        public void Clear()
        {
            for (int i = 0; i < SlotCount; i++)
            {
                slots[i].populated = false;
            }
            PopulatedSlotCount = 0;
        }

        /// <summary>
        /// Records a live Ghost <see cref="PoseFrame"/> into the phase bucket matching <paramref name="ghostPhase01"/>.
        /// Landmarks are stored relative to the Ghost's MidHip so lookups remain translation-invariant.
        /// </summary>
        public void RecordGhostSample(in PoseFrame ghostFrame, float ghostPhase01, float minVisibility = 0.5f)
        {
            if (!ghostFrame.IsValid)
                return;

            if (!PoseMathUtils.TryGetMidHip(in ghostFrame, out Vector3 ghostMidHip, minVisibility))
                return;

            int idx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(ghostPhase01) * (SlotCount - 1)), 0, SlotCount - 1);
            Slot slot = slots[idx];

            if (!slot.populated)
            {
                for (int j = 0; j < PoseFrame.LandmarkCount; j++)
                {
                    slot.relLandmarks[j] = ghostFrame.landmarks[j] - ghostMidHip;
                    slot.visibility[j] = ghostFrame.visibility[j];
                }
                slot.populated = true;
                PopulatedSlotCount++;
            }
            else
            {
                // Gentle blend to keep reference pose smooth across loop cycles
                const float blend = 0.2f;
                for (int j = 0; j < PoseFrame.LandmarkCount; j++)
                {
                    if (ghostFrame.visibility[j] >= minVisibility)
                    {
                        Vector3 rel = ghostFrame.landmarks[j] - ghostMidHip;
                        slot.relLandmarks[j] = Vector3.Lerp(slot.relLandmarks[j], rel, blend);
                        slot.visibility[j] = Mathf.Max(slot.visibility[j], ghostFrame.visibility[j]);
                    }
                }
            }
        }

        /// <summary>
        /// Samples an interpolated Ghost reference <see cref="PoseFrame"/> at <paramref name="userPhase01"/>,
        /// anchored around <paramref name="anchorMidHip"/>.
        /// </summary>
        public bool TrySampleAtPhase(float userPhase01, Vector3 anchorMidHip, ref PoseFrame outFrame)
        {
            if (!HasEnoughData)
                return false;

            if (outFrame.landmarks == null || outFrame.landmarks.Length != PoseFrame.LandmarkCount ||
                outFrame.visibility == null || outFrame.visibility.Length != PoseFrame.LandmarkCount)
            {
                outFrame = PoseFrame.CreateEmpty();
            }

            float scaled = Mathf.Clamp01(userPhase01) * (SlotCount - 1);
            int lowIdx = Mathf.FloorToInt(scaled);
            int highIdx = Mathf.CeilToInt(scaled);

            // Search outward for nearest populated slots so lookups succeed smoothly even while warming up
            int left = FindNearestPopulated(lowIdx, -1);
            int right = FindNearestPopulated(highIdx, +1);

            if (left < 0 && right < 0)
                return false;

            if (left < 0) left = right;
            if (right < 0) right = left;

            Slot sA = slots[left];
            Slot sB = slots[right];
            float t = (right > left) ? Mathf.Clamp01((scaled - left) / (right - left)) : 0f;

            for (int j = 0; j < PoseFrame.LandmarkCount; j++)
            {
                float vis = Mathf.Min(sA.visibility[j], sB.visibility[j]);
                outFrame.visibility[j] = vis;
                if (vis > 0f)
                {
                    Vector3 rel = Vector3.Lerp(sA.relLandmarks[j], sB.relLandmarks[j], t);
                    outFrame.landmarks[j] = anchorMidHip + rel;
                }
                else
                {
                    outFrame.landmarks[j] = anchorMidHip;
                }
            }

            outFrame.isDetected = true;
            outFrame.timestamp = Time.time;
            return true;
        }

        private int FindNearestPopulated(int startIdx, int step)
        {
            for (int i = startIdx; i >= 0 && i < SlotCount; i += step)
            {
                if (slots[i].populated)
                    return i;
            }
            return -1;
        }
    }
}
