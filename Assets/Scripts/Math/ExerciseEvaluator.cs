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
        private PoseFrame ghostFrame;

        private float rejectedNoticeTimer;
        private const float RejectedNoticeDurationSec = 1.5f;

        private void Awake()
        {
            jitterTracker = new JitterTracker(jitterWindowFrames);
            repCounter = new RepCounterFSM();
            ghostFrame = PoseFrame.CreateEmpty();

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
        /// Switches the reference Ghost Avatar at runtime (e.g. toggling between Y Bot male and X Bot female).
        /// </summary>
        public void SetGhostAnimator(Animator newGhostAnimator, Material newGhostMaterial = null)
        {
            ResetGhostMaterialHighlight();
            ghostAnimator = newGhostAnimator;

            if (newGhostMaterial != null)
            {
                ghostMaterial = newGhostMaterial;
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
            currentFsmState = repCounter != null ? repCounter.CurrentState : RepState.Start;
            lastRepAverageMatch = 100f;
            currentFeedback = ExerciseFeedback.Default(activeExercise);
            ResetGhostMaterialHighlight();
            OnFeedbackUpdated?.Invoke(currentFeedback);
        }

        /// <summary>
        /// Evaluates a single user <see cref="PoseFrame"/> against the active exercise rules and Ghost Avatar,
        /// updates the RepCounterFSM and Ghost Shader, and fires <see cref="OnFeedbackUpdated"/>.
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

            if (!userFrame.IsValid)
            {
                jitterTracker.Reset();
                ResetGhostMaterialHighlight();

                currentFeedback = ExerciseFeedback.Default(activeSettings.ExerciseType);
                currentFeedback.repCount = repCounter.RepCount;
                currentFeedback.matchPercent = 0f;
                currentFeedback.message = "Posizionati davanti alla fotocamera";

                OnFeedbackUpdated?.Invoke(currentFeedback);
                return;
            }

            // 1. Sample Ghost Avatar reference pose (if assigned)
            bool hasGhost = ghostAnimator != null && AnimatorPoseExtractor.Extract(ghostAnimator, ref ghostFrame);

            // 2. Evaluate biomechanical angle rules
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

                float referenceAngle = rule.FallbackTargetDeg;
                if (hasGhost && PoseMathUtils.TryCalculateJointAngle(
                        in ghostFrame, rule.JointA, rule.JointB, rule.JointC,
                        out float ghostAngle, minLandmarkVisibility))
                {
                    referenceAngle = ghostAngle;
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

            float meanAngleErrorDeg = validRuleCount > 0 ? angleErrorSum / validRuleCount : 0f;

            // 3. Hip-centered 3D spatial deviation against Ghost Avatar (mm)
            float meanDeviationMm = 0f;
            PoseLandmark worstSpatialJoint = activeSettings.PrimaryJointB;
            Vector3 worstCorrectionDir = Vector3.zero;
            float worstSpatialDevMm = 0f;

            if (hasGhost)
            {
                meanDeviationMm = PoseMathUtils.ComputeHipCenteredDeviationMm(
                    in userFrame,
                    in ghostFrame,
                    PoseMathUtils.DefaultTrackedJoints,
                    out worstSpatialJoint,
                    out worstCorrectionDir,
                    out worstSpatialDevMm,
                    minLandmarkVisibility);
            }

            bool hasSpatialViolation = hasGhost && worstSpatialDevMm > activeSettings.JointDeviationToleranceMm;

            // 4. Overall postural match score (0..100%) and static spatial jitter (mm)
            float matchPercent = PoseMathUtils.ComputeMatchPercent(
                meanDeviationMm,
                meanAngleErrorDeg,
                hasGhost,
                activeSettings.MaxDeviationMm,
                activeSettings.MaxAngleErrorDeg);

            float spatialJitterMm = jitterTracker.Update(in userFrame, minLandmarkVisibility);

            // 5. Advance RepCounterFSM using primary joint angle
            if (PoseMathUtils.TryCalculateJointAngle(
                    in userFrame,
                    activeSettings.PrimaryJointA,
                    activeSettings.PrimaryJointB,
                    activeSettings.PrimaryJointC,
                    out primaryJointAngleDeg,
                    minLandmarkVisibility))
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
            }

            // 6. Determine primary error joint, world position, correction direction, and user message
            bool hasError = hasAngleViolation || hasSpatialViolation;
            PoseLandmark errorJoint = hasAngleViolation ? worstAngleJoint : worstSpatialJoint;
            Vector3 errorUserWorldPos = userFrame.GetLandmark(errorJoint);

            Vector3 correctionDir = Vector3.zero;
            if (hasError && hasGhost &&
                PoseMathUtils.TryGetMidHip(in userFrame, out Vector3 userHip, minLandmarkVisibility) &&
                PoseMathUtils.TryGetMidHip(in ghostFrame, out Vector3 ghostHip, minLandmarkVisibility) &&
                ghostFrame.GetVisibility(errorJoint) >= minLandmarkVisibility)
            {
                Vector3 userRel = errorUserWorldPos - userHip;
                Vector3 ghostRel = ghostFrame.GetLandmark(errorJoint) - ghostHip;
                Vector3 delta = ghostRel - userRel;
                if (delta.sqrMagnitude > 1e-8f)
                {
                    correctionDir = delta.normalized;
                }
            }
            else if (hasError)
            {
                correctionDir = worstCorrectionDir;
            }

            string feedbackMessage;
            if (hasAngleViolation && !string.IsNullOrEmpty(angleErrorMessage))
            {
                feedbackMessage = angleErrorMessage;
            }
            else if (hasSpatialViolation)
            {
                feedbackMessage = $"Allinea {errorJoint} con il fantasma!";
            }
            else if (rejectedNoticeTimer > 0f)
            {
                feedbackMessage = $"Ripetizione non valida ({lastRepAverageMatch:F0}% < {activeSettings.MinValidMatchPercent:F0}%)";
            }
            else
            {
                feedbackMessage = "Ottima postura!";
            }

            // 7. Update Ghost Overlay shader highlight (_ErrorPos on the Ghost Avatar's joint)
            UpdateGhostMaterialHighlight(hasError, hasGhost, errorJoint, errorUserWorldPos);

            // 8. Package and publish ExerciseFeedback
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

            jitterTracker.Reset();
            rejectedNoticeTimer = 0f;
            currentFsmState = repCounter.CurrentState;
            lastRepAverageMatch = 100f;
            currentFeedback = ExerciseFeedback.Default(settings.ExerciseType);
            ResetGhostMaterialHighlight();
        }

        private void UpdateGhostMaterialHighlight(bool hasError, bool hasGhost, PoseLandmark errorJoint, Vector3 fallbackPos)
        {
            if (ghostMaterial == null)
                return;

            if (hasError)
            {
                Vector3 shaderPos = (hasGhost && ghostFrame.GetVisibility(errorJoint) >= minLandmarkVisibility)
                    ? ghostFrame.GetLandmark(errorJoint)
                    : fallbackPos;

                ghostMaterial.SetVector(ErrorPosShaderId, shaderPos);
                ghostMaterial.SetFloat(ErrorWeightShaderId, 1f);
            }
            else
            {
                ghostMaterial.SetFloat(ErrorWeightShaderId, 0f);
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
