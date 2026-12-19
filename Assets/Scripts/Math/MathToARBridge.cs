using UnityEngine;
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

        [Header("Testing & Webcam Background (PC / Editor)")]
        [Tooltip("Automatically disables MockFeedbackProvider in the scene so it does not overwrite real Module 3 feedback.")]
        [SerializeField] private bool disableARMockFeedbackProvider = true;
        [Tooltip("Renders the PC webcam fullscreen behind the 3D Ghost Avatar (simulating ARCameraBackground in Editor/Simulator).")]
        [SerializeField] private bool showFullscreenWebcamBackground = true;
        [Tooltip("Shows a small unobtrusive AI latency/FPS readout during active workouts.")]
        [SerializeField] private bool showBenchmarkReadout = true;

        private Animator lastSyncedGhostAnimator;
        private bool usingLiveAI;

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
                    aiPipeline.SetSkeletonOrigin(ghostController.transform);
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
            UpdateFullscreenWebcamBackground();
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
                aiPipeline.SetSkeletonOrigin(ghostController.transform);
            }
            else if (syncMockWithGhostAnimator && mockPoseProvider != null)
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

        private void OnGUI()
        {
            if (!showBenchmarkReadout || !usingLiveAI || aiPipeline == null)
                return;

            bool workoutActive = uiManager == null || uiManager.IsWorkoutActive;
            if (!workoutActive)
                return;

            if (benchmarkLabelStyle == null)
            {
                benchmarkLabelStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 13,
                    alignment = TextAnchor.MiddleLeft,
                    normal = { textColor = Color.white }
                };
            }

            string backend = aiPipeline.ActiveBackendIsGpu ? "GPU" : "CPU";
            string text = $" AI ({backend}): {aiPipeline.SmoothedInferenceMs:F1} ms | {aiPipeline.SmoothedFps:F0} FPS";
            // Placed neatly top-left below the header bar so it never overlaps POSTURE MATCH or the notch
            Rect rect = new Rect(12f, Screen.height * 0.13f, 210f, 26f);
            GUI.Box(rect, text, benchmarkLabelStyle);
        }
    }
}
