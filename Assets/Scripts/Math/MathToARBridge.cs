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
        private bool hasStarted;

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        // Runtime fullscreen webcam background (3D Unlit Quad parented behind the Ghost Avatar,
        // avoiding Unity 6 URP RenderGraph issues with ScreenSpaceCamera Canvases)
        private GameObject webcamBgQuadObj;
        private Material webcamBgMaterial;
        private Camera attachedCamera;
        private GUIStyle benchmarkLabelStyle;

        // Pre-allocated visual overlay buffer projecting BlazePose 2D+depth keypoints directly onto the camera video body
        private readonly Vector3[] visualWorldLandmarks = new Vector3[PoseFrame.LandmarkCount];
        private bool hasValidVisualOverlay;

        private void Awake()
        {
            ResolveReferences();

            if (preferLiveAIOverMock && aiPipeline != null)
            {
                EnsureAIPipelineEnabled();
                // Pre-disable MockPoseProvider immediately so it never emits fake reps during startup
                if (mockPoseProvider != null && mockPoseProvider.enabled)
                {
                    mockPoseProvider.enabled = false;
                }
            }
        }

        private void Start()
        {
            hasStarted = true;
            ResolveReferences();

            if (!TryActivateLiveAIMode())
            {
                ActivateMockFallbackMode();
            }
        }

        private void OnEnable()
        {
            ResolveReferences();

            if (evaluator != null)
            {
                evaluator.OnFeedbackUpdated -= HandleFeedbackUpdated;
                evaluator.OnFeedbackUpdated += HandleFeedbackUpdated;
            }

            if (hasStarted)
            {
                if (!TryActivateLiveAIMode())
                {
                    ActivateMockFallbackMode();
                }
            }

            if (uiManager != null)
            {
                uiManager.OnExerciseSelected -= HandleExerciseSelected;
                uiManager.OnExerciseSelected += HandleExerciseSelected;
                uiManager.OnWorkoutStarted -= HandleExerciseSelected;
                uiManager.OnWorkoutStarted += HandleExerciseSelected;
                uiManager.OnSetStarted -= HandleSetStarted;
                uiManager.OnSetStarted += HandleSetStarted;
                uiManager.OnRestStarted -= HandlePauseOrStop;
                uiManager.OnRestStarted += HandlePauseOrStop;
                uiManager.OnWorkoutEnded -= HandlePauseOrStop;
                uiManager.OnWorkoutEnded += HandlePauseOrStop;
                uiManager.OnUseFrontCameraSettingChanged -= HandleUseFrontCameraChanged;
                uiManager.OnUseFrontCameraSettingChanged += HandleUseFrontCameraChanged;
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
                uiManager.OnUseFrontCameraSettingChanged -= HandleUseFrontCameraChanged;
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
            if (preferLiveAIOverMock && !usingLiveAI)
            {
                TryActivateLiveAIMode();
            }

            bool guideOpen = uiManager != null && uiManager.IsGuideModalOpen;
            if (skeletonVisualizer != null)
            {
                skeletonVisualizer.SetGuideModalSuppressed(guideOpen);
            }
            if (guideOpen && correctionArrow != null)
            {
                correctionArrow.HideArrow();
            }

            SyncGhostAnimatorIfChanged();
            UpdateFullscreenWebcamBackground();
        }

        private void ResolveReferences()
        {
            if (evaluator == null) evaluator = GetComponent<ExerciseEvaluator>();
            if (mockPoseProvider == null) mockPoseProvider = GetComponent<MockPoseProvider>() ?? FindFirstObjectByType<MockPoseProvider>();
            if (aiPipeline == null) aiPipeline = FindFirstObjectByType<PosePipelineController>(FindObjectsInactive.Include);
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
        }

        private void EnsureAIPipelineEnabled()
        {
            if (aiPipeline == null)
                return;

            if (!aiPipeline.gameObject.activeSelf)
                aiPipeline.gameObject.SetActive(true);
            if (!aiPipeline.enabled)
                aiPipeline.enabled = true;

            CameraFrameProvider cfp = aiPipeline.GetComponent<CameraFrameProvider>();
            if (cfp != null)
            {
                if (uiManager != null)
                {
                    cfp.SetPreferFrontCamera(uiManager.UseFrontCameraEnabled, restartIfNeeded: false);
                }
                if (!cfp.enabled)
                {
                    cfp.enabled = true;
                }
            }
        }

        private bool TryActivateLiveAIMode()
        {
            if (!preferLiveAIOverMock)
                return false;

            if (aiPipeline == null)
                aiPipeline = FindFirstObjectByType<PosePipelineController>(FindObjectsInactive.Include);

            if (aiPipeline == null)
                return false;

            EnsureAIPipelineEnabled();

            // Check activeInHierarchy + enabled rather than Behaviour.isActiveAndEnabled,
            // which can report false during standalone AwakeFromLoadQueue ordering.
            if (!aiPipeline.enabled || !aiPipeline.gameObject.activeInHierarchy)
                return false;

            usingLiveAI = true;

            if (mockPoseProvider != null)
            {
                mockPoseProvider.OnPoseUpdated -= HandleIncomingPose;
                if (mockPoseProvider.enabled)
                    mockPoseProvider.enabled = false;
            }

            aiPipeline.OnPoseFrameReady -= HandleIncomingPose;
            aiPipeline.OnPoseFrameReady += HandleIncomingPose;

            if (uiManager != null && aiPipeline.CameraProvider != null)
            {
                aiPipeline.CameraProvider.SetPreferFrontCamera(uiManager.UseFrontCameraEnabled, restartIfNeeded: false);
            }

            if (ghostController != null)
            {
                aiPipeline.SetSkeletonOrigin(ghostController.transform);
            }

            if (showFullscreenWebcamBackground)
            {
                EnsureFullscreenWebcamBackground();
            }

            Debug.Log("[MathToARBridge] Modalità LIVE AI attiva (PosePipelineController -> ExerciseEvaluator -> AR_UI).");
            return true;
        }

        private void ActivateMockFallbackMode()
        {
            usingLiveAI = false;

            if (aiPipeline != null)
            {
                aiPipeline.OnPoseFrameReady -= HandleIncomingPose;
            }

            if (mockPoseProvider != null)
            {
                if (!mockPoseProvider.enabled)
                    mockPoseProvider.enabled = true;
                mockPoseProvider.OnPoseUpdated -= HandleIncomingPose;
                mockPoseProvider.OnPoseUpdated += HandleIncomingPose;
            }

            Debug.Log("[MathToARBridge] Modalità MOCK attiva (MockPoseProvider -> ExerciseEvaluator -> AR_UI).");
        }

        private void HandleUseFrontCameraChanged(bool useFrontCamera)
        {
            if (aiPipeline != null && aiPipeline.CameraProvider != null)
            {
                aiPipeline.CameraProvider.SetPreferFrontCamera(useFrontCamera, restartIfNeeded: true);
            }
        }

        /// <summary>
        /// Public entry point for feeding poses manually if needed.
        /// </summary>
        public void FeedExternalPose(PoseFrame userPose)
        {
            HandleIncomingPose(userPose);
        }

        private void EnsureFullscreenWebcamBackground()
        {
            if (webcamBgQuadObj != null && webcamBgMaterial != null)
                return;

            attachedCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (attachedCamera == null)
                return;

            if (webcamBgQuadObj == null)
            {
                webcamBgQuadObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
                webcamBgQuadObj.name = "WebcamBackgroundQuad";

                // Remove collider so it never blocks AR/UI raycasts
                Collider col = webcamBgQuadObj.GetComponent<Collider>();
                if (col != null)
                    Destroy(col);

                webcamBgQuadObj.transform.SetParent(attachedCamera.transform, false);
                webcamBgQuadObj.transform.localRotation = Quaternion.identity;
            }

            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null) unlitShader = Shader.Find("Unlit/Texture");
            if (unlitShader == null) unlitShader = Shader.Find("Sprites/Default");
            if (unlitShader == null) unlitShader = Shader.Find("UI/Default");

            if (unlitShader != null)
            {
                webcamBgMaterial = new Material(unlitShader)
                {
                    name = "WebcamBackground (Runtime)"
                };

                if (webcamBgMaterial.HasProperty(BaseColorId))
                    webcamBgMaterial.SetColor(BaseColorId, Color.white);
                if (webcamBgMaterial.HasProperty(ColorId))
                    webcamBgMaterial.SetColor(ColorId, Color.white);

                MeshRenderer renderer = webcamBgQuadObj.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = webcamBgMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            webcamBgQuadObj.SetActive(false);
        }

        private void UpdateFullscreenWebcamBackground()
        {
            if (!showFullscreenWebcamBackground || !usingLiveAI || aiPipeline == null)
            {
                if (webcamBgQuadObj != null && webcamBgQuadObj.activeSelf)
                    webcamBgQuadObj.SetActive(false);
                return;
            }

            if (webcamBgQuadObj == null || webcamBgMaterial == null)
            {
                EnsureFullscreenWebcamBackground();
                if (webcamBgQuadObj == null || webcamBgMaterial == null)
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
            ComputeWebcamQuadDimensions(
                attachedCamera,
                Mathf.Max(0.1f, cam.OrientedAspectRatio),
                out float distance,
                out float quadWidth,
                out float quadHeight);

            webcamBgQuadObj.transform.localPosition = new Vector3(0f, 0f, distance);
            webcamBgQuadObj.transform.localScale = new Vector3(quadWidth, quadHeight, 1f);

            // Bind SquareFrameTexture on both _BaseMap (URP/Unlit) and _MainTex (Unlit/Texture, Sprites/Default)
            Vector4 lb = cam.LetterboxScaleOffset;
            Vector2 uvScale = new Vector2(Mathf.Max(0.01f, lb.x), Mathf.Max(0.01f, lb.y));
            Vector2 uvOffset = new Vector2(lb.z, lb.w);
            Texture frameTex = cam.SquareFrameTexture;

            if (webcamBgMaterial.HasProperty(BaseMapId))
            {
                webcamBgMaterial.SetTexture(BaseMapId, frameTex);
                webcamBgMaterial.SetTextureScale(BaseMapId, uvScale);
                webcamBgMaterial.SetTextureOffset(BaseMapId, uvOffset);
            }

            if (webcamBgMaterial.HasProperty(MainTexId))
            {
                webcamBgMaterial.SetTexture(MainTexId, frameTex);
                webcamBgMaterial.SetTextureScale(MainTexId, uvScale);
                webcamBgMaterial.SetTextureOffset(MainTexId, uvOffset);
            }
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

        private static void ComputeWebcamQuadDimensions(
            Camera camObj,
            float contentAspect,
            out float distance,
            out float quadWidth,
            out float quadHeight)
        {
            distance = Mathf.Clamp(25f, camObj.nearClipPlane + 8f, camObj.farClipPlane - 2f);
            float frustumHeight = 2f * distance * Mathf.Tan(camObj.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float frustumWidth = frustumHeight * Mathf.Max(0.1f, camObj.aspect);

            if (contentAspect >= camObj.aspect)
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

        private PoseFrame BuildCameraAlignedVisualPose(in PoseFrame metricPose)
        {
            hasValidVisualOverlay = false;

            if (!usingLiveAI || aiPipeline == null || !metricPose.IsValid)
                return metricPose;

            CameraFrameProvider cam = aiPipeline.CameraProvider;
            if (cam == null || !cam.IsReady || cam.IsUsingARCamera)
                return metricPose;

            if (attachedCamera == null)
            {
                attachedCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
                if (attachedCamera == null)
                    return metricPose;
            }

            ComputeWebcamQuadDimensions(
                attachedCamera,
                Mathf.Max(0.1f, cam.OrientedAspectRatio),
                out float quadDist,
                out float quadW,
                out float quadH);

            Vector4 lb = cam.LetterboxScaleOffset;
            float sx = Mathf.Max(0.0001f, lb.x);
            float sy = Mathf.Max(0.0001f, lb.y);

            Vector2[] square2D = aiPipeline.SquareImageLandmarks2D;
            Vector3[] hip3D = aiPipeline.HipCenteredLandmarks;
            if (square2D == null || square2D.Length < PoseFrame.LandmarkCount)
                return metricPose;

            const float BaseOverlayDepthMeters = 2.4f;
            float minDepth = attachedCamera.nearClipPlane + 0.5f;
            float maxDepth = quadDist - 2f;

            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                Vector2 sqTL = square2D[i];
                // Map Top-Left [0,1] square texture coordinates -> Unity bottom-left UV -> WebcamBackgroundQuad mesh [0,1]
                float meshU = (sqTL.x - lb.z) / sx;
                float meshV = ((1f - sqTL.y) - lb.w) / sy;

                float xOnQuad = (meshU - 0.5f) * quadW;
                float yOnQuad = (meshV - 0.5f) * quadH;

                float relZ = (hip3D != null && i < hip3D.Length) ? hip3D[i].z * 0.35f : 0f;
                float jointDepth = Mathf.Clamp(BaseOverlayDepthMeters + relZ, minDepth, maxDepth);
                float rayScale = jointDepth / quadDist;

                Vector3 camLocalPos = new Vector3(xOnQuad * rayScale, yOnQuad * rayScale, jointDepth);
                visualWorldLandmarks[i] = attachedCamera.transform.TransformPoint(camLocalPos);
            }

            hasValidVisualOverlay = true;
            return new PoseFrame
            {
                isDetected = true,
                landmarks = visualWorldLandmarks,
                visibility = metricPose.visibility,
                timestamp = metricPose.timestamp,
                inferenceTimeMs = metricPose.inferenceTimeMs,
                usedGpu = metricPose.usedGpu
            };
        }

        private void HandleIncomingPose(PoseFrame userPose)
        {
            bool inWorkoutScreen = uiManager == null || uiManager.CurrentState == WorkoutUIManager.UIState.Workout;
            if (!inWorkoutScreen)
                return;

            SyncGhostAnimatorIfChanged();

            // Project visual 3D skeleton directly onto the user's real body in the camera video
            if (skeletonVisualizer != null)
            {
                PoseFrame visualPose = BuildCameraAlignedVisualPose(in userPose);
                skeletonVisualizer.UpdatePose(visualPose);
            }

            // Evaluate reps and posture feedback on pure 3D metric landmarks ONLY while the set is actively running
            bool workoutActive = uiManager == null || uiManager.IsWorkoutActive;
            if (workoutActive && evaluator != null)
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

            if (skeletonVisualizer != null)
            {
                skeletonVisualizer.ApplyFeedback(feedback);
            }

            if (correctionArrow != null)
            {
                if (uiManager != null && uiManager.IsGuideModalOpen)
                {
                    correctionArrow.HideArrow();
                }
                else if (hasValidVisualOverlay && feedback.hasError)
                {
                    ExerciseFeedback visualFeedback = feedback;
                    visualFeedback.errorWorldPos = visualWorldLandmarks[(int)feedback.errorJoint];
                    if (attachedCamera != null)
                    {
                        visualFeedback.correctionDir = attachedCamera.transform.TransformDirection(feedback.correctionDir);
                    }
                    correctionArrow.ApplyFeedback(visualFeedback);
                }
                else
                {
                    correctionArrow.ApplyFeedback(feedback);
                }
            }
        }

        private void HandleExerciseSelected(ExerciseType exercise)
        {
            evaluator?.SetExercise(exercise);
            if (usingLiveAI && aiPipeline != null && aiPipeline.CameraProvider != null)
            {
                aiPipeline.CameraProvider.EnsureRunning();
            }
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
            if (!showBenchmarkReadout)
                return;

            bool inWorkoutScreen = uiManager == null || uiManager.CurrentState == WorkoutUIManager.UIState.Workout;
            if (!inWorkoutScreen)
                return;

            if (benchmarkLabelStyle == null)
            {
                benchmarkLabelStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 24,
                    alignment = TextAnchor.MiddleLeft,
                    normal = { textColor = Color.white }
                };
            }

            string text;
            if (usingLiveAI && aiPipeline != null)
            {
                string backend = aiPipeline.ActiveBackendIsGpu ? "GPU" : "CPU";
                CameraFrameProvider cam = aiPipeline.CameraProvider;
                string camStatus = (cam != null && !cam.IsReady)
                    ? $" | CAM: {cam.ActiveCameraName}"
                    : string.Empty;
                text = $" AI ({backend}): {aiPipeline.SmoothedInferenceMs:F1}ms | {aiPipeline.SmoothedFps:F0}FPS{camStatus}";
            }
            else
            {
                text = $" MODE: MOCK (aiPipeline={(aiPipeline == null ? "NULL" : "OFF")})";
            }

            Rect rect = new Rect(16f, Screen.height * 0.13f, Mathf.Min(Screen.width - 32f, 760f), 44f);
            GUI.Box(rect, text, benchmarkLabelStyle);
        }
    }
}
