using UnityEngine;
using RehabTrainer.Core;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Utility that extracts a 33-landmark BlazePose-compatible <see cref="PoseFrame"/>
    /// from any Unity Humanoid <see cref="Animator"/>.
    /// Used both for the Ghost Avatar (reference pose) and for the MockPoseProvider during testing.
    /// </summary>
    public static class AnimatorPoseExtractor
    {
        private static readonly (HumanBodyBones bone, PoseLandmark landmark)[] BoneMap =
        {
            // Head
            (HumanBodyBones.Head, PoseLandmark.Nose),

            // Upper body (Note: in Unity Humanoid, UpperArm is the shoulder joint; Shoulder is the clavicle)
            (HumanBodyBones.LeftUpperArm, PoseLandmark.LeftShoulder),
            (HumanBodyBones.RightUpperArm, PoseLandmark.RightShoulder),
            (HumanBodyBones.LeftLowerArm, PoseLandmark.LeftElbow),
            (HumanBodyBones.RightLowerArm, PoseLandmark.RightElbow),
            (HumanBodyBones.LeftHand, PoseLandmark.LeftWrist),
            (HumanBodyBones.RightHand, PoseLandmark.RightWrist),

            // Hands (optional, skipped safely if not mapped on the rig)
            (HumanBodyBones.LeftLittleProximal, PoseLandmark.LeftPinky),
            (HumanBodyBones.RightLittleProximal, PoseLandmark.RightPinky),
            (HumanBodyBones.LeftIndexProximal, PoseLandmark.LeftIndex),
            (HumanBodyBones.RightIndexProximal, PoseLandmark.RightIndex),
            (HumanBodyBones.LeftThumbProximal, PoseLandmark.LeftThumb),
            (HumanBodyBones.RightThumbProximal, PoseLandmark.RightThumb),

            // Lower body
            (HumanBodyBones.LeftUpperLeg, PoseLandmark.LeftHip),
            (HumanBodyBones.RightUpperLeg, PoseLandmark.RightHip),
            (HumanBodyBones.LeftLowerLeg, PoseLandmark.LeftKnee),
            (HumanBodyBones.RightLowerLeg, PoseLandmark.RightKnee),
            (HumanBodyBones.LeftFoot, PoseLandmark.LeftAnkle),
            (HumanBodyBones.RightFoot, PoseLandmark.RightAnkle),
            (HumanBodyBones.LeftToes, PoseLandmark.LeftFootIndex),
            (HumanBodyBones.RightToes, PoseLandmark.RightFootIndex),
        };

        /// <summary>
        /// Main anatomical connections for debug visualization (Gizmos / LineRenderer).
        /// </summary>
        public static readonly (PoseLandmark a, PoseLandmark b)[] MainConnections =
        {
            // Torso
            (PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder),
            (PoseLandmark.LeftHip, PoseLandmark.RightHip),
            (PoseLandmark.LeftShoulder, PoseLandmark.LeftHip),
            (PoseLandmark.RightShoulder, PoseLandmark.RightHip),

            // Left arm
            (PoseLandmark.LeftShoulder, PoseLandmark.LeftElbow),
            (PoseLandmark.LeftElbow, PoseLandmark.LeftWrist),

            // Right arm
            (PoseLandmark.RightShoulder, PoseLandmark.RightElbow),
            (PoseLandmark.RightElbow, PoseLandmark.RightWrist),

            // Left leg
            (PoseLandmark.LeftHip, PoseLandmark.LeftKnee),
            (PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle),
            (PoseLandmark.LeftAnkle, PoseLandmark.LeftFootIndex),

            // Right leg
            (PoseLandmark.RightHip, PoseLandmark.RightKnee),
            (PoseLandmark.RightKnee, PoseLandmark.RightAnkle),
            (PoseLandmark.RightAnkle, PoseLandmark.RightFootIndex),
        };

        /// <summary>
        /// Populates <paramref name="frame"/> with world-space bone positions from a Humanoid <paramref name="animator"/>.
        /// Call this inside <c>LateUpdate()</c> so the Animator has already evaluated the current frame.
        /// </summary>
        public static bool Extract(Animator animator, ref PoseFrame frame)
        {
            if (frame.landmarks == null || frame.landmarks.Length != PoseFrame.LandmarkCount ||
                frame.visibility == null || frame.visibility.Length != PoseFrame.LandmarkCount)
            {
                frame = PoseFrame.CreateEmpty();
            }

            if (animator == null || !animator.isHuman)
            {
                frame.isDetected = false;
                return false;
            }

            // Reset visibility before filling mapped bones
            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                frame.visibility[i] = 0f;
            }

            for (int i = 0; i < BoneMap.Length; i++)
            {
                var (bone, landmark) = BoneMap[i];
                Transform boneTransform = animator.GetBoneTransform(bone);
                if (boneTransform != null)
                {
                    int idx = (int)landmark;
                    frame.landmarks[idx] = boneTransform.position;
                    frame.visibility[idx] = 1f;
                }
            }

            // Approximate heel positions from ankles so foot-based checks have valid data
            CopyFallback(PoseLandmark.LeftAnkle, PoseLandmark.LeftHeel, ref frame);
            CopyFallback(PoseLandmark.RightAnkle, PoseLandmark.RightHeel, ref frame);

            frame.isDetected = true;
            frame.timestamp = Time.time;
            frame.inferenceTimeMs = 0f;
            frame.usedGpu = false;
            return true;
        }

        private static void CopyFallback(PoseLandmark source, PoseLandmark target, ref PoseFrame frame)
        {
            int srcIdx = (int)source;
            int dstIdx = (int)target;
            if (frame.visibility[srcIdx] > 0.5f && frame.visibility[dstIdx] <= 0f)
            {
                frame.landmarks[dstIdx] = frame.landmarks[srcIdx];
                frame.visibility[dstIdx] = frame.visibility[srcIdx];
            }
        }
    }
}
