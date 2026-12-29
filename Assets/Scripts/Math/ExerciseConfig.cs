using System;
using System.Collections.Generic;
using UnityEngine;
using RehabTrainer.Core;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Defines a single biomechanical angle check (vertex at JointB formed by JointA-JointB-JointC).
    /// Read-only at runtime to protect exercise specifications from unintended external modification.
    /// </summary>
    [Serializable]
    public struct AngleRule
    {
        [SerializeField] private PoseLandmark jointA;
        [SerializeField] private PoseLandmark jointB;
        [SerializeField] private PoseLandmark jointC;
        [SerializeField] private float toleranceDeg;
        [SerializeField] private float fallbackTargetDeg;
        [SerializeField] private string errorMessage;

        public PoseLandmark JointA => jointA;
        public PoseLandmark JointB => jointB;
        public PoseLandmark JointC => jointC;
        public float ToleranceDeg => toleranceDeg;
        public float FallbackTargetDeg => fallbackTargetDeg;
        public string ErrorMessage => errorMessage;

        public AngleRule(
            PoseLandmark jointA,
            PoseLandmark jointB,
            PoseLandmark jointC,
            float toleranceDeg,
            float fallbackTargetDeg,
            string errorMessage)
        {
            this.jointA = jointA;
            this.jointB = jointB;
            this.jointC = jointC;
            this.toleranceDeg = toleranceDeg;
            this.fallbackTargetDeg = fallbackTargetDeg;
            this.errorMessage = errorMessage;
        }
    }

    /// <summary>
    /// Immutable runtime snapshot of an exercise's math and FSM parameters.
    /// Allows <see cref="ExerciseEvaluator"/> to work seamlessly with either a ScriptableObject asset
    /// or built-in default presets.
    /// </summary>
    public sealed class ExerciseRuntimeSettings
    {
        public ExerciseType ExerciseType { get; }
        public PoseLandmark PrimaryJointA { get; }
        public PoseLandmark PrimaryJointB { get; }
        public PoseLandmark PrimaryJointC { get; }
        public float StartThresholdDeg { get; }
        public float PeakThresholdDeg { get; }
        public float PhaseStartAngleDeg { get; }
        public float PhasePeakAngleDeg { get; }
        public float GhostStartNormalizedTime { get; }
        public float GhostPeakNormalizedTime { get; }
        public float MinValidMatchPercent { get; }
        public bool IsHoldExercise { get; }
        public bool InvertDirection { get; }
        public bool IsBilateral { get; }
        public float JointDeviationToleranceMm { get; }
        public float MaxDeviationMm { get; }
        public float MaxAngleErrorDeg { get; }
        public PoseLandmark[] TrackedJoints { get; }
        public IReadOnlyList<AngleRule> AngleRules { get; }

        public ExerciseRuntimeSettings(
            ExerciseType exerciseType,
            PoseLandmark primaryJointA,
            PoseLandmark primaryJointB,
            PoseLandmark primaryJointC,
            float startThresholdDeg,
            float peakThresholdDeg,
            float minValidMatchPercent,
            bool isHoldExercise,
            bool invertDirection,
            float jointDeviationToleranceMm,
            float maxDeviationMm,
            float maxAngleErrorDeg,
            IReadOnlyList<AngleRule> angleRules,
            PoseLandmark[] trackedJoints = null,
            float? phaseStartAngleDeg = null,
            float? phasePeakAngleDeg = null,
            float ghostStartNormalizedTime = 0f,
            float ghostPeakNormalizedTime = 0.5f,
            bool isBilateral = true)
        {
            ExerciseType = exerciseType;
            PrimaryJointA = primaryJointA;
            PrimaryJointB = primaryJointB;
            PrimaryJointC = primaryJointC;
            StartThresholdDeg = startThresholdDeg;
            PeakThresholdDeg = peakThresholdDeg;
            PhaseStartAngleDeg = phaseStartAngleDeg ?? startThresholdDeg;
            PhasePeakAngleDeg = phasePeakAngleDeg ?? peakThresholdDeg;
            GhostStartNormalizedTime = Mathf.Clamp01(ghostStartNormalizedTime);
            GhostPeakNormalizedTime = Mathf.Clamp01(ghostPeakNormalizedTime);
            MinValidMatchPercent = minValidMatchPercent;
            IsHoldExercise = isHoldExercise;
            InvertDirection = invertDirection;
            IsBilateral = isBilateral;
            JointDeviationToleranceMm = jointDeviationToleranceMm;
            MaxDeviationMm = maxDeviationMm;
            MaxAngleErrorDeg = maxAngleErrorDeg;
            AngleRules = angleRules ?? Array.Empty<AngleRule>();
            TrackedJoints = (trackedJoints != null && trackedJoints.Length > 0)
                ? trackedJoints
                : PoseMathUtils.DefaultTrackedJoints;
        }
    }

    /// <summary>
    /// ScriptableObject defining biomechanical rules, tolerances, and FSM thresholds for an exercise.
    /// Create via: Right Click in Project -> Create -> RehabTrainer -> Exercise Config.
    /// All fields are serialized privately and exposed as read-only properties at runtime.
    /// </summary>
    [CreateAssetMenu(fileName = "Config_Exercise", menuName = "RehabTrainer/Exercise Config")]
    public class ExerciseConfig : ScriptableObject
    {
        [Header("Exercise Identity")]
        [SerializeField] private ExerciseType exerciseType = ExerciseType.AirSquat;

        [Header("Primary Joint Angle (RepCounterFSM)")]
        [SerializeField] private PoseLandmark primaryJointA = PoseLandmark.LeftHip;
        [SerializeField] private PoseLandmark primaryJointB = PoseLandmark.LeftKnee;
        [SerializeField] private PoseLandmark primaryJointC = PoseLandmark.LeftAnkle;

        [Header("FSM Hysteresis Thresholds (Rep Counting)")]
        [SerializeField] private float startThresholdDeg = 155f;
        [SerializeField] private float peakThresholdDeg = 125f;
        [Header("Full Motion Range (Smooth Ghost Phase Mapping)")]
        [SerializeField] private float phaseStartAngleDeg = 170f;
        [SerializeField] private float phasePeakAngleDeg = 80f;
        [Tooltip("Normalized animation time [0..1] where the Ghost clip is at Start pose (e.g. 0.0 for Squat, 0.5 for PushUp).")]
        [Range(0f, 1f)]
        [SerializeField] private float ghostStartNormalizedTime = 0f;
        [Tooltip("Normalized animation time [0..1] where the Ghost clip is at Peak pose (e.g. 0.5 for Squat, 0.0 for PushUp).")]
        [Range(0f, 1f)]
        [SerializeField] private float ghostPeakNormalizedTime = 0.5f;
        [Range(0f, 100f)]
        [SerializeField] private float minValidMatchPercent = 75f;
        [SerializeField] private bool isHoldExercise = false;
        [SerializeField] private bool invertDirection = false;
        [Tooltip("True for symmetric exercises (both sides move together). Set false for future unilateral exercises (e.g. single-arm curl).")]
        [SerializeField] private bool isBilateral = true;

        [Header("Biomechanical Tolerances & Scoring")]
        [SerializeField] private float jointDeviationToleranceMm = 100f;
        [SerializeField] private float maxDeviationMm = 200f;
        [SerializeField] private float maxAngleErrorDeg = 45f;

        [Header("Biomechanically Relevant Joints (Avoids False Errors from Free Limbs)")]
        [SerializeField] private PoseLandmark[] trackedJoints =
        {
            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
            PoseLandmark.LeftHip, PoseLandmark.RightHip,
            PoseLandmark.LeftKnee, PoseLandmark.RightKnee,
            PoseLandmark.LeftAnkle, PoseLandmark.RightAnkle
        };

        [Header("Angle Rules")]
        [SerializeField] private AngleRule[] angleRules =
        {
            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 15f, 95f, "Ginocchio sinistro fuori allineamento!"),
            new AngleRule(PoseLandmark.RightHip, PoseLandmark.RightKnee, PoseLandmark.RightAnkle, 15f, 95f, "Ginocchio destro fuori allineamento!"),
            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 20f, 95f, "Controlla l'inclinazione del busto!")
        };

        public ExerciseType ExerciseType => exerciseType;
        public PoseLandmark PrimaryJointA => primaryJointA;
        public PoseLandmark PrimaryJointB => primaryJointB;
        public PoseLandmark PrimaryJointC => primaryJointC;
        public float StartThresholdDeg => startThresholdDeg;
        public float PeakThresholdDeg => peakThresholdDeg;
        public float PhaseStartAngleDeg => phaseStartAngleDeg;
        public float PhasePeakAngleDeg => phasePeakAngleDeg;
        public float GhostStartNormalizedTime => ghostStartNormalizedTime;
        public float GhostPeakNormalizedTime => ghostPeakNormalizedTime;
        public float MinValidMatchPercent => minValidMatchPercent;
        public bool IsHoldExercise => isHoldExercise;
        public bool InvertDirection => invertDirection;
        public bool IsBilateral => isBilateral;
        public float JointDeviationToleranceMm => jointDeviationToleranceMm;
        public float MaxDeviationMm => maxDeviationMm;
        public float MaxAngleErrorDeg => maxAngleErrorDeg;
        public IReadOnlyList<PoseLandmark> TrackedJoints => trackedJoints;
        public IReadOnlyList<AngleRule> AngleRules => angleRules;

        public ExerciseRuntimeSettings ToRuntimeSettings()
        {
            return new ExerciseRuntimeSettings(
                exerciseType,
                primaryJointA,
                primaryJointB,
                primaryJointC,
                startThresholdDeg,
                peakThresholdDeg,
                minValidMatchPercent,
                isHoldExercise,
                invertDirection,
                jointDeviationToleranceMm,
                maxDeviationMm,
                maxAngleErrorDeg,
                angleRules,
                trackedJoints,
                phaseStartAngleDeg,
                phasePeakAngleDeg,
                ghostStartNormalizedTime,
                ghostPeakNormalizedTime,
                isBilateral);
        }

        /// <summary>
        /// Provides biomechanically tuned presets (relevant joints + FSM thresholds + full smooth phase range + clip timing)
        /// for all 6 exercises when no custom ScriptableObject asset is assigned.
        /// </summary>
        public static ExerciseRuntimeSettings CreateDefaultSettings(ExerciseType type)
        {
            switch (type)
            {
                case ExerciseType.PushUp:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.PushUp,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftElbow, PoseLandmark.LeftWrist,
                        startThresholdDeg: 145f, peakThresholdDeg: 112f, minValidMatchPercent: 75f,
                        isHoldExercise: false, invertDirection: false,
                        jointDeviationToleranceMm: 165f, maxDeviationMm: 280f, maxAngleErrorDeg: 48f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftElbow, PoseLandmark.LeftWrist, 22f, 95f, "Mantieni i gomiti simmetrici nella spinta!"),
                            new AngleRule(PoseLandmark.RightShoulder, PoseLandmark.RightElbow, PoseLandmark.RightWrist, 22f, 95f, "Mantieni i gomiti simmetrici nella spinta!"),
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftAnkle, 18f, 175f, "Mantieni la schiena dritta e il bacino allineato!")
                        },
                        new[]
                        {
                            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
                            PoseLandmark.LeftElbow, PoseLandmark.RightElbow,
                            PoseLandmark.LeftWrist, PoseLandmark.RightWrist,
                            PoseLandmark.LeftHip, PoseLandmark.RightHip,
                            PoseLandmark.LeftAnkle, PoseLandmark.RightAnkle
                        },
                        phaseStartAngleDeg: 168f, phasePeakAngleDeg: 80f,
                        ghostStartNormalizedTime: 0.5f, ghostPeakNormalizedTime: 0.0f,
                        isBilateral: true);

                case ExerciseType.Plank:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.Plank,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftAnkle,
                        startThresholdDeg: 160f, peakThresholdDeg: 160f, minValidMatchPercent: 75f,
                        isHoldExercise: true, invertDirection: false,
                        jointDeviationToleranceMm: 150f, maxDeviationMm: 260f, maxAngleErrorDeg: 38f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftAnkle, 18f, 175f, "Allinea il bacino con spalle e caviglie!"),
                            new AngleRule(PoseLandmark.RightShoulder, PoseLandmark.RightHip, PoseLandmark.RightAnkle, 18f, 175f, "Non inarcare o abbassare la schiena!")
                        },
                        new[]
                        {
                            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
                            PoseLandmark.LeftElbow, PoseLandmark.RightElbow,
                            PoseLandmark.LeftHip, PoseLandmark.RightHip,
                            PoseLandmark.LeftKnee, PoseLandmark.RightKnee,
                            PoseLandmark.LeftAnkle, PoseLandmark.RightAnkle
                        },
                        phaseStartAngleDeg: 165f, phasePeakAngleDeg: 165f,
                        ghostStartNormalizedTime: 0f, ghostPeakNormalizedTime: 0f,
                        isBilateral: true);

                case ExerciseType.Situps:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.Situps,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee,
                        startThresholdDeg: 132f, peakThresholdDeg: 80f, minValidMatchPercent: 75f,
                        isHoldExercise: false, invertDirection: false,
                        jointDeviationToleranceMm: 170f, maxDeviationMm: 290f, maxAngleErrorDeg: 48f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 22f, 75f, "Controlla la flessione del busto!"),
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 24f, 90f, "Mantieni le ginocchia stabili e piegate!")
                        },
                        new[]
                        {
                            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
                            PoseLandmark.LeftHip, PoseLandmark.RightHip,
                            PoseLandmark.LeftKnee, PoseLandmark.RightKnee,
                            PoseLandmark.LeftAnkle, PoseLandmark.RightAnkle
                        },
                        phaseStartAngleDeg: 145f, phasePeakAngleDeg: 65f,
                        ghostStartNormalizedTime: 0f, ghostPeakNormalizedTime: 0.5f,
                        isBilateral: true);

                case ExerciseType.KettlebellSwing:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.KettlebellSwing,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee,
                        startThresholdDeg: 128f, peakThresholdDeg: 160f, minValidMatchPercent: 75f,
                        isHoldExercise: false, invertDirection: true,
                        jointDeviationToleranceMm: 175f, maxDeviationMm: 290f, maxAngleErrorDeg: 48f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 22f, 170f, "Guida lo swing con l'estensione delle anche!"),
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 22f, 165f, "Controlla la flessione delle ginocchia!")
                        },
                        new[]
                        {
                            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
                            PoseLandmark.LeftWrist, PoseLandmark.RightWrist,
                            PoseLandmark.LeftHip, PoseLandmark.RightHip,
                            PoseLandmark.LeftKnee, PoseLandmark.RightKnee,
                            PoseLandmark.LeftAnkle, PoseLandmark.RightAnkle
                        },
                        phaseStartAngleDeg: 110f, phasePeakAngleDeg: 172f,
                        ghostStartNormalizedTime: 0f, ghostPeakNormalizedTime: 0.5f,
                        isBilateral: true);

                case ExerciseType.Snatch:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.Snatch,
                        PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle,
                        startThresholdDeg: 152f, peakThresholdDeg: 118f, minValidMatchPercent: 75f,
                        isHoldExercise: false, invertDirection: false,
                        jointDeviationToleranceMm: 180f, maxDeviationMm: 300f, maxAngleErrorDeg: 50f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 22f, 105f, "Controlla l'allineamento delle ginocchia!"),
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftElbow, PoseLandmark.LeftWrist, 24f, 170f, "Estendi bene il braccio in alto!")
                        },
                        PoseMathUtils.DefaultTrackedJoints,
                        phaseStartAngleDeg: 170f, phasePeakAngleDeg: 85f,
                        ghostStartNormalizedTime: 0f, ghostPeakNormalizedTime: 0.5f,
                        isBilateral: true);

                case ExerciseType.Affondi:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.Affondi,
                        PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle,
                        startThresholdDeg: 155f, peakThresholdDeg: 126f, minValidMatchPercent: 70f,
                        isHoldExercise: false, invertDirection: false,
                        jointDeviationToleranceMm: 220f, maxDeviationMm: 360f, maxAngleErrorDeg: 58f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 32f, 100f, "Piega bene il ginocchio controllando l'affondo!"),
                            new AngleRule(PoseLandmark.RightHip, PoseLandmark.RightKnee, PoseLandmark.RightAnkle, 32f, 100f, "Piega bene il ginocchio controllando l'affondo!")
                        },
                        new[]
                        {
                            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
                            PoseLandmark.LeftHip, PoseLandmark.RightHip,
                            PoseLandmark.LeftKnee, PoseLandmark.RightKnee
                        },
                        phaseStartAngleDeg: 168f, phasePeakAngleDeg: 95f,
                        ghostStartNormalizedTime: 0f, ghostPeakNormalizedTime: 0.5f,
                        isBilateral: true);

                case ExerciseType.ChildPose:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.ChildPose,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee,
                        startThresholdDeg: 55f, peakThresholdDeg: 55f, minValidMatchPercent: 75f,
                        isHoldExercise: true, invertDirection: false,
                        jointDeviationToleranceMm: 175f, maxDeviationMm: 300f, maxAngleErrorDeg: 45f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 25f, 50f, "Abbassa il busto verso le cosce rilassando la schiena!"),
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 25f, 45f, "Avvicina i glutei ai talloni!")
                        },
                        new[]
                        {
                            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
                            PoseLandmark.LeftElbow, PoseLandmark.RightElbow,
                            PoseLandmark.LeftHip, PoseLandmark.RightHip,
                            PoseLandmark.LeftKnee, PoseLandmark.RightKnee,
                            PoseLandmark.LeftAnkle, PoseLandmark.RightAnkle
                        },
                        phaseStartAngleDeg: 50f, phasePeakAngleDeg: 50f,
                        ghostStartNormalizedTime: 0f, ghostPeakNormalizedTime: 0f,
                        isBilateral: true);

                case ExerciseType.GluteBridge:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.GluteBridge,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee,
                        startThresholdDeg: 170f, peakThresholdDeg: 170f, minValidMatchPercent: 75f,
                        isHoldExercise: true, invertDirection: false,
                        jointDeviationToleranceMm: 165f, maxDeviationMm: 280f, maxAngleErrorDeg: 40f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 20f, 172f, "Solleva bene il bacino allineando spalle, anche e ginocchia!"),
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 24f, 92f, "Mantieni le ginocchia piegate a circa 90° con i piedi a terra!")
                        },
                        new[]
                        {
                            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
                            PoseLandmark.LeftHip, PoseLandmark.RightHip,
                            PoseLandmark.LeftKnee, PoseLandmark.RightKnee,
                            PoseLandmark.LeftAnkle, PoseLandmark.RightAnkle
                        },
                        phaseStartAngleDeg: 172f, phasePeakAngleDeg: 172f,
                        ghostStartNormalizedTime: 0f, ghostPeakNormalizedTime: 0f,
                        isBilateral: true);

                case ExerciseType.KneesToChest:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.KneesToChest,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee,
                        startThresholdDeg: 55f, peakThresholdDeg: 55f, minValidMatchPercent: 75f,
                        isHoldExercise: true, invertDirection: false,
                        jointDeviationToleranceMm: 175f, maxDeviationMm: 300f, maxAngleErrorDeg: 45f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 24f, 55f, "Avvicina bene le ginocchia al petto mantenendo la schiena a terra!"),
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 26f, 60f, "Mantieni le ginocchia raccolte e rilassate!")
                        },
                        new[]
                        {
                            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
                            PoseLandmark.LeftElbow, PoseLandmark.RightElbow,
                            PoseLandmark.LeftHip, PoseLandmark.RightHip,
                            PoseLandmark.LeftKnee, PoseLandmark.RightKnee,
                            PoseLandmark.LeftAnkle, PoseLandmark.RightAnkle
                        },
                        phaseStartAngleDeg: 55f, phasePeakAngleDeg: 55f,
                        ghostStartNormalizedTime: 0f, ghostPeakNormalizedTime: 0f,
                        isBilateral: true);

                case ExerciseType.AirSquat:
                default:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.AirSquat,
                        PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle,
                        startThresholdDeg: 152f, peakThresholdDeg: 122f, minValidMatchPercent: 75f,
                        isHoldExercise: false, invertDirection: false,
                        jointDeviationToleranceMm: 165f, maxDeviationMm: 280f, maxAngleErrorDeg: 50f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 22f, 100f, "Mantieni le ginocchia simmetriche nella discesa!"),
                            new AngleRule(PoseLandmark.RightHip, PoseLandmark.RightKnee, PoseLandmark.RightAnkle, 22f, 100f, "Mantieni le ginocchia simmetriche nella discesa!"),
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 24f, 100f, "Controlla l'inclinazione della schiena!")
                        },
                        new[]
                        {
                            PoseLandmark.LeftShoulder, PoseLandmark.RightShoulder,
                            PoseLandmark.LeftHip, PoseLandmark.RightHip,
                            PoseLandmark.LeftKnee, PoseLandmark.RightKnee,
                            PoseLandmark.LeftAnkle, PoseLandmark.RightAnkle
                        },
                        phaseStartAngleDeg: 170f, phasePeakAngleDeg: 80f,
                        ghostStartNormalizedTime: 0f, ghostPeakNormalizedTime: 0.5f,
                        isBilateral: true);
            }
        }
    }
}
