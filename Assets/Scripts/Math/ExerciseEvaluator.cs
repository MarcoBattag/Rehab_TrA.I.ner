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
        [SerializeField, Range(0f, 1f)] private float ghostPhase01;
        [SerializeField, Range(0f, 1f)] private float poseTableCoverage;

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
        public float GhostPhase01 => ghostPhase01;
        public float PoseTableCoverage => poseTableCoverage;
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
        private GhostPoseTable ghostPoseTable;
        private PoseFrame ghostFrame;
        private PoseFrame phaseMatchedGhostFrame;

        private float rejectedNoticeTimer;
        private const float RejectedNoticeDurationSec = 1.5f;

        private void Awake()
        {
            jitterTracker = new JitterTracker(jitterWindowFrames);
            repCounter = new RepCounterFSM();
            ghostPoseTable = new GhostPoseTable();
            ghostFrame = PoseFrame.CreateEmpty();
            phaseMatchedGhostFrame = PoseFrame.CreateEmpty();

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
            if (ghostAnimator != newGhostAnimator)
            {
                ghostPoseTable?.Clear();
                poseTableCoverage = 0f;
            }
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

            // 1. Sample live Ghost Avatar pose and compute normalized phases [0..1]
            // Uses Left->Right mirror fallback so side-view exercises (Push Up, Plank, Situps) work from either profile
            bool hasPrimaryUserAngle = TryCalculatePrimaryAngleWithFallback(in userFrame, out primaryJointAngleDeg);

            if (hasPrimaryUserAngle && !activeSettings.IsHoldExercise)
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

            bool hasGhost = ghostAnimator != null && AnimatorPoseExtractor.Extract(ghostAnimator, ref ghostFrame);

            // Feed live Ghost pose into the phase-indexed PoseTable (learns all 21 depth buckets smoothly)
            if (hasGhost && !activeSettings.IsHoldExercise &&
                TryCalculatePrimaryAngleWithFallback(in ghostFrame, out float ghostPrimaryAngle))
            {
                ghostPhase01 = Mathf.Clamp01(Mathf.InverseLerp(
                    activeSettings.PhaseStartAngleDeg,
                    activeSettings.PhasePeakAngleDeg,
                    ghostPrimaryAngle));

                ghostPoseTable.RecordGhostSample(in ghostFrame, ghostPhase01, minLandmarkVisibility);
                poseTableCoverage = ghostPoseTable.Coverage;
            }
            else if (activeSettings.IsHoldExercise)
            {
                ghostPhase01 = 1f;
            }

            // Choose reference pose: Phase-Matched pose at user's exact depth (Sol. 1) or live Time-Locked ghost
            bool usePhaseTableForFrame =
                usePhaseMatchedEvaluation &&
                hasGhost &&
                !activeSettings.IsHoldExercise &&
                hasPrimaryUserAngle &&
                PoseMathUtils.TryGetMidHip(in ghostFrame, out Vector3 ghostMidHip, minLandmarkVisibility) &&
                ghostPoseTable.TrySampleAtPhase(userPhase01, ghostMidHip, ref phaseMatchedGhostFrame);

            PoseFrame referenceFrame = usePhaseTableForFrame ? phaseMatchedGhostFrame : ghostFrame;

            // 2. Evaluate all biomechanical angle rules in parallel (confidence-weighted by vis^4)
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
                if (!PoseMathUtils.TryCalculateJointAngleWithConfidence(
                        in userFrame, rule.JointA, rule.JointB, rule.JointC,
                        out float userAngle, out float ruleConf, minLandmarkVisibility))
                {
                    continue;
                }

                float referenceAngle = rule.FallbackTargetDeg;
                if (hasGhost && PoseMathUtils.TryCalculateJointAngle(
                        in referenceFrame, rule.JointA, rule.JointB, rule.JointC,
                        out float ghostAngle, minLandmarkVisibility))
                {
                    referenceAngle = ghostAngle;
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

            // Optional bilateral Left-vs-Right symmetry check (independent of timing)
            if (enableBilateralSymmetryCheck && TryEvaluateSymmetryError(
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

            float meanAngleErrorDeg = totalAngleWeight > 1e-5f ? weightedAngleErrorSum / totalAngleWeight : 0f;

            // 3. Confidence-weighted Procrustes 3D spatial deviation against referenceFrame (mm)
            float meanDeviationMm = 0f;
            PoseLandmark worstSpatialJoint = activeSettings.PrimaryJointB;
            Vector3 worstCorrectionDir = Vector3.zero;
            float worstSpatialDevMm = 0f;

            if (hasGhost)
            {
                meanDeviationMm = PoseMathUtils.ComputeHipCenteredDeviationMm(
                    in userFrame,
                    in referenceFrame,
                    activeSettings.TrackedJoints,
                    out worstSpatialJoint,
                    out worstCorrectionDir,
                    out worstSpatialDevMm,
                    minLandmarkVisibility,
                    errorAlertMinVisibility);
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
            if (hasPrimaryUserAngle)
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

            // Anchor error marker/arrow cleanly on the Ghost Avatar's matching joint when Ghost is active
            Vector3 errorDisplayWorldPos = (hasGhost && ghostFrame.GetVisibility(errorJoint) >= minLandmarkVisibility)
                ? ghostFrame.GetLandmark(errorJoint)
                : errorUserWorldPos;

            Vector3 correctionDir = hasError ? worstCorrectionDir : Vector3.zero;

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
            UpdateGhostMaterialHighlight(hasError, hasGhost, errorJoint, errorDisplayWorldPos);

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
                errorWorldPos = errorDisplayWorldPos,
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
            ghostPoseTable?.Clear();
            userPhase01 = 0f;
            ghostPhase01 = 0f;
            poseTableCoverage = 0f;
            rejectedNoticeTimer = 0f;
            currentFsmState = repCounter.CurrentState;
            lastRepAverageMatch = 100f;
            currentFeedback = ExerciseFeedback.Default(settings.ExerciseType);
            ResetGhostMaterialHighlight();
        }

        /// <summary>
        /// Evaluates Left and Right primary joint triplets in parallel and fuses them via
        /// confidence weighting (w = vis^4) when the exercise is bilateral:
        /// - Frontal views (both ~0.95): smooth 50/50 bilateral average
        /// - Profile views (e.g. Right 0.95 vs occluded Left 0.55): automatically weights the camera-facing side ~90%
        /// </summary>
        private bool TryCalculatePrimaryAngleWithFallback(in PoseFrame frame, out float angleDeg)
        {
            bool hasPrimary = PoseMathUtils.TryCalculateJointAngleWithConfidence(
                in frame,
                activeSettings.PrimaryJointA,
                activeSettings.PrimaryJointB,
                activeSettings.PrimaryJointC,
                out float primaryAngle,
                out float primaryConf,
                minLandmarkVisibility);

            if (!activeSettings.IsBilateral)
            {
                angleDeg = primaryAngle;
                return hasPrimary;
            }

            PoseLandmark mA = MirrorLandmark(activeSettings.PrimaryJointA);
            PoseLandmark mB = MirrorLandmark(activeSettings.PrimaryJointB);
            PoseLandmark mC = MirrorLandmark(activeSettings.PrimaryJointC);

            bool hasMirror = PoseMathUtils.TryCalculateJointAngleWithConfidence(
                in frame, mA, mB, mC,
                out float mirrorAngle,
                out float mirrorConf,
                minLandmarkVisibility);

            if (hasPrimary && hasMirror)
            {
                float w1 = primaryConf * primaryConf * primaryConf * primaryConf;
                float w2 = mirrorConf * mirrorConf * mirrorConf * mirrorConf;
                float denom = w1 + w2;
                angleDeg = denom > 1e-6f
                    ? (w1 * primaryAngle + w2 * mirrorAngle) / denom
                    : (primaryAngle + mirrorAngle) * 0.5f;
                return true;
            }

            if (hasPrimary)
            {
                angleDeg = primaryAngle;
                return true;
            }

            if (hasMirror)
            {
                angleDeg = mirrorAngle;
                return true;
            }

            angleDeg = 0f;
            return false;
        }

        private static PoseLandmark MirrorLandmark(PoseLandmark lm)
        {
            return lm switch
            {
                PoseLandmark.LeftShoulder => PoseLandmark.RightShoulder,
                PoseLandmark.RightShoulder => PoseLandmark.LeftShoulder,
                PoseLandmark.LeftElbow => PoseLandmark.RightElbow,
                PoseLandmark.RightElbow => PoseLandmark.LeftElbow,
                PoseLandmark.LeftWrist => PoseLandmark.RightWrist,
                PoseLandmark.RightWrist => PoseLandmark.LeftWrist,
                PoseLandmark.LeftHip => PoseLandmark.RightHip,
                PoseLandmark.RightHip => PoseLandmark.LeftHip,
                PoseLandmark.LeftKnee => PoseLandmark.RightKnee,
                PoseLandmark.RightKnee => PoseLandmark.LeftKnee,
                PoseLandmark.LeftAnkle => PoseLandmark.RightAnkle,
                PoseLandmark.RightAnkle => PoseLandmark.LeftAnkle,
                PoseLandmark.LeftFootIndex => PoseLandmark.RightFootIndex,
                PoseLandmark.RightFootIndex => PoseLandmark.LeftFootIndex,
                _ => lm
            };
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

            // Data-driven check based on PrimaryJointB (no hardcoded exercise names)
            bool checkArms = activeSettings.PrimaryJointB == PoseLandmark.LeftElbow ||
                             activeSettings.PrimaryJointB == PoseLandmark.RightElbow;

            PoseLandmark lA = checkArms ? PoseLandmark.LeftShoulder : PoseLandmark.LeftHip;
            PoseLandmark lB = checkArms ? PoseLandmark.LeftElbow : PoseLandmark.LeftKnee;
            PoseLandmark lC = checkArms ? PoseLandmark.LeftWrist : PoseLandmark.LeftAnkle;
            PoseLandmark rA = checkArms ? PoseLandmark.RightShoulder : PoseLandmark.RightHip;
            PoseLandmark rB = checkArms ? PoseLandmark.RightElbow : PoseLandmark.RightKnee;
            PoseLandmark rC = checkArms ? PoseLandmark.RightWrist : PoseLandmark.RightAnkle;

            // Require high visibility on BOTH sides so an occluded far-side limb in profile view is ignored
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
