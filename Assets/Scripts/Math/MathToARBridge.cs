using UnityEngine;
using UnityEngine.Video;
using RehabTrainer.Core;
using RehabTrainer.AI;
using RehabTrainer.AR_UI;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Full end-to-end integration bridge connecting:
    /// - Module 1-2 (PosePipelineController: Webcam/ARCamera -> BlazePose ONNX -> One-Euro Filter)
    /// - Module 3 (ExerciseEvaluator: 3D Math, RepCounterFSM, JitterTracker)
    /// - Module 4 (WorkoutUIManager, GhostController, CorrectionArrowController, SkeletonVisualizer)
    ///
    /// Automatically uses live AI if PoseAIPipeline is present in the scene (displaying the PC webcam
    /// fullscreen behind the 3D Ghost Avatar like AR mode), or falls back cleanly to MockPoseProvider.
    /// </summary>
    public class MathToARBridge : MonoBehaviour
    {
        [Header("Module 1-2 (AI Pipeline — auto-found if in scene)")]
        [SerializeField] private PosePipelineController aiPipeline;
        [Tooltip("When PosePipelineController is active in the scene, automatically use live AI and disable MockPoseProvider.")]
        [SerializeField] private bool preferLiveAIOverMock = true;

        [Header("Module 3 (Math)")]
        [SerializeField] private ExerciseEvaluator evaluator;
        [Tooltip("Fallback MockPoseProvider used only when no active PosePipelineController is present.")]
        [SerializeField] private MockPoseProvider mockPoseProvider;
        [Tooltip("When using MockPoseProvider, automatically track GhostController.ActiveAnimator (Y Bot / X Bot).")]
        [SerializeField] private bool syncMockWithGhostAnimator = true;

        [Header("Module 4 (AR & UI — auto-found if empty)")]
        [SerializeField] private WorkoutUIManager uiManager;
        [SerializeField] private GhostController ghostController;
        [SerializeField] private CorrectionArrowController correctionArrow;
        [SerializeField] private SkeletonVisualizer skeletonVisualizer;

        [Header("Ghost Digital Twin Sync (0.0 <-> 0.5)")]
        [Tooltip("Synchronizes the visible Ghost Avatar smoothly to the user's real-time exercise depth (0.0 = Start, 0.5 = Peak).")]
        [SerializeField] private bool enableDigitalTwinGhostSync = true;
        [SerializeField, Range(1f, 20f)] private float phaseScrubSmoothRate = 10f;
        [Tooltip("Default Animator speed used when Digital Twin Sync is OFF or for isometric exercises.")]
        [SerializeField, Range(0.2f, 1.5f)] private float baseGhostSpeed = 0.65f;

        [Header("Testing & Webcam Background (PC / Editor)")]
        [Tooltip("Automatically disables MockFeedbackProvider in the scene so it does not overwrite real Module 3 feedback.")]
        [SerializeField] private bool disableARMockFeedbackProvider = true;
        [Tooltip("When using TestVideoOrTexture mode, holds the video at 00:00 and starts it at the exact frame the Ghost starts the set.")]
        [SerializeField] private bool syncTestVideoWithWorkout = true;
        [Tooltip("Renders the PC webcam fullscreen behind the 3D Ghost Avatar (simulating ARCameraBackground in Editor/Simulator).")]
        [SerializeField] private bool showFullscreenWebcamBackground = true;
        [Tooltip("Keep full body (head to feet) visible without vertical cropping on wider screens/tablets.")]
        [SerializeField] private bool fitFullBodyWithoutCropping = true;
        [Tooltip("Shows a small unobtrusive AI latency/FPS readout during active workouts.")]
        [SerializeField] private bool showBenchmarkReadout = true;

        private Animator lastSyncedGhostAnimator;
        private bool usingLiveAI;

        // Digital Twin continuous phase sync state
        private float smoothedCyclePhase;
        private bool cyclePhaseInitialized;
        private bool videoHeldForSetStart;

        // Fixed-rotation anchor for the 3D user skeleton so rotating the Ghost ("Ruota 90°")
        // rotates ONLY the Ghost Avatar without spinning the user's live skeleton
        private GameObject skeletonFixedAnchorObj;

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

        // Runtime fullscreen webcam background (3D URP/Unlit Quad parented behind the Ghost Avatar,
        // avoiding Unity 6 URP RenderGraph issues with ScreenSpaceCamera Canvases in Device Simulator)
        private GameObject webcamBgQuadObj;
        private Material webcamBgMaterial;
        private Camera attachedCamera;
        private GUIStyle benchmarkLabelStyle;

        private void Awake()
        {
            if (evaluator == null) evaluator = GetComponent<ExerciseEvaluator>();
            if (mockPoseProvider == null) mockPoseProvider = GetComponent<MockPoseProvider>();

            if (aiPipeline == null) aiPipeline = FindFirstObjectByType<PosePipelineController>();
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
                    Debug.Log("[MathToARBridge] MockFeedbackProvider disattivato automaticamente.");
                }
            }

            usingLiveAI = preferLiveAIOverMock && aiPipeline != null && aiPipeline.isActiveAndEnabled;

            if (usingLiveAI)
            {
                if (mockPoseProvider != null && mockPoseProvider.enabled)
                {
                    mockPoseProvider.enabled = false;
                }

                if (ghostController != null)
                {
                    EnsureSkeletonFixedAnchor();
                    aiPipeline.SetSkeletonOrigin(skeletonFixedAnchorObj.transform);
                }

                if (showFullscreenWebcamBackground)
                {
                    CreateFullscreenWebcamBackground();
                }

                Debug.Log("[MathToARBridge] Modalità LIVE AI attiva (PosePipelineController -> ExerciseEvaluator -> AR_UI).");
            }
            else
            {
                Debug.Log("[MathToARBridge] Modalità MOCK attiva (MockPoseProvider -> ExerciseEvaluator -> AR_UI).");
            }
        }

        private void OnEnable()
        {
            if (evaluator != null)
            {
                evaluator.OnFeedbackUpdated += HandleFeedbackUpdated;
            }

            if (usingLiveAI && aiPipeline != null)
            {
                aiPipeline.OnPoseFrameReady += HandleIncomingPose;
            }
            else if (mockPoseProvider != null)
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

            if (aiPipeline != null)
            {
                aiPipeline.OnPoseFrameReady -= HandleIncomingPose;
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

        private void OnDestroy()
        {
            if (skeletonFixedAnchorObj != null)
            {
                Destroy(skeletonFixedAnchorObj);
            }
            if (webcamBgQuadObj != null)
            {
                Destroy(webcamBgQuadObj);
            }
            if (webcamBgMaterial != null)
            {
                Destroy(webcamBgMaterial);
            }
        }

        private void Update()
        {
            SyncGhostAnimatorIfChanged();
            UpdateSkeletonFixedAnchorPosition();
            UpdateTestVideoSync();
            UpdateFullscreenWebcamBackground();
            UpdateDigitalTwinGhostSync();
        }

        /// <summary>
        /// Public entry point for feeding poses manually if needed.
        /// </summary>
        public void FeedExternalPose(PoseFrame userPose)
        {
            HandleIncomingPose(userPose);
        }

        private void CreateFullscreenWebcamBackground()
        {
            attachedCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (attachedCamera == null)
                return;

            webcamBgQuadObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            webcamBgQuadObj.name = "WebcamBackgroundQuad";

            // Remove collider so it never blocks AR/UI raycasts
            Collider col = webcamBgQuadObj.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            webcamBgQuadObj.transform.SetParent(attachedCamera.transform, false);
            webcamBgQuadObj.transform.localRotation = Quaternion.identity;

            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null)
                unlitShader = Shader.Find("Unlit/Texture");

            if (unlitShader != null)
            {
                webcamBgMaterial = new Material(unlitShader)
                {
                    name = "WebcamBackground (Runtime)"
                };

                MeshRenderer renderer = webcamBgQuadObj.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = webcamBgMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            webcamBgQuadObj.SetActive(false);
        }

        private void UpdateFullscreenWebcamBackground()
        {
            if (webcamBgQuadObj == null || webcamBgMaterial == null)
                return;

            if (!showFullscreenWebcamBackground || !usingLiveAI || aiPipeline == null)
            {
                if (webcamBgQuadObj.activeSelf)
                    webcamBgQuadObj.SetActive(false);
                return;
            }

            CameraFrameProvider cam = aiPipeline.CameraProvider;
            bool isInWorkoutScreen = uiManager == null || uiManager.CurrentState == WorkoutUIManager.UIState.Workout;
            bool shouldShow = isInWorkoutScreen &&
                              cam != null &&
                              cam.IsReady &&
                              !cam.IsUsingARCamera &&
                              cam.SquareFrameTexture != null;

            if (webcamBgQuadObj.activeSelf != shouldShow)
            {
                webcamBgQuadObj.SetActive(shouldShow);
            }

            if (!shouldShow)
                return;

            if (attachedCamera == null)
            {
                attachedCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
                if (attachedCamera == null)
                    return;
                webcamBgQuadObj.transform.SetParent(attachedCamera.transform, false);
                webcamBgQuadObj.transform.localRotation = Quaternion.identity;
            }

            // Place well behind the 3D Ghost Avatar (z ~ 2.5m) inside camera clip planes
            float distance = Mathf.Clamp(25f, attachedCamera.nearClipPlane + 8f, attachedCamera.farClipPlane - 2f);
            webcamBgQuadObj.transform.localPosition = new Vector3(0f, 0f, distance);

            // Compute exact camera frustum dimensions at that distance and cover-fit the webcam aspect ratio
            float frustumHeight = 2f * distance * Mathf.Tan(attachedCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float frustumWidth = frustumHeight * Mathf.Max(0.1f, attachedCamera.aspect);
            float contentAspect = Mathf.Max(0.1f, cam.OrientedAspectRatio);

            float quadWidth;
            float quadHeight;
            if (fitFullBodyWithoutCropping)
            {
                // Contain/Fit mode: preserves full head-to-feet height without vertical cropping
                if (contentAspect >= attachedCamera.aspect)
                {
                    quadWidth = frustumWidth;
                    quadHeight = quadWidth / contentAspect;
                }
                else
                {
                    quadHeight = frustumHeight;
                    quadWidth = quadHeight * contentAspect;
                }
            }
            else
            {
                // Cover mode: fills 100% of screen area (may crop top/bottom or sides)
                if (contentAspect >= attachedCamera.aspect)
                {
                    quadHeight = frustumHeight;
                    quadWidth = quadHeight * contentAspect;
                }
                else
                {
                    quadWidth = frustumWidth;
                    quadHeight = quadWidth / contentAspect;
                }
            }

            webcamBgQuadObj.transform.localScale = new Vector3(quadWidth, quadHeight, 1f);

            // Bind SquareFrameTexture and crop out black letterbox bars cleanly via UV tiling/offset
            Vector4 lb = cam.LetterboxScaleOffset;
            webcamBgMaterial.SetTexture(BaseMapId, cam.SquareFrameTexture);
            webcamBgMaterial.SetTextureScale(BaseMapId, new Vector2(Mathf.Max(0.01f, lb.x), Mathf.Max(0.01f, lb.y)));
            webcamBgMaterial.SetTextureOffset(BaseMapId, new Vector2(lb.z, lb.w));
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

            if (usingLiveAI && aiPipeline != null)
            {
                EnsureSkeletonFixedAnchor();
                aiPipeline.SetSkeletonOrigin(skeletonFixedAnchorObj.transform);
            }
            else if (syncMockWithGhostAnimator && mockPoseProvider != null)
            {
                mockPoseProvider.SetTargetAnimator(active);
            }
        }

        private void EnsureSkeletonFixedAnchor()
        {
            if (skeletonFixedAnchorObj == null)
            {
                skeletonFixedAnchorObj = new GameObject("SkeletonFixedAnchor");
                skeletonFixedAnchorObj.transform.rotation = Quaternion.identity;
            }

            UpdateSkeletonFixedAnchorPosition();
        }

        private void UpdateSkeletonFixedAnchorPosition()
        {
            if (skeletonFixedAnchorObj == null || ghostController == null)
                return;

            // Follow AR room position of the Ghost while keeping rotation fixed to camera space
            skeletonFixedAnchorObj.transform.position = ghostController.transform.position;
            skeletonFixedAnchorObj.transform.rotation = Quaternion.identity;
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
            float startTime = evaluator != null ? evaluator.GhostStartNormalizedTime : 0f;
            ForceGhostToExerciseState(exercise, startTime);
        }

        private void HandleSetStarted(int setIndex, int totalSets)
        {
            SyncGhostAnimatorIfChanged();
            evaluator?.ResetSession();
            cyclePhaseInitialized = false;

            if (evaluator != null)
            {
                ForceGhostToExerciseState(evaluator.ActiveExercise, evaluator.GhostStartNormalizedTime);
            }
            ghostController?.SetPlaybackSpeed(baseGhostSpeed);

            if (syncTestVideoWithWorkout && usingLiveAI && aiPipeline != null)
            {
                VideoPlayer vp = aiPipeline.GetComponent<VideoPlayer>();
                if (vp != null)
                {
                    vp.time = 0d;
                    vp.Play();
                    videoHeldForSetStart = false;
                }
            }
        }

        private void HandlePauseOrStop()
        {
            ghostController?.ClearErrorHighlight(immediate: false);
            ghostController?.SetPlaybackSpeed(baseGhostSpeed);
            correctionArrow?.HideArrow();

            if (syncTestVideoWithWorkout && usingLiveAI && aiPipeline != null)
            {
                VideoPlayer vp = aiPipeline.GetComponent<VideoPlayer>();
                if (vp != null && vp.isPlaying)
                {
                    vp.Pause();
                    vp.time = 0d;
                    videoHeldForSetStart = true;
                }
            }
        }

        private void UpdateTestVideoSync()
        {
            if (!syncTestVideoWithWorkout || !usingLiveAI || aiPipeline == null || uiManager == null)
                return;

            // Hold test video on frame 0 during menus / Ready / Countdown until the exact frame the set starts
            if (!uiManager.IsWorkoutActive && !videoHeldForSetStart)
            {
                CameraFrameProvider cam = aiPipeline.CameraProvider;
                VideoPlayer vp = aiPipeline.GetComponent<VideoPlayer>();
                if (vp != null && cam != null && cam.IsReady && vp.isPlaying)
                {
                    vp.Pause();
                    vp.time = 0d;
                    videoHeldForSetStart = true;
                }
            }
        }

        /// <summary>
        /// Digital Twin Continuous Sync: smoothly maps the user's real-time exercise depth [0..1]
        /// onto the Ghost Animator's continuous curve [0.0 = Start <-> 0.5 = Peak] with zero jumps,
        /// explicitly playing the active exercise state so Animator never stalls on default state.
        /// </summary>
        private void UpdateDigitalTwinGhostSync()
        {
            if (!enableDigitalTwinGhostSync || evaluator == null || ghostController == null)
                return;

            bool workoutActive = uiManager == null || uiManager.IsWorkoutActive;
            Animator ghostAnim = ghostController.ActiveAnimator;
            if (!workoutActive || ghostAnim == null)
                return;

            // Isometric hold exercises (e.g. Plank) do not have a Start <-> Peak cycle
            if (evaluator.CurrentFsmState == RepState.Holding)
                return;

            float dt = Time.deltaTime;
            if (dt <= 0.0001f)
                return;

            float targetNormalizedTime = Mathf.Lerp(
                evaluator.GhostStartNormalizedTime,
                evaluator.GhostPeakNormalizedTime,
                Mathf.Clamp01(evaluator.UserPhase01));
            if (!cyclePhaseInitialized)
            {
                smoothedCyclePhase = targetNormalizedTime;
                cyclePhaseInitialized = true;
            }
            else
            {
                float scrubT = 1f - Mathf.Exp(-phaseScrubSmoothRate * dt);
                smoothedCyclePhase = Mathf.Lerp(smoothedCyclePhase, targetNormalizedTime, scrubT);
            }

            int targetStateHash = ResolveExerciseStateHash(ghostAnim, evaluator.ActiveExercise);
            ghostAnim.speed = 0f;
            ghostAnim.Play(targetStateHash, 0, smoothedCyclePhase);
        }

        private void ForceGhostToExerciseState(ExerciseType exercise, float normalizedTime)
        {
            if (ghostController == null || ghostController.ActiveAnimator == null)
                return;

            Animator anim = ghostController.ActiveAnimator;
            int hash = ResolveExerciseStateHash(anim, exercise);
            anim.Play(hash, 0, normalizedTime);
            anim.Update(0f);
        }

        private static int ResolveExerciseStateHash(Animator anim, ExerciseType exercise)
        {
            string stateName = exercise switch
            {
                ExerciseType.AirSquat => "Squat",
                ExerciseType.PushUp => "Push Up",
                ExerciseType.Plank => "Plank",
                ExerciseType.Situps => "Situps",
                ExerciseType.KettlebellSwing => "KettlebellSwing",
                ExerciseType.Snatch => "Snatch",
                _ => "Squat"
            };

            int hash = Animator.StringToHash(stateName);
            if (anim != null && anim.HasState(0, hash))
                return hash;

            return anim != null ? anim.GetCurrentAnimatorStateInfo(0).fullPathHash : hash;
        }

        private void OnGUI()
        {
            if (!showBenchmarkReadout || !usingLiveAI || aiPipeline == null)
                return;

            bool workoutActive = uiManager == null || uiManager.IsWorkoutActive;
            if (!workoutActive)
                return;

            float uiScale = Mathf.Clamp(Screen.width / 420f, 1f, 4f);
            if (benchmarkLabelStyle == null)
            {
                benchmarkLabelStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleLeft,
                    normal = { textColor = Color.white }
                };
            }
            benchmarkLabelStyle.fontSize = Mathf.RoundToInt(12f * uiScale);

            string backend = aiPipeline.ActiveBackendIsGpu ? "GPU" : "CPU";
            string text = $" AI ({backend}): {aiPipeline.SmoothedInferenceMs:F1} ms | {aiPipeline.SmoothedFps:F0} FPS";
            float margin = 10f * uiScale;
            float boxW = 195f * uiScale;
            float boxH = 24f * uiScale;
            Rect rect = new Rect(margin, Screen.height * 0.215f, boxW, boxH);
            GUI.Box(rect, text, benchmarkLabelStyle);
        }
    }
}
