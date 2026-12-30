using System;
using RehabTrainer.Core;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Simulates both PoseFrame (33 BlazePose 3D landmarks) and ExerciseFeedback frames
    /// so the entire AR_UI / Ghost / Skeleton / Arrow layer can be tested without the
    /// AI Inference or 3D Math modules.
    ///
    /// Play Mode Keyboard Shortcuts (when Enable Keyboard Shortcuts is ON):
    ///   [E] Toggle posture error on/off (with 3D errorWorldPos &amp; correctionDir)
    ///   [R] +1 Repetition immediately
    ///   [M] Toggle smooth matching % oscillation (Green / Yellow / Red)
    /// </summary>
    public class MockFeedbackProvider : MonoBehaviour
    {
        [Header("Target UI")]
        [SerializeField] private WorkoutUIManager uiManager;

        [Header("3D Mock Skeleton Origin")]
        [Tooltip("Optional world transform where the 33 mock BlazePose landmarks are centered. If null, Default World Origin is used.")]
        [SerializeField] private Transform skeletonOrigin;
        [SerializeField] private Vector3 defaultWorldOrigin = new Vector3(0f, 0f, 2.5f);

        [Header("Simulation Mode")]
        [SerializeField] private bool autoSimulate = true;
        [SerializeField] private bool oscillateMatch = true;
        [SerializeField] private bool enableKeyboardShortcuts = true;
        [SerializeField] private bool emitOutsideWorkout = false;
        [SerializeField, Range(1f, 60f)] private float updateRateHz = 20f;

        [Header("Automatic Simulation Settings")]
        [SerializeField, Min(0.5f)] private float repIntervalSeconds = 3.0f;
        [SerializeField, Min(1f)] private float matchCycleSeconds = 10.0f;
        [SerializeField, Range(0f, 100f)] private float errorTriggerThreshold = 75f;

        [Header("Manual / Inspector Override")]
        [SerializeField, Range(0f, 100f)] private float manualMatchPercent = 88f;
        [SerializeField, Min(0)] private int manualRepCount = 0;
        [SerializeField] private bool manualHasError = false;
        [SerializeField] private string manualCorrectionMessage = "Ginocchio troppo avanti";

        /// <summary>Raised whenever a new simulated 33-landmark PoseFrame is emitted.</summary>
        public event Action<PoseFrame> OnPoseFrameGenerated;

        /// <summary>Raised whenever a new simulated ExerciseFeedback frame is emitted.</summary>
        public event Action<ExerciseFeedback> OnFeedbackGenerated;

        /// <summary>Most recently generated PoseFrame (33 landmarks).</summary>
        public PoseFrame LastPoseFrame { get; private set; }

        /// <summary>Most recently generated ExerciseFeedback frame.</summary>
        public ExerciseFeedback LastFeedback { get; private set; }

        private ExerciseType _activeExercise = ExerciseType.AirSquat;
        private bool _isSimulating;
        private float _elapsed;
        private float _emitTimer;
        private float _repTimer;
        private int _simulatedReps;
        private int _messageIndex;
        private bool _wasInError;
        private bool _forceEmitNow;

        private readonly Vector3[] _landmarkBuffer = new Vector3[PoseFrame.LandmarkCount];
        private readonly float[] _visibilityBuffer = new float[PoseFrame.LandmarkCount];

        private void Awake()
        {
            LastPoseFrame = PoseFrame.CreateEmpty();
            LastFeedback = ExerciseFeedback.Default(_activeExercise);
        }

        private void Start()
        {
            if (skeletonOrigin == null)
            {
                GhostController ghost = FindFirstObjectByType<GhostController>();
                if (ghost != null)
                    skeletonOrigin = ghost.transform;
            }
        }

        private void OnEnable()
        {
            if (uiManager != null)
            {
                uiManager.OnExerciseSelected += HandleExerciseSelected;
                uiManager.OnSetStarted += HandleSetStarted;
                uiManager.OnRestStarted += HandleRestStarted;
                uiManager.OnWorkoutEnded += HandleWorkoutEnded;
            }
        }

        private void OnDisable()
        {
            if (uiManager != null)
            {
                uiManager.OnExerciseSelected -= HandleExerciseSelected;
                uiManager.OnSetStarted -= HandleSetStarted;
                uiManager.OnRestStarted -= HandleRestStarted;
                uiManager.OnWorkoutEnded -= HandleWorkoutEnded;
            }
        }

        private void Update()
        {
            bool workoutActive = uiManager != null && uiManager.IsWorkoutActive;
            bool canEmit = emitOutsideWorkout || (_isSimulating && (uiManager == null || workoutActive));
            if (!canEmit)
                return;

            if (enableKeyboardShortcuts)
                HandleKeyboardShortcuts();

            float dt = Time.deltaTime;
            _elapsed += dt;
            _emitTimer += dt;

            float emitInterval = 1f / Mathf.Max(1f, updateRateHz);
            if (!_forceEmitNow && _emitTimer < emitInterval)
                return;

            _forceEmitNow = false;
            float stepDelta = _emitTimer;
            _emitTimer = 0f;

            EmitSimulatedFrame(stepDelta);
        }

        private void HandleKeyboardShortcuts()
        {
            // [E] Toggle posture error on/off
            if (WasKeyPressedThisFrame(KeyCode.E))
            {
                autoSimulate = false;
                manualHasError = !manualHasError;
                manualMatchPercent = manualHasError ? 38f : 92f;
                manualCorrectionMessage = GetMockCorrectionMessage(_activeExercise, _messageIndex++);
                _forceEmitNow = true;
                Debug.Log($"[MockFeedbackProvider] [E] Errore postura: {(manualHasError ? "ATTIVO (" + manualCorrectionMessage + ")" : "DISATTIVO")}");
            }

            // [R] +1 Rep immediately
            if (WasKeyPressedThisFrame(KeyCode.R))
            {
                if (autoSimulate)
                    _simulatedReps++;
                else
                    manualRepCount++;

                _forceEmitNow = true;
                Debug.Log($"[MockFeedbackProvider] [R] +1 Rep (totale serie: {(autoSimulate ? _simulatedReps : manualRepCount)})");
            }

            // [M] Toggle match % oscillation
            if (WasKeyPressedThisFrame(KeyCode.M))
            {
                oscillateMatch = !oscillateMatch;
                _forceEmitNow = true;
                Debug.Log($"[MockFeedbackProvider] [M] Oscillazione Matching %: {(oscillateMatch ? "ON" : "OFF")}");
            }
        }

        private static bool WasKeyPressedThisFrame(KeyCode key)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                switch (key)
                {
                    case KeyCode.E: return kb.eKey.wasPressedThisFrame;
                    case KeyCode.R: return kb.rKey.wasPressedThisFrame;
                    case KeyCode.M: return kb.mKey.wasPressedThisFrame;
                }
            }
            return false;
#else
            return Input.GetKeyDown(key);
#endif
        }

        private void EmitSimulatedFrame(float stepDelta)
        {
            float matchPercent;
            int repCount;
            bool hasError;
            string message;

            if (autoSimulate)
            {
                matchPercent = oscillateMatch ? EvaluateOscillatingMatch() : manualMatchPercent;

                _repTimer += stepDelta;
                float activeInterval = WorkoutUIManager.IsHoldExercise(_activeExercise) ? 1.0f : repIntervalSeconds;
                if (_repTimer >= activeInterval)
                {
                    _repTimer -= activeInterval;
                    if (matchPercent >= 50f)
                        _simulatedReps++;
                }

                hasError = matchPercent < errorTriggerThreshold;
                if (hasError && !_wasInError)
                    _messageIndex++;
                _wasInError = hasError;

                repCount = _simulatedReps;
                message = hasError ? GetMockCorrectionMessage(_activeExercise, _messageIndex) : string.Empty;
            }
            else
            {
                matchPercent = oscillateMatch ? EvaluateOscillatingMatch() : Mathf.Clamp(manualMatchPercent, 0f, 100f);
                repCount = Mathf.Max(0, manualRepCount);
                hasError = manualHasError;
                message = hasError ? manualCorrectionMessage : string.Empty;
            }

            PoseLandmark errorJoint = GetMockErrorJoint(_activeExercise);
            PoseFrame poseFrame = BuildMockPoseFrame(hasError, errorJoint, out Vector3 errorWorldPos, out Vector3 correctionDir);

            float errorRatio = 1f - (matchPercent / 100f);
            ExerciseFeedback feedback = new ExerciseFeedback
            {
                exercise = _activeExercise,
                repCount = repCount,
                matchPercent = matchPercent,
                meanDeviationMm = Mathf.Lerp(8f, 95f, errorRatio),
                meanAngleErrorDeg = Mathf.Lerp(2f, 28f, errorRatio),
                spatialJitterMm = UnityEngine.Random.Range(1.5f, 4.5f),
                hasError = hasError,
                errorJoint = errorJoint,
                errorWorldPos = errorWorldPos,
                correctionDir = correctionDir,
                message = message
            };

            LastPoseFrame = poseFrame;
            LastFeedback = feedback;

            OnPoseFrameGenerated?.Invoke(poseFrame);
            OnFeedbackGenerated?.Invoke(feedback);

            if (uiManager != null && uiManager.IsWorkoutActive)
            {
                uiManager.UpdateFeedback(feedback);
            }
        }

        private float EvaluateOscillatingMatch()
        {
            float phase = (_elapsed / Mathf.Max(1f, matchCycleSeconds)) * Mathf.PI * 2f;
            float normalizedWave = 0.5f + 0.5f * Mathf.Cos(phase);
            return Mathf.Lerp(25f, 98f, normalizedWave);
        }

        /// <summary>
        /// Builds a 33-landmark BlazePose PoseFrame centered at SkeletonOrigin (or DefaultWorldOrigin),
        /// animated with a gentle squat/exercise motion, and applies an offset to errorJoint when hasError is true.
        /// </summary>
        private PoseFrame BuildMockPoseFrame(
            bool hasError,
            PoseLandmark errorJoint,
            out Vector3 errorWorldPos,
            out Vector3 correctionDir)
        {
            Vector3 origin = skeletonOrigin != null ? skeletonOrigin.position : defaultWorldOrigin;
            Quaternion rot = skeletonOrigin != null ? skeletonOrigin.rotation : Quaternion.identity;

            // Smooth vertical exercise cycle (0 = standing, 1 = bottom of squat)
            float squatDepth = 0.5f - 0.5f * Mathf.Cos(_elapsed * 2.1f);
            float hipDrop = squatDepth * 0.34f;
            float kneeBendZ = squatDepth * 0.16f;

            // Local humanoid proportions (meters, feet at y = 0, facing +Z)
            SetJoint(PoseLandmark.Nose,            new Vector3(0.00f, 1.62f - hipDrop,  0.08f), origin, rot);
            SetJoint(PoseLandmark.LeftEyeInner,    new Vector3(-0.02f, 1.65f - hipDrop, 0.07f), origin, rot);
            SetJoint(PoseLandmark.LeftEye,         new Vector3(-0.04f, 1.65f - hipDrop, 0.06f), origin, rot);
            SetJoint(PoseLandmark.LeftEyeOuter,    new Vector3(-0.06f, 1.65f - hipDrop, 0.05f), origin, rot);
            SetJoint(PoseLandmark.RightEyeInner,   new Vector3( 0.02f, 1.65f - hipDrop, 0.07f), origin, rot);
            SetJoint(PoseLandmark.RightEye,        new Vector3( 0.04f, 1.65f - hipDrop, 0.06f), origin, rot);
            SetJoint(PoseLandmark.RightEyeOuter,   new Vector3( 0.06f, 1.65f - hipDrop, 0.05f), origin, rot);
            SetJoint(PoseLandmark.LeftEar,         new Vector3(-0.08f, 1.63f - hipDrop, 0.00f), origin, rot);
            SetJoint(PoseLandmark.RightEar,        new Vector3( 0.08f, 1.63f - hipDrop, 0.00f), origin, rot);
            SetJoint(PoseLandmark.MouthLeft,       new Vector3(-0.03f, 1.57f - hipDrop, 0.07f), origin, rot);
            SetJoint(PoseLandmark.MouthRight,      new Vector3( 0.03f, 1.57f - hipDrop, 0.07f), origin, rot);

            // Shoulders & Arms
            SetJoint(PoseLandmark.LeftShoulder,    new Vector3(-0.20f, 1.42f - hipDrop,  0.00f), origin, rot);
            SetJoint(PoseLandmark.RightShoulder,   new Vector3( 0.20f, 1.42f - hipDrop,  0.00f), origin, rot);
            SetJoint(PoseLandmark.LeftElbow,       new Vector3(-0.26f, 1.14f - hipDrop,  0.08f + squatDepth * 0.14f), origin, rot);
            SetJoint(PoseLandmark.RightElbow,      new Vector3( 0.26f, 1.14f - hipDrop,  0.08f + squatDepth * 0.14f), origin, rot);
            SetJoint(PoseLandmark.LeftWrist,       new Vector3(-0.22f, 0.96f - hipDrop,  0.22f + squatDepth * 0.22f), origin, rot);
            SetJoint(PoseLandmark.RightWrist,      new Vector3( 0.22f, 0.96f - hipDrop,  0.22f + squatDepth * 0.22f), origin, rot);
            SetJoint(PoseLandmark.LeftPinky,       new Vector3(-0.23f, 0.92f - hipDrop,  0.26f + squatDepth * 0.22f), origin, rot);
            SetJoint(PoseLandmark.RightPinky,      new Vector3( 0.23f, 0.92f - hipDrop,  0.26f + squatDepth * 0.22f), origin, rot);
            SetJoint(PoseLandmark.LeftIndex,       new Vector3(-0.21f, 0.92f - hipDrop,  0.28f + squatDepth * 0.22f), origin, rot);
            SetJoint(PoseLandmark.RightIndex,      new Vector3( 0.21f, 0.92f - hipDrop,  0.28f + squatDepth * 0.22f), origin, rot);
            SetJoint(PoseLandmark.LeftThumb,       new Vector3(-0.19f, 0.94f - hipDrop,  0.25f + squatDepth * 0.22f), origin, rot);
            SetJoint(PoseLandmark.RightThumb,      new Vector3( 0.19f, 0.94f - hipDrop,  0.25f + squatDepth * 0.22f), origin, rot);

            // Hips, Knees, Ankles, Feet
            SetJoint(PoseLandmark.LeftHip,         new Vector3(-0.12f, 0.94f - hipDrop, -squatDepth * 0.14f), origin, rot);
            SetJoint(PoseLandmark.RightHip,        new Vector3( 0.12f, 0.94f - hipDrop, -squatDepth * 0.14f), origin, rot);
            SetJoint(PoseLandmark.LeftKnee,        new Vector3(-0.14f, 0.50f - hipDrop * 0.35f,  kneeBendZ), origin, rot);
            SetJoint(PoseLandmark.RightKnee,       new Vector3( 0.14f, 0.50f - hipDrop * 0.35f,  kneeBendZ), origin, rot);
            SetJoint(PoseLandmark.LeftAnkle,       new Vector3(-0.14f, 0.08f,  0.00f), origin, rot);
            SetJoint(PoseLandmark.RightAnkle,      new Vector3( 0.14f, 0.08f,  0.00f), origin, rot);
            SetJoint(PoseLandmark.LeftHeel,        new Vector3(-0.14f, 0.02f, -0.05f), origin, rot);
            SetJoint(PoseLandmark.RightHeel,       new Vector3( 0.14f, 0.02f, -0.05f), origin, rot);
            SetJoint(PoseLandmark.LeftFootIndex,   new Vector3(-0.14f, 0.02f,  0.14f), origin, rot);
            SetJoint(PoseLandmark.RightFootIndex,  new Vector3( 0.14f, 0.02f,  0.14f), origin, rot);

            int errIdx = (int)errorJoint;
            Vector3 idealPos = _landmarkBuffer[errIdx];
            if (hasError)
            {
                Vector3 localErrorOffset = GetMockErrorOffset(errorJoint);
                Vector3 worldOffset = rot * localErrorOffset;
                _landmarkBuffer[errIdx] = idealPos + worldOffset;
                errorWorldPos = _landmarkBuffer[errIdx];
                correctionDir = (-worldOffset).normalized;
            }
            else
            {
                errorWorldPos = idealPos;
                correctionDir = Vector3.zero;
            }

            return new PoseFrame
            {
                isDetected = true,
                landmarks = _landmarkBuffer,
                visibility = _visibilityBuffer,
                timestamp = Time.time,
                inferenceTimeMs = 12.5f,
                usedGpu = true
            };
        }

        private void SetJoint(PoseLandmark joint, Vector3 localPos, Vector3 origin, Quaternion rot)
        {
            int idx = (int)joint;
            _landmarkBuffer[idx] = origin + rot * localPos;
            _visibilityBuffer[idx] = 0.98f;
        }

        private static Vector3 GetMockErrorOffset(PoseLandmark joint)
        {
            switch (joint)
            {
                case PoseLandmark.LeftKnee:
                case PoseLandmark.RightKnee:
                    return new Vector3(0f, 0f, 0.18f);   // Knee too far forward -> correct backward
                case PoseLandmark.LeftHip:
                case PoseLandmark.RightHip:
                    return new Vector3(0f, -0.16f, 0f);  // Hip sagging -> correct upward
                case PoseLandmark.LeftElbow:
                case PoseLandmark.RightElbow:
                    return new Vector3(-0.15f, 0f, 0f);  // Elbow flaring out -> correct inward
                default:
                    return new Vector3(0f, -0.14f, 0.08f);
            }
        }

        private void HandleExerciseSelected(ExerciseType exercise)
        {
            _activeExercise = exercise;
            ResetSimulation();
            _isSimulating = false; // Wait for 5s countdown -> OnSetStarted
        }

        private void HandleSetStarted(int currentSet, int totalSets)
        {
            _simulatedReps = 0;
            manualRepCount = 0;
            _repTimer = 0f;
            _emitTimer = 0f;
            _isSimulating = true;
        }

        private void HandleRestStarted()
        {
            _isSimulating = false;
        }

        private void HandleWorkoutEnded()
        {
            _isSimulating = false;
        }

        /// <summary>
        /// Resets internal timers and rep counters for a new session.
        /// </summary>
        public void ResetSimulation()
        {
            _elapsed = 0f;
            _emitTimer = 0f;
            _repTimer = 0f;
            _simulatedReps = 0;
            manualRepCount = 0;
            _messageIndex = 0;
            _wasInError = false;
            LastFeedback = ExerciseFeedback.Default(_activeExercise);
        }

        private static string GetMockCorrectionMessage(ExerciseType exercise, int index)
        {
            string[] messages;
            switch (exercise)
            {
                case ExerciseType.AirSquat:
                    messages = new[]
                    {
                        "Ginocchia troppo avanti",
                        "Mantieni la schiena dritta",
                        "Scendi leggermente di più"
                    };
                    break;
                case ExerciseType.PushUp:
                    messages = new[]
                    {
                        "Non abbassare i fianchi",
                        "Tieni i gomiti più vicini al busto",
                        "Allinea testa e colonna"
                    };
                    break;
                case ExerciseType.Plank:
                    messages = new[]
                    {
                        "Solleva leggermente il bacino",
                        "Contrai l'addome e stabilizza le spalle",
                        "Allinea collo e schiena"
                    };
                    break;
                case ExerciseType.Situps:
                    messages = new[]
                    {
                        "Non tirare il collo con le mani",
                        "Controlla la discesa del busto",
                        "Mantieni i piedi stabili a terra"
                    };
                    break;
                case ExerciseType.KettlebellSwing:
                    messages = new[]
                    {
                        "Estendi le anche con più controllo",
                        "Non inarcare la zona lombare",
                        "Mantieni le spalle basse"
                    };
                    break;
                case ExerciseType.Snatch:
                    messages = new[]
                    {
                        "Tieni il peso vicino al baricentro",
                        "Stabilizza il polso in alto",
                        "Allinea ginocchia e punte dei piedi"
                    };
                    break;
                case ExerciseType.Affondi:
                    messages = new[]
                    {
                        "Mantieni il busto eretto",
                        "Allinea il ginocchio anteriore alla caviglia",
                        "Controlla la discesa dell'affondo"
                    };
                    break;
                case ExerciseType.ChildPose:
                    messages = new[]
                    {
                        "Avvicina i glutei ai talloni",
                        "Rilassa spalle e schiena verso terra",
                        "Allunga bene le braccia in avanti"
                    };
                    break;
                case ExerciseType.GluteBridge:
                    messages = new[]
                    {
                        "Solleva il bacino allineando spalle e ginocchia",
                        "Spingi sui talloni e contrai i glutei",
                        "Non chiudere le ginocchia verso l'interno"
                    };
                    break;
                case ExerciseType.KneesToChest:
                    messages = new[]
                    {
                        "Avvicina le ginocchia al petto",
                        "Mantieni la schiena e la testa appoggiate a terra",
                        "Rilassa le spalle sul tappetino"
                    };
                    break;
                default:
                    messages = new[] { "Correggi la postura" };
                    break;
            }

            return messages[Mathf.Abs(index) % messages.Length];
        }

        private static PoseLandmark GetMockErrorJoint(ExerciseType exercise)
        {
            switch (exercise)
            {
                case ExerciseType.AirSquat:        return PoseLandmark.LeftKnee;
                case ExerciseType.PushUp:          return PoseLandmark.LeftElbow;
                case ExerciseType.Plank:           return PoseLandmark.LeftHip;
                case ExerciseType.Situps:          return PoseLandmark.LeftShoulder;
                case ExerciseType.KettlebellSwing: return PoseLandmark.RightHip;
                case ExerciseType.Snatch:          return PoseLandmark.RightShoulder;
                case ExerciseType.Affondi:         return PoseLandmark.LeftKnee;
                case ExerciseType.ChildPose:       return PoseLandmark.LeftHip;
                case ExerciseType.GluteBridge:     return PoseLandmark.LeftHip;
                case ExerciseType.KneesToChest:    return PoseLandmark.LeftKnee;
                default:                           return PoseLandmark.LeftKnee;
            }
        }

        #region Inspector Context Menu Helpers

        [ContextMenu("Manual: +1 Rep")]
        private void ContextAddRep()
        {
            autoSimulate = false;
            manualRepCount++;
            _forceEmitNow = true;
        }

        [ContextMenu("Manual: Good Posture (92%)")]
        private void ContextGoodPosture()
        {
            autoSimulate = false;
            oscillateMatch = false;
            manualMatchPercent = 92f;
            manualHasError = false;
            _forceEmitNow = true;
        }

        [ContextMenu("Manual: Warning Posture (65%)")]
        private void ContextWarningPosture()
        {
            autoSimulate = false;
            oscillateMatch = false;
            manualMatchPercent = 65f;
            manualHasError = true;
            manualCorrectionMessage = GetMockCorrectionMessage(_activeExercise, 0);
            _forceEmitNow = true;
        }

        [ContextMenu("Manual: Error Posture (32%)")]
        private void ContextErrorPosture()
        {
            autoSimulate = false;
            oscillateMatch = false;
            manualMatchPercent = 32f;
            manualHasError = true;
            manualCorrectionMessage = GetMockCorrectionMessage(_activeExercise, 1);
            _forceEmitNow = true;
        }

        #endregion
    }
}
