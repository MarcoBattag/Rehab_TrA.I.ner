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
            angleDeg = 0f;
            if (!frame.IsValid)
                return false;

            if (frame.GetVisibility(a) < minVisibility ||
                frame.GetVisibility(b) < minVisibility ||
                frame.GetVisibility(c) < minVisibility)
            {
                return false;
            }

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
        /// Computes the primary joint angle bilaterally: averages Left and Right sides when both are visible,
        /// or seamlessly uses whichever side is visible when the patient stands in left or right profile.
        /// </summary>
        public static bool TryCalculateBilateralPrimaryAngle(
            in PoseFrame frame,
            PoseLandmark a,
            PoseLandmark b,
            PoseLandmark c,
            out float angleDeg,
            float minVisibility = 0.5f)
        {
            angleDeg = 0f;
            bool hasPrimary = TryCalculateJointAngle(in frame, a, b, c, out float primaryDeg, minVisibility);

            PoseLandmark ma = GetMirroredLandmark(a);
            PoseLandmark mb = GetMirroredLandmark(b);
            PoseLandmark mc = GetMirroredLandmark(c);
            bool isDistinctMirror = (ma != a || mb != b || mc != c);
            float mirrorDeg = 0f;
            bool hasMirror = isDistinctMirror && TryCalculateJointAngle(in frame, ma, mb, mc, out mirrorDeg, minVisibility);

            if (hasPrimary && hasMirror)
            {
                angleDeg = (primaryDeg + mirrorDeg) * 0.5f;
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
        /// Computes the hip-centered mean Euclidean distance (in millimeters) between user keypoints and ghost avatar joints.
        /// Also identifies the single joint with the largest spatial deviation and its normalized 3D correction direction.
        /// </summary>
        public static float ComputeHipCenteredDeviationMm(
            in PoseFrame user,
            in PoseFrame ghost,
            PoseLandmark[] trackedJoints,
            out PoseLandmark worstJoint,
            out Vector3 worstCorrectionDir,
            out float worstJointDeviationMm,
            float minVisibility = 0.5f)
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

            float sumMm = 0f;
            int validCount = 0;

            for (int i = 0; i < trackedJoints.Length; i++)
            {
                PoseLandmark joint = trackedJoints[i];
                if (user.GetVisibility(joint) < minVisibility || ghost.GetVisibility(joint) < minVisibility)
                    continue;

                // Compare relative to pelvis center so global room offset does not distort posture error
                Vector3 userRel = user.GetLandmark(joint) - userHip;
                Vector3 ghostRel = ghost.GetLandmark(joint) - ghostHip;
                Vector3 delta = ghostRel - userRel; // vector from user joint toward ideal ghost joint

                float distMm = delta.magnitude * 1000f;
                sumMm += distMm;
                validCount++;

                if (distMm > worstJointDeviationMm)
                {
                    worstJointDeviationMm = distMm;
                    worstJoint = joint;
                    worstCorrectionDir = delta.sqrMagnitude > 1e-8f ? delta.normalized : Vector3.zero;
                }
            }

            return validCount > 0 ? sumMm / validCount : 0f;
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

