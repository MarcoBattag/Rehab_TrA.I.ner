using RehabTrainer.Core;
using UnityEngine;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Visualizes the 33 BlazePose 3D keypoints from PoseFrame using runtime spheres
    /// (or a custom joint prefab) connected by anatomical LineRenderers.
    /// Highlights the primary faulty joint in red when ExerciseFeedback.hasError is true.
    /// </summary>
    public class SkeletonVisualizer : MonoBehaviour
    {
        // Standard BlazePose anatomical bone connections (excluding face by default unless enabled)
        private static readonly (PoseLandmark a, PoseLandmark b)[] BodyConnections =
        {
            // Torso
            (PoseLandmark.LeftShoulder,  PoseLandmark.RightShoulder),
            (PoseLandmark.LeftShoulder,  PoseLandmark.LeftHip),
            (PoseLandmark.RightShoulder, PoseLandmark.RightHip),
            (PoseLandmark.LeftHip,       PoseLandmark.RightHip),

            // Left arm
            (PoseLandmark.LeftShoulder,  PoseLandmark.LeftElbow),
            (PoseLandmark.LeftElbow,     PoseLandmark.LeftWrist),
            (PoseLandmark.LeftWrist,     PoseLandmark.LeftPinky),
            (PoseLandmark.LeftWrist,     PoseLandmark.LeftIndex),
            (PoseLandmark.LeftWrist,     PoseLandmark.LeftThumb),
            (PoseLandmark.LeftPinky,     PoseLandmark.LeftIndex),

            // Right arm
            (PoseLandmark.RightShoulder, PoseLandmark.RightElbow),
            (PoseLandmark.RightElbow,    PoseLandmark.RightWrist),
            (PoseLandmark.RightWrist,    PoseLandmark.RightPinky),
            (PoseLandmark.RightWrist,    PoseLandmark.RightIndex),
            (PoseLandmark.RightWrist,    PoseLandmark.RightThumb),
            (PoseLandmark.RightPinky,    PoseLandmark.RightIndex),

            // Left leg
            (PoseLandmark.LeftHip,       PoseLandmark.LeftKnee),
            (PoseLandmark.LeftKnee,      PoseLandmark.LeftAnkle),
            (PoseLandmark.LeftAnkle,     PoseLandmark.LeftHeel),
            (PoseLandmark.LeftAnkle,     PoseLandmark.LeftFootIndex),
            (PoseLandmark.LeftHeel,      PoseLandmark.LeftFootIndex),

            // Right leg
            (PoseLandmark.RightHip,      PoseLandmark.RightKnee),
            (PoseLandmark.RightKnee,     PoseLandmark.RightAnkle),
            (PoseLandmark.RightAnkle,    PoseLandmark.RightHeel),
            (PoseLandmark.RightAnkle,    PoseLandmark.RightFootIndex),
            (PoseLandmark.RightHeel,     PoseLandmark.RightFootIndex)
        };

        private static readonly (PoseLandmark a, PoseLandmark b)[] FaceConnections =
        {
            (PoseLandmark.Nose,          PoseLandmark.LeftEyeInner),
            (PoseLandmark.LeftEyeInner,  PoseLandmark.LeftEye),
            (PoseLandmark.LeftEye,       PoseLandmark.LeftEyeOuter),
            (PoseLandmark.LeftEyeOuter,  PoseLandmark.LeftEar),
            (PoseLandmark.Nose,          PoseLandmark.RightEyeInner),
            (PoseLandmark.RightEyeInner, PoseLandmark.RightEye),
            (PoseLandmark.RightEye,      PoseLandmark.RightEyeOuter),
            (PoseLandmark.RightEyeOuter, PoseLandmark.RightEar),
            (PoseLandmark.MouthLeft,     PoseLandmark.MouthRight)
        };

        [Header("Visual Settings")]
        [Tooltip("Optional prefab for each of the 33 joints. If null, runtime spheres are generated.")]
        [SerializeField] private GameObject jointPrefab;
        [SerializeField, Min(0.01f)] private float jointRadius = 0.032f;
        [SerializeField, Min(0.002f)] private float boneWidth = 0.014f;
        [SerializeField, Range(0f, 0.2f)] private float cameraForwardOffset = 0.06f;
        [SerializeField, Range(0f, 1f)] private float minVisibility = 0.5f;
        [SerializeField] private bool showFaceLandmarks = false;
        [Tooltip("Serialized URP Unlit shader reference to prevent shader stripping in mobile APK/IPA builds.")]
        [SerializeField] private Shader unlitShader;

        [Header("Colors (Dynamic Green -> Yellow -> Red)")]
        [SerializeField] private Color goodJointColor = new Color(0.16f, 0.86f, 0.48f, 1f);
        [SerializeField] private Color warnJointColor = new Color(0.98f, 0.80f, 0.16f, 1f);
        [SerializeField] private Color errorJointColor = new Color(0.96f, 0.22f, 0.24f, 1f);
        [SerializeField] private Color boneColor = new Color(0.90f, 0.98f, 1.00f, 0.90f);
        [SerializeField, Range(0f, 100f)] private float greenColorThreshold = 80f;
        [SerializeField, Range(0f, 100f)] private float yellowColorThreshold = 55f;
        [SerializeField, Min(1f)] private float colorSmoothSpeed = 10f;

        [Header("Optional Integrations (UI & Mock)")]
        [SerializeField] private WorkoutUIManager uiManager;
        [SerializeField] private MockFeedbackProvider mockProvider;
        [SerializeField] private bool onlyVisibleDuringWorkout = true;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private GameObject _visualRoot;
        private Transform[] _jointTransforms;
        private Renderer[] _jointRenderers;
        private LineRenderer[] _boneLines;
        private (PoseLandmark a, PoseLandmark b)[] _activeConnections;

        private Material _jointMaterial;
        private Material _errorJointMaterial;
        private Material _boneMaterial;

        private bool _hasError;
        private PoseLandmark _errorJoint;
        private Color _currentJointColor;
        private Color _targetJointColor;
        private bool _visible = true;
        private bool _suppressedByGuide;
        private bool _inWorkout;

        private void Awake()
        {
            _currentJointColor = goodJointColor;
            _targetJointColor = goodJointColor;
            BuildMaterials();
            BuildSkeletonGeometry();
        }

        private void Update()
        {
            if (_jointMaterial == null)
                return;

            float t = 1f - Mathf.Exp(-colorSmoothSpeed * Time.deltaTime);
            _currentJointColor = Color.Lerp(_currentJointColor, _targetJointColor, t);
            SetMaterialColor(_jointMaterial, _currentJointColor);
        }

        private void OnEnable()
        {
            if (mockProvider != null)
            {
                mockProvider.OnPoseFrameGenerated += UpdatePose;
                mockProvider.OnFeedbackGenerated += ApplyFeedback;
            }

            if (uiManager != null)
            {
                uiManager.OnExerciseSelected += HandleExerciseSelected;
                uiManager.OnWorkoutEnded += HandleWorkoutEnded;
                uiManager.OnSkeletonVisibilitySettingChanged += SetVisible;
                uiManager.OnGreenThresholdSettingChanged += HandleGreenThresholdChanged;
            }
        }

        private void OnDisable()
        {
            if (mockProvider != null)
            {
                mockProvider.OnPoseFrameGenerated -= UpdatePose;
                mockProvider.OnFeedbackGenerated -= ApplyFeedback;
            }

            if (uiManager != null)
            {
                uiManager.OnExerciseSelected -= HandleExerciseSelected;
                uiManager.OnWorkoutEnded -= HandleWorkoutEnded;
                uiManager.OnSkeletonVisibilitySettingChanged -= SetVisible;
                uiManager.OnGreenThresholdSettingChanged -= HandleGreenThresholdChanged;
            }
        }

        private void Start()
        {
            if (uiManager != null)
            {
                _visible = uiManager.ShowSkeletonEnabled;
                greenColorThreshold = uiManager.GreenThresholdSetting;
            }

            _inWorkout = uiManager == null || uiManager.CurrentState == WorkoutUIManager.UIState.Workout;
            RefreshRootVisibility();
        }

        private void HandleGreenThresholdChanged(float newThreshold)
        {
            greenColorThreshold = Mathf.Clamp(newThreshold, 55f, 95f);
        }

        private void OnDestroy()
        {
            if (_jointMaterial != null) Destroy(_jointMaterial);
            if (_errorJointMaterial != null) Destroy(_errorJointMaterial);
            if (_boneMaterial != null) Destroy(_boneMaterial);
        }

        #region Public API

        /// <summary>
        /// Updates all 33 joint transforms and anatomical LineRenderers from a PoseFrame.
        /// </summary>
        public void UpdatePose(PoseFrame frame)
        {
            if (_visualRoot == null)
                return;

            if (!ShouldRender() || !frame.IsValid)
            {
                SetAllElementsActive(false);
                return;
            }

            // Dynamic proportional scale based on projected torso size so joints/bones look crisp near and far
            float dynamicScale = ComputeProportionalBodyScale(in frame);
            float effectiveJointRadius = jointRadius * dynamicScale;
            float effectiveBoneWidth = boneWidth * dynamicScale;

            // Pull skeleton slightly toward camera so it stays sharp in front of the green Ghost Avatar without Z-fighting
            Camera cam = Camera.main;
            Vector3 forwardPull = (cam != null && cameraForwardOffset > 0f)
                ? -cam.transform.forward * cameraForwardOffset
                : Vector3.zero;

            // Update 33 joints
            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                bool isFace = i <= (int)PoseLandmark.MouthRight;
                bool visible = (!isFace || showFaceLandmarks) && frame.visibility[i] >= minVisibility;

                GameObject jointGo = _jointTransforms[i].gameObject;
                if (jointGo.activeSelf != visible)
                    jointGo.SetActive(visible);

                if (visible)
                {
                    _jointTransforms[i].position = frame.landmarks[i] + forwardPull;

                    bool isErr = _hasError && i == (int)_errorJoint;
                    float scale = isErr ? effectiveJointRadius * 2.8f : effectiveJointRadius * 2f;
                    _jointTransforms[i].localScale = Vector3.one * scale;

                    if (_jointRenderers[i] != null)
                        _jointRenderers[i].sharedMaterial = isErr ? _errorJointMaterial : _jointMaterial;
                }
            }

            // Update bones
            for (int i = 0; i < _activeConnections.Length; i++)
            {
                int idxA = (int)_activeConnections[i].a;
                int idxB = (int)_activeConnections[i].b;

                bool showBone = _jointTransforms[idxA].gameObject.activeSelf
                             && _jointTransforms[idxB].gameObject.activeSelf;

                LineRenderer lr = _boneLines[i];
                if (lr.enabled != showBone)
                    lr.enabled = showBone;

                if (showBone)
                {
                    lr.startWidth = effectiveBoneWidth;
                    lr.endWidth = effectiveBoneWidth;
                    lr.SetPosition(0, frame.landmarks[idxA] + forwardPull);
                    lr.SetPosition(1, frame.landmarks[idxB] + forwardPull);
                }
            }
        }

        private float ComputeProportionalBodyScale(in PoseFrame frame)
        {
            bool hasLS = frame.GetVisibility(PoseLandmark.LeftShoulder) >= minVisibility;
            bool hasRS = frame.GetVisibility(PoseLandmark.RightShoulder) >= minVisibility;
            bool hasLH = frame.GetVisibility(PoseLandmark.LeftHip) >= minVisibility;
            bool hasRH = frame.GetVisibility(PoseLandmark.RightHip) >= minVisibility;

            if ((!hasLS && !hasRS) || (!hasLH && !hasRH))
                return 1f;

            Vector3 midSh = (hasLS && hasRS)
                ? (frame.GetLandmark(PoseLandmark.LeftShoulder) + frame.GetLandmark(PoseLandmark.RightShoulder)) * 0.5f
                : (hasLS ? frame.GetLandmark(PoseLandmark.LeftShoulder) : frame.GetLandmark(PoseLandmark.RightShoulder));
            Vector3 midHip = (hasLH && hasRH)
                ? (frame.GetLandmark(PoseLandmark.LeftHip) + frame.GetLandmark(PoseLandmark.RightHip)) * 0.5f
                : (hasLH ? frame.GetLandmark(PoseLandmark.LeftHip) : frame.GetLandmark(PoseLandmark.RightHip));

            float torsoLen = Vector3.Distance(midSh, midHip);
            if (torsoLen < 0.08f)
                return 1f;

            return Mathf.Clamp(torsoLen / 0.52f, 0.55f, 1.35f);
        }

        /// <summary>
        /// Dynamically updates skeleton joint colors (Green -> Yellow -> Red) from matchPercent
        /// and highlights the primary faulty joint in bright red when ExerciseFeedback.hasError is true.
        /// </summary>
        public void ApplyFeedback(ExerciseFeedback feedback)
        {
            _hasError = feedback.hasError;
            _errorJoint = feedback.errorJoint;
            _targetJointColor = EvaluateDynamicJointColor(feedback.matchPercent);
        }

        private Color EvaluateDynamicJointColor(float matchPercent)
        {
            float m = Mathf.Clamp(matchPercent, 0f, 100f);
            float high = Mathf.Max(yellowColorThreshold + 1f, greenColorThreshold);
            float low = Mathf.Clamp(yellowColorThreshold, 1f, high - 1f);

            if (m >= high)
                return goodJointColor;

            if (m >= low)
            {
                float t = (m - low) / (high - low);
                return Color.Lerp(warnJointColor, goodJointColor, t);
            }

            float redT = Mathf.Clamp01(m / low);
            return Color.Lerp(errorJointColor, warnJointColor, redT);
        }

        private static void SetMaterialColor(Material mat, Color col)
        {
            if (mat == null) return;
            if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, col);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, col);
            mat.color = col;
        }

        public void SetVisible(bool visible)
        {
            _visible = visible;
            RefreshRootVisibility();
        }

        /// <summary>
        /// Temporarily hides the user's skeleton overlay while the '?' 3D Guide Modal is open
        /// without altering the user's saved Settings toggle.
        /// </summary>
        public void SetGuideModalSuppressed(bool suppressed)
        {
            if (_suppressedByGuide == suppressed)
                return;

            _suppressedByGuide = suppressed;
            RefreshRootVisibility();
        }

        #endregion

        #region Initialization

#if UNITY_EDITOR
        private void Reset()
        {
            if (unlitShader == null)
                unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
        }

        private void OnValidate()
        {
            if (unlitShader == null)
                unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
        }
#endif

        private void BuildMaterials()
        {
            Shader resolvedShader = unlitShader != null ? unlitShader : Shader.Find("Universal Render Pipeline/Unlit");
            if (resolvedShader == null)
                resolvedShader = Shader.Find("Unlit/Color");
            if (resolvedShader == null)
                resolvedShader = Shader.Find("Sprites/Default");
            if (resolvedShader == null)
            {
                Debug.LogError("[SkeletonVisualizer] Nessuno shader Unlit disponibile per i materiali dello scheletro.");
                return;
            }

            _jointMaterial = new Material(resolvedShader);
            SetMaterialColor(_jointMaterial, goodJointColor);
            _errorJointMaterial = new Material(resolvedShader);
            SetMaterialColor(_errorJointMaterial, errorJointColor);
            _boneMaterial = new Material(resolvedShader);
            SetMaterialColor(_boneMaterial, boneColor);
        }

        private void BuildSkeletonGeometry()
        {
            _visualRoot = new GameObject("BlazePoseSkeleton_Runtime");
            _visualRoot.transform.SetParent(transform, false);

            _jointTransforms = new Transform[PoseFrame.LandmarkCount];
            _jointRenderers = new Renderer[PoseFrame.LandmarkCount];

            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                GameObject jointGo;
                if (jointPrefab != null)
                {
                    jointGo = Instantiate(jointPrefab, _visualRoot.transform);
                }
                else
                {
                    jointGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    jointGo.transform.SetParent(_visualRoot.transform, false);
                    Collider col = jointGo.GetComponent<Collider>();
                    if (col != null) Destroy(col);
                }

                jointGo.name = $"Joint_{i}_{(PoseLandmark)i}";
                jointGo.transform.localScale = Vector3.one * (jointRadius * 2f);

                Renderer rend = jointGo.GetComponentInChildren<Renderer>();
                if (rend != null)
                {
                    rend.sharedMaterial = _jointMaterial;
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    rend.receiveShadows = false;
                }

                jointGo.SetActive(false);
                _jointTransforms[i] = jointGo.transform;
                _jointRenderers[i] = rend;
            }

            int totalConnections = BodyConnections.Length + (showFaceLandmarks ? FaceConnections.Length : 0);
            _activeConnections = new (PoseLandmark, PoseLandmark)[totalConnections];
            for (int i = 0; i < BodyConnections.Length; i++)
                _activeConnections[i] = BodyConnections[i];

            if (showFaceLandmarks)
            {
                for (int i = 0; i < FaceConnections.Length; i++)
                    _activeConnections[BodyConnections.Length + i] = FaceConnections[i];
            }

            _boneLines = new LineRenderer[_activeConnections.Length];
            for (int i = 0; i < _activeConnections.Length; i++)
            {
                GameObject boneGo = new GameObject($"Bone_{_activeConnections[i].a}_{_activeConnections[i].b}");
                boneGo.transform.SetParent(_visualRoot.transform, false);

                LineRenderer lr = boneGo.AddComponent<LineRenderer>();
                lr.positionCount = 2;
                lr.useWorldSpace = true;
                lr.startWidth = boneWidth;
                lr.endWidth = boneWidth;
                lr.numCapVertices = 4;
                lr.sharedMaterial = _boneMaterial;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.enabled = false;

                _boneLines[i] = lr;
            }
        }

        private bool ShouldRender()
        {
            return _visible && !_suppressedByGuide && (!onlyVisibleDuringWorkout || _inWorkout);
        }

        private void RefreshRootVisibility()
        {
            if (_visualRoot != null)
                _visualRoot.SetActive(ShouldRender());
        }

        private void SetAllElementsActive(bool active)
        {
            if (_jointTransforms != null)
            {
                for (int i = 0; i < _jointTransforms.Length; i++)
                {
                    if (_jointTransforms[i] != null && _jointTransforms[i].gameObject.activeSelf != active)
                        _jointTransforms[i].gameObject.SetActive(active);
                }
            }

            if (_boneLines != null)
            {
                for (int i = 0; i < _boneLines.Length; i++)
                {
                    if (_boneLines[i] != null && _boneLines[i].enabled != active)
                        _boneLines[i].enabled = active;
                }
            }
        }

        private void HandleExerciseSelected(ExerciseType exercise)
        {
            _inWorkout = true;
            _hasError = false;
            RefreshRootVisibility();
        }

        private void HandleWorkoutEnded()
        {
            _inWorkout = false;
            _hasError = false;
            SetAllElementsActive(false);
            RefreshRootVisibility();
        }

        #endregion
    }
}
