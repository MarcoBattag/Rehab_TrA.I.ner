using System.Collections.Generic;
using UnityEngine;
using RehabTrainer.Core;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Single phase snapshot of an exercise's ideal reference movement stored in memory.
    /// Positions are stored both as a canonical <see cref="PoseFrame"/> (for arbitrary joint angle queries)
    /// and as torso-normalized, body-aligned vectors (invariant to user height, camera distance, and room yaw).
    /// </summary>
    public struct ReferencePoseSample
    {
        public float normalizedTime;
        public float primaryAngleDeg;
        public bool isHorizontalFrame;
        public PoseFrame canonicalFrame;
        public Vector3[] normalizedRelPositions;
        public bool[] validMask;
    }

    /// <summary>
    /// Full speed-independent trajectory of an exercise baked once from the reference Avatar Animator
    /// and cached in memory.
    /// </summary>
    public sealed class ReferenceExerciseMotion
    {
        public ExerciseType Exercise { get; }
        public ReferencePoseSample[] Samples { get; }
        public float MinPrimaryAngleDeg { get; }
        public float MaxPrimaryAngleDeg { get; }

        public bool IsValid => Samples != null && Samples.Length > 0;

        public ReferenceExerciseMotion(
            ExerciseType exercise,
            ReferencePoseSample[] samples,
            float minAngle,
            float maxAngle)
        {
            Exercise = exercise;
            Samples = samples;
            MinPrimaryAngleDeg = minAngle;
            MaxPrimaryAngleDeg = maxAngle;
        }
    }

    /// <summary>
    /// Samples and caches the Ghost Avatar's base exercise animations into memory so posture evaluation
    /// compares the patient against the ideal movement phase (0%..100%) rather than the live on-screen
    /// Animator clock. Patients in rehabilitation can therefore move at their own natural pace.
    /// </summary>
    public sealed class ReferenceMotionLibrary
    {
        private const int DefaultSampleCount = 48;
        private const float CanonicalTorsoLengthMeters = 0.50f;
        private const float DepthErrorWeight = 0.50f; // Down-weights noisy monocular Z depth vs X/Y screen plane
        private static readonly int ExerciseIndexParamHash = Animator.StringToHash("ExerciseIndex");

        private readonly Dictionary<(ExerciseType, int), ReferenceExerciseMotion> _cache =
            new Dictionary<(ExerciseType, int), ReferenceExerciseMotion>();

        // Reusable scratch buffers for zero-allocation runtime comparison (upright & horizontal canonical bases)
        private readonly Vector3[] _userNormalizedScratch = new Vector3[PoseFrame.LandmarkCount];
        private readonly bool[] _userValidScratch = new bool[PoseFrame.LandmarkCount];
        private readonly Vector3[] _userHorizontalScratch = new Vector3[PoseFrame.LandmarkCount];
        private readonly bool[] _userHorizontalValidScratch = new bool[PoseFrame.LandmarkCount];

        public void Clear()
        {
            _cache.Clear();
        }

        public bool HasMotion(ExerciseType exercise, int sideIndex = 0)
        {
            return _cache.TryGetValue((exercise, sideIndex), out ReferenceExerciseMotion motion) && motion != null && motion.IsValid;
        }

        public bool TryGetOrBakeMotion(
            ExerciseType exercise,
            Animator sourceAnimator,
            ExerciseRuntimeSettings settings,
            out ReferenceExerciseMotion motion,
            int sideIndex = 0)
        {
            var key = (exercise, sideIndex);
            if (_cache.TryGetValue(key, out motion) && motion != null && motion.IsValid)
            {
                return true;
            }

            if (sourceAnimator == null || settings == null)
            {
                motion = null;
                return false;
            }

            motion = BakeFromAnimator(sourceAnimator, exercise, settings, sideIndex);
            if (motion != null && motion.IsValid)
            {
                _cache[key] = motion;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Finds the reference pose sample in memory that best matches the user's current movement phase
        /// (independent of execution speed or Animator time).
        /// </summary>
        public bool TryFindBestPhaseSample(
            ReferenceExerciseMotion motion,
            float userPrimaryAngleDeg,
            in PoseFrame userFrame,
            float minVisibility,
            out ReferencePoseSample bestSample,
            out int bestSampleIndex,
            bool allowMirrorMatch = false)
        {
            bestSample = default;
            bestSampleIndex = -1;

            if (motion == null || !motion.IsValid)
                return false;

            ReferencePoseSample[] samples = motion.Samples;

            // Step 1: Find the closest primary joint angle in the cached trajectory
            float minAngleDiff = float.MaxValue;
            int closestAngleIdx = 0;

            for (int i = 0; i < samples.Length; i++)
            {
                float diff = Mathf.Abs(samples[i].primaryAngleDeg - userPrimaryAngleDeg);
                if (diff < minAngleDiff)
                {
                    minAngleDiff = diff;
                    closestAngleIdx = i;
                }
            }

            // Step 2: Refine among all samples within +/- 10° of the best primary angle
            // (disambiguates eccentric descent vs concentric ascent phases cleanly, matching each sample's canonical basis)
            bool builtUpright = false;
            bool hasUpright = false;
            bool builtHorizontal = false;
            bool hasHorizontal = false;

            float angleWindow = minAngleDiff + 10f;
            float bestCost = float.MaxValue;
            int chosenIdx = closestAngleIdx;

            for (int i = 0; i < samples.Length; i++)
            {
                float angleDiff = Mathf.Abs(samples[i].primaryAngleDeg - userPrimaryAngleDeg);
                if (angleDiff > angleWindow)
                    continue;

                Vector3[] userNorm;
                bool[] userValid;
                bool hasCanonical;

                if (samples[i].isHorizontalFrame)
                {
                    if (!builtHorizontal)
                    {
                        builtHorizontal = true;
                        hasHorizontal = TryBuildNormalizedBodySpace(
                            in userFrame,
                            minVisibility,
                            _userHorizontalScratch,
                            _userHorizontalValidScratch,
                            out _,
                            out _,
                            out _,
                            out _,
                            forceHorizontalFrame: true);
                    }
                    hasCanonical = hasHorizontal;
                    userNorm = _userHorizontalScratch;
                    userValid = _userHorizontalValidScratch;
                }
                else
                {
                    if (!builtUpright)
                    {
                        builtUpright = true;
                        hasUpright = TryBuildNormalizedBodySpace(
                            in userFrame,
                            minVisibility,
                            _userNormalizedScratch,
                            _userValidScratch,
                            out _,
                            out _,
                            out _,
                            out _,
                            forceHorizontalFrame: false);
                    }
                    hasCanonical = hasUpright;
                    userNorm = _userNormalizedScratch;
                    userValid = _userValidScratch;
                }

                if (!hasCanonical)
                    continue;

                float poseDist = ComputeQuickNormalizedDistance(samples[i], userNorm, userValid, mirrored: false);
                if (allowMirrorMatch)
                {
                    float mirroredDist = ComputeQuickNormalizedDistance(samples[i], userNorm, userValid, mirrored: true);
                    if (mirroredDist < poseDist)
                        poseDist = mirroredDist;
                }
                float totalCost = (angleDiff * 0.008f) + poseDist;
                if (totalCost < bestCost)
                {
                    bestCost = totalCost;
                    chosenIdx = i;
                }
            }

            bestSampleIndex = chosenIdx;
            bestSample = samples[chosenIdx];
            return true;
        }

        /// <summary>
        /// Computes confidence-weighted (w = vis^2), torso-normalized, yaw-invariant 3D deviation (in canonical millimeters)
        /// between the user's current pose and the phase-matched reference pose in memory.
        /// Down-weights monocular depth noise (DepthErrorWeight = 0.50) and only flags reliably visible joints (>= alertMinVisibility).
        /// </summary>
        public float ComputePhaseDeviationMm(
            in PoseFrame userFrame,
            in ReferencePoseSample refSample,
            PoseLandmark[] trackedJoints,
            float minVisibility,
            out PoseLandmark worstJoint,
            out Vector3 worstWorldCorrectionDir,
            out float worstJointDeviationMm,
            float alertMinVisibility = 0.65f,
            bool allowMirrorMatch = false)
        {
            return ComputePhaseDeviationMm(
                in userFrame,
                in refSample,
                trackedJoints,
                minVisibility,
                out worstJoint,
                out worstWorldCorrectionDir,
                out worstJointDeviationMm,
                out _,
                alertMinVisibility,
                allowMirrorMatch);
        }

        public float ComputePhaseDeviationMm(
            in PoseFrame userFrame,
            in ReferencePoseSample refSample,
            PoseLandmark[] trackedJoints,
            float minVisibility,
            out PoseLandmark worstJoint,
            out Vector3 worstWorldCorrectionDir,
            out float worstJointDeviationMm,
            out bool matchedMirrored,
            float alertMinVisibility = 0.65f,
            bool allowMirrorMatch = false)
        {
            worstJoint = PoseLandmark.LeftKnee;
            worstWorldCorrectionDir = Vector3.zero;
            worstJointDeviationMm = 0f;
            matchedMirrored = false;

            if (!TryBuildNormalizedBodySpace(
                    in userFrame,
                    minVisibility,
                    _userNormalizedScratch,
                    _userValidScratch,
                    out Vector3 bodyRight,
                    out Vector3 bodyUp,
                    out Vector3 bodyForward,
                    out _,
                    forceHorizontalFrame: refSample.isHorizontalFrame))
            {
                return 0f;
            }

            if (trackedJoints == null || trackedJoints.Length == 0)
                trackedJoints = PoseMathUtils.DefaultTrackedJoints;

            float reqAlertVis = Mathf.Max(minVisibility, alertMinVisibility);

            float normalMean = EvaluateDeviationPass(
                in userFrame, in refSample, trackedJoints, bodyRight, bodyUp, bodyForward, reqAlertVis,
                mirrored: false,
                out PoseLandmark normalWorstJoint,
                out Vector3 normalWorstDir,
                out float normalWorstDev);

            if (!allowMirrorMatch)
            {
                worstJoint = normalWorstJoint;
                worstWorldCorrectionDir = normalWorstDir;
                worstJointDeviationMm = normalWorstDev;
                return normalMean;
            }

            float mirroredMean = EvaluateDeviationPass(
                in userFrame, in refSample, trackedJoints, bodyRight, bodyUp, bodyForward, reqAlertVis,
                mirrored: true,
                out PoseLandmark mirrorWorstJoint,
                out Vector3 mirrorWorstDir,
                out float mirrorWorstDev);

            if (mirroredMean < normalMean)
            {
                worstJoint = mirrorWorstJoint;
                worstWorldCorrectionDir = mirrorWorstDir;
                worstJointDeviationMm = mirrorWorstDev;
                matchedMirrored = true;
                return mirroredMean;
            }

            worstJoint = normalWorstJoint;
            worstWorldCorrectionDir = normalWorstDir;
            worstJointDeviationMm = normalWorstDev;
            return normalMean;
        }

        private float EvaluateDeviationPass(
            in PoseFrame userFrame,
            in ReferencePoseSample refSample,
            PoseLandmark[] trackedJoints,
            Vector3 bodyRight,
            Vector3 bodyUp,
            Vector3 bodyForward,
            float reqAlertVis,
            bool mirrored,
            out PoseLandmark worstJoint,
            out Vector3 worstWorldCorrectionDir,
            out float worstJointDeviationMm)
        {
            worstJoint = PoseLandmark.LeftKnee;
            worstWorldCorrectionDir = Vector3.zero;
            worstJointDeviationMm = 0f;

            // Closed-form optimal horizontal yaw alignment around +Y (upright poses only):
            // eliminates monocular Z yaw bias at 45° oblique and 90° side-profile camera angles
            // while preserving all vertical heights, torso lean, and joint flexion angles.
            ComputeOptimalHorizontalYaw(in userFrame, in refSample, trackedJoints, mirrored, out float cosYaw, out float sinYaw);

            float weightedSumMm = 0f;
            float totalWeight = 0f;

            for (int i = 0; i < trackedJoints.Length; i++)
            {
                PoseLandmark joint = trackedJoints[i];
                int userIdx = (int)joint;
                int refIdx = mirrored ? (int)PoseMathUtils.GetMirroredLandmark(joint) : userIdx;

                if (!_userValidScratch[userIdx] || refSample.validMask == null || !refSample.validMask[refIdx])
                    continue;

                float userVis = userFrame.GetVisibility(joint);
                Vector3 rawUser = _userNormalizedScratch[userIdx];
                Vector3 userLocal = new Vector3(
                    rawUser.x * cosYaw + rawUser.z * sinYaw,
                    rawUser.y,
                    -rawUser.x * sinYaw + rawUser.z * cosYaw);

                Vector3 refLocal = refSample.normalizedRelPositions[refIdx];
                if (mirrored)
                    refLocal.x = -refLocal.x;

                Vector3 deltaLocal = refLocal - userLocal;

                // Transform delta back into camera-aligned space BEFORE attenuating monocular depth (camera Z),
                // so depth uncertainty is always down-weighted along the real camera axis across 0°, 45°, and 90° views.
                float unrotX = deltaLocal.x * cosYaw - deltaLocal.z * sinYaw;
                float unrotZ = deltaLocal.x * sinYaw + deltaLocal.z * cosYaw;
                Vector3 cameraSpaceDelta = (bodyRight * unrotX)
                                         + (bodyUp * deltaLocal.y)
                                         + (bodyForward * unrotZ);

                Vector3 weightedCameraDelta = new Vector3(
                    cameraSpaceDelta.x,
                    cameraSpaceDelta.y,
                    cameraSpaceDelta.z * DepthErrorWeight);
                float distMm = weightedCameraDelta.magnitude * 1000f;

                float w = userVis * userVis;
                weightedSumMm += w * distMm;
                totalWeight += w;

                if (userVis >= reqAlertVis && distMm > worstJointDeviationMm)
                {
                    worstJointDeviationMm = distMm;
                    worstJoint = joint;

                    // weightedCameraDelta already points from userLocal toward refLocal (the corrected posture)
                    worstWorldCorrectionDir = weightedCameraDelta.sqrMagnitude > 1e-8f ? weightedCameraDelta.normalized : Vector3.zero;
                }
            }

            return totalWeight > 1e-5f ? weightedSumMm / totalWeight : 0f;
        }

        private void ComputeOptimalHorizontalYaw(
            in PoseFrame userFrame,
            in ReferencePoseSample refSample,
            PoseLandmark[] trackedJoints,
            bool mirrored,
            out float cosYaw,
            out float sinYaw)
        {
            cosYaw = 1f;
            sinYaw = 0f;
            if (refSample.isHorizontalFrame)
                return;

            if (trackedJoints == null || trackedJoints.Length == 0)
                trackedJoints = PoseMathUtils.DefaultTrackedJoints;

            float cosSum = 0f;
            float sinSum = 0f;
            for (int i = 0; i < trackedJoints.Length; i++)
            {
                PoseLandmark joint = trackedJoints[i];
                int userIdx = (int)joint;
                int refIdx = mirrored ? (int)PoseMathUtils.GetMirroredLandmark(joint) : userIdx;

                if (!_userValidScratch[userIdx] || refSample.validMask == null || !refSample.validMask[refIdx])
                    continue;

                float vis = userFrame.GetVisibility(joint);
                float w = vis * vis;
                Vector3 u = _userNormalizedScratch[userIdx];
                Vector3 r = refSample.normalizedRelPositions[refIdx];
                if (mirrored)
                    r.x = -r.x;

                cosSum += w * (u.x * r.x + u.z * r.z);
                sinSum += w * (u.z * r.x - u.x * r.z);
            }

            float mag = Mathf.Sqrt(cosSum * cosSum + sinSum * sinSum);
            if (mag > 1e-5f)
            {
                cosYaw = cosSum / mag;
                sinYaw = sinSum / mag;
            }
        }

        /// <summary>
        /// Computes the world-space correction vector pointing FROM the user's faulty joint TOWARD the phase-matched reference pose.
        /// </summary>
        public Vector3 GetWorldCorrectionForJoint(
            in PoseFrame userFrame,
            in ReferencePoseSample refSample,
            PoseLandmark joint,
            float minVisibility,
            PoseLandmark[] trackedJoints = null,
            bool mirrored = false)
        {
            int userIdx = (int)joint;
            int refIdx = mirrored ? (int)PoseMathUtils.GetMirroredLandmark(joint) : userIdx;
            if (refSample.validMask == null || !refSample.validMask[refIdx])
                return Vector3.zero;

            if (!TryBuildNormalizedBodySpace(
                    in userFrame,
                    minVisibility,
                    _userNormalizedScratch,
                    _userValidScratch,
                    out Vector3 bodyRight,
                    out Vector3 bodyUp,
                    out Vector3 bodyForward,
                    out _,
                    forceHorizontalFrame: refSample.isHorizontalFrame))
            {
                return Vector3.zero;
            }

            if (!_userValidScratch[userIdx])
                return Vector3.zero;

            ComputeOptimalHorizontalYaw(in userFrame, in refSample, trackedJoints, mirrored, out float cosYaw, out float sinYaw);

            Vector3 rawUser = _userNormalizedScratch[userIdx];
            Vector3 userLocal = new Vector3(
                rawUser.x * cosYaw + rawUser.z * sinYaw,
                rawUser.y,
                -rawUser.x * sinYaw + rawUser.z * cosYaw);

            Vector3 refLocal = refSample.normalizedRelPositions[refIdx];
            if (mirrored)
                refLocal.x = -refLocal.x;

            Vector3 deltaLocal = refLocal - userLocal;
            float unrotX = deltaLocal.x * cosYaw - deltaLocal.z * sinYaw;
            float unrotZ = deltaLocal.x * sinYaw + deltaLocal.z * cosYaw;

            Vector3 worldDelta = (bodyRight * unrotX)
                               + (bodyUp * deltaLocal.y)
                               + (bodyForward * (unrotZ * DepthErrorWeight));
            return worldDelta.sqrMagnitude > 1e-8f ? worldDelta.normalized : Vector3.zero;
        }

        private static ReferenceExerciseMotion BakeFromAnimator(
            Animator animator,
            ExerciseType exercise,
            ExerciseRuntimeSettings settings,
            int sideIndex = 0)
        {
            if (animator == null || !animator.isHuman || animator.runtimeAnimatorController == null)
                return null;

            string stateName = GetAnimatorStateName(exercise, sideIndex);
            int stateHash = Animator.StringToHash(stateName);

            // Temporarily ensure the Animator hierarchy is active so Mecanim evaluates bone transforms synchronously,
            // then restore exact active states before Unity renders the frame (zero visual flicker).
            List<GameObject> temporarilyActivated = new List<GameObject>(4);
            Transform cursor = animator.transform;
            while (cursor != null)
            {
                if (!cursor.gameObject.activeSelf)
                {
                    temporarilyActivated.Add(cursor.gameObject);
                }
                cursor = cursor.parent;
            }

            for (int i = temporarilyActivated.Count - 1; i >= 0; i--)
            {
                temporarilyActivated[i].SetActive(true);
            }

            bool prevAnimatorEnabled = animator.enabled;
            float prevSpeed = animator.speed;
            AnimatorCullingMode prevCulling = animator.cullingMode;

            var validSamples = new List<ReferencePoseSample>(DefaultSampleCount);
            float minAngle = float.MaxValue;
            float maxAngle = float.MinValue;

            try
            {
                animator.enabled = true;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.speed = 0f;

                if (HasIntParameter(animator, ExerciseIndexParamHash))
                {
                    animator.SetInteger(ExerciseIndexParamHash, GetAnimatorExerciseIndex(exercise, sideIndex));
                }

                // Pre-warm Mecanim into target state once so AnyState transitions settle before sampling normalized times
                animator.Play(stateHash, 0, 0f);
                animator.Update(0.001f);

                PoseFrame rawFrame = PoseFrame.CreateEmpty();

                for (int s = 0; s < DefaultSampleCount; s++)
                {
                    float normTime = (float)s / DefaultSampleCount;
                    animator.Play(stateHash, 0, normTime);
                    animator.Update(0f);

                    if (!AnimatorPoseExtractor.Extract(animator, ref rawFrame))
                        continue;

                    float primaryDeg;
                    bool gotPrimary;
                    if (exercise == ExerciseType.Affondi)
                    {
                        bool hasL = PoseMathUtils.TryCalculateJointAngle(in rawFrame, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, out float lDeg, 0.4f);
                        bool hasR = PoseMathUtils.TryCalculateJointAngle(in rawFrame, PoseLandmark.RightHip, PoseLandmark.RightKnee, PoseLandmark.RightAnkle, out float rDeg, 0.4f);
                        if (hasL && hasR)
                        {
                            primaryDeg = Mathf.Min(lDeg, rDeg);
                            gotPrimary = true;
                        }
                        else if (hasL)
                        {
                            primaryDeg = lDeg;
                            gotPrimary = true;
                        }
                        else if (hasR)
                        {
                            primaryDeg = rDeg;
                            gotPrimary = true;
                        }
                        else
                        {
                            gotPrimary = PoseMathUtils.TryCalculateBilateralPrimaryAngle(
                                in rawFrame, settings.PrimaryJointA, settings.PrimaryJointB, settings.PrimaryJointC,
                                out primaryDeg, 0.4f, settings.IsBilateral);
                        }
                    }
                    else
                    {
                        gotPrimary = PoseMathUtils.TryCalculateBilateralPrimaryAngle(
                            in rawFrame,
                            settings.PrimaryJointA,
                            settings.PrimaryJointB,
                            settings.PrimaryJointC,
                            out primaryDeg,
                            0.4f,
                            settings.IsBilateral);
                    }

                    if (!gotPrimary)
                    {
                        continue;
                    }

                    var normPositions = new Vector3[PoseFrame.LandmarkCount];
                    var mask = new bool[PoseFrame.LandmarkCount];
                    if (!TryBuildNormalizedBodySpace(
                            in rawFrame,
                            0.4f,
                            normPositions,
                            mask,
                            out _,
                            out _,
                            out _,
                            out bool sampleIsHorizontal))
                    {
                        continue;
                    }

                    // Deep-copy landmarks & visibility into canonicalFrame for angle rule queries
                    PoseFrame snapshotFrame = PoseFrame.CreateEmpty();
                    snapshotFrame.isDetected = true;
                    for (int k = 0; k < PoseFrame.LandmarkCount; k++)
                    {
                        snapshotFrame.landmarks[k] = normPositions[k];
                        snapshotFrame.visibility[k] = mask[k] ? 1f : 0f;
                    }

                    if (primaryDeg < minAngle) minAngle = primaryDeg;
                    if (primaryDeg > maxAngle) maxAngle = primaryDeg;

                    validSamples.Add(new ReferencePoseSample
                    {
                        normalizedTime = normTime,
                        primaryAngleDeg = primaryDeg,
                        isHorizontalFrame = sampleIsHorizontal,
                        canonicalFrame = snapshotFrame,
                        normalizedRelPositions = normPositions,
                        validMask = mask
                    });
                }

                // Reset Animator cleanly to start of active exercise
                animator.Play(stateHash, 0, 0f);
                animator.Update(0f);
            }
            finally
            {
                animator.cullingMode = prevCulling;
                animator.speed = prevSpeed;
                animator.enabled = prevAnimatorEnabled;

                for (int i = 0; i < temporarilyActivated.Count; i++)
                {
                    temporarilyActivated[i].SetActive(false);
                }
            }

            if (validSamples.Count == 0)
                return null;

            Debug.Log($"[ReferenceMotionLibrary] Movimento base '{exercise}' salvato in memoria ({validSamples.Count} pose di fase, angolo {minAngle:F0}°..{maxAngle:F0}°).");
            return new ReferenceExerciseMotion(exercise, validSamples.ToArray(), minAngle, maxAngle);
        }

        /// <summary>
        /// Converts any 3D PoseFrame into a body-centered, torso-scaled, yaw-aligned canonical coordinate frame:
        /// - Origin = MidHip
        /// - Scale = CanonicalTorsoLengthMeters / |MidShoulder - MidHip|
        /// - Axes: +Y = world up (or spine axis when horizontal, e.g. Plank/Push-Up!),
        ///         +X = lateral Left-to-Right body axis,
        ///         +Z = body facing direction.
        /// Works identically for standing exercises (Squat, Kettlebell, Snatch) and floor exercises (Push-Up, Plank, Sit-ups).
        /// </summary>
        private static bool TryBuildNormalizedBodySpace(
            in PoseFrame frame,
            float minVisibility,
            Vector3[] outLocalPositions,
            bool[] outValidMask,
            out Vector3 axisX,
            out Vector3 axisY,
            out Vector3 axisZ,
            out bool usedHorizontalFrame,
            bool? forceHorizontalFrame = null)
        {
            axisX = Vector3.right;
            axisY = Vector3.up;
            axisZ = Vector3.forward;
            usedHorizontalFrame = false;

            if (!frame.IsValid || !PoseMathUtils.TryGetMidHip(in frame, out Vector3 midHip, minVisibility))
                return false;

            bool hasLS = frame.GetVisibility(PoseLandmark.LeftShoulder) >= minVisibility;
            bool hasRS = frame.GetVisibility(PoseLandmark.RightShoulder) >= minVisibility;
            bool hasLH = frame.GetVisibility(PoseLandmark.LeftHip) >= minVisibility;
            bool hasRH = frame.GetVisibility(PoseLandmark.RightHip) >= minVisibility;

            Vector3 midShoulder;
            if (hasLS && hasRS)
                midShoulder = (frame.GetLandmark(PoseLandmark.LeftShoulder) + frame.GetLandmark(PoseLandmark.RightShoulder)) * 0.5f;
            else if (hasLS)
                midShoulder = frame.GetLandmark(PoseLandmark.LeftShoulder);
            else if (hasRS)
                midShoulder = frame.GetLandmark(PoseLandmark.RightShoulder);
            else
                return false;

            Vector3 spineVec = midShoulder - midHip;
            float torsoLen = spineVec.magnitude;
            if (torsoLen < 0.08f)
                return false;

            float scale = CanonicalTorsoLengthMeters / torsoLen;

            // Lateral vector from anatomical Right side toward anatomical Left side
            Vector3 lateral = Vector3.zero;
            if (hasLS && hasRS)
                lateral += (frame.GetLandmark(PoseLandmark.LeftShoulder) - frame.GetLandmark(PoseLandmark.RightShoulder));
            if (hasLH && hasRH)
                lateral += (frame.GetLandmark(PoseLandmark.LeftHip) - frame.GetLandmark(PoseLandmark.RightHip));

            // Build orthonormal basis that handles BOTH upright standing AND horizontal floor exercises (Push-Up/Plank)
            Vector3 spineDir = spineVec / torsoLen;
            bool isMostlyHorizontal = forceHorizontalFrame ?? (Mathf.Abs(Vector3.Dot(spineDir, Vector3.up)) < 0.55f);
            usedHorizontalFrame = isMostlyHorizontal;

            if (!isMostlyHorizontal)
            {
                // Upright / seated exercises: lock +Y to gravity (Vector3.up) so torso lean forward/back is preserved!
                axisY = Vector3.up;
                Vector3 horizLateral = Vector3.ProjectOnPlane(lateral, axisY);
                if (horizLateral.sqrMagnitude > 1e-5f)
                {
                    axisX = horizLateral.normalized;
                }
                else
                {
                    Vector3 fallbackLat = Vector3.Cross(axisY, spineDir);
                    axisX = fallbackLat.sqrMagnitude > 1e-5f ? fallbackLat.normalized : Vector3.right;
                }
                axisZ = Vector3.Cross(axisX, axisY).normalized;
            }
            else
            {
                // Horizontal exercises (Push-Up, Plank, supine Sit-up): +Z along spine toward head, +Y against gravity
                axisZ = spineDir;
                Vector3 upProj = Vector3.ProjectOnPlane(Vector3.up, axisZ);
                axisY = upProj.sqrMagnitude > 1e-5f ? upProj.normalized : Vector3.up;
                axisX = Vector3.Cross(axisY, axisZ).normalized;
                if (lateral.sqrMagnitude > 1e-5f && Vector3.Dot(axisX, lateral) < 0f)
                {
                    axisX = -axisX;
                }
            }

            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                if (frame.visibility[i] < minVisibility)
                {
                    outValidMask[i] = false;
                    outLocalPositions[i] = Vector3.zero;
                    continue;
                }

                Vector3 rel = (frame.landmarks[i] - midHip) * scale;
                outLocalPositions[i] = new Vector3(
                    Vector3.Dot(rel, axisX),
                    Vector3.Dot(rel, axisY),
                    Vector3.Dot(rel, axisZ));
                outValidMask[i] = true;
            }

            return true;
        }

        private static float ComputeQuickNormalizedDistance(
            in ReferencePoseSample sample,
            Vector3[] userNorm,
            bool[] userValid,
            bool mirrored = false)
        {
            PoseLandmark[] joints = PoseMathUtils.DefaultTrackedJoints;
            float cosYaw = 1f;
            float sinYaw = 0f;

            if (!sample.isHorizontalFrame)
            {
                float cosSum = 0f;
                float sinSum = 0f;
                for (int i = 0; i < joints.Length; i++)
                {
                    PoseLandmark joint = joints[i];
                    int userIdx = (int)joint;
                    int refIdx = mirrored ? (int)PoseMathUtils.GetMirroredLandmark(joint) : userIdx;
                    if (!userValid[userIdx] || !sample.validMask[refIdx])
                        continue;

                    Vector3 u = userNorm[userIdx];
                    Vector3 r = sample.normalizedRelPositions[refIdx];
                    if (mirrored)
                        r.x = -r.x;

                    cosSum += (u.x * r.x + u.z * r.z);
                    sinSum += (u.z * r.x - u.x * r.z);
                }

                float mag = Mathf.Sqrt(cosSum * cosSum + sinSum * sinSum);
                if (mag > 1e-5f)
                {
                    cosYaw = cosSum / mag;
                    sinYaw = sinSum / mag;
                }
            }

            float sum = 0f;
            int count = 0;

            for (int i = 0; i < joints.Length; i++)
            {
                PoseLandmark joint = joints[i];
                int userIdx = (int)joint;
                int refIdx = mirrored ? (int)PoseMathUtils.GetMirroredLandmark(joint) : userIdx;
                if (!userValid[userIdx] || !sample.validMask[refIdx])
                    continue;

                Vector3 rawU = userNorm[userIdx];
                Vector3 uRot = new Vector3(
                    rawU.x * cosYaw + rawU.z * sinYaw,
                    rawU.y,
                    -rawU.x * sinYaw + rawU.z * cosYaw);

                Vector3 refPos = sample.normalizedRelPositions[refIdx];
                if (mirrored)
                    refPos.x = -refPos.x;

                Vector3 d = refPos - uRot;
                d.z *= DepthErrorWeight;
                sum += d.magnitude;
                count++;
            }

            return count > 0 ? sum / count : 1f;
        }

        private static int GetAnimatorExerciseIndex(ExerciseType exercise, int sideIndex = 0)
        {
            switch (exercise)
            {
                case ExerciseType.Affondi:      return sideIndex == 1 ? 7 : 6;
                case ExerciseType.ChildPose:    return 8;
                case ExerciseType.GluteBridge:  return 9;
                case ExerciseType.KneesToChest: return 10;
                default:                        return (int)exercise;
            }
        }

        private static string GetAnimatorStateName(ExerciseType exercise, int sideIndex = 0)
        {
            switch (exercise)
            {
                case ExerciseType.AirSquat:        return "Squat";
                case ExerciseType.PushUp:          return "Push Up";
                case ExerciseType.Plank:           return "Plank";
                case ExerciseType.Situps:          return "Situps";
                case ExerciseType.KettlebellSwing: return "KettlebellSwing";
                case ExerciseType.Snatch:          return "Snatch";
                case ExerciseType.Affondi:         return sideIndex == 1 ? "AffondiSinistra" : "AffondiDestra";
                case ExerciseType.ChildPose:       return "ChildPose";
                case ExerciseType.GluteBridge:     return "GluteBridge";
                case ExerciseType.KneesToChest:    return "KneesToChest";
                default:                           return "Squat";
            }
        }

        private static bool HasIntParameter(Animator animator, int paramHash)
        {
            AnimatorControllerParameter[] parameters = animator.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].nameHash == paramHash && parameters[i].type == AnimatorControllerParameterType.Int)
                    return true;
            }
            return false;
        }
    }
}
