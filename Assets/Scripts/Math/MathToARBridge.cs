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

        [Header("Ghost Full-Body Mirror / Digital Twin Sync")]
        [Tooltip("Drives the green Ghost Avatar's arms, legs, torso, position, and scale directly from the user's live camera keypoints.")]
        [SerializeField] private bool enableFullBodyAvatarTracking = true;
        [Tooltip("Fallback: synchronizes the visible Ghost Avatar smoothly to the user's real-time exercise depth (0.0 = Start, 0.5 = Peak) when Full-Body Tracking is OFF.")]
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
        [Tooltip("Keep full body (head to feet) visible with letterbox bars instead of filling 100% of the screen.")]
        [SerializeField] private bool fitFullBodyWithoutCropping = false;
        [Tooltip("Shows a small unobtrusive AI latency/FPS readout during active workouts (Editor / Simulator).")]
        [SerializeField] private bool showBenchmarkReadout = true;
        [Tooltip("Keep the debug AI readout hidden on standalone Android/iOS builds so the app UI stays clean.")]
        [SerializeField] private bool hideBenchmarkReadoutOnDevice = true;
        [Tooltip("Serialized URP Unlit shader reference so standalone mobile builds never strip the webcam background shader.")]
        [SerializeField] private Shader webcamUnlitShader;

        private Animator lastSyncedGhostAnimator;
        private bool usingLiveAI;
        private bool hasStarted;

        // Digital Twin continuous phase sync state
        private float smoothedCyclePhase;
        private bool cyclePhaseInitialized;
        private bool videoHeldForSetStart;
        private bool wasGuideModalOpen;

        // Fixed-rotation anchor for the 3D user skeleton so rotating the Ghost ("Ruota 90°")
        // rotates ONLY the Ghost Avatar without spinning the user's live skeleton
        private GameObject skeletonFixedAnchorObj;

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

            if (uiManager != null)
            {
                evaluator?.SetMinValidMatchPercent(uiManager.GreenThresholdSetting);
            }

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
                uiManager.OnExerciseSideChanged -= HandleExerciseSideChanged;
                uiManager.OnExerciseSideChanged += HandleExerciseSideChanged;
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
                uiManager.OnGreenThresholdSettingChanged -= HandleGreenThresholdChanged;
                uiManager.OnGreenThresholdSettingChanged += HandleGreenThresholdChanged;

                evaluator?.SetMinValidMatchPercent(uiManager.GreenThresholdSetting);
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
                uiManager.OnExerciseSideChanged -= HandleExerciseSideChanged;
                uiManager.OnWorkoutStarted -= HandleExerciseSelected;
                uiManager.OnSetStarted -= HandleSetStarted;
                uiManager.OnRestStarted -= HandlePauseOrStop;
                uiManager.OnWorkoutEnded -= HandlePauseOrStop;
                uiManager.OnUseFrontCameraSettingChanged -= HandleUseFrontCameraChanged;
                uiManager.OnGreenThresholdSettingChanged -= HandleGreenThresholdChanged;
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
            if (preferLiveAIOverMock && !usingLiveAI)
            {
                TryActivateLiveAIMode();
            }

            bool inWorkoutScreen = uiManager == null || uiManager.CurrentState == WorkoutUIManager.UIState.Workout;
            bool guideOpen = uiManager != null && uiManager.IsGuideModalOpen;

            // Pause ONNX inference and camera GPU blitting in menus / '?' Guide Modal so mobile menus stay silky smooth at 60 FPS
            if (aiPipeline != null)
            {
                bool shouldRunAI = inWorkoutScreen && !guideOpen;
                aiPipeline.IsInferencePaused = !shouldRunAI;
                if (aiPipeline.CameraProvider != null)
                {
                    aiPipeline.CameraProvider.IsProcessingPaused = !shouldRunAI;
                }
            }

            if (skeletonVisualizer != null)
            {
                skeletonVisualizer.SetGuideModalSuppressed(guideOpen);
            }
            if (guideOpen)
            {
                if (correctionArrow != null)
                {
                    correctionArrow.HideArrow();
                }
                if (!wasGuideModalOpen && ghostController != null)
                {
                    // Release live body mirroring and restore normal playback speed for the '?' 3D Guide Modal
                    ghostController.ReleaseLiveUserPose();
                    ghostController.ResumeAnimation();
                }
            }
            else if (wasGuideModalOpen)
            {
                cyclePhaseInitialized = false;
            }
            wasGuideModalOpen = guideOpen;

            SyncGhostAnimatorIfChanged();
            UpdateSkeletonFixedAnchorPosition();
            UpdateTestVideoSync();
            UpdateFullscreenWebcamBackground();
            if (!enableFullBodyAvatarTracking)
            {
                UpdateDigitalTwinGhostSync();
            }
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
                EnsureSkeletonFixedAnchor();
                aiPipeline.SetSkeletonOrigin(skeletonFixedAnchorObj.transform);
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

        private void HandleGreenThresholdChanged(float newThresholdPercent)
        {
            evaluator?.SetMinValidMatchPercent(newThresholdPercent);
        }

        /// <summary>
        /// Public entry point for feeding poses manually if needed.
        /// </summary>
        public void FeedExternalPose(PoseFrame userPose)
        {
            HandleIncomingPose(userPose);
        }

#if UNITY_EDITOR
        private void Reset()
        {
            if (webcamUnlitShader == null)
                webcamUnlitShader = Shader.Find("Universal Render Pipeline/Unlit");
        }

        private void OnValidate()
        {
            if (webcamUnlitShader == null)
                webcamUnlitShader = Shader.Find("Universal Render Pipeline/Unlit");
        }
#endif

        private Shader ResolveWebcamUnlitShader()
        {
            if (webcamUnlitShader != null) return webcamUnlitShader;
            Shader s = Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null) return s;
            s = Shader.Find("Unlit/Texture");
            if (s != null) return s;
            s = Shader.Find("Sprites/Default");
            if (s != null) return s;
            return Shader.Find("UI/Default");
        }

        private void EnsureFullscreenWebcamBackground()
        {
            if (webcamBgQuadObj != null && webcamBgMaterial != null)
                return;

            attachedCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (attachedCamera == null)
                return;

            // Never show the default Unity skybox behind the live camera feed
            attachedCamera.clearFlags = CameraClearFlags.SolidColor;
            attachedCamera.backgroundColor = Color.black;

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

            Shader unlitShader = ResolveWebcamUnlitShader();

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
                fitFullBodyWithoutCropping,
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

        private static void ComputeWebcamQuadDimensions(
            Camera camObj,
            float contentAspect,
            bool fitFullBody,
            out float distance,
            out float quadWidth,
            out float quadHeight)
        {
            distance = Mathf.Clamp(25f, camObj.nearClipPlane + 8f, camObj.farClipPlane - 2f);
            float frustumHeight = 2f * distance * Mathf.Tan(camObj.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float frustumWidth = frustumHeight * Mathf.Max(0.1f, camObj.aspect);

            if (fitFullBody)
            {
                // Contain/Fit mode: keeps full head-to-feet height visible on any screen/tablet
                if (contentAspect >= camObj.aspect)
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
                // Cover mode: fills 100% of screen area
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
        }

        private PoseFrame BuildCameraAlignedVisualPose(in PoseFrame metricPose)
        {
            hasValidVisualOverlay = false;

            if (!usingLiveAI || aiPipeline == null || !metricPose.IsValid)
                return metricPose;

            CameraFrameProvider cam = aiPipeline.CameraProvider;
            if (cam == null || !cam.IsReady)
                return metricPose;

            if (attachedCamera == null)
            {
                attachedCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
                if (attachedCamera == null)
                    return metricPose;
            }

            // ARCameraBackground renders fullscreen aspect-fill (Cover); WebcamBackgroundQuad respects fitFullBodyWithoutCropping
            bool effectiveFitFullBody = !cam.IsUsingARCamera && fitFullBodyWithoutCropping;
            ComputeWebcamQuadDimensions(
                attachedCamera,
                Mathf.Max(0.1f, cam.OrientedAspectRatio),
                effectiveFitFullBody,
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

            // Project visual 3D pose directly onto the user's real body in the camera video
            PoseFrame visualPose = BuildCameraAlignedVisualPose(in userPose);

            if (skeletonVisualizer != null)
            {
                skeletonVisualizer.UpdatePose(visualPose);
            }

            if (enableFullBodyAvatarTracking && ghostController != null && !(uiManager != null && uiManager.IsGuideModalOpen))
            {
                ghostController.ApplyLiveUserPose(in visualPose);
            }

            // Evaluate reps and posture feedback on 3D metric landmarks (+ camera-aligned 2D/visual pose for frontal foreshortening)
            bool workoutActive = uiManager == null || uiManager.IsWorkoutActive;
            if (workoutActive && evaluator != null)
            {
                PoseFrame projPose = hasValidVisualOverlay ? visualPose : BuildNormalized2DPoseFallback(in userPose);
                evaluator.EvaluatePose(userPose, projPose);
            }
        }

        private PoseFrame BuildNormalized2DPoseFallback(in PoseFrame metricPose)
        {
            if (aiPipeline == null || aiPipeline.SquareImageLandmarks2D == null || aiPipeline.SquareImageLandmarks2D.Length < PoseFrame.LandmarkCount)
                return default;

            Vector2[] sq2D = aiPipeline.SquareImageLandmarks2D;
            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                visualWorldLandmarks[i] = new Vector3(sq2D[i].x, 1f - sq2D[i].y, 0f);
            }

            return new PoseFrame
            {
                isDetected = metricPose.isDetected,
                landmarks = visualWorldLandmarks,
                visibility = metricPose.visibility,
                timestamp = metricPose.timestamp,
                inferenceTimeMs = metricPose.inferenceTimeMs,
                usedGpu = metricPose.usedGpu
            };
        }

        private void HandleFeedbackUpdated(ExerciseFeedback feedback)
        {
            if (uiManager != null && uiManager.IsWorkoutActive)
            {
                uiManager.UpdateFeedback(feedback);
            }

            ExerciseFeedback visualFeedback = feedback;
            if (hasValidVisualOverlay && feedback.hasError)
            {
                visualFeedback.errorWorldPos = visualWorldLandmarks[(int)feedback.errorJoint];
                if (attachedCamera != null)
                {
                    visualFeedback.correctionDir = attachedCamera.transform.TransformDirection(feedback.correctionDir);
                }
            }

            if (ghostController != null)
            {
                ghostController.ApplyFeedback(enableFullBodyAvatarTracking ? visualFeedback : feedback);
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
                else
                {
                    correctionArrow.ApplyFeedback(visualFeedback);
                }
            }
        }

        private void HandleExerciseSelected(ExerciseType exercise)
        {
            int sideIndex = uiManager != null ? uiManager.ActiveSideIndex : 0;
            evaluator?.SetExercise(exercise, sideIndex);
            float startTime = evaluator != null ? evaluator.GhostStartNormalizedTime : 0f;
            ForceGhostToExerciseState(exercise, startTime, sideIndex);

            if (usingLiveAI && aiPipeline != null && aiPipeline.CameraProvider != null)
            {
                aiPipeline.CameraProvider.EnsureRunning();
            }
        }

        private void HandleExerciseSideChanged(ExerciseType exercise, int sideIndex)
        {
            evaluator?.SetExercise(exercise, sideIndex);
            float startTime = evaluator != null ? evaluator.GhostStartNormalizedTime : 0f;
            ForceGhostToExerciseState(exercise, startTime, sideIndex);
        }

        private void HandleSetStarted(int setIndex, int totalSets)
        {
            SyncGhostAnimatorIfChanged();
            evaluator?.ResetSession();
            cyclePhaseInitialized = false;

            if (evaluator != null)
            {
                ForceGhostToExerciseState(evaluator.ActiveExercise, evaluator.GhostStartNormalizedTime, evaluator.ActiveSideIndex);
            }
            if (!enableDigitalTwinGhostSync)
            {
                ghostController?.SetPlaybackSpeed(baseGhostSpeed);
            }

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
            ghostController?.PauseAnimation();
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

            int targetStateHash = ResolveExerciseStateHash(ghostAnim, evaluator.ActiveExercise, evaluator.ActiveSideIndex);
            ghostAnim.speed = 0f;
            ghostAnim.Play(targetStateHash, 0, smoothedCyclePhase);
        }

        private void ForceGhostToExerciseState(ExerciseType exercise, float normalizedTime, int sideIndex = 0)
        {
            if (ghostController == null || ghostController.ActiveAnimator == null)
                return;

            Animator anim = ghostController.ActiveAnimator;
            int hash = ResolveExerciseStateHash(anim, exercise, sideIndex);
            anim.Play(hash, 0, normalizedTime);
            anim.Update(0f);
        }

        private static int ResolveExerciseStateHash(Animator anim, ExerciseType exercise, int sideIndex = 0)
        {
            string stateName = exercise switch
            {
                ExerciseType.AirSquat => "Squat",
                ExerciseType.PushUp => "Push Up",
                ExerciseType.Plank => "Plank",
                ExerciseType.Situps => "Situps",
                ExerciseType.KettlebellSwing => "KettlebellSwing",
                ExerciseType.Snatch => "Snatch",
                ExerciseType.Affondi => sideIndex == 1 ? "AffondiSinistra" : "AffondiDestra",
                ExerciseType.ChildPose => "ChildPose",
                ExerciseType.GluteBridge => "GluteBridge",
                ExerciseType.KneesToChest => "KneesToChest",
                _ => "Squat"
            };

            int hash = Animator.StringToHash(stateName);
            if (anim != null && anim.HasState(0, hash))
                return hash;

            return anim != null ? anim.GetCurrentAnimatorStateInfo(0).fullPathHash : hash;
        }

        private void OnGUI()
        {
#if !UNITY_EDITOR && (UNITY_ANDROID || UNITY_IOS)
            return;
#else
            if (!showBenchmarkReadout)
                return;

#if !UNITY_EDITOR
            if (hideBenchmarkReadoutOnDevice)
                return;
#endif

            bool inWorkoutScreen = uiManager == null || uiManager.CurrentState == WorkoutUIManager.UIState.Workout;
            if (!inWorkoutScreen)
                return;

            Rect safe = Screen.safeArea;
            float uiScale = Mathf.Clamp(Mathf.Min(safe.width, safe.height) / 420f, 1f, 3.5f);
            if (benchmarkLabelStyle == null)
            {
                benchmarkLabelStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 24,
                    alignment = TextAnchor.MiddleLeft,
                    normal = { textColor = Color.white }
                };
            }
            benchmarkLabelStyle.fontSize = Mathf.RoundToInt(11f * uiScale);

            string fsmInfo = evaluator != null
                ? $" | {evaluator.PrimaryJointAngleDeg:F0}° [{evaluator.CurrentFsmState}]"
                : string.Empty;

            string text;
            if (usingLiveAI && aiPipeline != null)
            {
                string backend = aiPipeline.ActiveBackendIsGpu ? "GPU" : "CPU";
                CameraFrameProvider cam = aiPipeline.CameraProvider;
                string camStatus = (cam != null && !cam.IsReady)
                    ? $" | CAM: {cam.ActiveCameraName}"
                    : string.Empty;
                text = $" AI ({backend}): {aiPipeline.SmoothedInferenceMs:F1}ms | {aiPipeline.SmoothedFps:F0}FPS{fsmInfo}{camStatus}";
            }
            else
            {
                text = $" MODE: MOCK (aiPipeline={(aiPipeline == null ? "NULL" : "OFF")}){fsmInfo}";
            }

            float margin = 10f * uiScale;
            float boxW = Mathf.Min(safe.width - margin * 2f, 275f * uiScale);
            float boxH = 22f * uiScale;
            float safeBottomGuiY = Screen.height - safe.yMin;
            float bottomOffsetRatio = safe.width > safe.height ? 0.22f : 0.165f;
            float guiY = Mathf.Max(Screen.height - safe.yMax + margin, safeBottomGuiY - safe.height * bottomOffsetRatio - boxH);
            Rect rect = new Rect(safe.xMin + margin, guiY, boxW, boxH);
            GUI.Box(rect, text, benchmarkLabelStyle);
#endif
        }
    }
}
