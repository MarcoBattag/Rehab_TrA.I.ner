using System;
using UnityEngine;
using RehabTrainer.Core;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Main entry point and coordinator of Module 3 (3D Math, Posture Evaluation, Rep Counter FSM & Benchmarks).
    /// - Module 2 (AI) feeds user poses via <see cref="EvaluatePose"/> (or via MockPoseProvider during testing).
    /// - Module 4 (AR / Ghost / UI) subscribes to <see cref="OnFeedbackUpdated"/> and switches exercises/avatars
    ///   via <see cref="SetExercise(ExerciseType)"/> and <see cref="SetGhostAnimator"/>.
    /// </summary>
    public class ExerciseEvaluator : MonoBehaviour
    {
        private static readonly int ErrorPosShaderId = Shader.PropertyToID("_ErrorPos");
        private static readonly int ErrorWeightShaderId = Shader.PropertyToID("_ErrorWeight");

        [Header("Exercise Configuration")]
        [SerializeField] private ExerciseType activeExercise = ExerciseType.AirSquat;
        [Tooltip("Optional custom ExerciseConfig assets. Missing exercises fall back to built-in defaults.")]
        [SerializeField] private ExerciseConfig[] customConfigs;

        [Header("Input & Ghost References")]
        [Tooltip("Optional MockPoseProvider for standalone testing without Module 2.")]
        [SerializeField] private MockPoseProvider mockPoseProvider;
        [Tooltip("Humanoid Animator of the active Ghost Avatar (Y Bot or X Bot).")]
        [SerializeField] private Animator ghostAnimator;
        [Tooltip("Optional Ghost Overlay material (ghostOverlay.mat) to automatically highlight errors in red.")]
        [SerializeField] private Material ghostMaterial;

        [Header("Real-World Sync (Phase-Matched Evaluation — Sol. 1)")]
        [Tooltip("Compares the user against the Ghost's ideal pose at the USER's current exercise depth (0..1) instead of fixed wall-clock time.")]
        [SerializeField] private bool usePhaseMatchedEvaluation = true;
        [Tooltip("Checks Left vs Right bilateral symmetry (e.g. knees/elbows) independent of timing.")]
        [SerializeField] private bool enableBilateralSymmetryCheck = true;
        [SerializeField, Range(5f, 45f)] private float symmetryToleranceDeg = 18f;
        [Tooltip("Minimum landmark confidence required on BOTH sides to run bilateral symmetry (prevents false alerts on occluded far limbs in side-profile views).")]
        [SerializeField, Range(0.5f, 0.95f)] private float symmetryMinVisibility = 0.75f;

        [Header("Tracking & Debug Settings")]
        [SerializeField] private int jitterWindowFrames = 30;
        [Range(0.1f, 0.95f)]
        [SerializeField] private float minLandmarkVisibility = 0.5f;
        [Tooltip("Minimum landmark confidence required to trigger a red/yellow error alert (prevents false warnings on partially occluded limbs).")]
        [Range(0.5f, 0.95f)]
        [SerializeField] private float errorAlertMinVisibility = 0.65f;
        [SerializeField] private bool drawDebugGizmos = true;
        [SerializeField] private bool logRepEvents = true;

        [Header("Live Telemetry (Read-Only in Play Mode)")]
        [SerializeField] private ExerciseFeedback currentFeedback;
        [SerializeField] private RepState currentFsmState;
        [SerializeField] private float primaryJointAngleDeg;
        [SerializeField] private float lastRepAverageMatch = 100f;
        [SerializeField, Range(0f, 1f)] private float userPhase01;

        /// <summary>
        /// Published every evaluated frame for Module 4 (UI, Skeleton Visualizer, Corrective Arrow).
        /// </summary>
        public event Action<ExerciseFeedback> OnFeedbackUpdated;

        public ExerciseFeedback CurrentFeedback => currentFeedback;
        public ExerciseType ActiveExercise => activeSettings != null ? activeSettings.ExerciseType : activeExercise;
        public RepState CurrentFsmState => currentFsmState;
        public float PrimaryJointAngleDeg => primaryJointAngleDeg;
        public float LastRepAverageMatch => lastRepAverageMatch;
        public float UserPhase01 => userPhase01;
        public float GhostStartNormalizedTime => activeSettings != null ? activeSettings.GhostStartNormalizedTime : 0f;
        public float GhostPeakNormalizedTime => activeSettings != null ? activeSettings.GhostPeakNormalizedTime : 0.5f;
        public bool UsePhaseMatchedEvaluation
        {
            get => usePhaseMatchedEvaluation;
            set => usePhaseMatchedEvaluation = value;
        }

        private ExerciseRuntimeSettings activeSettings;
        private RepCounterFSM repCounter;
        private JitterTracker jitterTracker;
        private readonly ReferenceMotionLibrary referenceLibrary = new ReferenceMotionLibrary();

        private float rejectedNoticeTimer;
        private float shallowRepNoticeTimer;
        private float smoothedMatchPercent = 100f;
        private bool matchPercentInitialized;
        private float? minValidMatchPercentOverride;
        private float calibratedStandingThighRatio;
        private float calibratedStandingBodyY;
        private bool hasCalibratedStandingBodyY;
        private float lastEvaluateTime = -1f;
        private const float RejectedNoticeDurationSec = 1.8f;

        private void Awake()
        {
            jitterTracker = new JitterTracker(jitterWindowFrames);
            repCounter = new RepCounterFSM();

            ApplyExerciseSettings(ResolveSettings(activeExercise));
        }

        private void OnEnable()
        {
            if (mockPoseProvider != null)
            {
                mockPoseProvider.OnPoseUpdated += EvaluatePose;
            }
        }

        private void OnDisable()
        {
            if (mockPoseProvider != null)
            {
                mockPoseProvider.OnPoseUpdated -= EvaluatePose;
            }

            // Ensure the ghost material asset does not stay stuck red after exiting Play Mode
            ResetGhostMaterialHighlight();
        }

        private int activeSideIndex = 0;

        /// <summary>
        /// Active side index for two-sided exercises (e.g. Affondi: 0 = Destra, 1 = Sinistra).
        /// </summary>
        public int ActiveSideIndex => activeSideIndex;

        /// <summary>
        /// Switches the active exercise by enum type (uses matching custom ExerciseConfig if provided, else built-in preset).
        /// </summary>
        public void SetExercise(ExerciseType exerciseType, int sideIndex = 0)
        {
            activeExercise = exerciseType;
            activeSideIndex = sideIndex;
            ApplyExerciseSettings(ResolveSettings(exerciseType));
        }

        /// <summary>
        /// Switches the active exercise using an explicit ExerciseConfig ScriptableObject.
        /// </summary>
        public void SetExercise(ExerciseConfig config)
        {
            if (config == null)
                return;

            activeExercise = config.ExerciseType;
            ApplyExerciseSettings(config.ToRuntimeSettings());
        }

        /// <summary>
        /// Overrides the minimum postural match (%) required by RepCounterFSM to count a repetition as valid
        /// (e.g. synced from the Settings UI slider).
        /// </summary>
        public void SetMinValidMatchPercent(float minMatchPercent)
        {
            float clamped = Mathf.Clamp(minMatchPercent, 0f, 100f);
            minValidMatchPercentOverride = clamped;
            repCounter?.SetMinValidMatchPercent(clamped);
        }

        /// <summary>
        /// Assigns the reference Humanoid Animator (Y Bot / X Bot) used to bake the base exercise motion into memory.
        /// Evaluation at runtime uses the cached reference motion rather than the live Animator clock.
        /// </summary>
        public void SetGhostAnimator(Animator newGhostAnimator, Material newGhostMaterial = null)
        {
            ResetGhostMaterialHighlight();
            bool animatorChanged = ghostAnimator != newGhostAnimator;
            ghostAnimator = newGhostAnimator;

            if (newGhostMaterial != null)
            {
                ghostMaterial = newGhostMaterial;
            }

            if (animatorChanged)
            {
                referenceLibrary.Clear();
            }

            if (ghostAnimator != null && activeSettings != null)
            {
                referenceLibrary.TryGetOrBakeMotion(activeSettings.ExerciseType, ghostAnimator, activeSettings, out _, activeSideIndex);
            }
        }

        /// <summary>
        /// Resets rep count, FSM state, and jitter history for a new exercise set.
        /// </summary>
        public void ResetSession()
        {
            repCounter?.Reset();
            jitterTracker?.Reset();
            rejectedNoticeTimer = 0f;
            shallowRepNoticeTimer = 0f;
            smoothedMatchPercent = 100f;
            matchPercentInitialized = false;
            calibratedStandingThighRatio = 0f;
            calibratedStandingBodyY = 0f;
            hasCalibratedStandingBodyY = false;
            lastEvaluateTime = -1f;
            currentFsmState = repCounter != null ? repCounter.CurrentState : RepState.Start;
            lastRepAverageMatch = 100f;
            currentFeedback = ExerciseFeedback.Default(activeExercise);
            ResetGhostMaterialHighlight();
            OnFeedbackUpdated?.Invoke(currentFeedback);
        }

        /// <summary>
        /// Evaluates a single user <see cref="PoseFrame"/> against the phase-aligned reference motion saved in memory
        /// and active biomechanical rules (completely independent of on-screen Ghost Avatar timing/speed).
        /// </summary>
        public void EvaluatePose(PoseFrame userFrame)
        {
            EvaluatePose(userFrame, default);
        }

        /// <summary>
        /// Evaluates a single user <see cref="PoseFrame"/> against the phase-aligned reference motion saved in memory,
        /// optionally using camera-plane <paramref name="visualFrame"/> to compensate monocular Z-foreshortening on frontal lunges.
        /// </summary>
        public void EvaluatePose(PoseFrame userFrame, PoseFrame visualFrame)
        {
            if (activeSettings == null)
            {
                ApplyExerciseSettings(ResolveSettings(activeExercise));
            }

            // Compute actual elapsed wall-clock time since the previous evaluated AI/video frame
            // so isometric hold seconds always advance at true 1.0 real second per second regardless of AI/webcam FPS.
            float now = Time.time;
            float evalDeltaTime = (lastEvaluateTime >= 0f && (now - lastEvaluateTime) > 0f && (now - lastEvaluateTime) <= 0.5f)
                ? (now - lastEvaluateTime)
                : Time.deltaTime;
            lastEvaluateTime = now;

            if (rejectedNoticeTimer > 0f)
            {
                rejectedNoticeTimer = Mathf.Max(0f, rejectedNoticeTimer - evalDeltaTime);
            }

            if (shallowRepNoticeTimer > 0f)
            {
                shallowRepNoticeTimer = Mathf.Max(0f, shallowRepNoticeTimer - evalDeltaTime);
            }

            if (!userFrame.IsValid)
            {
                jitterTracker.Reset();
                ResetGhostMaterialHighlight();
                matchPercentInitialized = false;

                currentFeedback = ExerciseFeedback.Default(activeSettings.ExerciseType);
                currentFeedback.repCount = repCounter.RepCount;
                currentFeedback.matchPercent = 0f;
                currentFeedback.message = "Posizionati davanti alla fotocamera";

                OnFeedbackUpdated?.Invoke(currentFeedback);
                return;
            }

            // 1. Compute user's primary joint angle.
            // For Affondi, frontal monocular 3D world landmarks under-predict Z knee bend when stepping toward the camera
            // (especially when ankles are cropped at the bottom of the screen), while 2D camera-plane thigh vertical length
            // foreshortens reliably from ~1.0x torso height (standing) down to ~0.55x torso height (90° lunge).
            bool hasPrimaryAngle;
            float measuredPrimaryAngleDeg;
            float leftForeshortenedDeg = 180f;
            float rightForeshortenedDeg = 180f;
            bool hasForeshortening = false;

            if (activeSettings.ExerciseType == ExerciseType.Affondi)
            {
                // In lateral profile / 45° views, only trust the higher-confidence (camera-facing) leg's 3D Hip-Knee-Ankle
                // when its ankle is clearly inside the frame (>= 0.85), avoiding occluded far-leg or cropped-ankle artifacts.
                const float reliableAnkleVis = 0.85f;
                const float minSagittalSpreadMeters = 0.18f;
                float lSpreadX = Mathf.Abs(userFrame.GetLandmark(PoseLandmark.LeftHip).x - userFrame.GetLandmark(PoseLandmark.LeftAnkle).x);
                float rSpreadX = Mathf.Abs(userFrame.GetLandmark(PoseLandmark.RightHip).x - userFrame.GetLandmark(PoseLandmark.RightAnkle).x);

                float leftKneeDeg = 180f;
                float rightKneeDeg = 180f;
                float leftKneeConf = 0f;
                float rightKneeConf = 0f;
                bool hasLKnee = lSpreadX >= minSagittalSpreadMeters && PoseMathUtils.TryCalculateJointAngleWithConfidence(
                    in userFrame, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle,
                    out leftKneeDeg, out leftKneeConf, reliableAnkleVis);
                bool hasRKnee = rSpreadX >= minSagittalSpreadMeters && PoseMathUtils.TryCalculateJointAngleWithConfidence(
                    in userFrame, PoseLandmark.RightHip, PoseLandmark.RightKnee, PoseLandmark.RightAnkle,
                    out rightKneeDeg, out rightKneeConf, reliableAnkleVis);

                float bestFlexionDeg = float.MaxValue;
                if (hasLKnee && hasRKnee)
                {
                    // Prefer the clearly camera-facing leg if one has significantly higher confidence
                    if (leftKneeConf > rightKneeConf + 0.06f)
                        bestFlexionDeg = leftKneeDeg;
                    else if (rightKneeConf > leftKneeConf + 0.06f)
                        bestFlexionDeg = rightKneeDeg;
                    else
                        bestFlexionDeg = Mathf.Min(leftKneeDeg, rightKneeDeg);
                }
                else if (hasLKnee)
                {
                    bestFlexionDeg = leftKneeDeg;
                }
                else if (hasRKnee)
                {
                    bestFlexionDeg = rightKneeDeg;
                }

                bool torsoUpright = true;
                if (PoseMathUtils.TryGetMidHip(in userFrame, out Vector3 mHip, minLandmarkVisibility))
                {
                    bool hasLS = userFrame.GetVisibility(PoseLandmark.LeftShoulder) >= minLandmarkVisibility;
                    bool hasRS = userFrame.GetVisibility(PoseLandmark.RightShoulder) >= minLandmarkVisibility;
                    if (hasLS || hasRS)
                    {
                        Vector3 mShoulder = (hasLS && hasRS)
                            ? (userFrame.GetLandmark(PoseLandmark.LeftShoulder) + userFrame.GetLandmark(PoseLandmark.RightShoulder)) * 0.5f
                            : (hasLS ? userFrame.GetLandmark(PoseLandmark.LeftShoulder) : userFrame.GetLandmark(PoseLandmark.RightShoulder));
                        Vector3 spineVec = mShoulder - mHip;
                        if (spineVec.sqrMagnitude > 0.01f)
                        {
                            torsoUpright = Mathf.Abs(Vector3.Dot(spineVec.normalized, Vector3.up)) >= 0.78f;
                        }
                    }
                }

                if (torsoUpright)
                {
                    // Auto-calibrated camera-plane thigh foreshortening + vertical center-of-mass drop
                    // (perspective magnification when stepping toward the camera enlarges the front thigh, while shoulders & hips drop by ~25-35% of torso height)
                    PoseFrame projFrame = visualFrame.IsValid ? visualFrame : userFrame;
                    if (TryComputeFrontalLungeForeshortening(
                            in projFrame,
                            minLandmarkVisibility,
                            ref calibratedStandingThighRatio,
                            ref calibratedStandingBodyY,
                            ref hasCalibratedStandingBodyY,
                            out leftForeshortenedDeg,
                            out rightForeshortenedDeg))
                    {
                        hasForeshortening = true;
                        bestFlexionDeg = Mathf.Min(bestFlexionDeg, Mathf.Min(leftForeshortenedDeg, rightForeshortenedDeg));
                    }
                }

                if (bestFlexionDeg < float.MaxValue)
                {
                    measuredPrimaryAngleDeg = bestFlexionDeg;
                    hasPrimaryAngle = true;
                }
                else
                {
                    measuredPrimaryAngleDeg = primaryJointAngleDeg;
                    hasPrimaryAngle = false;
                }
            }
            else
            {
                hasPrimaryAngle = PoseMathUtils.TryCalculateBilateralPrimaryAngle(
                    in userFrame,
                    activeSettings.PrimaryJointA,
                    activeSettings.PrimaryJointB,
                    activeSettings.PrimaryJointC,
                    out measuredPrimaryAngleDeg,
                    minLandmarkVisibility,
                    activeSettings.IsBilateral);
            }

            if (hasPrimaryAngle)
            {
                primaryJointAngleDeg = measuredPrimaryAngleDeg;
            }

            // Smooth normalized phase [0 = Start .. 1 = Peak] over the full motion range (used for Digital Twin Ghost Sync)
            if (hasPrimaryAngle && !activeSettings.IsHoldExercise)
            {
                userPhase01 = Mathf.Clamp01(Mathf.InverseLerp(
                    activeSettings.PhaseStartAngleDeg,
                    activeSettings.PhasePeakAngleDeg,
                    primaryJointAngleDeg));
            }
            else if (activeSettings.IsHoldExercise)
            {
                userPhase01 = 1f;
            }

            // 2. Query the cached 48-sample base motion in memory at the user's CURRENT movement phase (speed-independent!)
            ReferenceExerciseMotion refMotion = null;
            bool hasRefMotion = usePhaseMatchedEvaluation && referenceLibrary.TryGetOrBakeMotion(
                activeSettings.ExerciseType,
                ghostAnimator,
                activeSettings,
                out refMotion,
                activeSideIndex);

            bool isAffondi = activeSettings.ExerciseType == ExerciseType.Affondi;

            ReferencePoseSample refSample = default;
            bool hasPhaseSample = hasRefMotion &&
                                  referenceLibrary.TryFindBestPhaseSample(
                                      refMotion,
                                      primaryJointAngleDeg,
                                      in userFrame,
                                      minLandmarkVisibility,
                                      out refSample,
                                      out _,
                                      allowMirrorMatch: isAffondi);

            // 3. Confidence-weighted, torso-normalized, yaw-aligned 3D trajectory deviation on exercise-specific TrackedJoints
            float meanDeviationMm = 0f;
            PoseLandmark worstSpatialJoint = activeSettings.PrimaryJointB;
            Vector3 worstCorrectionDir = Vector3.zero;
            float worstSpatialDevMm = 0f;
            bool matchedMirrored = false;

            if (hasPhaseSample)
            {
                meanDeviationMm = referenceLibrary.ComputePhaseDeviationMm(
                    in userFrame,
                    in refSample,
                    activeSettings.TrackedJoints,
                    minLandmarkVisibility,
                    out worstSpatialJoint,
                    out worstCorrectionDir,
                    out worstSpatialDevMm,
                    out matchedMirrored,
                    errorAlertMinVisibility,
                    allowMirrorMatch: isAffondi);
            }

            bool hasSpatialViolation = hasPhaseSample && worstSpatialDevMm > activeSettings.JointDeviationToleranceMm;

            // 4. Evaluate all biomechanical angle rules in parallel (confidence-weighted by vis^4)
            float weightedAngleErrorSum = 0f;
            float totalAngleWeight = 0f;
            bool hasAngleViolation = false;
            float worstAngleExcess = 0f;
            PoseLandmark worstAngleJoint = activeSettings.PrimaryJointB;
            string angleErrorMessage = string.Empty;
            float reqAlertVis = Mathf.Max(minLandmarkVisibility, errorAlertMinVisibility);

            var rules = activeSettings.AngleRules;
            for (int i = 0; i < rules.Count; i++)
            {
                AngleRule rule = rules[i];

                // In frontal Affondi with feet cropped or Z-occluded behind the body, BlazePose world3D cannot observe
                // the back shin bending backward in +Z and reports ~160° on the rear knee even in a deep 90/90 lunge.
                // Only run raw 3D Hip-Knee-Ankle angle checks on Affondi when seen from a lateral profile with high ankle confidence.
                if (isAffondi && (rule.JointB == PoseLandmark.LeftKnee || rule.JointB == PoseLandmark.RightKnee))
                {
                    float ankleVis = userFrame.GetVisibility(rule.JointC);
                    float sagittalSpreadX = Mathf.Abs(userFrame.GetLandmark(rule.JointA).x - userFrame.GetLandmark(rule.JointC).x);
                    if (ankleVis < 0.85f || sagittalSpreadX < 0.16f)
                    {
                        continue;
                    }
                }

                if (!PoseMathUtils.TryCalculateJointAngleWithConfidence(
                        in userFrame, rule.JointA, rule.JointB, rule.JointC,
                        out float userAngle, out float ruleConf, minLandmarkVisibility))
                {
                    continue;
                }

                PoseLandmark refA = matchedMirrored ? PoseMathUtils.GetMirroredLandmark(rule.JointA) : rule.JointA;
                PoseLandmark refB = matchedMirrored ? PoseMathUtils.GetMirroredLandmark(rule.JointB) : rule.JointB;
                PoseLandmark refC = matchedMirrored ? PoseMathUtils.GetMirroredLandmark(rule.JointC) : rule.JointC;

                float referenceAngle;
                if (hasPhaseSample && PoseMathUtils.TryCalculateJointAngle(
                        in refSample.canonicalFrame, refA, refB, refC,
                        out float cachedPhaseAngle, 0.4f))
                {
                    referenceAngle = cachedPhaseAngle;
                }
                else
                {
                    float startAngle = activeSettings.IsHoldExercise ? rule.FallbackTargetDeg : 172f;
                    referenceAngle = Mathf.Lerp(startAngle, rule.FallbackTargetDeg, userPhase01);
                }

                float errorDeg = Mathf.Abs(userAngle - referenceAngle);
                float w = ruleConf * ruleConf * ruleConf * ruleConf; // vis^4 emphasizes clear camera-facing limbs
                weightedAngleErrorSum += w * errorDeg;
                totalAngleWeight += w;

                // Only trigger visual error alerts on reliably visible joints
                if (ruleConf >= reqAlertVis)
                {
                    float excess = errorDeg - rule.ToleranceDeg;
                    if (excess > worstAngleExcess)
                    {
                        worstAngleExcess = excess;
                        hasAngleViolation = true;
                        worstAngleJoint = rule.JointB;
                        angleErrorMessage = rule.ErrorMessage;
                    }
                }
            }

            // Additional clinical check: torso forward lean during Affondi (gravity-relative, independent of which leg is forward)
            if (isAffondi && PoseMathUtils.TryGetMidHip(in userFrame, out Vector3 affMidHip, minLandmarkVisibility))
            {
                bool hasLS = userFrame.GetVisibility(PoseLandmark.LeftShoulder) >= reqAlertVis;
                bool hasRS = userFrame.GetVisibility(PoseLandmark.RightShoulder) >= reqAlertVis;
                if (hasLS || hasRS)
                {
                    Vector3 affMidShoulder = (hasLS && hasRS)
                        ? (userFrame.GetLandmark(PoseLandmark.LeftShoulder) + userFrame.GetLandmark(PoseLandmark.RightShoulder)) * 0.5f
                        : (hasLS ? userFrame.GetLandmark(PoseLandmark.LeftShoulder) : userFrame.GetLandmark(PoseLandmark.RightShoulder));
                    Vector3 affSpine = affMidShoulder - affMidHip;
                    if (affSpine.sqrMagnitude > 0.01f)
                    {
                        float trunkTiltDeg = Vector3.Angle(affSpine, Vector3.up);
                        const float maxAllowedTrunkTiltDeg = 28f;
                        if (trunkTiltDeg > maxAllowedTrunkTiltDeg)
                        {
                            float tiltExcess = trunkTiltDeg - maxAllowedTrunkTiltDeg;
                            weightedAngleErrorSum += trunkTiltDeg;
                            totalAngleWeight += 1f;
                            if (tiltExcess > worstAngleExcess)
                            {
                                worstAngleExcess = tiltExcess;
                                hasAngleViolation = true;
                                worstAngleJoint = hasLS ? PoseLandmark.LeftShoulder : PoseLandmark.RightShoulder;
                                angleErrorMessage = "Mantieni il busto eretto durante l'affondo!";
                            }
                        }
                    }
                }
            }

            // Determine whether the user is facing mostly frontally (shoulder span in screen X >= 0.24m).
            // At 45° oblique or 90° side profile, the far-side limbs are partially occluded behind the torso,
            // so bilateral symmetry and frontal knee valgus checks must be skipped to prevent false errors.
            bool isFrontalCameraView = true;
            if (userFrame.GetVisibility(PoseLandmark.LeftShoulder) >= minLandmarkVisibility &&
                userFrame.GetVisibility(PoseLandmark.RightShoulder) >= minLandmarkVisibility)
            {
                float shoulderSpanX = Mathf.Abs(
                    userFrame.GetLandmark(PoseLandmark.LeftShoulder).x -
                    userFrame.GetLandmark(PoseLandmark.RightShoulder).x);
                isFrontalCameraView = shoulderSpanX >= 0.24f;
            }

            // Optional data-driven bilateral symmetry check (only in frontal view, and skip unilateral exercises like Affondi)
            if (enableBilateralSymmetryCheck &&
                isFrontalCameraView &&
                activeSettings.ExerciseType != ExerciseType.Affondi &&
                TryEvaluateSymmetryError(
                    in userFrame, out float symErrorDeg, out float symConf, out PoseLandmark symJoint, out string symMessage))
            {
                float symW = symConf * symConf * symConf * symConf;
                weightedAngleErrorSum += symW * symErrorDeg;
                totalAngleWeight += symW;

                float symExcess = symErrorDeg - symmetryToleranceDeg;
                if (symExcess > worstAngleExcess)
                {
                    worstAngleExcess = symExcess;
                    hasAngleViolation = true;
                    worstAngleJoint = symJoint;
                    angleErrorMessage = symMessage;
                }
            }

            // Additional clinical check: frontal-plane knee valgus during Squat / Snatch (frontal camera views only)
            bool hasValgusViolation = false;
            PoseLandmark valgusKnee = PoseLandmark.LeftKnee;
            Vector3 valgusOutwardDir = Vector3.zero;
            if (isFrontalCameraView &&
                (activeSettings.ExerciseType == ExerciseType.AirSquat || activeSettings.ExerciseType == ExerciseType.Snatch) &&
                hasPrimaryAngle &&
                PoseMathUtils.TryDetectKneeValgus(in userFrame, primaryJointAngleDeg, out valgusKnee, out valgusOutwardDir, minLandmarkVisibility))
            {
                hasValgusViolation = true;
                weightedAngleErrorSum += 22f;
                totalAngleWeight += 1f;
            }

            float meanAngleErrorDeg = totalAngleWeight > 1e-5f ? weightedAngleErrorSum / totalAngleWeight : 0f;

            // 4b. Gravity-relative body orientation check (prevents e.g. standing Squat from scoring high on Push-Up/Plank)
            bool hasOrientationViolation = CheckBodyOrientationViolation(
                in userFrame,
                activeSettings.ExerciseType,
                minLandmarkVisibility,
                out string orientationMessage);

            // 5. Overall postural match score (0..100%) smoothed against single-frame camera jitter
            float rawMatchPercent = hasOrientationViolation
                ? 8f
                : PoseMathUtils.ComputeMatchPercent(
                    meanDeviationMm,
                    meanAngleErrorDeg,
                    hasPhaseSample,
                    activeSettings.MaxDeviationMm,
                    activeSettings.MaxAngleErrorDeg);

            if (!matchPercentInitialized)
            {
                smoothedMatchPercent = rawMatchPercent;
                matchPercentInitialized = true;
            }
            else
            {
                smoothedMatchPercent = Mathf.Lerp(smoothedMatchPercent, rawMatchPercent, 0.28f);
            }

            float matchPercent = smoothedMatchPercent;
            float spatialJitterMm = jitterTracker.Update(in userFrame, minLandmarkVisibility);

            // 6. Advance RepCounterFSM using bilateral primary joint angle (paused while in wrong body orientation)
            if ((hasPrimaryAngle || activeSettings.IsHoldExercise) && !hasOrientationViolation)
            {
                repCounter.Update(primaryJointAngleDeg, matchPercent, evalDeltaTime);
                currentFsmState = repCounter.CurrentState;
                lastRepAverageMatch = repCounter.LastRepAverageMatch;

                if (repCounter.RepJustCompleted && logRepEvents)
                {
                    Debug.Log($"[ExerciseEvaluator] {activeSettings.ExerciseType} — Rep #{repCounter.RepCount} VALIDA (mediana {lastRepAverageMatch:F1}%)");
                }
                else if (repCounter.RepJustRejected)
                {
                    rejectedNoticeTimer = RejectedNoticeDurationSec;
                    if (logRepEvents)
                    {
                        Debug.LogWarning($"[ExerciseEvaluator] {activeSettings.ExerciseType} — Rep SCARTATA (mediana {lastRepAverageMatch:F1}% < {repCounter.MinValidMatchPercent:F0}%)");
                    }
                }
                else if (repCounter.ShallowRepJustDetected)
                {
                    shallowRepNoticeTimer = RejectedNoticeDurationSec;
                }
            }

            // 7. Determine primary error joint, world position, correction direction, and user message
            bool hasError = hasOrientationViolation || hasValgusViolation || hasAngleViolation || hasSpatialViolation;
            PoseLandmark errorJoint;
            Vector3 correctionDir = Vector3.zero;

            if (hasOrientationViolation)
            {
                errorJoint = PoseLandmark.LeftHip;
                correctionDir = (activeSettings.ExerciseType == ExerciseType.PushUp
                              || activeSettings.ExerciseType == ExerciseType.Plank
                              || activeSettings.ExerciseType == ExerciseType.ChildPose
                              || activeSettings.ExerciseType == ExerciseType.GluteBridge
                              || activeSettings.ExerciseType == ExerciseType.KneesToChest)
                    ? Vector3.down
                    : Vector3.up;
            }
            else if (hasValgusViolation)
            {
                errorJoint = valgusKnee;
                correctionDir = valgusOutwardDir;
            }
            else if (hasAngleViolation)
            {
                errorJoint = worstAngleJoint;
                if (hasPhaseSample)
                {
                    correctionDir = referenceLibrary.GetWorldCorrectionForJoint(in userFrame, in refSample, errorJoint, minLandmarkVisibility);
                }
                if (correctionDir.sqrMagnitude < 1e-6f)
                {
                    correctionDir = worstCorrectionDir;
                }
            }
            else
            {
                errorJoint = worstSpatialJoint;
                correctionDir = worstCorrectionDir;
            }

            Vector3 errorUserWorldPos = userFrame.GetLandmark(errorJoint);

            string feedbackMessage;
            if (hasOrientationViolation)
            {
                feedbackMessage = orientationMessage;
            }
            else if (hasValgusViolation)
            {
                feedbackMessage = "Non chiudere le ginocchia verso l'interno!";
            }
            else if (hasAngleViolation && !string.IsNullOrEmpty(angleErrorMessage))
            {
                feedbackMessage = angleErrorMessage;
            }
            else if (hasSpatialViolation)
            {
                feedbackMessage = $"Controlla la posizione di {FormatJointItalian(errorJoint)}!";
            }
            else if (rejectedNoticeTimer > 0f)
            {
                feedbackMessage = $"Ripetizione non valida: cura la postura ({lastRepAverageMatch:F0}%)";
            }
            else if (shallowRepNoticeTimer > 0f)
            {
                feedbackMessage = GetShallowRepCue(activeSettings.ExerciseType);
            }
            else
            {
                feedbackMessage = "Ottima postura!";
            }

            // 8. Update optional Ghost Overlay shader highlight if assigned
            UpdateGhostMaterialHighlight(hasError, errorUserWorldPos);

            // 9. Package and publish ExerciseFeedback
            currentFeedback = new ExerciseFeedback
            {
                exercise = activeSettings.ExerciseType,
                repCount = repCounter.RepCount,
                matchPercent = matchPercent,
                meanDeviationMm = meanDeviationMm,
                meanAngleErrorDeg = meanAngleErrorDeg,
                spatialJitterMm = spatialJitterMm,
                hasError = hasError,
                errorJoint = errorJoint,
                errorWorldPos = errorUserWorldPos,
                correctionDir = correctionDir,
                message = feedbackMessage
            };

            OnFeedbackUpdated?.Invoke(currentFeedback);
        }

        private ExerciseRuntimeSettings ResolveSettings(ExerciseType type)
        {
            if (customConfigs != null)
            {
                for (int i = 0; i < customConfigs.Length; i++)
                {
                    if (customConfigs[i] != null && customConfigs[i].ExerciseType == type)
                    {
                        return customConfigs[i].ToRuntimeSettings();
                    }
                }
            }

            return ExerciseConfig.CreateDefaultSettings(type);
        }

        private void ApplyExerciseSettings(ExerciseRuntimeSettings settings)
        {
            activeSettings = settings;
            float effectiveMinMatch = minValidMatchPercentOverride ?? settings.MinValidMatchPercent;
            repCounter.Configure(
                settings.StartThresholdDeg,
                settings.PeakThresholdDeg,
                effectiveMinMatch,
                settings.IsHoldExercise,
                settings.InvertDirection);

            if (ghostAnimator != null)
            {
                referenceLibrary.TryGetOrBakeMotion(settings.ExerciseType, ghostAnimator, settings, out _, activeSideIndex);
            }

            jitterTracker.Reset();
            userPhase01 = 0f;
            rejectedNoticeTimer = 0f;
            shallowRepNoticeTimer = 0f;
            smoothedMatchPercent = 100f;
            matchPercentInitialized = false;
            currentFsmState = repCounter.CurrentState;
            lastRepAverageMatch = 100f;
            currentFeedback = ExerciseFeedback.Default(settings.ExerciseType);
            ResetGhostMaterialHighlight();
        }

        private bool TryEvaluateSymmetryError(
            in PoseFrame userFrame,
            out float diffDeg,
            out float minConf,
            out PoseLandmark joint,
            out string message)
        {
            diffDeg = 0f;
            minConf = 0f;
            joint = activeSettings.PrimaryJointB;
            message = string.Empty;

            if (!activeSettings.IsBilateral)
                return false;

            bool checkArms = activeSettings.PrimaryJointB == PoseLandmark.LeftElbow ||
                             activeSettings.PrimaryJointB == PoseLandmark.RightElbow;

            PoseLandmark lA = checkArms ? PoseLandmark.LeftShoulder : PoseLandmark.LeftHip;
            PoseLandmark lB = checkArms ? PoseLandmark.LeftElbow : PoseLandmark.LeftKnee;
            PoseLandmark lC = checkArms ? PoseLandmark.LeftWrist : PoseLandmark.LeftAnkle;
            PoseLandmark rA = checkArms ? PoseLandmark.RightShoulder : PoseLandmark.RightHip;
            PoseLandmark rB = checkArms ? PoseLandmark.RightElbow : PoseLandmark.RightKnee;
            PoseLandmark rC = checkArms ? PoseLandmark.RightWrist : PoseLandmark.RightAnkle;

            float reqVis = Mathf.Max(minLandmarkVisibility, symmetryMinVisibility);
            if (!PoseMathUtils.TryCalculateJointAngleWithConfidence(in userFrame, lA, lB, lC, out float leftAngle, out float leftConf, reqVis) ||
                !PoseMathUtils.TryCalculateJointAngleWithConfidence(in userFrame, rA, rB, rC, out float rightAngle, out float rightConf, reqVis))
            {
                return false;
            }

            minConf = Mathf.Min(leftConf, rightConf);
            diffDeg = Mathf.Abs(leftAngle - rightAngle);
            joint = leftAngle < rightAngle ? lB : rB;
            message = checkArms
                ? "Mantieni entrambe le braccia simmetriche!"
                : "Mantieni entrambe le ginocchia simmetriche!";
            return true;
        }

        private void UpdateGhostMaterialHighlight(bool hasError, Vector3 worldPos)
        {
            if (ghostMaterial == null)
                return;

            if (hasError)
            {
                ghostMaterial.SetVector(ErrorPosShaderId, worldPos);
                ghostMaterial.SetFloat(ErrorWeightShaderId, 1f);
            }
            else
            {
                ghostMaterial.SetFloat(ErrorWeightShaderId, 0f);
            }
        }

        /// <summary>
        /// Estimates left and right leg flexion angles from camera-plane vertical thigh foreshortening
        /// normalized against the user's own standing thigh-to-torso vertical ratio (~1.15-1.25x in BlazePose 2D).
        /// Stepping forward into a frontal lunge foreshortens the front thigh to ~60% of its standing vertical span (~95°).
        /// </summary>
        private static bool TryComputeFrontalLungeForeshortening(
            in PoseFrame projFrame,
            float minVis,
            ref float standingThighRatio,
            ref float standingBodyY,
            ref bool hasStandingBodyY,
            out float leftFlexionDeg,
            out float rightFlexionDeg)
        {
            leftFlexionDeg = 180f;
            rightFlexionDeg = 180f;

            if (!projFrame.IsValid)
                return false;

            bool hasLS = projFrame.GetVisibility(PoseLandmark.LeftShoulder) >= minVis;
            bool hasRS = projFrame.GetVisibility(PoseLandmark.RightShoulder) >= minVis;
            bool hasLH = projFrame.GetVisibility(PoseLandmark.LeftHip) >= minVis;
            bool hasRH = projFrame.GetVisibility(PoseLandmark.RightHip) >= minVis;

            if ((!hasLS && !hasRS) || (!hasLH && !hasRH))
                return false;

            float shoulderY = (hasLS && hasRS)
                ? (projFrame.GetLandmark(PoseLandmark.LeftShoulder).y + projFrame.GetLandmark(PoseLandmark.RightShoulder).y) * 0.5f
                : (hasLS ? projFrame.GetLandmark(PoseLandmark.LeftShoulder).y : projFrame.GetLandmark(PoseLandmark.RightShoulder).y);

            float hipY = (hasLH && hasRH)
                ? (projFrame.GetLandmark(PoseLandmark.LeftHip).y + projFrame.GetLandmark(PoseLandmark.RightHip).y) * 0.5f
                : (hasLH ? projFrame.GetLandmark(PoseLandmark.LeftHip).y : projFrame.GetLandmark(PoseLandmark.RightHip).y);

            float torsoSpanY = shoulderY - hipY;
            if (torsoSpanY <= 1e-4f)
                return false;

            // Track vertical center-of-mass (mid-torso Y) relative to torso height:
            // When lunging down, the upright torso drops downward on screen by ~0.20-0.38x torsoSpanY.
            float bodyCenterY = (shoulderY + hipY) * 0.5f;
            if (!hasStandingBodyY)
            {
                standingBodyY = bodyCenterY;
                hasStandingBodyY = true;
            }
            else if (bodyCenterY > standingBodyY)
            {
                // Quickly lock onto the user's highest upright standing height
                standingBodyY = Mathf.Lerp(standingBodyY, bodyCenterY, 0.45f);
            }
            else
            {
                // Very slow drift (~2%/sec at 60fps) so slight camera movement adapts without losing lunge depth
                standingBodyY = Mathf.Lerp(standingBodyY, bodyCenterY, 0.0005f);
            }

            float bodyDropNormalized = Mathf.Max(0f, (standingBodyY - bodyCenterY) / torsoSpanY);
            float dropFlexionDeg = Mathf.Lerp(92f, 172f, 1f - Mathf.InverseLerp(0.06f, 0.28f, bodyDropNormalized));

            bool gotL = false;
            bool gotR = false;
            float lRatio = 0f;
            float rRatio = 0f;
            float kneeVisReq = Mathf.Min(minVis, 0.40f);

            if (hasLH && projFrame.GetVisibility(PoseLandmark.LeftKnee) >= kneeVisReq)
            {
                float lThighY = Mathf.Max(0f, projFrame.GetLandmark(PoseLandmark.LeftHip).y - projFrame.GetLandmark(PoseLandmark.LeftKnee).y);
                lRatio = lThighY / torsoSpanY;
                gotL = true;
            }

            if (hasRH && projFrame.GetVisibility(PoseLandmark.RightKnee) >= kneeVisReq)
            {
                float rThighY = Mathf.Max(0f, projFrame.GetLandmark(PoseLandmark.RightHip).y - projFrame.GetLandmark(PoseLandmark.RightKnee).y);
                rRatio = rThighY / torsoSpanY;
                gotR = true;
            }

            if (!gotL && !gotR)
            {
                leftFlexionDeg = dropFlexionDeg;
                rightFlexionDeg = dropFlexionDeg;
                return true;
            }

            float minLegRatio = (gotL && gotR) ? Mathf.Min(lRatio, rRatio) : (gotL ? lRatio : rRatio);
            float maxLegRatio = (gotL && gotR) ? Mathf.Max(lRatio, rRatio) : minLegRatio;

            if (standingThighRatio <= 0.01f)
            {
                standingThighRatio = Mathf.Clamp(maxLegRatio, 0.65f, 1.35f);
            }
            else
            {
                if (minLegRatio > standingThighRatio)
                {
                    standingThighRatio = Mathf.Lerp(standingThighRatio, Mathf.Clamp(minLegRatio, 0.65f, 1.35f), 0.35f);
                }
                else if (gotL && gotR && Mathf.Abs(lRatio - rRatio) < 0.08f && bodyDropNormalized < 0.05f)
                {
                    float avgSymmetric = (lRatio + rRatio) * 0.5f;
                    standingThighRatio = Mathf.Lerp(standingThighRatio, Mathf.Clamp(avgSymmetric, 0.65f, 1.35f), 0.12f);
                }
            }

            float refStanding = Mathf.Max(0.50f, standingThighRatio);

            if (gotL)
            {
                float normL = lRatio / refStanding;
                float thighDegL = Mathf.Lerp(92f, 172f, Mathf.InverseLerp(0.70f, 0.90f, normL));
                leftFlexionDeg = Mathf.Min(thighDegL, dropFlexionDeg);
            }
            else
            {
                leftFlexionDeg = dropFlexionDeg;
            }

            if (gotR)
            {
                float normR = rRatio / refStanding;
                float thighDegR = Mathf.Lerp(92f, 172f, Mathf.InverseLerp(0.70f, 0.90f, normR));
                rightFlexionDeg = Mathf.Min(thighDegR, dropFlexionDeg);
            }
            else
            {
                rightFlexionDeg = dropFlexionDeg;
            }

            return true;
        }

        private static bool CheckBodyOrientationViolation(
            in PoseFrame userFrame,
            ExerciseType exercise,
            float minVisibility,
            out string message)
        {
            message = string.Empty;

            bool requiresHorizontal = exercise == ExerciseType.PushUp
                                   || exercise == ExerciseType.Plank
                                   || exercise == ExerciseType.ChildPose
                                   || exercise == ExerciseType.GluteBridge
                                   || exercise == ExerciseType.KneesToChest;
            bool requiresUpright = exercise == ExerciseType.AirSquat
                                || exercise == ExerciseType.KettlebellSwing
                                || exercise == ExerciseType.Snatch
                                || exercise == ExerciseType.Affondi;

            if (!requiresHorizontal && !requiresUpright)
                return false;

            if (!PoseMathUtils.TryGetMidHip(in userFrame, out Vector3 midHip, minVisibility))
                return false;

            bool hasLS = userFrame.GetVisibility(PoseLandmark.LeftShoulder) >= minVisibility;
            bool hasRS = userFrame.GetVisibility(PoseLandmark.RightShoulder) >= minVisibility;
            Vector3 midShoulder;
            if (hasLS && hasRS)
                midShoulder = (userFrame.GetLandmark(PoseLandmark.LeftShoulder) + userFrame.GetLandmark(PoseLandmark.RightShoulder)) * 0.5f;
            else if (hasLS)
                midShoulder = userFrame.GetLandmark(PoseLandmark.LeftShoulder);
            else if (hasRS)
                midShoulder = userFrame.GetLandmark(PoseLandmark.RightShoulder);
            else
                return false;

            Vector3 spine = midShoulder - midHip;
            if (spine.sqrMagnitude < 0.01f)
                return false;

            float verticality = Mathf.Abs(Vector3.Dot(spine.normalized, Vector3.up));

            if (requiresHorizontal && verticality > 0.72f)
            {
                message = "Mettiti a terra in posizione orizzontale!";
                return true;
            }

            if (requiresUpright && verticality < 0.32f)
            {
                message = "Mettiti in piedi per questo esercizio!";
                return true;
            }

            return false;
        }

        private static string GetShallowRepCue(ExerciseType exercise)
        {
            switch (exercise)
            {
                case ExerciseType.AirSquat:        return "Scendi un po' di più per completare lo squat!";
                case ExerciseType.PushUp:          return "Piega un po' di più le braccia nella discesa!";
                case ExerciseType.Situps:          return "Solleva un po' di più il busto verso le ginocchia!";
                case ExerciseType.KettlebellSwing: return "Estendi completamente le anche in chiusura!";
                case ExerciseType.Snatch:          return "Completa l'accosciata e la distensione!";
                case ExerciseType.Affondi:         return "Scendi un po' di più con il ginocchio per completare l'affondo!";
                default:                           return "Completa tutta l'escursione del movimento!";
            }
        }

        private static string FormatJointItalian(PoseLandmark joint)
        {
            switch (joint)
            {
                case PoseLandmark.LeftShoulder:  return "spalla sinistra";
                case PoseLandmark.RightShoulder: return "spalla destra";
                case PoseLandmark.LeftElbow:     return "gomito sinistro";
                case PoseLandmark.RightElbow:    return "gomito destro";
                case PoseLandmark.LeftWrist:     return "polso sinistro";
                case PoseLandmark.RightWrist:    return "polso destro";
                case PoseLandmark.LeftHip:       return "anca sinistra";
                case PoseLandmark.RightHip:      return "anca destra";
                case PoseLandmark.LeftKnee:      return "ginocchio sinistro";
                case PoseLandmark.RightKnee:     return "ginocchio destro";
                case PoseLandmark.LeftAnkle:     return "caviglia sinistra";
                case PoseLandmark.RightAnkle:    return "caviglia destra";
                default:                         return joint.ToString();
            }
        }

        private void ResetGhostMaterialHighlight()
        {
            if (ghostMaterial != null)
            {
                ghostMaterial.SetFloat(ErrorWeightShaderId, 0f);
            }
        }

        private void OnDrawGizmos()
        {
            if (!drawDebugGizmos || !currentFeedback.hasError)
                return;

            // Red sphere on the user's joint out of tolerance
            Gizmos.color = Color.red;
            Gizmos.DrawSphere(currentFeedback.errorWorldPos, 0.055f);

            // Yellow correction vector arrow pointing toward ideal posture
            if (currentFeedback.correctionDir.sqrMagnitude > 0.001f)
            {
                Vector3 end = currentFeedback.errorWorldPos + currentFeedback.correctionDir * 0.35f;
                Gizmos.color = Color.yellow;
                Gizmos.DrawLine(currentFeedback.errorWorldPos, end);
                Gizmos.DrawSphere(end, 0.025f);
            }
        }
    }
}
