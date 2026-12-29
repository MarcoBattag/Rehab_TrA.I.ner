using RehabTrainer.Core;
using UnityEngine;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Controls the translucent 3D Ghost Avatar (Y Bot = Male, X Bot = Female):
    /// - Switches M/F model based on saved UserProfileData
    /// - Drives Animator int parameter "ExerciseIndex" and playback speed synchronization
    /// - Updates ghostOverlay.mat shader properties (_ErrorPos, _ErrorWeight, _ErrorRadius)
    ///   from ExerciseFeedback frames.
    /// </summary>
    public class GhostController : MonoBehaviour
    {
        private static readonly int ErrorPosId = Shader.PropertyToID("_ErrorPos");
        private static readonly int ErrorWeightId = Shader.PropertyToID("_ErrorWeight");
        private static readonly int ErrorRadiusId = Shader.PropertyToID("_ErrorRadius");

        [Header("Avatars (Y Bot = Male, X Bot = Female)")]
        [SerializeField] private GameObject maleAvatarRoot;
        [SerializeField] private GameObject femaleAvatarRoot;
        [Tooltip("Optional fallback Animator if only one avatar is assigned.")]
        [SerializeField] private Animator fallbackAnimator;

        [Header("Ghost Shader Material")]
        [Tooltip("Assign Assets/Material/ghostOverlay.mat. A runtime instance is created automatically so the asset on disk is not modified.")]
        [SerializeField] private Material ghostMaterial;
        [SerializeField] private bool autoApplyMaterialToRenderers = true;
        [SerializeField, Min(0.05f)] private float errorRadius = 0.25f;
        [SerializeField, Min(0f)] private float errorBlendSpeed = 8f;

        [Header("Animator Configuration")]
        [SerializeField] private string exerciseIndexParam = "ExerciseIndex";
        [SerializeField, Range(0.1f, 2f)] private float defaultPlaybackSpeed = 1f;
        [SerializeField, Min(1f)] private float rotateSmoothSpeed = 10f;

        [Header("Optional Integrations (UI & Mock)")]
        [SerializeField] private WorkoutUIManager uiManager;
        [SerializeField] private MockFeedbackProvider mockProvider;
        [SerializeField] private bool onlyVisibleDuringWorkout = true;

        public Animator ActiveAnimator { get; private set; }
        public ExerciseType CurrentExercise { get; private set; } = ExerciseType.AirSquat;
        public int CurrentSideIndex { get; private set; } = 0;
        public AvatarGender CurrentGender { get; private set; } = AvatarGender.Male;
        public bool IsPlaying => _isPlaying;

        private Material _runtimeMaterial;
        private int _exerciseIndexHash;
        private float _currentErrorWeight;
        private float _targetErrorWeight;
        private Vector3 _targetErrorPos;
        private bool _userVisibilitySetting = true;
        private bool _isInWorkoutScreen;
        private bool _isPlaying;
        private bool _isGuidePreviewActive;
        private Quaternion _targetRotation;
        private bool _isRotating;
        private FullBodyAvatarDriver _fullBodyDriver;

        private void Awake()
        {
            _exerciseIndexHash = Animator.StringToHash(exerciseIndexParam);
            _targetRotation = transform.rotation;
            maleAvatarRoot = ResolveSceneInstance(maleAvatarRoot);
            femaleAvatarRoot = ResolveSceneInstance(femaleAvatarRoot);

            _fullBodyDriver = GetComponent<FullBodyAvatarDriver>() ?? gameObject.AddComponent<FullBodyAvatarDriver>();
            CaptureAvatarRestPoses();

            InitializeRuntimeMaterial();

            UserProfileData profile = UserProfileStore.Load();
            CurrentGender = profile.gender;

            if (uiManager != null)
                _userVisibilitySetting = uiManager.ShowGhostAvatarEnabled;

            ApplyActiveGenderAvatar();
            ClearErrorHighlight(immediate: true);
        }

        private void OnEnable()
        {
            if (uiManager != null)
            {
                uiManager.OnExerciseSelected += HandleExerciseSelected;
                uiManager.OnExerciseSideChanged += HandleExerciseSideChanged;
                uiManager.OnSetStarted += HandleSetStarted;
                uiManager.OnRestStarted += HandleRestStarted;
                uiManager.OnWorkoutEnded += HandleWorkoutEnded;
                uiManager.OnUserProfileUpdated += HandleUserProfileUpdated;
                uiManager.OnGhostAvatarSettingChanged += SetGhostVisible;
                uiManager.OnGhostSpeedSettingChanged += HandleGhostSpeedSettingChanged;
                uiManager.OnRotateAvatarRequested += RotateAvatar90;
            }

            if (mockProvider != null)
            {
                mockProvider.OnFeedbackGenerated += ApplyFeedback;
            }
        }

        private void OnDisable()
        {
            if (uiManager != null)
            {
                uiManager.OnExerciseSelected -= HandleExerciseSelected;
                uiManager.OnExerciseSideChanged -= HandleExerciseSideChanged;
                uiManager.OnSetStarted -= HandleSetStarted;
                uiManager.OnRestStarted -= HandleRestStarted;
                uiManager.OnWorkoutEnded -= HandleWorkoutEnded;
                uiManager.OnUserProfileUpdated -= HandleUserProfileUpdated;
                uiManager.OnGhostAvatarSettingChanged -= SetGhostVisible;
                uiManager.OnGhostSpeedSettingChanged -= HandleGhostSpeedSettingChanged;
                uiManager.OnRotateAvatarRequested -= RotateAvatar90;
            }

            if (mockProvider != null)
            {
                mockProvider.OnFeedbackGenerated -= ApplyFeedback;
            }
        }

        private void Start()
        {
            if (uiManager != null)
            {
                _userVisibilitySetting = uiManager.ShowGhostAvatarEnabled;
                defaultPlaybackSpeed = uiManager.GhostPlaybackSpeed;
                _isInWorkoutScreen = uiManager.CurrentState == WorkoutUIManager.UIState.Workout;
            }

            RefreshVisibility();
            PauseAnimation();
        }

        private void Update()
        {
            if (_isRotating)
            {
                float rt = 1f - Mathf.Exp(-rotateSmoothSpeed * Time.deltaTime);
                transform.rotation = Quaternion.Slerp(transform.rotation, _targetRotation, rt);
                if (Quaternion.Angle(transform.rotation, _targetRotation) < 0.25f)
                {
                    transform.rotation = _targetRotation;
                    _isRotating = false;
                }
            }

            if (_runtimeMaterial == null)
                return;

            if (errorBlendSpeed > 0f)
            {
                float t = 1f - Mathf.Exp(-errorBlendSpeed * Time.deltaTime);
                _currentErrorWeight = Mathf.Lerp(_currentErrorWeight, _targetErrorWeight, t);
            }
            else
            {
                _currentErrorWeight = _targetErrorWeight;
            }

            _runtimeMaterial.SetVector(ErrorPosId, new Vector4(_targetErrorPos.x, _targetErrorPos.y, _targetErrorPos.z, 0f));
            _runtimeMaterial.SetFloat(ErrorWeightId, _currentErrorWeight);
            _runtimeMaterial.SetFloat(ErrorRadiusId, errorRadius);
        }

        private void OnDestroy()
        {
            if (_runtimeMaterial != null)
            {
                Destroy(_runtimeMaterial);
                _runtimeMaterial = null;
            }
        }

        #region Public API

        /// <summary>
        /// Updates the Ghost shader highlight (_ErrorPos, _ErrorWeight) from the latest ExerciseFeedback.
        /// </summary>
        public void ApplyFeedback(ExerciseFeedback feedback)
        {
            if (feedback.hasError)
            {
                _targetErrorPos = feedback.errorWorldPos;
                _targetErrorWeight = 1f;
            }
            else
            {
                _targetErrorWeight = 0f;
            }
        }

        /// <summary>
        /// Switches the active exercise animation on the Animator via the int parameter "ExerciseIndex".
        /// </summary>
        public void SetExercise(ExerciseType exercise)
        {
            SetExerciseSide(exercise, 0);
        }

        /// <summary>
        /// Switches the active exercise animation and side (e.g. Affondi: 0 = Destra, 1 = Sinistra).
        /// </summary>
        public void SetExerciseSide(ExerciseType exercise, int sideIndex)
        {
            CurrentExercise = exercise;
            CurrentSideIndex = sideIndex;
            SetExerciseByIndex(GetAnimatorExerciseIndex(exercise, sideIndex));
        }

        public static int GetAnimatorExerciseIndex(ExerciseType exercise, int sideIndex = 0)
        {
            switch (exercise)
            {
                case ExerciseType.Affondi:      return sideIndex == 1 ? 7 : 6;
                case ExerciseType.ChildPose:    return 8;
                case ExerciseType.GluteBridge:  return 9;
                case ExerciseType.KneesToChest: return 10;
                default:                        return (int)exercise;
            }
        }

        /// <summary>
        /// Switches the active exercise animation by integer index (0..5 matching ExerciseType).
        /// </summary>
        public void SetExerciseByIndex(int index)
        {
            if (ActiveAnimator == null)
                return;

            if (HasIntParameter(ActiveAnimator, _exerciseIndexHash))
            {
                ActiveAnimator.SetInteger(_exerciseIndexHash, index);
            }
        }

        /// <summary>
        /// Sets the Animator playback speed (use 0 to pause, 1 for normal speed, or modulate for user sync).
        /// </summary>
        public void SetPlaybackSpeed(float speed)
        {
            float clamped = Mathf.Max(0f, speed);
            _isPlaying = clamped > 0.001f;

            if (ActiveAnimator != null)
                ActiveAnimator.speed = clamped;
        }

        public void ResumeAnimation()
        {
            SetPlaybackSpeed(defaultPlaybackSpeed);
        }

        public void PauseAnimation()
        {
            SetPlaybackSpeed(0f);
        }

        /// <summary>
        /// Switches between Male (Y Bot) and Female (X Bot) Ghost Avatar.
        /// </summary>
        public void SetGender(AvatarGender gender)
        {
            CurrentGender = gender;
            ApplyActiveGenderAvatar();
            SetExerciseSide(CurrentExercise, CurrentSideIndex);
            SetPlaybackSpeed(_isPlaying ? defaultPlaybackSpeed : 0f);
        }

        /// <summary>
        /// Enables or disables Ghost Avatar visibility (e.g. from the Settings toggle).
        /// </summary>
        public void SetGhostVisible(bool visible)
        {
            _userVisibilitySetting = visible;
            RefreshVisibility();
        }

        /// <summary>
        /// Clears any red error highlight on the Ghost shader.
        /// </summary>
        public void ClearErrorHighlight(bool immediate = false)
        {
            _targetErrorWeight = 0f;
            if (immediate)
            {
                _currentErrorWeight = 0f;
                if (_runtimeMaterial != null)
                    _runtimeMaterial.SetFloat(ErrorWeightId, 0f);
            }
        }

        /// <summary>
        /// Smoothly rotates the Ghost Avatar by 90 degrees around the vertical Y axis
        /// (useful for switching between frontal and lateral/profile exercises like Plank or Push-Up).
        /// </summary>
        public void RotateAvatar90()
        {
            _targetRotation = (_isRotating ? _targetRotation : transform.rotation) * Quaternion.Euler(0f, 90f, 0f);
            _isRotating = true;
        }

        /// <summary>
        /// Temporarily forces the active Ghost Avatar visible while the '?' Exercise Guide Modal
        /// renders a live 3D animation preview.
        /// </summary>
        public void SetGuidePreviewActive(bool active)
        {
            _isGuidePreviewActive = active;
            if (active)
                _fullBodyDriver?.ReleaseControl();
            RefreshVisibility();
        }

        /// <summary>
        /// Mirrors the user's real-time camera-aligned 3D PoseFrame directly onto the green Ghost Avatar
        /// (full-body tracking mode). Ignored while the '?' 3D Guide Modal is open.
        /// </summary>
        public void ApplyLiveUserPose(in PoseFrame visualPose)
        {
            if (_isGuidePreviewActive || !ShouldShowAvatar() || ActiveAnimator == null)
                return;

            _fullBodyDriver?.SetLivePose(ActiveAnimator, in visualPose);
        }

        /// <summary>
        /// Releases live full-body mirroring and restores normal Animator playback (e.g. for '?' guide or menus).
        /// </summary>
        public void ReleaseLiveUserPose()
        {
            _fullBodyDriver?.ReleaseControl();
        }

        private void CaptureAvatarRestPoses()
        {
            if (_fullBodyDriver == null)
                return;

            if (maleAvatarRoot != null)
            {
                Animator mAnim = maleAvatarRoot.GetComponentInChildren<Animator>(includeInactive: true);
                if (mAnim != null) _fullBodyDriver.CaptureRestPose(mAnim);
            }
            if (femaleAvatarRoot != null)
            {
                Animator fAnim = femaleAvatarRoot.GetComponentInChildren<Animator>(includeInactive: true);
                if (fAnim != null) _fullBodyDriver.CaptureRestPose(fAnim);
            }
            if (fallbackAnimator != null)
            {
                _fullBodyDriver.CaptureRestPose(fallbackAnimator);
            }
        }

        #endregion

        #region Internal Helpers

        private GameObject ResolveSceneInstance(GameObject assigned)
        {
            if (assigned == null || assigned.scene.IsValid())
                return assigned;

            // The user dragged a Prefab asset from the Project window instead of a Hierarchy instance.
            // Try finding a matching child under this GhostAvatar first; otherwise instantiate it.
            Transform child = transform.Find(assigned.name);
            if (child != null)
                return child.gameObject;

            GameObject instance = Instantiate(assigned, transform);
            instance.name = assigned.name;
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            return instance;
        }

        private void InitializeRuntimeMaterial()
        {
            if (ghostMaterial == null)
                return;

            _runtimeMaterial = new Material(ghostMaterial)
            {
                name = $"{ghostMaterial.name} (Runtime)"
            };
            _runtimeMaterial.SetFloat(ErrorWeightId, 0f);
            _runtimeMaterial.SetFloat(ErrorRadiusId, errorRadius);

            if (autoApplyMaterialToRenderers)
            {
                ApplyMaterialToHierarchy(maleAvatarRoot);
                ApplyMaterialToHierarchy(femaleAvatarRoot);

                if (maleAvatarRoot == null && femaleAvatarRoot == null)
                    ApplyMaterialToHierarchy(gameObject);
            }
        }

        private void ApplyMaterialToHierarchy(GameObject root)
        {
            if (root == null || _runtimeMaterial == null)
                return;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(includeInactive: true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] mats = new Material[renderers[i].sharedMaterials.Length];
                for (int m = 0; m < mats.Length; m++)
                    mats[m] = _runtimeMaterial;

                renderers[i].sharedMaterials = mats;
            }
        }

        private void ApplyActiveGenderAvatar()
        {
            bool showMale = CurrentGender == AvatarGender.Male;

            if (maleAvatarRoot != null)
                maleAvatarRoot.SetActive(showMale && ShouldShowAvatar());

            if (femaleAvatarRoot != null)
                femaleAvatarRoot.SetActive(!showMale && ShouldShowAvatar());

            GameObject activeRoot = showMale ? maleAvatarRoot : femaleAvatarRoot;
            if (activeRoot != null)
                ActiveAnimator = activeRoot.GetComponentInChildren<Animator>(includeInactive: true);
            else
                ActiveAnimator = fallbackAnimator != null ? fallbackAnimator : GetComponentInChildren<Animator>(includeInactive: true);
        }

        private bool ShouldShowAvatar()
        {
            if (_isGuidePreviewActive)
                return true;

            if (!_userVisibilitySetting)
                return false;

            return !onlyVisibleDuringWorkout || _isInWorkoutScreen;
        }

        private void RefreshVisibility()
        {
            bool visible = ShouldShowAvatar();
            bool isMale = CurrentGender == AvatarGender.Male;

            bool maleWasActive = maleAvatarRoot != null && maleAvatarRoot.activeSelf;
            bool femaleWasActive = femaleAvatarRoot != null && femaleAvatarRoot.activeSelf;

            bool showMale = visible && isMale;
            bool showFemale = visible && !isMale;

            if (maleAvatarRoot != null)
                maleAvatarRoot.SetActive(showMale);

            if (femaleAvatarRoot != null)
                femaleAvatarRoot.SetActive(showFemale);

            bool newlyActivated = (showMale && !maleWasActive) || (showFemale && !femaleWasActive);
            if (newlyActivated && ActiveAnimator != null)
            {
                SetExerciseSide(CurrentExercise, CurrentSideIndex);
                ActiveAnimator.speed = _isPlaying ? defaultPlaybackSpeed : 0f;
            }
        }

        private static bool HasIntParameter(Animator animator, int paramHash)
        {
            if (animator == null || animator.runtimeAnimatorController == null)
                return false;

            AnimatorControllerParameter[] parameters = animator.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].nameHash == paramHash && parameters[i].type == AnimatorControllerParameterType.Int)
                    return true;
            }
            return false;
        }

        #endregion

        #region UI Event Handlers

        private void HandleExerciseSelected(ExerciseType exercise)
        {
            _isInWorkoutScreen = true;
            RefreshVisibility();
            SetExercise(exercise);
            ClearErrorHighlight(immediate: true);
            PauseAnimation();
        }

        private void HandleExerciseSideChanged(ExerciseType exercise, int sideIndex)
        {
            SetExerciseSide(exercise, sideIndex);
        }

        private void HandleSetStarted(int currentSet, int totalSets)
        {
            _isInWorkoutScreen = true;
            RefreshVisibility();
            SetExerciseSide(CurrentExercise, CurrentSideIndex);
            ResumeAnimation();
        }

        private void HandleRestStarted()
        {
            PauseAnimation();
            ClearErrorHighlight();
        }

        private void HandleWorkoutEnded()
        {
            _isInWorkoutScreen = false;
            _fullBodyDriver?.ReleaseControl();
            PauseAnimation();
            ClearErrorHighlight(immediate: true);
            RefreshVisibility();
        }

        private void HandleUserProfileUpdated(UserProfileData profile)
        {
            if (profile != null)
                SetGender(profile.gender);
        }

        private void HandleGhostSpeedSettingChanged(float newSpeed)
        {
            defaultPlaybackSpeed = Mathf.Clamp(newSpeed, 0.5f, 1.5f);
            if (_isPlaying)
                SetPlaybackSpeed(defaultPlaybackSpeed);
        }

        #endregion
    }
}
