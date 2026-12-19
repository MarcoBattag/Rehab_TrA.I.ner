using UnityEngine;
using RehabTrainer.Core;
using RehabTrainer.AR_UI;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Clean integration bridge between Module 3 (ExerciseEvaluator) and Module 4 (AR_UI:
    /// WorkoutUIManager, GhostController, CorrectionArrowController, SkeletonVisualizer)
    /// without modifying any AR_UI scripts.
    ///
    /// Also supports standalone testing with MockPoseProvider (sampling GhostController.ActiveAnimator)
    /// until Module 2 (AI Inference) supplies live BlazePose frames via <see cref="FeedExternalPose"/>.
    /// </summary>
    public class MathToARBridge : MonoBehaviour
    {
        [Header("Module 3 (Math)")]
        [SerializeField] private ExerciseEvaluator evaluator;
        [Tooltip("Optional MockPoseProvider for testing without Module 2 AI. Leave empty when using real AI.")]
        [SerializeField] private MockPoseProvider mockPoseProvider;
        [Tooltip("When enabled, MockPoseProvider automatically tracks GhostController.ActiveAnimator (Y Bot / X Bot).")]
        [SerializeField] private bool syncMockWithGhostAnimator = true;

        [Header("Module 4 (AR & UI — auto-found if empty)")]
        [SerializeField] private WorkoutUIManager uiManager;
        [SerializeField] private GhostController ghostController;
        [SerializeField] private CorrectionArrowController correctionArrow;
        [SerializeField] private SkeletonVisualizer skeletonVisualizer;

        [Header("Testing Convenience")]
        [Tooltip("Automatically disables MockFeedbackProvider in the scene so it does not overwrite real Module 3 feedback.")]
        [SerializeField] private bool disableARMockFeedbackProvider = true;

        private Animator lastSyncedGhostAnimator;

        private void Awake()
        {
            if (evaluator == null) evaluator = GetComponent<ExerciseEvaluator>();
            if (mockPoseProvider == null) mockPoseProvider = GetComponent<MockPoseProvider>();

            if (uiManager == null) uiManager = FindFirstObjectByType<WorkoutUIManager>();
            if (ghostController == null) ghostController = FindFirstObjectByType<GhostController>();
            if (correctionArrow == null) correctionArrow = FindFirstObjectByType<CorrectionArrowController>();
            if (skeletonVisualizer == null) skeletonVisualizer = FindFirstObjectByType<SkeletonVisualizer>();

            if (disableARMockFeedbackProvider)
            {
                MockFeedbackProvider arMock = FindFirstObjectByType<MockFeedbackProvider>();
                if (arMock != null && arMock.enabled)
                {
                    arMock.enabled = false;
                    Debug.Log("[MathToARBridge] MockFeedbackProvider disattivato automaticamente per usare il Modulo 3 reale.");
                }
            }
        }

        private void OnEnable()
        {
            if (evaluator != null)
            {
                evaluator.OnFeedbackUpdated += HandleFeedbackUpdated;
            }

            if (mockPoseProvider != null)
            {
                mockPoseProvider.OnPoseUpdated += HandleIncomingPose;
            }

            if (uiManager != null)
            {
                uiManager.OnExerciseSelected += HandleExerciseSelected;
                uiManager.OnWorkoutStarted += HandleExerciseSelected;
                uiManager.OnSetStarted += HandleSetStarted;
                uiManager.OnRestStarted += HandlePauseOrStop;
                uiManager.OnWorkoutEnded += HandlePauseOrStop;
            }
        }

        private void OnDisable()
        {
            if (evaluator != null)
            {
                evaluator.OnFeedbackUpdated -= HandleFeedbackUpdated;
            }

            if (mockPoseProvider != null)
            {
                mockPoseProvider.OnPoseUpdated -= HandleIncomingPose;
            }

            if (uiManager != null)
            {
                uiManager.OnExerciseSelected -= HandleExerciseSelected;
                uiManager.OnWorkoutStarted -= HandleExerciseSelected;
                uiManager.OnSetStarted -= HandleSetStarted;
                uiManager.OnRestStarted -= HandlePauseOrStop;
                uiManager.OnWorkoutEnded -= HandlePauseOrStop;
            }
        }

        private void Update()
        {
            SyncGhostAnimatorIfChanged();
        }

        /// <summary>
        /// Public entry point for Module 2 (AI BlazePose) when replacing MockPoseProvider.
        /// </summary>
        public void FeedExternalPose(PoseFrame userPose)
        {
            HandleIncomingPose(userPose);
        }

        private void SyncGhostAnimatorIfChanged()
        {
            if (ghostController == null)
                return;

            Animator active = ghostController.ActiveAnimator;
            if (active == null || active == lastSyncedGhostAnimator)
                return;

            lastSyncedGhostAnimator = active;

            // Leave ghostMaterial null on ExerciseEvaluator because GhostController owns the runtime shader material
            evaluator?.SetGhostAnimator(active, null);

            if (syncMockWithGhostAnimator && mockPoseProvider != null)
            {
                mockPoseProvider.SetTargetAnimator(active);
            }
        }

        private void HandleIncomingPose(PoseFrame userPose)
        {
            bool workoutActive = uiManager == null || uiManager.IsWorkoutActive;
            if (!workoutActive)
                return;

            SyncGhostAnimatorIfChanged();

            if (skeletonVisualizer != null)
            {
                skeletonVisualizer.UpdatePose(userPose);
            }

            if (evaluator != null)
            {
                evaluator.EvaluatePose(userPose);
            }
        }

        private void HandleFeedbackUpdated(ExerciseFeedback feedback)
        {
            if (uiManager != null && uiManager.IsWorkoutActive)
            {
                uiManager.UpdateFeedback(feedback);
            }

            if (ghostController != null)
            {
                ghostController.ApplyFeedback(feedback);
            }

            if (correctionArrow != null)
            {
                correctionArrow.ApplyFeedback(feedback);
            }
        }

        private void HandleExerciseSelected(ExerciseType exercise)
        {
            evaluator?.SetExercise(exercise);
        }

        private void HandleSetStarted(int setIndex, int totalSets)
        {
            SyncGhostAnimatorIfChanged();
            evaluator?.ResetSession();
        }

        private void HandlePauseOrStop()
        {
            ghostController?.ClearErrorHighlight(immediate: false);
            correctionArrow?.HideArrow();
        }
    }
}
