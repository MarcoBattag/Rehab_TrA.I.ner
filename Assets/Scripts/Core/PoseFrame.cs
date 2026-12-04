using System;
using UnityEngine;

namespace RehabTrainer.Core
{
    /// <summary>
    /// Standard 33 BlazePose body landmark indices.
    /// </summary>
    public enum PoseLandmark
    {
        Nose = 0,
        LeftEyeInner = 1,
        LeftEye = 2,
        LeftEyeOuter = 3,
        RightEyeInner = 4,
        RightEye = 5,
        RightEyeOuter = 6,
        LeftEar = 7,
        RightEar = 8,
        MouthLeft = 9,
        MouthRight = 10,
        LeftShoulder = 11,
        RightShoulder = 12,
        LeftElbow = 13,
        RightElbow = 14,
        LeftWrist = 15,
        RightWrist = 16,
        LeftPinky = 17,
        RightPinky = 18,
        LeftIndex = 19,
        RightIndex = 20,
        LeftThumb = 21,
        RightThumb = 22,
        LeftHip = 23,
        RightHip = 24,
        LeftKnee = 25,
        RightKnee = 26,
        LeftAnkle = 27,
        RightAnkle = 28,
        LeftHeel = 29,
        RightHeel = 30,
        LeftFootIndex = 31,
        RightFootIndex = 32
    }

    /// <summary>
    /// Output produced each frame by the AI Pose Estimation module (BlazePose / Unity Inference Engine)
    /// and consumed by the 3D Math Engine and Skeleton Visualizer.
    /// </summary>
    [Serializable]
    public struct PoseFrame
    {
        public const int LandmarkCount = 33;

        /// <summary>True when a person is detected in the current frame.</summary>
        public bool isDetected;

        /// <summary>3D positions of the 33 BlazePose landmarks.</summary>
        public Vector3[] landmarks;

        /// <summary>Confidence / visibility score (0..1) for each landmark.</summary>
        public float[] visibility;

        /// <summary>Timestamp (Time.time) when this frame was captured.</summary>
        public float timestamp;

        /// <summary>Inference latency in milliseconds (measured around Unity Inference Engine execution).</summary>
        public float inferenceTimeMs;

        /// <summary>True when inference ran on GPU (GPUCompute), false when on CPU.</summary>
        public bool usedGpu;

        public bool IsValid =>
            isDetected &&
            landmarks != null && landmarks.Length == LandmarkCount &&
            visibility != null && visibility.Length == LandmarkCount;

        public Vector3 GetLandmark(PoseLandmark joint) => landmarks[(int)joint];

        public float GetVisibility(PoseLandmark joint) => visibility[(int)joint];

        public static PoseFrame CreateEmpty()
        {
            return new PoseFrame
            {
                isDetected = false,
                landmarks = new Vector3[LandmarkCount],
                visibility = new float[LandmarkCount],
                timestamp = 0f,
                inferenceTimeMs = 0f,
                usedGpu = true
            };
        }
    }
}
