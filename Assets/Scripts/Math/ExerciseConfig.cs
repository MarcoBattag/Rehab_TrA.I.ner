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
        public float MinValidMatchPercent { get; }
        public bool IsHoldExercise { get; }
        public bool InvertDirection { get; }
        public float JointDeviationToleranceMm { get; }
        public float MaxDeviationMm { get; }
        public float MaxAngleErrorDeg { get; }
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
            IReadOnlyList<AngleRule> angleRules)
        {
            ExerciseType = exerciseType;
            PrimaryJointA = primaryJointA;
            PrimaryJointB = primaryJointB;
            PrimaryJointC = primaryJointC;
            StartThresholdDeg = startThresholdDeg;
            PeakThresholdDeg = peakThresholdDeg;
            MinValidMatchPercent = minValidMatchPercent;
            IsHoldExercise = isHoldExercise;
            InvertDirection = invertDirection;
            JointDeviationToleranceMm = jointDeviationToleranceMm;
            MaxDeviationMm = maxDeviationMm;
            MaxAngleErrorDeg = maxAngleErrorDeg;
            AngleRules = angleRules ?? Array.Empty<AngleRule>();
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

        [Header("FSM Hysteresis Thresholds")]
        [SerializeField] private float startThresholdDeg = 155f;
        [SerializeField] private float peakThresholdDeg = 105f;
        [Range(0f, 100f)]
        [SerializeField] private float minValidMatchPercent = 75f;
        [SerializeField] private bool isHoldExercise = false;
        [SerializeField] private bool invertDirection = false;

        [Header("Biomechanical Tolerances & Scoring")]
        [SerializeField] private float jointDeviationToleranceMm = 100f;
        [SerializeField] private float maxDeviationMm = 200f;
        [SerializeField] private float maxAngleErrorDeg = 45f;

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
        public float MinValidMatchPercent => minValidMatchPercent;
        public bool IsHoldExercise => isHoldExercise;
        public bool InvertDirection => invertDirection;
        public float JointDeviationToleranceMm => jointDeviationToleranceMm;
        public float MaxDeviationMm => maxDeviationMm;
        public float MaxAngleErrorDeg => maxAngleErrorDeg;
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
                angleRules);
        }

        /// <summary>
        /// Provides sensible built-in presets for all supported exercises when no ScriptableObject asset is assigned.
        /// </summary>
        public static ExerciseRuntimeSettings CreateDefaultSettings(ExerciseType type)
        {
            switch (type)
            {
                case ExerciseType.PushUp:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.PushUp,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftElbow, PoseLandmark.LeftWrist,
                        startThresholdDeg: 152f, peakThresholdDeg: 104f, minValidMatchPercent: 68f,
                        isHoldExercise: false, invertDirection: false,
                        jointDeviationToleranceMm: 165f, maxDeviationMm: 280f, maxAngleErrorDeg: 45f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftElbow, PoseLandmark.LeftWrist, 20f, 95f, "Mantieni i gomiti simmetrici nella spinta!"),
                            new AngleRule(PoseLandmark.RightShoulder, PoseLandmark.RightElbow, PoseLandmark.RightWrist, 20f, 95f, "Mantieni i gomiti simmetrici nella spinta!"),
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftAnkle, 18f, 175f, "Mantieni la schiena dritta e il bacino allineato!")
                        });

                case ExerciseType.Plank:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.Plank,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftAnkle,
                        startThresholdDeg: 160f, peakThresholdDeg: 160f, minValidMatchPercent: 68f,
                        isHoldExercise: true, invertDirection: false,
                        jointDeviationToleranceMm: 150f, maxDeviationMm: 260f, maxAngleErrorDeg: 38f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftAnkle, 18f, 175f, "Allinea il bacino con spalle e caviglie!"),
                            new AngleRule(PoseLandmark.RightShoulder, PoseLandmark.RightHip, PoseLandmark.RightAnkle, 18f, 175f, "Non inarcare o abbassare la schiena!")
                        });

                case ExerciseType.Situps:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.Situps,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee,
                        startThresholdDeg: 132f, peakThresholdDeg: 78f, minValidMatchPercent: 68f,
                        isHoldExercise: false, invertDirection: false,
                        jointDeviationToleranceMm: 170f, maxDeviationMm: 290f, maxAngleErrorDeg: 45f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 22f, 75f, "Controlla la flessione del busto!"),
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 24f, 90f, "Mantieni le ginocchia stabili e piegate!")
                        });

                case ExerciseType.KettlebellSwing:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.KettlebellSwing,
                        PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee,
                        startThresholdDeg: 128f, peakThresholdDeg: 162f, minValidMatchPercent: 68f,
                        isHoldExercise: false, invertDirection: true,
                        jointDeviationToleranceMm: 175f, maxDeviationMm: 290f, maxAngleErrorDeg: 45f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 22f, 170f, "Guida lo swing con l'estensione delle anche!"),
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 22f, 165f, "Controlla la flessione delle ginocchia!")
                        });

                case ExerciseType.Snatch:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.Snatch,
                        PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle,
                        startThresholdDeg: 152f, peakThresholdDeg: 112f, minValidMatchPercent: 68f,
                        isHoldExercise: false, invertDirection: false,
                        jointDeviationToleranceMm: 180f, maxDeviationMm: 300f, maxAngleErrorDeg: 48f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 22f, 105f, "Controlla l'allineamento delle ginocchia!"),
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftElbow, PoseLandmark.LeftWrist, 24f, 170f, "Estendi bene il braccio in alto!")
                        });

                case ExerciseType.AirSquat:
                default:
                    return new ExerciseRuntimeSettings(
                        ExerciseType.AirSquat,
                        PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle,
                        startThresholdDeg: 152f, peakThresholdDeg: 114f, minValidMatchPercent: 68f,
                        isHoldExercise: false, invertDirection: false,
                        jointDeviationToleranceMm: 165f, maxDeviationMm: 280f, maxAngleErrorDeg: 45f,
                        new[]
                        {
                            new AngleRule(PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle, 20f, 100f, "Mantieni le ginocchia simmetriche nella discesa!"),
                            new AngleRule(PoseLandmark.RightHip, PoseLandmark.RightKnee, PoseLandmark.RightAnkle, 20f, 100f, "Mantieni le ginocchia simmetriche nella discesa!"),
                            new AngleRule(PoseLandmark.LeftShoulder, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, 24f, 100f, "Controlla l'inclinazione della schiena!")
                        });
            }
        }
    }
}
