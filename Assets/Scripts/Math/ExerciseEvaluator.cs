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

        [Header("Tracking & Debug Settings")]
        [SerializeField] private int jitterWindowFrames = 30;
        [Range(0.1f, 0.95f)]
        [SerializeField] private float minLandmarkVisibility = 0.5f;
        [SerializeField] private bool drawDebugGizmos = true;
        [SerializeField] private bool logRepEvents = true;

        [Header("Live Telemetry (Read-Only in Play Mode)")]
        [SerializeField] private ExerciseFeedback currentFeedback;
        [SerializeField] private RepState currentFsmState;
        [SerializeField] private float primaryJointAngleDeg;
        [SerializeField] private float lastRepAverageMatch = 100f;

        /// <summary>
        /// Published every evaluated frame for Module 4 (UI, Skeleton Visualizer, Corrective Arrow).
        /// </summary>
        public event Action<ExerciseFeedback> OnFeedbackUpdated;

        public ExerciseFeedback CurrentFeedback => currentFeedback;
        public RepState CurrentFsmState => currentFsmState;
        public float PrimaryJointAngleDeg => primaryJointAngleDeg;
        public float LastRepAverageMatch => lastRepAverageMatch;

        private ExerciseRuntimeSettings activeSettings;
        private RepCounterFSM repCounter;
        private JitterTracker jitterTracker;
        private readonly ReferenceMotionLibrary referenceLibrary = new ReferenceMotionLibrary();

        private float rejectedNoticeTimer;
        private float shallowRepNoticeTimer;
        private float smoothedMatchPercent = 100f;
        private bool matchPercentInitialized;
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

        /// <summary>
        /// Switches the active exercise by enum type (uses matching custom ExerciseConfig if provided, else built-in preset).
        /// </summary>
        public void SetExercise(ExerciseType exerciseType)
        {
            activeExercise = exerciseType;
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
                referenceLibrary.TryGetOrBakeMotion(activeSettings.ExerciseType, ghostAnimator, activeSettings, out _);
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
            if (activeSettings == null)
            {
                ApplyExerciseSettings(ResolveSettings(activeExercise));
            }

            if (rejectedNoticeTimer > 0f)
            {
                rejectedNoticeTimer = Mathf.Max(0f, rejectedNoticeTimer - Time.deltaTime);
            }

            if (shallowRepNoticeTimer > 0f)
            {
                shallowRepNoticeTimer = Mathf.Max(0f, shallowRepNoticeTimer - Time.deltaTime);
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

            // 1. Compute user's bilateral primary joint angle (works frontally and from left/right profile)
            bool hasPrimaryAngle = PoseMathUtils.TryCalculateBilateralPrimaryAngle(
                in userFrame,
                activeSettings.PrimaryJointA,
                activeSettings.PrimaryJointB,
                activeSettings.PrimaryJointC,
                out float measuredPrimaryAngleDeg,
                minLandmarkVisibility);

            if (hasPrimaryAngle)
            {
                primaryJointAngleDeg = measuredPrimaryAngleDeg;
            }

            // 2. Query the cached base motion in memory at the user's CURRENT movement phase (speed-independent!)
            bool hasRefMotion = referenceLibrary.TryGetOrBakeMotion(
                activeSettings.ExerciseType,
                ghostAnimator,
                activeSettings,
                out ReferenceExerciseMotion refMotion);

            ReferencePoseSample refSample = default;
            bool hasPhaseSample = hasRefMotion &&
                                  referenceLibrary.TryFindBestPhaseSample(
                                      refMotion,
                                      primaryJointAngleDeg,
                                      in userFrame,
                                      minLandmarkVisibility,
                                      out refSample,
                                      out _);

            // Normalized phase [0 = Start .. 1 = Peak] used as clean fallback if no Animator exists in scene
            float phaseSpan = Mathf.Max(5f, Mathf.Abs(activeSettings.StartThresholdDeg - activeSettings.PeakThresholdDeg));
            float phase01 = activeSettings.IsHoldExercise
                ? 1f
                : (activeSettings.InvertDirection
                    ? Mathf.Clamp01((primaryJointAngleDeg - activeSettings.StartThresholdDeg) / phaseSpan)
                    : Mathf.Clamp01((activeSettings.StartThresholdDeg - primaryJointAngleDeg) / phaseSpan));

            // 3. Evaluate biomechanical angle rules against the phase-matched reference pose in memory
            float angleErrorSum = 0f;
            int validRuleCount = 0;
            bool hasAngleViolation = false;
            float worstAngleExcess = 0f;
            PoseLandmark worstAngleJoint = activeSettings.PrimaryJointB;
            string angleErrorMessage = string.Empty;

            var rules = activeSettings.AngleRules;
            for (int i = 0; i < rules.Count; i++)
            {
                AngleRule rule = rules[i];
                if (!PoseMathUtils.TryCalculateJointAngle(
                        in userFrame, rule.JointA, rule.JointB, rule.JointC,
                        out float userAngle, minLandmarkVisibility))
                {
                    continue;
                }

                float referenceAngle;
                if (hasPhaseSample && PoseMathUtils.TryCalculateJointAngle(
                        in refSample.canonicalFrame, rule.JointA, rule.JointB, rule.JointC,
                        out float cachedPhaseAngle, 0.4f))
                {
                    referenceAngle = cachedPhaseAngle;
                }
                else
                {
                    // Phase-interpolated fallback (172° upright/extended -> FallbackTargetDeg at peak)
                    float startAngle = activeSettings.IsHoldExercise ? rule.FallbackTargetDeg : 172f;
                    referenceAngle = Mathf.Lerp(startAngle, rule.FallbackTargetDeg, phase01);
                }

                float errorDeg = Mathf.Abs(userAngle - referenceAngle);
                angleErrorSum += errorDeg;
                validRuleCount++;

                float excess = errorDeg - rule.ToleranceDeg;
                if (excess > worstAngleExcess)
                {
                    worstAngleExcess = excess;
                    hasAngleViolation = true;
                    worstAngleJoint = rule.JointB;
                    angleErrorMessage = rule.ErrorMessage;
                }
            }

            // Additional clinical check: frontal-plane knee valgus during Squat / Snatch
            bool hasValgusViolation = false;
            PoseLandmark valgusKnee = PoseLandmark.LeftKnee;
            Vector3 valgusOutwardDir = Vector3.zero;
            if ((activeSettings.ExerciseType == ExerciseType.AirSquat || activeSettings.ExerciseType == ExerciseType.Snatch) &&
                hasPrimaryAngle &&
                PoseMathUtils.TryDetectKneeValgus(in userFrame, primaryJointAngleDeg, out valgusKnee, out valgusOutwardDir, minLandmarkVisibility))
            {
                hasValgusViolation = true;
                angleErrorSum += 22f;
                validRuleCount++;
            }

            float meanAngleErrorDeg = validRuleCount > 0 ? angleErrorSum / validRuleCount : 0f;

            // 4. Torso-normalized, yaw-aligned 3D trajectory deviation against the phase-matched pose in memory
            float meanDeviationMm = 0f;
            PoseLandmark worstSpatialJoint = activeSettings.PrimaryJointB;
            Vector3 worstCorrectionDir = Vector3.zero;
            float worstSpatialDevMm = 0f;

            if (hasPhaseSample)
            {
                meanDeviationMm = referenceLibrary.ComputePhaseDeviationMm(
                    in userFrame,
                    in refSample,
                    PoseMathUtils.DefaultTrackedJoints,
                    minLandmarkVisibility,
                    out worstSpatialJoint,
                    out worstCorrectionDir,
                    out worstSpatialDevMm);
            }

            bool hasSpatialViolation = hasPhaseSample && worstSpatialDevMm > activeSettings.JointDeviationToleranceMm;

            // 5. Overall postural match score (0..100%) smoothed against single-frame camera jitter
            float rawMatchPercent = PoseMathUtils.ComputeMatchPercent(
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

            // 6. Advance RepCounterFSM using bilateral primary joint angle
            if (hasPrimaryAngle)
            {
                repCounter.Update(primaryJointAngleDeg, matchPercent, Time.deltaTime);
                currentFsmState = repCounter.CurrentState;
                lastRepAverageMatch = repCounter.LastRepAverageMatch;

                if (repCounter.RepJustCompleted && logRepEvents)
                {
                    Debug.Log($"[ExerciseEvaluator] {activeSettings.ExerciseType} — Rep #{repCounter.RepCount} VALIDA (media {lastRepAverageMatch:F1}%)");
                }
                else if (repCounter.RepJustRejected)
                {
                    rejectedNoticeTimer = RejectedNoticeDurationSec;
                    if (logRepEvents)
                    {
                        Debug.LogWarning($"[ExerciseEvaluator] {activeSettings.ExerciseType} — Rep SCARTATA (media {lastRepAverageMatch:F1}% < {activeSettings.MinValidMatchPercent:F0}%)");
                    }
                }
                else if (repCounter.ShallowRepJustDetected)
                {
                    shallowRepNoticeTimer = RejectedNoticeDurationSec;
                }
            }

            // 7. Determine primary error joint, world position, correction direction, and user message
            bool hasError = hasValgusViolation || hasAngleViolation || hasSpatialViolation;
            PoseLandmark errorJoint;
            Vector3 correctionDir = Vector3.zero;

            if (hasValgusViolation)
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
            if (hasValgusViolation)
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
            repCounter.Configure(
                settings.StartThresholdDeg,
                settings.PeakThresholdDeg,
                settings.MinValidMatchPercent,
                settings.IsHoldExercise,
                settings.InvertDirection);

            if (ghostAnimator != null)
            {
                referenceLibrary.TryGetOrBakeMotion(settings.ExerciseType, ghostAnimator, settings, out _);
            }

            jitterTracker.Reset();
            rejectedNoticeTimer = 0f;
            shallowRepNoticeTimer = 0f;
            smoothedMatchPercent = 100f;
            matchPercentInitialized = false;
            currentFsmState = repCounter.CurrentState;
            lastRepAverageMatch = 100f;
            currentFeedback = ExerciseFeedback.Default(settings.ExerciseType);
            ResetGhostMaterialHighlight();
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

        private static string GetShallowRepCue(ExerciseType exercise)
        {
            switch (exercise)
            {
                case ExerciseType.AirSquat:        return "Scendi un po' di più per completare lo squat!";
                case ExerciseType.PushUp:          return "Piega un po' di più le braccia nella discesa!";
                case ExerciseType.Situps:          return "Solleva un po' di più il busto verso le ginocchia!";
                case ExerciseType.KettlebellSwing: return "Estendi completamente le anche in chiusura!";
                case ExerciseType.Snatch:          return "Completa l'accosciata e la distensione!";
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
