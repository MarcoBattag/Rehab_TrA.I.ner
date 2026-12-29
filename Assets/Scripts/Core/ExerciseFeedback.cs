using System;
using UnityEngine;

namespace RehabTrainer.Core
{
    /// <summary>
    /// Supported rehabilitation and fitness exercises.
    /// </summary>
    public enum ExerciseType
    {
        AirSquat,
        PushUp,
        Plank,
        Situps,
        KettlebellSwing,
        Snatch,
        Affondi,
        ChildPose,
        GluteBridge,
        KneesToChest
    }

    /// <summary>
    /// Output produced by the 3D Math & Posture Evaluation Engine
    /// and consumed by the Ghost Overlay, Corrective Arrow, and UI modules.
    /// </summary>
    [Serializable]
    public struct ExerciseFeedback
    {
        /// <summary>Currently active exercise.</summary>
        public ExerciseType exercise;

        /// <summary>Number of valid repetitions completed.</summary>
        public int repCount;

        /// <summary>Overall postural accuracy / synchronization score (0..100%).</summary>
        [Range(0f, 100f)]
        public float matchPercent;

        /// <summary>Mean Euclidean distance between user keypoints and ghost avatar joints, in millimeters.</summary>
        public float meanDeviationMm;

        /// <summary>Mean angular deviation from target/ghost reference joint angles, in degrees.</summary>
        public float meanAngleErrorDeg;

        /// <summary>Spatial jitter (stability noise) of 3D keypoints in millimeters (evaluated when static).</summary>
        public float spatialJitterMm;

        /// <summary>True when a joint exceeds the allowed posture tolerance.</summary>
        public bool hasError;

        /// <summary>BlazePose landmark index of the primary joint out of tolerance.</summary>
        public PoseLandmark errorJoint;

        /// <summary>World-space position of the joint with error (used by Ghost shader _ErrorPos).</summary>
        public Vector3 errorWorldPos;

        /// <summary>Normalized 3D direction pointing toward the corrected posture (for the 3D arrow).</summary>
        public Vector3 correctionDir;

        /// <summary>Human-readable instruction shown in the UI (e.g., "Ginocchio troppo avanti").</summary>
        public string message;

        public static ExerciseFeedback Default(ExerciseType exercise = ExerciseType.AirSquat)
        {
            return new ExerciseFeedback
            {
                exercise = exercise,
                repCount = 0,
                matchPercent = 100f,
                meanDeviationMm = 0f,
                meanAngleErrorDeg = 0f,
                spatialJitterMm = 0f,
                hasError = false,
                errorJoint = PoseLandmark.LeftKnee,
                errorWorldPos = Vector3.zero,
                correctionDir = Vector3.zero,
                message = string.Empty
            };
        }
    }
}
