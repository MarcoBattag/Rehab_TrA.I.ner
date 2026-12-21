using UnityEngine;
using RehabTrainer.Core;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Pure 3D vector math utilities for joint angle calculation, hip-centered spatial deviation (mm),
    /// and postural synchronization score (%).
    /// </summary>
    public static class PoseMathUtils
    {
        public static readonly PoseLandmark[] DefaultTrackedJoints =
        {
            PoseLandmark.LeftShoulder,
            PoseLandmark.RightShoulder,
            PoseLandmark.LeftElbow,
            PoseLandmark.RightElbow,
            PoseLandmark.LeftWrist,
            PoseLandmark.RightWrist,
            PoseLandmark.LeftHip,
            PoseLandmark.RightHip,
            PoseLandmark.LeftKnee,
            PoseLandmark.RightKnee,
            PoseLandmark.LeftAnkle,
            PoseLandmark.RightAnkle
        };

        /// <summary>
        /// Computes the interior angle in degrees at vertex <paramref name="b"/> formed by segments BA and BC.
        /// Example: CalculateAngle(hip, knee, ankle) returns ~180° when standing straight and ~90° in a deep squat.
        /// </summary>
        public static float CalculateAngle(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ba = a - b;
            Vector3 bc = c - b;

            if (ba.sqrMagnitude < 1e-8f || bc.sqrMagnitude < 1e-8f)
                return 0f;

            return Vector3.Angle(ba, bc);
        }

        /// <summary>
        /// Computes the angle projected onto a plane with normal <paramref name="planeNormal"/>
        /// (useful for isolating sagittal or frontal plane motion).
        /// </summary>
        public static float CalculateProjectedAngle(Vector3 a, Vector3 b, Vector3 c, Vector3 planeNormal)
        {
            Vector3 ba = Vector3.ProjectOnPlane(a - b, planeNormal);
            Vector3 bc = Vector3.ProjectOnPlane(c - b, planeNormal);

            if (ba.sqrMagnitude < 1e-8f || bc.sqrMagnitude < 1e-8f)
                return 0f;

            return Vector3.Angle(ba, bc);
        }

        /// <summary>
        /// Safely computes the joint angle at <paramref name="b"/> if all three landmarks meet <paramref name="minVisibility"/>.
        /// </summary>
        public static bool TryCalculateJointAngle(
            in PoseFrame frame,
            PoseLandmark a,
            PoseLandmark b,
            PoseLandmark c,
            out float angleDeg,
            float minVisibility = 0.5f)
        {
            return TryCalculateJointAngleWithConfidence(in frame, a, b, c, out angleDeg, out _, minVisibility);
        }

        /// <summary>
        /// Safely computes the joint angle at <paramref name="b"/> and returns <paramref name="minConfidence"/>
        /// (the minimum visibility among the 3 landmarks) for confidence-weighted evaluation.
        /// </summary>
        public static bool TryCalculateJointAngleWithConfidence(
            in PoseFrame frame,
            PoseLandmark a,
            PoseLandmark b,
            PoseLandmark c,
            out float angleDeg,
            out float minConfidence,
            float minVisibility = 0.5f)
        {
            angleDeg = 0f;
            minConfidence = 0f;
            if (!frame.IsValid)
                return false;

            float visA = frame.GetVisibility(a);
            float visB = frame.GetVisibility(b);
            float visC = frame.GetVisibility(c);
            minConfidence = Mathf.Min(visA, Mathf.Min(visB, visC));

            if (minConfidence < minVisibility)
                return false;

            angleDeg = CalculateAngle(frame.GetLandmark(a), frame.GetLandmark(b), frame.GetLandmark(c));
            return true;
        }

        /// <summary>
        /// Returns the contralateral (Left &lt;-&gt; Right) landmark for bilateral joint evaluation.
        /// </summary>
        public static PoseLandmark GetMirroredLandmark(PoseLandmark landmark)
        {
            switch (landmark)
            {
                case PoseLandmark.LeftShoulder:  return PoseLandmark.RightShoulder;
                case PoseLandmark.RightShoulder: return PoseLandmark.LeftShoulder;
                case PoseLandmark.LeftElbow:     return PoseLandmark.RightElbow;
                case PoseLandmark.RightElbow:    return PoseLandmark.LeftElbow;
                case PoseLandmark.LeftWrist:     return PoseLandmark.RightWrist;
                case PoseLandmark.RightWrist:    return PoseLandmark.LeftWrist;
                case PoseLandmark.LeftHip:       return PoseLandmark.RightHip;
                case PoseLandmark.RightHip:      return PoseLandmark.LeftHip;
                case PoseLandmark.LeftKnee:      return PoseLandmark.RightKnee;
                case PoseLandmark.RightKnee:     return PoseLandmark.LeftKnee;
                case PoseLandmark.LeftAnkle:     return PoseLandmark.RightAnkle;
                case PoseLandmark.RightAnkle:    return PoseLandmark.LeftAnkle;
                case PoseLandmark.LeftHeel:      return PoseLandmark.RightHeel;
                case PoseLandmark.RightHeel:     return PoseLandmark.LeftHeel;
                case PoseLandmark.LeftFootIndex: return PoseLandmark.RightFootIndex;
                case PoseLandmark.RightFootIndex:return PoseLandmark.LeftFootIndex;
                default:                         return landmark;
            }
        }

        /// <summary>
        /// Computes the primary joint angle bilaterally using confidence-weighted fusion (w = vis^4):
        /// - Frontal views (both ~0.95): smooth 50/50 bilateral average
        /// - Profile views (e.g. Right 0.95 vs occluded Left 0.55): automatically emphasizes camera-facing side (~90%)
        /// - Unilateral exercises (isBilateral = false): evaluates only the specified primary side.
        /// Includes a 0.35 soft fallback so brief profile self-occlusion never drops FSM state.
        /// </summary>
        public static bool TryCalculateBilateralPrimaryAngle(
            in PoseFrame frame,
            PoseLandmark a,
            PoseLandmark b,
            PoseLandmark c,
            out float angleDeg,
            float minVisibility = 0.5f,
            bool isBilateral = true)
        {
            angleDeg = 0f;
            bool hasPrimary = TryCalculateJointAngleWithConfidence(
                in frame, a, b, c, out float primaryDeg, out float primaryConf, minVisibility);

            if (!isBilateral)
            {
                if (hasPrimary)
                {
                    angleDeg = primaryDeg;
                    return true;
                }
                float softVis = Mathf.Min(minVisibility, 0.35f);
                return TryCalculateJointAngle(in frame, a, b, c, out angleDeg, softVis);
            }

            PoseLandmark ma = GetMirroredLandmark(a);
            PoseLandmark mb = GetMirroredLandmark(b);
            PoseLandmark mc = GetMirroredLandmark(c);
            bool isDistinctMirror = (ma != a || mb != b || mc != c);
            float mirrorDeg = 0f;
            float mirrorConf = 0f;
            bool hasMirror = isDistinctMirror &&
                             TryCalculateJointAngleWithConfidence(
                                 in frame, ma, mb, mc, out mirrorDeg, out mirrorConf, minVisibility);

            if (hasPrimary && hasMirror)
            {
                float w1 = primaryConf * primaryConf * primaryConf * primaryConf;
                float w2 = mirrorConf * mirrorConf * mirrorConf * mirrorConf;
                float denom = w1 + w2;
                angleDeg = denom > 1e-6f
                    ? (w1 * primaryDeg + w2 * mirrorDeg) / denom
                    : (primaryDeg + mirrorDeg) * 0.5f;
                return true;
            }
            if (hasPrimary)
            {
                angleDeg = primaryDeg;
                return true;
            }
            if (hasMirror)
            {
                angleDeg = mirrorDeg;
                return true;
            }

            // Soft fallback at slightly lower visibility (0.35) so brief profile self-occlusion doesn't drop FSM state
            float fallbackVis = Mathf.Min(minVisibility, 0.35f);
            if (TryCalculateJointAngle(in frame, a, b, c, out angleDeg, fallbackVis))
                return true;
            if (isDistinctMirror && TryCalculateJointAngle(in frame, ma, mb, mc, out angleDeg, fallbackVis))
                return true;

            angleDeg = 0f;
            return false;
        }

        /// <summary>
        /// Detects frontal-plane knee valgus (inward knee collapse relative to ankle stance width)
        /// during lower-body exercises such as Air Squat.
        /// </summary>
        public static bool TryDetectKneeValgus(
            in PoseFrame frame,
            float currentKneeAngleDeg,
            out PoseLandmark worseKnee,
            out Vector3 outwardCorrectionDir,
            float minVisibility = 0.5f)
        {
            worseKnee = PoseLandmark.LeftKnee;
            outwardCorrectionDir = Vector3.zero;

            // Only evaluate valgus while knees are actively flexed and user is viewed mostly frontally
            if (!frame.IsValid || currentKneeAngleDeg > 148f)
                return false;

            if (frame.GetVisibility(PoseLandmark.LeftHip) < minVisibility ||
                frame.GetVisibility(PoseLandmark.RightHip) < minVisibility ||
                frame.GetVisibility(PoseLandmark.LeftKnee) < minVisibility ||
                frame.GetVisibility(PoseLandmark.RightKnee) < minVisibility ||
                frame.GetVisibility(PoseLandmark.LeftAnkle) < minVisibility ||
                frame.GetVisibility(PoseLandmark.RightAnkle) < minVisibility)
            {
                return false;
            }

            Vector3 lHip = frame.GetLandmark(PoseLandmark.LeftHip);
            Vector3 rHip = frame.GetLandmark(PoseLandmark.RightHip);
            Vector3 lateralAxis = Vector3.ProjectOnPlane(lHip - rHip, Vector3.up);
            float hipWidth = lateralAxis.magnitude;

            // Skip valgus check when user stands sideways in profile (projected hip width is small)
            if (hipWidth < 0.14f)
                return false;

            Vector3 latDir = lateralAxis / hipWidth; // points from Right side toward Left side

            Vector3 lKnee = frame.GetLandmark(PoseLandmark.LeftKnee);
            Vector3 rKnee = frame.GetLandmark(PoseLandmark.RightKnee);
            Vector3 lAnkle = frame.GetLandmark(PoseLandmark.LeftAnkle);
            Vector3 rAnkle = frame.GetLandmark(PoseLandmark.RightAnkle);

            float ankleSpan = Mathf.Abs(Vector3.Dot(lAnkle - rAnkle, latDir));
            float kneeSpan = Mathf.Abs(Vector3.Dot(lKnee - rKnee, latDir));

            if (ankleSpan < 0.14f || kneeSpan >= ankleSpan * 0.72f)
                return false;

            // Identify which knee collapsed further inward relative to its ipsilateral hip-ankle line
            Vector3 lMid = (lHip + lAnkle) * 0.5f;
            Vector3 rMid = (rHip + rAnkle) * 0.5f;
            float lInward = Vector3.Dot(lMid - lKnee, latDir);  // >0 means LeftKnee moved toward midline
            float rInward = Vector3.Dot(rKnee - rMid, latDir);  // >0 means RightKnee moved toward midline

            if (lInward >= rInward)
            {
                worseKnee = PoseLandmark.LeftKnee;
                outwardCorrectionDir = latDir;
            }
            else
            {
                worseKnee = PoseLandmark.RightKnee;
                outwardCorrectionDir = -latDir;
            }

            return true;
        }

        /// <summary>
        /// Computes the midpoint between LeftHip and RightHip (pelvis center) for translation-invariant comparison.
        /// </summary>
        public static bool TryGetMidHip(in PoseFrame frame, out Vector3 midHip, float minVisibility = 0.5f)
        {
            midHip = Vector3.zero;
            if (!frame.IsValid)
                return false;

            bool hasLeft = frame.GetVisibility(PoseLandmark.LeftHip) >= minVisibility;
            bool hasRight = frame.GetVisibility(PoseLandmark.RightHip) >= minVisibility;

            if (hasLeft && hasRight)
            {
                midHip = (frame.GetLandmark(PoseLandmark.LeftHip) + frame.GetLandmark(PoseLandmark.RightHip)) * 0.5f;
                return true;
            }
            if (hasLeft)
            {
                midHip = frame.GetLandmark(PoseLandmark.LeftHip);
                return true;
            }
            if (hasRight)
            {
                midHip = frame.GetLandmark(PoseLandmark.RightHip);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Computes the 3D Procrustes-aligned mean Euclidean distance (in millimeters) between user keypoints
        /// and ghost avatar joints:
        /// 1. Translation alignment (MidHip-centered)
        /// 2. Horizontal Yaw rotation alignment (removes 180° camera-facing flips or user body rotation)
        /// 3. Uniform body scale normalization (removes height differences between patient and Ghost Avatar)
        /// Also identifies the single joint with the largest spatial deviation and its 3D correction direction.
        /// </summary>
        public static float ComputeHipCenteredDeviationMm(
            in PoseFrame user,
            in PoseFrame ghost,
            PoseLandmark[] trackedJoints,
            out PoseLandmark worstJoint,
            out Vector3 worstCorrectionDir,
            out float worstJointDeviationMm,
            float minVisibility = 0.5f,
            float alertMinVisibility = 0.65f)
        {
            worstJoint = PoseLandmark.LeftKnee;
            worstCorrectionDir = Vector3.zero;
            worstJointDeviationMm = 0f;

            if (!user.IsValid || !ghost.IsValid)
                return 0f;

            if (!TryGetMidHip(in user, out Vector3 userHip, minVisibility) ||
                !TryGetMidHip(in ghost, out Vector3 ghostHip, minVisibility))
            {
                return 0f;
            }

            if (trackedJoints == null || trackedJoints.Length == 0)
                trackedJoints = DefaultTrackedJoints;

            // Step 1: Compute adaptive Yaw rotation around Y (spine axis for floor poses, hip/shoulder axis for upright poses)
            Quaternion alignYaw = ComputeYawAlignment(in user, in ghost, minVisibility);

            // Step 2: Compute confidence-weighted uniform body scale factor (w = vis^2)
            float userWeightedSqSum = 0f;
            float ghostWeightedSqSum = 0f;
            float scaleWeightSum = 0f;

            for (int i = 0; i < trackedJoints.Length; i++)
            {
                PoseLandmark joint = trackedJoints[i];
                float userVis = user.GetVisibility(joint);
                if (userVis < minVisibility || ghost.GetVisibility(joint) < minVisibility)
                    continue;

                float w = userVis * userVis;
                userWeightedSqSum += w * (user.GetLandmark(joint) - userHip).sqrMagnitude;
                ghostWeightedSqSum += w * (ghost.GetLandmark(joint) - ghostHip).sqrMagnitude;
                scaleWeightSum += w;
            }

            float scaleFactor = 1f;
            if (scaleWeightSum > 0.25f && userWeightedSqSum > 1e-5f && ghostWeightedSqSum > 1e-5f)
            {
                scaleFactor = Mathf.Clamp(Mathf.Sqrt(ghostWeightedSqSum / userWeightedSqSum), 0.5f, 2.0f);
            }

            // Step 3: Confidence-weighted Procrustes 3D deviation (w = vis^2) across all tracked joints
            float weightedSumMm = 0f;
            float totalWeight = 0f;
            float reqAlertVis = Mathf.Max(minVisibility, alertMinVisibility);

            for (int i = 0; i < trackedJoints.Length; i++)
            {
                PoseLandmark joint = trackedJoints[i];
                float userVis = user.GetVisibility(joint);
                if (userVis < minVisibility || ghost.GetVisibility(joint) < minVisibility)
                    continue;

                Vector3 userRel = alignYaw * ((user.GetLandmark(joint) - userHip) * scaleFactor);
                Vector3 ghostRel = ghost.GetLandmark(joint) - ghostHip;
                Vector3 delta = ghostRel - userRel; // vector toward ideal ghost joint in Ghost orientation

                float distMm = delta.magnitude * 1000f;
                float w = userVis * userVis;
                weightedSumMm += w * distMm;
                totalWeight += w;

                // Only flag high-confidence joints as primary error to prevent false alerts on occluded far limbs
                if (userVis >= reqAlertVis && distMm > worstJointDeviationMm)
                {
                    worstJointDeviationMm = distMm;
                    worstJoint = joint;
                    worstCorrectionDir = delta.sqrMagnitude > 1e-8f ? delta.normalized : Vector3.zero;
                }
            }

            return totalWeight > 1e-5f ? weightedSumMm / totalWeight : 0f;
        }

        /// <summary>
        /// Computes the Y-axis (Yaw) rotation that aligns the user's body orientation onto the Ghost Avatar's orientation:
        /// - For horizontal / floor poses (e.g. Push Up, Plank, Situps — detected purely from 3D torso geometry),
        ///   aligns the long MidHip -> MidShoulder spine axis on XZ for rock-solid profile stability.
        /// - For upright poses (e.g. Air Squat, Snatch, Lunges), aligns the horizontal Left -> Right hip/shoulder axis.
        /// </summary>
        private static Quaternion ComputeYawAlignment(in PoseFrame user, in PoseFrame ghost, float minVisibility)
        {
            // Automatic geometry check: is the reference Ghost torso predominantly horizontal (floor exercise)?
            if (TryGetMidHip(in ghost, out Vector3 ghostHip, minVisibility) &&
                TryGetMidShoulder(in ghost, out Vector3 ghostShoulder, minVisibility) &&
                TryGetMidHip(in user, out Vector3 userHip, minVisibility) &&
                TryGetMidShoulder(in user, out Vector3 userShoulder, minVisibility))
            {
                Vector3 ghostSpine = ghostShoulder - ghostHip;
                float ghostHoriz = new Vector2(ghostSpine.x, ghostSpine.z).magnitude;
                float ghostVert = Mathf.Abs(ghostSpine.y);

                if (ghostHoriz > ghostVert * 1.1f && ghostHoriz > 0.12f)
                {
                    Vector3 userSpineXZ = userShoulder - userHip;
                    userSpineXZ.y = 0f;
                    Vector3 ghostSpineXZ = ghostSpine;
                    ghostSpineXZ.y = 0f;

                    if (userSpineXZ.sqrMagnitude > 1e-4f && ghostSpineXZ.sqrMagnitude > 1e-4f)
                    {
                        float spineYawDeg = Vector3.SignedAngle(userSpineXZ, ghostSpineXZ, Vector3.up);
                        return Quaternion.AngleAxis(spineYawDeg, Vector3.up);
                    }
                }
            }

            Vector3 userAxis = Vector3.zero;
            Vector3 ghostAxis = Vector3.zero;

            if (user.GetVisibility(PoseLandmark.LeftHip) >= minVisibility &&
                user.GetVisibility(PoseLandmark.RightHip) >= minVisibility &&
                ghost.GetVisibility(PoseLandmark.LeftHip) >= minVisibility &&
                ghost.GetVisibility(PoseLandmark.RightHip) >= minVisibility)
            {
                userAxis += user.GetLandmark(PoseLandmark.RightHip) - user.GetLandmark(PoseLandmark.LeftHip);
                ghostAxis += ghost.GetLandmark(PoseLandmark.RightHip) - ghost.GetLandmark(PoseLandmark.LeftHip);
            }

            if (user.GetVisibility(PoseLandmark.LeftShoulder) >= minVisibility &&
                user.GetVisibility(PoseLandmark.RightShoulder) >= minVisibility &&
                ghost.GetVisibility(PoseLandmark.LeftShoulder) >= minVisibility &&
                ghost.GetVisibility(PoseLandmark.RightShoulder) >= minVisibility)
            {
                userAxis += user.GetLandmark(PoseLandmark.RightShoulder) - user.GetLandmark(PoseLandmark.LeftShoulder);
                ghostAxis += ghost.GetLandmark(PoseLandmark.RightShoulder) - ghost.GetLandmark(PoseLandmark.LeftShoulder);
            }

            userAxis.y = 0f;
            ghostAxis.y = 0f;

            if (userAxis.sqrMagnitude < 1e-5f || ghostAxis.sqrMagnitude < 1e-5f)
                return Quaternion.identity;

            float signedYawDeg = Vector3.SignedAngle(userAxis, ghostAxis, Vector3.up);
            return Quaternion.AngleAxis(signedYawDeg, Vector3.up);
        }

        private static bool TryGetMidShoulder(in PoseFrame frame, out Vector3 midShoulder, float minVisibility)
        {
            midShoulder = Vector3.zero;
            bool hasLeft = frame.GetVisibility(PoseLandmark.LeftShoulder) >= minVisibility;
            bool hasRight = frame.GetVisibility(PoseLandmark.RightShoulder) >= minVisibility;

            if (hasLeft && hasRight)
            {
                midShoulder = (frame.GetLandmark(PoseLandmark.LeftShoulder) + frame.GetLandmark(PoseLandmark.RightShoulder)) * 0.5f;
                return true;
            }
            if (hasLeft)
            {
                midShoulder = frame.GetLandmark(PoseLandmark.LeftShoulder);
                return true;
            }
            if (hasRight)
            {
                midShoulder = frame.GetLandmark(PoseLandmark.RightShoulder);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Converts mean spatial deviation (mm) and mean angular error (degrees) into a 0..100% postural match score.
        /// </summary>
        public static float ComputeMatchPercent(
            float meanDeviationMm,
            float meanAngleErrorDeg,
            bool hasGhostSpatialMetric,
            float maxDeviationMm = 200f,
            float maxAngleErrorDeg = 45f)
        {
            float angleScore = 1f - Mathf.Clamp01(meanAngleErrorDeg / Mathf.Max(1f, maxAngleErrorDeg));

            if (!hasGhostSpatialMetric)
                return Mathf.Clamp(angleScore * 100f, 0f, 100f);

            float spatialScore = 1f - Mathf.Clamp01(meanDeviationMm / Mathf.Max(1f, maxDeviationMm));

            // Weighted blend: 70% angular biomechanics + 30% canonical 3D phase trajectory
            float combined = (angleScore * 0.70f) + (spatialScore * 0.30f);
            return Mathf.Clamp(combined * 100f, 0f, 100f);
        }
    }
}

