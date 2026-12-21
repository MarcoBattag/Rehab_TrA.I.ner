using System.Collections.Generic;
using RehabTrainer.Core;
using UnityEngine;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Drives a Unity Humanoid avatar (Y Bot / X Bot) in real time directly from BlazePose 33-keypoint
    /// PoseFrames so the green Ghost Avatar mirrors the user's exact full-body movements (arms, legs,
    /// torso, head, position, and scale) overlaid onto the camera feed, just like SkeletonVisualizer.
    /// Automatically restores Animator control whenever the '?' 3D Guide Modal is open or outside workouts.
    /// </summary>
    public class FullBodyAvatarDriver : MonoBehaviour
    {
        [Header("Tracking & Smoothing")]
        [SerializeField, Range(0.2f, 0.8f)] private float minVisibility = 0.45f;
        [SerializeField, Range(2f, 30f)] private float positionSmoothSpeed = 16f;
        [SerializeField, Range(2f, 30f)] private float rotationSmoothSpeed = 16f;
        [SerializeField, Range(0.4f, 2.2f)] private float scaleMultiplier = 1.0f;

        private static readonly HumanBodyBones[] TrackedBones =
        {
            HumanBodyBones.Hips,
            HumanBodyBones.Spine,
            HumanBodyBones.Chest,
            HumanBodyBones.UpperChest,
            HumanBodyBones.Neck,
            HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder,
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm,
            HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm,
            HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg,
            HumanBodyBones.RightLowerLeg,
            HumanBodyBones.RightFoot
        };

        private sealed class RigSnapshot
        {
            public Animator animator;
            public Transform avatarRoot;
            public Vector3 savedRootLocalPos;
            public Quaternion savedRootLocalRot;
            public Vector3 savedRootLocalScale;

            public Transform hips;
            public Transform spine;
            public Transform chest;
            public Transform head;
            public Transform leftUpperArm;
            public Transform leftLowerArm;
            public Transform leftHand;
            public Transform rightUpperArm;
            public Transform rightLowerArm;
            public Transform rightHand;
            public Transform leftUpperLeg;
            public Transform leftLowerLeg;
            public Transform leftFoot;
            public Transform rightUpperLeg;
            public Transform rightLowerLeg;
            public Transform rightFoot;

            public readonly Dictionary<HumanBodyBones, Transform> bones = new Dictionary<HumanBodyBones, Transform>();
            public readonly Dictionary<HumanBodyBones, Quaternion> restLocalRots = new Dictionary<HumanBodyBones, Quaternion>();
            public readonly Dictionary<HumanBodyBones, Quaternion> smoothedWorldRots = new Dictionary<HumanBodyBones, Quaternion>();

            public float restTorsoLength = 0.48f;
            public Quaternion restHipsRotInRoot = Quaternion.identity;
            public Vector3 restRootForward = Vector3.forward;
            public Vector3 restRootUp = Vector3.up;
            public bool hasSmoothedState;
            public Vector3 smoothedHipWorldPos;
            public float smoothedScale = 1f;
        }

        private readonly Dictionary<Animator, RigSnapshot> _rigs = new Dictionary<Animator, RigSnapshot>();
        private RigSnapshot _activeRig;
        private bool _isDriving;
        private bool _hasPendingPose;
        private PoseFrame _latestPose;

        /// <summary>True while this driver is actively mirroring live user poses onto the avatar.</summary>
        public bool IsDriving => _isDriving;

        /// <summary>
        /// Captures the clean T-Pose / rest local rotations of an Animator before animations run.
        /// Call from Awake() for both male (Y Bot) and female (X Bot) Animators.
        /// </summary>
        public void CaptureRestPose(Animator animator)
        {
            if (animator == null || !animator.isHuman || _rigs.ContainsKey(animator))
                return;

            var rig = new RigSnapshot
            {
                animator = animator,
                avatarRoot = animator.transform,
                savedRootLocalPos = animator.transform.localPosition,
                savedRootLocalRot = animator.transform.localRotation,
                savedRootLocalScale = animator.transform.localScale,
                hips = animator.GetBoneTransform(HumanBodyBones.Hips),
                spine = animator.GetBoneTransform(HumanBodyBones.Spine),
                chest = animator.GetBoneTransform(HumanBodyBones.Chest),
                head = animator.GetBoneTransform(HumanBodyBones.Head),
                leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm),
                leftLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm),
                leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand),
                rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm),
                rightLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm),
                rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand),
                leftUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
                leftLowerLeg = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot),
                rightUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg),
                rightLowerLeg = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg),
                rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot)
            };

            for (int i = 0; i < TrackedBones.Length; i++)
            {
                HumanBodyBones hb = TrackedBones[i];
                Transform tr = animator.GetBoneTransform(hb);
                if (tr != null)
                {
                    rig.bones[hb] = tr;
                    rig.restLocalRots[hb] = tr.localRotation;
                }
            }

            if (rig.hips != null && rig.leftUpperArm != null && rig.rightUpperArm != null)
            {
                Vector3 restMidShoulder = (rig.leftUpperArm.position + rig.rightUpperArm.position) * 0.5f;
                float dist = Vector3.Distance(rig.hips.position, restMidShoulder);
                if (dist > 0.15f)
                    rig.restTorsoLength = dist;
            }

            if (rig.hips != null)
            {
                rig.restHipsRotInRoot = Quaternion.Inverse(rig.avatarRoot.rotation) * rig.hips.rotation;
            }

            rig.restRootForward = Vector3.forward;
            rig.restRootUp = Vector3.up;

            _rigs[animator] = rig;
        }

        /// <summary>
        /// Feeds the latest camera-aligned 3D PoseFrame to mirror onto the active avatar.
        /// </summary>
        public void SetLivePose(Animator targetAnimator, in PoseFrame visualPose)
        {
            if (targetAnimator == null || !visualPose.IsValid)
                return;

            if (!_rigs.TryGetValue(targetAnimator, out RigSnapshot rig))
            {
                CaptureRestPose(targetAnimator);
                if (!_rigs.TryGetValue(targetAnimator, out rig))
                    return;
            }

            if (_activeRig != rig && _activeRig != null)
            {
                RestoreRig(_activeRig);
            }

            _activeRig = rig;
            _latestPose = visualPose;
            _hasPendingPose = true;
            _isDriving = true;
        }

        /// <summary>
        /// Releases manual bone control and restores the avatar's original transform and Animator
        /// (used when opening the '?' 3D Guide Modal or leaving the Workout screen).
        /// </summary>
        public void ReleaseControl()
        {
            _isDriving = false;
            _hasPendingPose = false;

            if (_activeRig != null)
            {
                RestoreRig(_activeRig);
                _activeRig = null;
            }
        }

        private void LateUpdate()
        {
            if (!_isDriving || !_hasPendingPose || _activeRig == null)
                return;

            if (_activeRig.avatarRoot == null || !_activeRig.avatarRoot.gameObject.activeInHierarchy)
                return;

            ApplyPoseToRig(_activeRig, in _latestPose, Time.deltaTime);
        }

        private void OnDisable()
        {
            ReleaseControl();
        }

        private void RestoreRig(RigSnapshot rig)
        {
            if (rig == null || rig.avatarRoot == null)
                return;

            rig.avatarRoot.localPosition = rig.savedRootLocalPos;
            rig.avatarRoot.localRotation = rig.savedRootLocalRot;
            rig.avatarRoot.localScale = rig.savedRootLocalScale;
            rig.hasSmoothedState = false;
            rig.smoothedWorldRots.Clear();

            if (rig.animator != null)
            {
                rig.animator.enabled = true;
            }
        }

        private void ApplyPoseToRig(RigSnapshot rig, in PoseFrame pose, float dt)
        {
            if (rig.hips == null || !pose.IsValid)
                return;

            // Pause Animator while mirroring live user keypoints so Mecanim does not overwrite our bones
            if (rig.animator != null && rig.animator.enabled)
            {
                rig.animator.enabled = false;
            }

            if (!TryGetMidPoint(in pose, PoseLandmark.LeftHip, PoseLandmark.RightHip, out Vector3 userMidHip))
                return;
            if (!TryGetMidPoint(in pose, PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder, out Vector3 userMidShoulder))
                return;

            Vector3 torsoVec = userMidShoulder - userMidHip;
            float userTorsoLen = torsoVec.magnitude;
            if (userTorsoLen < 0.08f)
                return;

            float posT = 1f - Mathf.Exp(-positionSmoothSpeed * Mathf.Max(0.001f, dt));
            float rotT = 1f - Mathf.Exp(-rotationSmoothSpeed * Mathf.Max(0.001f, dt));

            // 1. Scale avatar root so its torso matches the user's projected body scale on screen
            float desiredScale = Mathf.Clamp((userTorsoLen / Mathf.Max(0.15f, rig.restTorsoLength)) * scaleMultiplier, 0.35f, 2.5f);
            if (!rig.hasSmoothedState)
            {
                rig.smoothedScale = desiredScale;
                rig.smoothedHipWorldPos = userMidHip;
                rig.hasSmoothedState = true;
            }
            else
            {
                rig.smoothedScale = Mathf.Lerp(rig.smoothedScale, desiredScale, posT);
                rig.smoothedHipWorldPos = Vector3.Lerp(rig.smoothedHipWorldPos, userMidHip, posT);
            }

            // 2. Reset all tracked bones to clean T-Pose rest rotations before solving top-down (zero twist drift)
            foreach (var kv in rig.restLocalRots)
            {
                if (rig.bones.TryGetValue(kv.Key, out Transform boneTr) && boneTr != null)
                {
                    boneTr.localRotation = kv.Value;
                }
            }

            rig.avatarRoot.localScale = rig.savedRootLocalScale * rig.smoothedScale;

            // 3. Orient root / pelvis to match user's torso up and facing direction
            Vector3 torsoUp = torsoVec / userTorsoLen;
            Vector3 lateral = Vector3.zero;
            if (IsVisible(in pose, PoseLandmark.LeftHip) && IsVisible(in pose, PoseLandmark.RightHip))
                lateral += pose.GetLandmark(PoseLandmark.LeftHip) - pose.GetLandmark(PoseLandmark.RightHip);
            if (IsVisible(in pose, PoseLandmark.LeftShoulder) && IsVisible(in pose, PoseLandmark.RightShoulder))
                lateral += pose.GetLandmark(PoseLandmark.LeftShoulder) - pose.GetLandmark(PoseLandmark.RightShoulder);

            Vector3 bodyForward;
            if (lateral.sqrMagnitude > 1e-5f)
            {
                // In Unity left-handed coords, Cross(torsoUp, Left - Right) points out the front of the chest
                bodyForward = Vector3.Cross(torsoUp, lateral).normalized;
            }
            else
            {
                bodyForward = -Vector3.forward;
            }

            if (bodyForward.sqrMagnitude < 1e-5f)
                bodyForward = -Vector3.forward;

            Quaternion targetRootWorldRot = Quaternion.LookRotation(bodyForward, torsoUp);
            rig.avatarRoot.rotation = SmoothBoneRotation(rig, HumanBodyBones.Hips, targetRootWorldRot, rotT);

            // 4. Translate avatar root so its Hips bone lands directly on userMidHip in world space
            Vector3 hipOffset = rig.hips.position - rig.avatarRoot.position;
            rig.avatarRoot.position = rig.smoothedHipWorldPos - hipOffset;

            // 5. Solve limbs top-down using FromToRotation from the clean rest pose
            // Spine / Chest alignment
            if (rig.spine != null && rig.leftUpperArm != null && rig.rightUpperArm != null)
            {
                Vector3 currSpineDir = ((rig.leftUpperArm.position + rig.rightUpperArm.position) * 0.5f - rig.spine.position).normalized;
                AlignBone(rig, HumanBodyBones.Spine, rig.spine, currSpineDir, torsoUp, rotT);
            }

            // Head alignment
            if (rig.head != null && IsVisible(in pose, PoseLandmark.Nose))
            {
                Vector3 headTarget = (pose.GetLandmark(PoseLandmark.Nose) - userMidShoulder).normalized;
                if (headTarget.sqrMagnitude > 1e-5f)
                {
                    AlignBone(rig, HumanBodyBones.Head, rig.head, rig.head.up, headTarget, rotT);
                }
            }

            // Left Arm (Shoulder -> Elbow -> Wrist)
            SolveSegment(rig, HumanBodyBones.LeftUpperArm, rig.leftUpperArm, rig.leftLowerArm,
                in pose, PoseLandmark.LeftShoulder, PoseLandmark.LeftElbow, rotT);
            SolveSegment(rig, HumanBodyBones.LeftLowerArm, rig.leftLowerArm, rig.leftHand,
                in pose, PoseLandmark.LeftElbow, PoseLandmark.LeftWrist, rotT);

            // Right Arm (Shoulder -> Elbow -> Wrist)
            SolveSegment(rig, HumanBodyBones.RightUpperArm, rig.rightUpperArm, rig.rightLowerArm,
                in pose, PoseLandmark.RightShoulder, PoseLandmark.RightElbow, rotT);
            SolveSegment(rig, HumanBodyBones.RightLowerArm, rig.rightLowerArm, rig.rightHand,
                in pose, PoseLandmark.RightElbow, PoseLandmark.RightWrist, rotT);

            // Left Leg (Hip -> Knee -> Ankle)
            SolveSegment(rig, HumanBodyBones.LeftUpperLeg, rig.leftUpperLeg, rig.leftLowerLeg,
                in pose, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, rotT);
            SolveSegment(rig, HumanBodyBones.LeftLowerLeg, rig.leftLowerLeg, rig.leftFoot,
                in pose, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, rotT);

            // Right Leg (Hip -> Knee -> Ankle)
            SolveSegment(rig, HumanBodyBones.RightUpperLeg, rig.rightUpperLeg, rig.rightLowerLeg,
                in pose, PoseLandmark.RightHip, PoseLandmark.RightKnee, rotT);
            SolveSegment(rig, HumanBodyBones.RightLowerLeg, rig.rightLowerLeg, rig.rightFoot,
                in pose, PoseLandmark.RightKnee, PoseLandmark.RightAnkle, rotT);
        }

        private void SolveSegment(
            RigSnapshot rig,
            HumanBodyBones boneId,
            Transform parentBone,
            Transform childBone,
            in PoseFrame pose,
            PoseLandmark fromLandmark,
            PoseLandmark toLandmark,
            float rotT)
        {
            if (parentBone == null || childBone == null)
                return;

            if (!IsVisible(in pose, fromLandmark) || !IsVisible(in pose, toLandmark))
            {
                if (rig.smoothedWorldRots.TryGetValue(boneId, out Quaternion heldRot))
                    parentBone.rotation = heldRot;
                return;
            }

            Vector3 targetVec = pose.GetLandmark(toLandmark) - pose.GetLandmark(fromLandmark);
            Vector3 currVec = childBone.position - parentBone.position;
            if (targetVec.sqrMagnitude < 1e-6f || currVec.sqrMagnitude < 1e-6f)
                return;

            AlignBone(rig, boneId, parentBone, currVec.normalized, targetVec.normalized, rotT);
        }

        private static void AlignBone(
            RigSnapshot rig,
            HumanBodyBones boneId,
            Transform bone,
            Vector3 currentDir,
            Vector3 targetDir,
            float rotT)
        {
            Quaternion delta = Quaternion.FromToRotation(currentDir, targetDir);
            Quaternion targetWorldRot = delta * bone.rotation;
            bone.rotation = SmoothBoneRotation(rig, boneId, targetWorldRot, rotT);
        }

        private static Quaternion SmoothBoneRotation(
            RigSnapshot rig,
            HumanBodyBones boneId,
            Quaternion targetWorldRot,
            float rotT)
        {
            if (rig.smoothedWorldRots.TryGetValue(boneId, out Quaternion prevRot))
            {
                Quaternion smoothed = Quaternion.Slerp(prevRot, targetWorldRot, rotT);
                rig.smoothedWorldRots[boneId] = smoothed;
                return smoothed;
            }

            rig.smoothedWorldRots[boneId] = targetWorldRot;
            return targetWorldRot;
        }

        private bool IsVisible(in PoseFrame pose, PoseLandmark lm)
        {
            return pose.GetVisibility(lm) >= minVisibility;
        }

        private bool TryGetMidPoint(in PoseFrame pose, PoseLandmark a, PoseLandmark b, out Vector3 mid)
        {
            bool hasA = IsVisible(in pose, a);
            bool hasB = IsVisible(in pose, b);

            if (hasA && hasB)
            {
                mid = (pose.GetLandmark(a) + pose.GetLandmark(b)) * 0.5f;
                return true;
            }
            if (hasA)
            {
                mid = pose.GetLandmark(a);
                return true;
            }
            if (hasB)
            {
                mid = pose.GetLandmark(b);
                return true;
            }

            mid = Vector3.zero;
            return false;
        }
    }
}
